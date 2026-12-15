using LocalAI;
using System.IO.Compression;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
Console.OutputEncoding=Encoding.UTF8;
Console.WriteLine(Environment.UserName+" "+Environment.OSVersion);
var dir=Directory.CreateDirectory("build/Проверка с пробелами/"+Guid.NewGuid().ToString("N")).FullName;
var root=Directory.CreateDirectory(dir+"/файлы").FullName;
void Check(bool ok,string name){
    Console.WriteLine((ok?"OK ":"FAIL ")+name);
    if(!ok) throw new Exception(name);
}
if(!args.Contains("live")){
    Directory.SetCurrentDirectory(dir);
    Directory.CreateDirectory("data/chats");Directory.CreateDirectory("data/settings");
    var s=Settings.Load(out var warning);Check(warning==null && s.theme=="dark","config");
    Check(s.default_model=="qwen3:1.7b","default Qwen3 1.7B");
    File.WriteAllBytes("a.001",[1,2]);File.WriteAllBytes("a.002",[3,4]);
    var expected=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(new byte[]{1,2,3,4}));
    await PortableModel.Join(["a.001","a.002"],"merged.bin",4,expected,null,default);
    Check(File.ReadAllBytes("merged.bin").SequenceEqual(new byte[]{1,2,3,4}),"part order and integrity");
    bool invalid=false;
    try{await PortableModel.Join(["a.002","a.001"],"invalid.bin",4,expected,null,default);}
    catch(InvalidDataException){invalid=true;}
    Check(invalid && !File.Exists("invalid.bin") && !Directory.EnumerateFiles(".","invalid.bin.*.tmp").Any(),"reject bad SHA256");
    s.theme="light";s.model_options.top_k=31;s.Save();
    Check(Settings.Load(out warning).model_options.top_k==31,"save settings");
    File.WriteAllText("config.json",File.ReadAllText("config.json").Replace("light","dark"));
    Check(Settings.Load(out warning).theme=="dark","manual config");
    File.WriteAllText("config.json","{oops");
    Check(Settings.Load(out warning).theme=="dark" && warning!=null && File.ReadAllText("config.json")=="{oops","broken config");
    var chat=new Chat{Title="История",Items=[new Entry{Role="user",Text="Вопрос"}]};
    chat.SetFolder(root);chat.Save();
    Check(Store.List()[0].Title==chat.Title && Chat.Read(chat.Id).Items[0].Text=="Вопрос" && Chat.Read(chat.Id).Root==root,"chat");
    chat.Items.Clear();chat.Title="Чат 2";chat.Save();Check(Chat.Read(chat.Id).Items.Count==0,"clear");
    File.Delete(chat.PathName);Check(Store.List().Count==0,"delete chat");
    var ws=new Workspace(root);
    var code="index.html\n```html\n<link href=\"css/style.css\" rel=\"stylesheet\">\n<button>OK</button>\n```\n```css\nbutton { background: blue; }\n```";
    var project=new Chat(); project.SetFolder(root);
    var report=new Entry();
    await ProjectFiles.Save(project,report,code,p=>Task.FromResult(true),default);
    Check(File.ReadAllText(root+"/css/style.css")=="button { background: blue; }\n" && project.ProjectPaths.Count==2,"/file HTML and nested CSS");
    await ProjectFiles.Save(project,report,code.Replace("blue","yellow"),p=>Task.FromResult(false),default);
    Check(File.ReadAllText(root+"/css/style.css").Contains("blue"),"cancel /file");
    bool unsafePath=false;
    try{ProjectFiles.Parse("../bad.py\n```python\nx=1\n```");}catch(IOException){unsafePath=true;}
    Check(unsafePath && ProjectFiles.Parse("```js\nunfinished").Count==0,"reject unsafe and incomplete blocks");
    Task<string> Run(string op,string path,string content=null,bool yes=true){
        var a=new JsonObject{["path"]=path};
        if(content!=null)a[op=="rename"?"destination":op is "find" or "search"?"query":"content"]=content;
        return ws.Run(op,a,p=>Task.FromResult(yes),default);
    }
    await Run("mkdir","проект");await Run("create","проект/a.txt","текст");await Run("edit","проект/a.txt","пример");
    Check(await Run("read","проект/a.txt")=="пример","write edit read");
    foreach(var op in new[]{"tree","find","search"})Check((await Run(op,".",op=="tree"?null:op=="find"?"a.":"пример")).Contains("a.txt"),op);
    await Run("rename","проект/a.txt","b.py");await Run("delete","b.py",null,false);
    Check(File.Exists(root+"/b.py"),"refuse delete");
    await Run("delete","b.py");Check(!File.Exists(root+"/b.py"),"delete");
    foreach(var path in new[]{@"..\leak.txt","../leak.txt","C:/secret.txt",@"\\host\share\x.txt","CON.txt","abc:123.txt","проект/../x.txt","file.txt.","/abs.txt"}){
        bool blocked=false;
        try{await Run("create",path,"тест",false);}catch(IOException){blocked=true;}
        Check(blocked,path);
    }
    File.WriteAllText(root+"/test.txt","Текст",Encoding.GetEncoding(1251));
    Check(Documents.Read(root+"/test.txt").Text=="Текст","1251");
    File.SetAttributes(root+"/test.txt",FileAttributes.ReadOnly);
    bool denied=false;
    try{await Run("edit","test.txt","new");}catch(UnauthorizedAccessException e){denied=Store.Error(e).StartsWith("Нет прав");}
    finally{File.SetAttributes(root+"/test.txt",FileAttributes.Normal);}
    Check(denied && Documents.Read(root+"/test.txt").Text=="Текст","write denied");
    using(var handle=File.Open(root+"/test.txt",FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
        bool blocked=false;
        try{await Run("read","test.txt");}catch(IOException){blocked=true;}
        Check(blocked,"locked file");
    }
    using(var zip=ZipFile.Open(root+"/x.docx",ZipArchiveMode.Create)){
        using var wr=new StreamWriter(zip.CreateEntry("word/document.xml").Open());
        wr.Write("<document><p><t>Тест</t></p></document>");
    }
    Check(Documents.Read(root+"/x.docx").Text.Trim()=="Тест","DOCX");
    var pdf=new UglyToad.PdfPig.Writer.PdfDocumentBuilder();
    var page=pdf.AddPage(320,180);
    var font=pdf.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.Helvetica);
    page.AddText("Local AI 123",14,new UglyToad.PdfPig.Core.PdfPoint(25,60),font);
    File.WriteAllBytes(root+"/test.pdf",pdf.Build());
    Check(Documents.Read(root+"/test.pdf").Text.Contains("123"),"PDF");
    File.WriteAllText(root+"/test.md",new string('Я',64002),Encoding.Unicode);
    Check(Documents.Read(root+"/test.md") is {Cut:true,Text.Length:64000},"UTF16 cut");
    if(args.Length>0){
        using var guard=new Guard(args[0]);
        foreach(var name in new[]{"junction/outside.txt","hardlink.txt"}){
            bool blocked=false;
            try{guard.Resolve(name);}catch(IOException e){blocked=e.Message.StartsWith("Запрещены");}
            Check(blocked,name);
        }
    }
    File.WriteAllBytes(root+"/binary.txt",[0,0,1,1]);
    foreach(var file in new[]{"binary.txt","broken.pdf","broken.docx","x.jpg"}){
        if(!File.Exists(root+"/"+file))File.WriteAllText(root+"/"+file,"broken");
        bool blocked=false;try{Documents.Read(root+"/"+file);}catch{blocked=true;}
        Check(blocked,file);
    }
    return;
}
Directory.SetCurrentDirectory(args.First(x=>x!="live"));
using var engine=new Engine();
var cts=new CancellationTokenSource(TimeSpan.FromMinutes(8));
await PortableModel.Prepare(null,cts.Token);
var names=await engine.Start(cts.Token);
Check(names.SequenceEqual(["qwen3:1.7b"]),"model "+engine.Address+" "+string.Join(",",names));
var features=await engine.Features("qwen3:1.7b",cts.Token);
Console.WriteLine("tools think ctx "+features);
var cfg=Settings.Defaults();cfg.model_options.num_predict=256;cfg.model_options.seed=7;
if(args.Contains("project")){
    var project=new Chat();
    project.SetFolder(root);
    var html="<link rel=\"stylesheet\" href=\"style.css\">\n<button>OK</button>";
    project.Items.Add(new Entry{Role="assistant",Text=$"```html\n{html}\n```\n```css\nbody {{ margin: 0; }}\nbutton {{ background-color: blue; color: white; }}\n```"});
    async Task Turn(string text){
        project.Items.Add(new Entry{Role="user",Text=text});
        var a=new Entry{Role="assistant"};project.Items.Add(a);
        await new Conversation(engine).Generate(cfg,project,a,Console.WriteLine,p=>{
            Console.WriteLine(p.PathName+" => "+p.After);
            return Task.FromResult(p.PathName.StartsWith(root+"\\") && p.After!=null);
        },cts.Token);
        Console.WriteLine(a.Text+" "+a.Note);
    }
    await Turn("/file");
    await Turn("поменяй цвет кнопки на желтый");
    var css=File.ReadAllText(root+"/style.css");
    Check((css.Contains("yellow")||css.Contains("#ffff00",StringComparison.OrdinalIgnoreCase)) && css.Contains("margin: 0") && css.Contains("color: white") && File.ReadAllText(root+"/index.html")==html+"\n","automatic CSS edit");
    await Turn("/file Напиши hello.py для вывода строки Привет");
    Check(File.ReadAllText(root+"/hello.py").Contains("print"),"generate and save");
    return;
}
var sample=engine.Measure();Console.WriteLine("idle "+sample+" pids "+string.Join(',',engine.Pids()));
async Task<string> Generate(string question,bool folder=false,bool stop=false,Attachment file=null){
    var ch=new Chat{Items=[new Entry{Role="user",Text=question,Files=file==null?[]:[file]}]};
    if(folder)ch.SetFolder(root);
    var answer=new Entry{Role="assistant"};ch.Items.Add(answer);
    var gen=new Conversation(engine);
    using var token=CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
    var t=gen.Generate(cfg,ch,answer,x=>{},p=>{
        Console.WriteLine("preview "+p);
        return Task.FromResult(p.PathName==Path.Combine(root,"test.txt") && p.Action is "Создать файл" or "Заменить содержимое");
    },token.Token);
    double max=0,cpu=0;int samples=0;
    while(!t.IsCompleted){
        await Task.WhenAny(t,Task.Delay(500));
        var m=engine.Measure();max=Math.Max(max,m.ram);cpu+=m.cpu;samples++;
        if(stop && gen.Fragments>1)token.Cancel();
    }
    try{await t;}catch(OperationCanceledException) when(stop){Console.WriteLine("CANCELLED");}
    Console.WriteLine(answer.Text+" "+answer.Note);
    Console.WriteLine($"chunks={gen.Fragments} tokens={gen.Tokens} rate={gen.Rate:F2} time={gen.Time.Elapsed.TotalSeconds:F2}s maxRAM={max:F1} MiB meanCPU={cpu/samples:F1}%");
    return answer.Text;
}
File.WriteAllText(root+"/пример.txt","Название проекта — Северный маяк.");
var first=await Generate("What is the project name in the attachment? Ответь кратко.",file:Documents.Read(root+"/пример.txt"));
Check(first.Contains("Северный маяк",StringComparison.OrdinalIgnoreCase),"attachment content");
var original=cfg.system_prompt;
cfg.system_prompt="На любой вопрос отвечай одним словом Сирень. Больше ничего не пиши.";
var response=await Generate("Назови столицу Италии.");
Console.WriteLine("conflicting prompt: "+(response.Trim().TrimEnd('.','!').Equals("Сирень",StringComparison.OrdinalIgnoreCase)?"OK":"NOT FOLLOWED"));
cfg.system_prompt="Твоё имя — Сирень. На вопрос об имени отвечай только своим именем по-русски.";
var replyName=await Generate("Как тебя зовут?");
Check(replyName.Contains("Сирень",StringComparison.OrdinalIgnoreCase),"system context");
cfg.system_prompt=original;
await Generate("Напиши длинную сказку про зиму.",stop:true);
await Generate("Используй инструмент create. Создай test.txt с единственной строкой Привет. Затем ответь кратко.",true);
if(File.Exists(root+"/test.txt"))await Generate("Используй edit. Замени всё содержимое test.txt на Мир. Затем ответь кратко.",true);
Console.WriteLine("result file: "+(File.Exists(root+"/test.txt")?File.ReadAllText(root+"/test.txt"):"нет файла"));
Check(File.Exists(root+"/test.txt") && File.ReadAllText(root+"/test.txt").Trim().TrimEnd('.')=="Мир","model tools");
var ids=engine.Pids();Console.WriteLine("pids "+string.Join(',',ids));engine.Dispose();await Task.Delay(700);
Check(!Process.GetProcesses().Any(p=>ids.Contains(p.Id)),"exit");




