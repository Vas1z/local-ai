using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.ComponentModel;

namespace LocalAI;

public class Engine:IDisposable {
    [DllImport("kernel32",SetLastError=true)] static extern IntPtr CreateJobObject(IntPtr a,string n);
    [DllImport("kernel32",SetLastError=true)] static extern bool SetInformationJobObject(IntPtr job,int c,byte[] buf,int length);
    [DllImport("kernel32",SetLastError=true)] static extern bool AssignProcessToJobObject(IntPtr job,IntPtr process);
    [DllImport("kernel32")] static extern bool QueryInformationJobObject(IntPtr job,int c,long[] buf,int length,IntPtr returned);
    [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
    IntPtr job;
    Process server;
    HttpClient http;
    public Uri Address=>http?.BaseAddress;
    public int[] Pids(){
        long[] list=new long[129];
        if(job==IntPtr.Zero || !QueryInformationJobObject(job,3,list,list.Length*8,IntPtr.Zero)) return [];
        return list.Skip(1).Where(x=>x!=0).Select(x=>(int)x).ToArray();
    }
    readonly Stopwatch clock=Stopwatch.StartNew();
    double lastClock,lastCpu;
    public (double ram,double cpu) Measure(){
        double ram=0,cpu=0;
        foreach(int id in Pids().Append(Environment.ProcessId)){
            try{
                using var p=Process.GetProcessById(id);
                ram+=p.WorkingSet64;
                cpu+=p.TotalProcessorTime.TotalSeconds;
            }catch{}
        }
        double now=clock.Elapsed.TotalSeconds;
        double percent=Math.Clamp((cpu-lastCpu)*100/Math.Max(.001,now-lastClock)/Environment.ProcessorCount,0,100);
        lastClock=now;lastCpu=cpu;
        return (ram/1048576,percent);
    }
    public bool Alive=>server!=null && !server.HasExited;
    public static bool Local(string model)=>!string.IsNullOrWhiteSpace(model) && !model.Contains("cloud",StringComparison.OrdinalIgnoreCase) && !model.Contains("://") && model.Length<=256;
    readonly StringBuilder messages=new();
    readonly object logWrite=new();
    System.Threading.Timer flush;
    void Log(object sender,DataReceivedEventArgs a){
        if(a.Data==null)return;
        lock(messages){if(messages.Length<128000)messages.AppendLine(a.Data);}
    }
    void WriteLog(){
        lock(logWrite){
            string value;
            lock(messages){
                if(messages.Length==0)return;
                value=messages.ToString();messages.Clear();
            }
            try{
                var path="logs/ollama.log";
                if(File.Exists(path) && new FileInfo(path).Length>512000) File.Move(path,path+".1",true);
                File.AppendAllText(path,value);
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
    public async Task<string[]> Start(CancellationToken ct){
        Dispose();
        flush=new System.Threading.Timer(_=>WriteLog(),null,2000,3000);
        var exe=Path.GetFullPath("ollama/ollama.exe");
        if(!File.Exists(exe)) throw new IOException("Не найден ollama/ollama.exe. Скопируйте полную сборку.");
        job=CreateJobObject(IntPtr.Zero,null);
        var limits=new byte[144];limits[17]=0x20; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE, x64
        if(job==IntPtr.Zero || !SetInformationJobObject(job,9,limits,limits.Length)) throw new Win32Exception();
        for(int attempt=0;attempt<3;attempt++){
            ct.ThrowIfCancellationRequested();
            using var socket=new TcpListener(IPAddress.Loopback,0);
            socket.Start(); int port=((IPEndPoint)socket.LocalEndpoint).Port;
            var url="http://127.0.0.1:"+port;
            var si=new ProcessStartInfo(exe,"serve"){WorkingDirectory=Path.GetDirectoryName(exe),
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true,
                StandardErrorEncoding=Encoding.UTF8,StandardOutputEncoding=Encoding.UTF8};
            var e=si.Environment;
            foreach(var k in e.Keys.ToArray()) if(k.StartsWith("OLLAMA_",StringComparison.OrdinalIgnoreCase) || k.EndsWith("_PROXY",StringComparison.OrdinalIgnoreCase)) e.Remove(k);
            e["OLLAMA_MODELS"]=Path.GetFullPath("models");
            e["OLLAMA_HOST"]=url;e["OLLAMA_NO_CLOUD"]="1";e["OLLAMA_NOPRUNE"]="1";
            e["OLLAMA_LOAD_TIMEOUT"]="12m";
            e["NO_PROXY"]="localhost,127.0.0.1,::1";
            e["HTTP_PROXY"]=e["HTTPS_PROXY"]="http://127.0.0.1:0";
            e["OLLAMA_NUM_PARALLEL"]="1";e["OLLAMA_MAX_LOADED_MODELS"]="1";
            e["OLLAMA_VULKAN"]="false";e["OLLAMA_DEBUG"]="false";e["OLLAMA_NOHISTORY"]="1";
            e["HOME"]=e["USERPROFILE"]=e["LOCALAPPDATA"]=e["APPDATA"]=Path.GetFullPath("data/settings");
            e["TEMP"]=e["TMP"]=Directory.CreateDirectory("data/tmp").FullName;
            e["PATH"]=si.WorkingDirectory+";"+Environment.SystemDirectory+";"+Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            socket.Stop();
            server=Process.Start(si);
            if(!AssignProcessToJobObject(job,server.Handle)){
                int code=Marshal.GetLastWin32Error();
                if(!server.HasExited) server.Kill(true);
                throw new Win32Exception(code,"Не удалось изолировать процесс Ollama. Проверьте ограничения Windows.");
            }
            server.ErrorDataReceived+=Log;server.OutputDataReceived+=Log;
            server.BeginErrorReadLine();server.BeginOutputReadLine();
            http=new HttpClient(new SocketsHttpHandler{UseProxy=false,AllowAutoRedirect=false,ConnectTimeout=TimeSpan.FromSeconds(3)})
                {BaseAddress=new Uri(url),Timeout=TimeSpan.FromMinutes(15)};
            for(int j=0;j<400 && Alive;j++){
                await Task.Delay(150,ct);
                try {
                    var tags=JsonNode.Parse(await http.GetStringAsync("api/tags",ct));
                    if(!Alive) break;
                    return tags["models"].AsArray().Where(x=>x["remote_host"]==null && x["remote_model"]==null)
                        .Select(x=>(string)x["name"]).Where(Local).ToArray();
                }catch(HttpRequestException){}
            }
            if(Alive) server.Kill(true);
            server.Dispose();server=null;http.Dispose();
        }
        throw new IOException("Не удалось запустить Ollama на локальном порту. Проверьте политики Windows и logs/ollama.log.");
    }
    static StringContent Json(object data)=>new(JsonSerializer.Serialize(data),Encoding.UTF8,"application/json");
    public async Task<(bool tools,bool thinking,int context)> Features(string model,CancellationToken ct){
        if(!Alive || !Local(model)) throw new IOException("Нет локальной модели.");
        using var r=await http.PostAsync("api/show",Json(new{model}),ct);
        var body=JsonNode.Parse(await r.Content.ReadAsStringAsync(ct));
        if(!r.IsSuccessStatusCode || body["remote_model"]!=null || body["remote_host"]!=null) throw new IOException("Нужна установленная локальная модель.");
        var caps=body["capabilities"]?.AsArray().Select(x=>(string)x).ToArray()??[];
        var size=body["model_info"]?.AsObject().FirstOrDefault(p=>p.Key.EndsWith(".context_length")).Value;
        return (caps.Contains("tools"),caps.Contains("thinking"),(int?)size??0);
    }
    public async Task<JsonObject> Stream(object payload,Action<string,bool> delta,CancellationToken ct){
        if(!Alive) throw new IOException("Процесс Ollama остановлен. Перезапустите сервер.");
        using var req=new HttpRequestMessage(HttpMethod.Post,"api/chat"){Content=Json(payload)};
        using var response=await http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,ct);
        using var reader=new StreamReader(await response.Content.ReadAsStreamAsync(ct));
        var calls=new JsonArray();
        while(await reader.ReadLineAsync(ct) is string line){
            if(line.Length==0) continue;
            var row=JsonNode.Parse(line).AsObject();
            if(row["error"]!=null) throw new IOException((string)row["error"]);
            var msg=row["message"];
            if(msg?["tool_calls"] is JsonArray a) foreach(var call in a) calls.Add(call.DeepClone());
            if((string)msg?["thinking"] is {Length:>0} thought) delta(thought,true);
            if((string)msg?["content"] is {Length:>0} chunk) delta(chunk,false);
            if((bool?)row["done"]==true){
                row["calls"]=calls;
                return row;
            }
        }
        throw new IOException("Ollama прервала ответ. Проверьте свободную память и журнал.");
    }
    public void Dispose(){
        http?.Dispose();http=null;
        if(job!=IntPtr.Zero){CloseHandle(job);job=IntPtr.Zero;}
        server?.WaitForExit(2500);server?.Dispose();server=null;
        flush?.Dispose();flush=null;WriteLog();
    }
}



