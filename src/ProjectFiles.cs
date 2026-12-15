using System.Text.RegularExpressions;

namespace LocalAI;

public static class ProjectFiles {
    public static bool Command(string text)=>text!=null && Regex.IsMatch(text,@"^/file(\s|$)",RegexOptions.IgnoreCase);
    public static bool EditRequest(string text)=>Regex.IsMatch(text,@"(?i)^(?:пожалуйста[, ]+)?(?:поменяй|измени|сделай|обнови|исправь|добавь|перекрась|замени|увеличь|уменьши|убери|change|update|fix|replace|add)\b");
    static readonly Regex Fence=new(@"(?m)^ {0,3}(?<mark>`{3,}|~{3,})(?<header>[^\r\n]*)\r?\n(?<body>[\s\S]*?)^ {0,3}\k<mark>[ \t]*\r?$",RegexOptions.None,TimeSpan.FromSeconds(1));
    static string Named(string line){
        var m=Regex.Match(line.Trim().TrimEnd(':','*','`',' '),@"(?:^|[\s`*""'=])(?<path>[\w./\\-]+\.[\w]+)['""]?$");
        return m.Success?m.Groups["path"].Value:null;
    }
    public static List<(string path,string code)> Parse(string text){
        var list=new List<(string,string)>();
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var matches=Fence.Matches(text);
        var html=matches.Cast<Match>().FirstOrDefault(m=>m.Groups["header"].Value.Trim().StartsWith("html",StringComparison.OrdinalIgnoreCase))?.Groups["body"].Value??"";
        foreach(Match m in matches){
            var header=m.Groups["header"].Value.Trim();
            var code=m.Groups["body"].Value;
            var prefix=text.AsSpan(0,m.Index).TrimEnd();
            var prev=prefix[(prefix.LastIndexOf('\n')+1)..].ToString();
            var path=Named(header)??Named(prev);
            var lang=header.Split(' ','\t')[0].ToLowerInvariant();
            if(lang=="")lang=code.TrimStart().StartsWith('<')?"html":"txt";
            if(path==null && lang is "js" or "javascript" or "css"){
                var pattern=lang=="css"?@"(?i)<link\b[^>]*\bhref\s*=\s*['""]([\w./-]+\.css)['""]":@"(?i)<script\b[^>]*\bsrc\s*=\s*['""]([\w./-]+\.js)['""]";
                var link=Regex.Match(html,pattern);
                if(link.Success)path=link.Groups[1].Value;
            }
            path??=lang switch{
                "html" or "html5"=>"index.html","css"=>"style.css","javascript" or "js"=>"script.js",
                "python" or "py"=>"main.py","csharp" or "c#" or "cs"=>"Program.cs","typescript" or "ts"=>"main.ts",
                "c++" or "cpp"=>"main.cpp","java"=>"Main.java","json"=>"data.json","text" or "txt"=>"output.txt",
                "markdown"=>"README.md","bash" or "shell" or "powershell" or "console" or "cmd"=>null,
                _ when Documents.Accept("main."+lang)=>"main."+lang,_=>null
            };
            if(path==null || string.IsNullOrWhiteSpace(code))continue;
            path=path.Replace('\\','/');
            if(path.StartsWith("./"))path=path[2..];
            Guard.ValidateRelative(path);
            if(!Documents.Accept(path) || path.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase) || path.EndsWith(".docx",StringComparison.OrdinalIgnoreCase))
                throw new IOException("Недопустимый формат файла "+path);
            if(!seen.Add(path))throw new IOException("Повторяется имя "+path+". Попросите ИИ указать разные имена перед блоками.");
            list.Add((path,code));
            if(list.Count>24)throw new IOException("Разделите ответ на группы до 24 файлов.");
        }
        return list;
    }

    public static async Task Save(Chat chat,Entry answer,string text,Func<Proposal,Task<bool>> approve,CancellationToken cancel){
        var blocks=Parse(text);
        if(blocks.Count==0){
            answer.Note+=" Нет завершённых блоков кода. Попросите ИИ оформить каждый файл отдельным блоком с именем.";
            return;
        }
        var workspace=new Workspace(chat.Root);
        async Task<bool> Write(string op,string rel,string content=null){
            var args=new JsonObject{["path"]=rel};
            if(content!=null)args["content"]=content;
            var result=await workspace.Run(op,args,approve,cancel);
            if(result.StartsWith("Пользователь отклонил")){answer.Note+=" Отменено · "+rel;return false;}
            answer.Note+=" Сохранено · "+rel;
            return true;
        }
        foreach(var (path,code) in blocks){
            string dir="";
            foreach(var part in path.Split('/').SkipLast(1)){
                dir=dir==""?part:dir+"/"+part;
                using var check=new Guard(chat.Root);
                if(Directory.Exists(Path.Combine(chat.Root,dir)))check.Resolve(dir,true);
                else if(!await Write("mkdir",dir))return;
            }
            if(!await Write(File.Exists(Path.Combine(chat.Root,path))?"edit":"create",path,code))return;
            if(!chat.ProjectPaths.Contains(path,StringComparer.OrdinalIgnoreCase))chat.ProjectPaths.Add(path);
        }
    }

    public record Source(string Path,string Text);
    public static async Task<List<Source>> Sources(Chat chat,string request,CancellationToken cancel){
        var tree=await new Workspace(chat.Root).Run("tree",new JsonObject{["path"]="."},_=>Task.FromResult(false),cancel);
        var styles=Regex.IsMatch(request,@"(?i)цвет|фон|стил|размер|шрифт|отступ|color|background|css");
        var paths=chat.ProjectPaths.Concat(tree.Split('\n').Select(x=>x.TrimEnd('\r')))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(x=>Regex.IsMatch(x,@"(?i)\.(html?|css|scss|less|js|ts|jsx|tsx|vue|svelte|cs|py|cpp|java|php|rs|go|lua|luau|gd|sql|xaml)$") &&
                !Regex.IsMatch(x,@"(?i)(^|[\\/])(\.git|node_modules|bin|obj|dist|\.venv)([\\/]|$)"))
            .OrderByDescending(x=>request.Contains(Path.GetFileName(x),StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(x=>styles && x.EndsWith("css",StringComparison.OrdinalIgnoreCase));
        var sources=new List<Source>();
        foreach(var path in paths.Take(20)){
            cancel.ThrowIfCancellationRequested();
            try{
                using var guard=new Guard(chat.Root);
                var full=guard.Resolve(path);
                if(new FileInfo(full).Length>256000)continue;
                var text=Documents.Decode(File.ReadAllBytes(full),out _);
                if(text.Length is >0 and <=64000)sources.Add(new(path,text));
            }catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException){}
        }
        return sources;
    }
}
