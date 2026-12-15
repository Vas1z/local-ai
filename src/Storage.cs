global using System;
global using System.IO;
global using System.Linq;
global using System.Collections.Generic;
global using System.Text;
global using System.Text.Json;
global using System.Text.Json.Nodes;
global using System.Threading;
global using System.Threading.Tasks;
global using System.Diagnostics;
global using System.Windows;
global using System.Windows.Controls;
global using System.Windows.Media;
using System.Text.Json.Serialization;
using System.Text.Encodings.Web;
using System.Text.Unicode;

namespace LocalAI;

public class Options {
    public double temperature {get;set;} = .6;
    public double top_p {get;set;} = .9;
    public int top_k {get;set;} = 40;
    public double repeat_penalty {get;set;} = 1.1;
    public int num_ctx {get;set;} = 4096;
    public int num_predict {get;set;} = 2048;
    public int num_thread {get;set;}
    public int seed {get;set;} = -1;
    [JsonExtensionData] public Dictionary<string,JsonElement> Other {get;set;}
}

public class Settings {
    public string language {get;set;}="ru";
    public string theme {get;set;}="dark";
    public string default_model {get;set;}="qwen3:1.7b";
    public bool minimize_to_tray {get;set;}=true;
    public bool tray_notifications {get;set;}
    public string system_prompt {get;set;}="";
    public Options model_options {get;set;}=new();
    public bool think {get;set;}
    public int keep_minutes {get;set;}=2;
    [JsonExtensionData] public Dictionary<string,JsonElement> Other {get;set;}
    public static Settings Defaults(){
        using var s=typeof(Settings).Assembly.GetManifestResourceStream("LocalAI.config.json");
        return JsonSerializer.Deserialize<Settings>(s);
    }
    public void Validate(){
        var o=model_options;
        if(language!="ru" || theme is not ("light" or "dark") || string.IsNullOrWhiteSpace(default_model) ||
            system_prompt==null || system_prompt.Length>32000 || keep_minutes is <0 or >1440 ||
            o==null || o.temperature is <0 or >2 || o.top_p is <0 or >1 || o.top_k is <0 or >1000 ||
            o.repeat_penalty is <0 or >3 || o.num_ctx is <1024 or >131072 || o.num_predict is <1 or >131072 ||
            o.num_thread is <0 or >256 || o.seed < -1)
            throw new InvalidDataException("Проверьте параметры, язык и тему. Допустимые значения указаны в настройках.");
    }
    public static string Original;
    public static Settings Load(out string error){
        error=null;
        if(!File.Exists("config.json")) Store.Write("config.json",Defaults());
        try {
            Original=File.ReadAllText("config.json");
            var s=JsonSerializer.Deserialize<Settings>(Original) ?? throw new InvalidDataException();
            if(!JsonNode.Parse(Original).AsObject().ContainsKey("system_prompt"))s.system_prompt=Defaults().system_prompt;
            s.Validate();
            return s;
        }catch(Exception e){
            error="Ошибка config.json. Временно применены стандартные параметры. Исходный файл сохранён. "+e.Message;
            return Defaults();
        }
    }
    public void Save(){
        Validate();
        if(File.Exists("config.json")){
            if(File.ReadAllText("config.json")!=Original) throw new IOException("config.json изменён снаружи. Перезапустите приложение, чтобы прочитать изменения.");
            File.Copy("config.json","data/settings/config.previous.json",true);
        }
        Store.Write("config.json",this);
        Original=File.ReadAllText("config.json");
    }
}
public record Attachment(string Name,string Text,bool Cut=false);
public class Entry {
    public string Role {get;set;}
    public string Text {get;set;}="";
    public List<Attachment> Files {get;set;}=new();
    public string Note {get;set;}="";
}
public class Chat {
    public string Id {get;set;}=Guid.NewGuid().ToString("N");
    public string Title {get;set;}="Новый чат";
    public string Folder {get;set;}
    public List<string> ProjectPaths {get;set;}=new();
    public List<Entry> Items {get;set;}=new();
    [JsonIgnore] public string PathName=>Path.Combine("data/chats",Id+".json");
    [JsonIgnore] public string Root=>Folder==null?null:Path.GetFullPath(Folder,AppContext.BaseDirectory);
    public void SetFolder(string folder){
        if(folder!=null) using(new Guard(folder)){}
        if(!string.Equals(folder,Root,StringComparison.OrdinalIgnoreCase))ProjectPaths.Clear();
        Folder=folder==null?null:Path.GetRelativePath(AppContext.BaseDirectory,folder);
    }
    public void Save()=>Store.Write(PathName,this);
    public static Chat Read(string id){
        if(!Guid.TryParseExact(id,"N",out _)) throw new InvalidDataException();
        var c=JsonSerializer.Deserialize<Chat>(File.ReadAllText("data/chats/"+id+".json"));
        if(c?.Id!=id || c.Title==null || c.Items==null || c.Items.Any(m=>m?.Text==null || m.Files==null ||
          m.Files.Any(f=>f?.Text==null || f.Name==null) || m.Role is not ("user" or "assistant"))) throw new InvalidDataException("Повреждён чат.");
        c.ProjectPaths??=new();
        return c;
    }
}
public record Header(string Id,string Title){
    public override string ToString()=>Title;
}
public static class Store {
    static readonly JsonSerializerOptions Format=new(){WriteIndented=true,Encoder=JavaScriptEncoder.Create(UnicodeRanges.All)};
    public static void Write(string path,object obj){
        var tmp=path+".new";
        File.WriteAllText(tmp,JsonSerializer.Serialize(obj,Format));
        File.Move(tmp,path,true);
    }
    public static List<Header> List(){
        var headers=new List<Header>();
        foreach(var f in new DirectoryInfo("data/chats").GetFiles("*.json").OrderByDescending(x=>x.LastWriteTimeUtc)){
            var id=Path.GetFileNameWithoutExtension(f.Name);
            if(!Guid.TryParseExact(id,"N",out _)) continue;
            try {
                using var r=f.OpenText();
                r.ReadLine(); r.ReadLine();
                var line=r.ReadLine()?.Trim();
                var title=line?.StartsWith("\"Title\":")==true ? JsonSerializer.Deserialize<string>(line[8..].TrimEnd(',')) : Chat.Read(id).Title;
                headers.Add(new(id,title));
            }catch{headers.Add(new(id,"Ошибка чтения чата"));}
        }
        return headers;
    }
    public static string Error(Exception ex)=>ex switch {
        UnauthorizedAccessException=>"Нет прав доступа к файлу или папке.",
        OutOfMemoryException=>"Недостаточно памяти. Закройте другие программы и уменьшите контекст.",
        JsonException=>"Некорректный формат JSON. "+ex.Message,
        _ when ex.Message.Contains("memory",StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("allocate",StringComparison.OrdinalIgnoreCase)
            =>"Недостаточно памяти для модели. Уменьшите контекст или освободите ОЗУ. "+ex.Message,
        _=>ex.Message
    };
}
