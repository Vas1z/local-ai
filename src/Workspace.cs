using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Text.RegularExpressions;
using System.ComponentModel;

namespace LocalAI;

// Пока выполняется операция, каталоги на пути нельзя переименовать или удалить.
public sealed class Guard:IDisposable {
    [StructLayout(LayoutKind.Sequential)]
    struct Info { public uint attr,c1,c2,a1,a2,w1,w2,volume,high,low,links,i1,i2; }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr security,uint mode,uint flags,IntPtr template);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle h,out Info info);
    readonly List<SafeFileHandle> locks=new();
    readonly string root;
    static readonly Regex Device=new(@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[0-9¹²³]|LPT[0-9¹²³]) *(\.|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    public Guard(string folder){
        if(folder==null || !Regex.IsMatch(folder,@"^[A-Za-z]:[\\/]") || new DriveInfo(folder[..3]).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram))
            throw new IOException("Выберите локальный каталог на диске.");
        root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        try{
            var p=Path.GetPathRoot(root);
            Pin(p,true);
            foreach(var name in root[3..].Split('\\',StringSplitOptions.RemoveEmptyEntries)){
                Check(name); p=Path.Combine(p,name); Pin(p,true);
            }
        }catch{Dispose();throw;}
    }
    static void Check(string name){
        if(name.Length is 0 or >255 || name.EndsWith('.') || name.EndsWith(' ') || name.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || Device.IsMatch(name) ||
           name.Any(c=>c is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069'))
            throw new IOException("Недопустимый путь. Используйте обычное относительное имя без .. и специальных символов.");
    }
    void Pin(string path,bool directory){
        var h=CreateFile(path,0,directory?3u:1u,IntPtr.Zero,3,0x02200000,IntPtr.Zero);
        if(h.IsInvalid){var n=Marshal.GetLastWin32Error(); h.Dispose();throw new IOException(new Win32Exception(n).Message);}
        locks.Add(h);
        if(!GetFileInformationByHandle(h,out var i) || (i.attr&0x400)!=0 || (!directory && i.links!=1) || ((i.attr&16)!=0)!=directory)
            throw new IOException("Запрещены ссылки, точки подключения и неверный тип объекта.");
    }
    public static void ValidateRelative(string relative){
        if(string.IsNullOrWhiteSpace(relative) || relative.Length>1024 || Path.IsPathRooted(relative))throw new IOException("Нужен относительный путь.");
        foreach(var part in relative.Replace('/','\\').Split('\\'))Check(part);
    }
    public string Resolve(string relative,bool directory=false,bool fresh=false){
        if(directory && !fresh && relative==".") return root;
        if(string.IsNullOrWhiteSpace(relative) || relative.Length>1024 || Path.IsPathRooted(relative)) throw new IOException("Нужен относительный путь.");
        var parts=relative.Replace('/','\\').Split('\\');
        var p=root;
        for(int i=0;i<parts.Length;i++){
            Check(parts[i]); p=Path.Combine(p,parts[i]);
            if(i<parts.Length-1) Pin(p,true);
            else if(!fresh) Pin(p,directory);
            else if(File.Exists(p)||Directory.Exists(p)) throw new IOException("Такое имя уже существует.");
        }
        return p;
    }
    public void Dispose(){foreach(var h in locks) h.Dispose();locks.Clear();}
}

public record Proposal(string Action,string PathName,string Before,string After);
public class Workspace(string root) {
    public static readonly Dictionary<string,(string detail,string[] args)> Specs=new(){
        ["list"]=("List immediate files and directories. Use . for root.",["path"]),
        ["tree"]=("Show recursive directory structure.",["path"]),
        ["find"]=("Find files by name substring recursively.",["path","query"]),
        ["search"]=("Search text inside files recursively.",["path","query"]),
        ["read"]=("Read one text file. Optional offset in characters.",["path"]),
        ["create"]=("Create a new text file with complete content.",["path","content"]),
        ["edit"]=("Replace the entire text of an existing file with content.",["path","content"]),
        ["mkdir"]=("Create one subdirectory.",["path"]),
        ["rename"]=("Rename a file to a new relative destination.",["path","destination"]),
        ["delete"]=("Delete one file.",["path"])
    };
    public static object[] Tools=>Specs.Select(pair=>{
        var props=pair.Value.args.ToDictionary(x=>x,x=>(object)new {type="string"});
        if(pair.Key=="read") props["offset"]=new{type="integer"};
        return (object)new{type="function",function=new{name=pair.Key,description=pair.Value.detail,
            parameters=new{type="object",properties=props,required=pair.Value.args,additionalProperties=false}}};
    }).ToArray();
    string Browse(string op,string rel,string query,CancellationToken cancel){
        var queue=new Queue<string>();queue.Enqueue(rel);
        int seen=0,files=0,skipped=0;
        var result=new StringBuilder();
        var timer=Stopwatch.StartNew();
        while(queue.Count>0){
            string dir=queue.Dequeue();
            try{
                using var guard=new Guard(root);
                foreach(var path in Directory.EnumerateFileSystemEntries(guard.Resolve(dir,true))){
                    cancel.ThrowIfCancellationRequested();
                    if(++seen>3000 || result.Length>6000 || files>=80 || timer.ElapsedMilliseconds>5000) return result+"\n[Поиск ограничен]";
                    try{
                        var a=File.GetAttributes(path);
                        if(a.HasFlag(FileAttributes.ReparsePoint)) continue;
                        var name=Path.GetRelativePath(root,path);
                        if(a.HasFlag(FileAttributes.Directory)){
                            if(op!="list") queue.Enqueue(name);
                            if(op is "list" or "tree") result.AppendLine(name+"/");
                        }else if(op=="search"){
                            if(!Documents.Accept(name)) continue;
                            files++;
                            using var check=new Guard(root);
                            var data=Documents.Read(check.Resolve(name));
                            int i=data.Text.IndexOf(query,StringComparison.OrdinalIgnoreCase);
                            if(i>=0) result.AppendLine(name+" — "+data.Text[Math.Max(0,i-70)..Math.Min(data.Text.Length,i+180)]);
                            if(data.Cut) skipped++;
                        }else if(op!="find" || Path.GetFileName(path).Contains(query,StringComparison.OrdinalIgnoreCase)) result.AppendLine(name);
                    }catch(Exception e) when(e is not OperationCanceledException){skipped++;}
                }
            }catch(Exception e) when(dir!=rel && e is not OperationCanceledException){skipped++;}
        }
        if(skipped>0) result.AppendLine($"Пропущено или сокращено файлов и папок: {skipped}");
        return result.Length==0?"Пусто":result.ToString();
    }
    public async Task<string> Run(string op,JsonObject args,Func<Proposal,Task<bool>> approve,CancellationToken cancel){
        cancel.ThrowIfCancellationRequested();
        if(!Specs.TryGetValue(op,out var spec) || args==null || args.Any(x=>!spec.args.Contains(x.Key) && !(op=="read" && x.Key=="offset")) ||
            spec.args.Any(x=>args[x]?.GetValueKind()!=JsonValueKind.String)) throw new InvalidDataException("Неверные аргументы инструмента.");
        string rel=(string)args["path"], content=(string)args["content"],query=(string)args["query"];
        using var guard=new Guard(root);
        if(query!=null && (string.IsNullOrWhiteSpace(query)||query.Length>256)) throw new InvalidDataException("Неверная поисковая строка.");
        if(op is "tree" or "list" or "search" or "find") return Browse(op,rel,query,cancel);
        if(op=="read"){
            var doc=Documents.Read(guard.Resolve(rel));
            int start=(int?)args["offset"]??0;
            if(start<0 || start>doc.Text.Length) throw new InvalidDataException("Неверное смещение.");
            int end=Math.Min(start+6000,doc.Text.Length);
            return doc.Text[start..end]+(end<doc.Text.Length?$"\n[Далее с {end}]":doc.Cut?"\n[Текст сокращён]":"");
        }
        string path=guard.Resolve(rel,false,op is "mkdir" or "create");
        string dest=op=="rename"?guard.Resolve((string)args["destination"],false,true):null;
        string old=null;
        Encoding enc=new UTF8Encoding(false,true);
        if(content!=null && (content.Length>64000 || content.Contains('\0') || !Documents.Accept(path) ||
            Path.GetExtension(path).ToLowerInvariant() is ".docx" or ".pdf")) throw new IOException("Можно записать до 64 000 символов в текстовый файл.");
        if(op=="edit"){
            if(new FileInfo(path).Length>256000) throw new IOException("Файл слишком большой для правки.");
            old=Documents.Decode(File.ReadAllBytes(path),out enc);
            if(old.Length>64000) throw new IOException("Слишком длинный текст.");
        }
        var action=op switch{"edit"=>"Заменить содержимое","create"=>"Создать файл","mkdir"=>"Создать папку","rename"=>"Переименовать",_=>"Удалить без корзины"};
        var proposal=new Proposal(action,path,old,dest??content);
        if(!await approve(proposal)) return "Пользователь отклонил изменение. Не повторять.";
        cancel.ThrowIfCancellationRequested();
        // Освобождаем блокировку самого файла непосредственно перед атомарной операцией.
        using var parent=new Guard(Path.GetDirectoryName(path));
        using var target=dest==null?null:new Guard(Path.GetDirectoryName(dest));
        if(op=="mkdir"){Directory.CreateDirectory(path);}
        else if(op=="rename"){guard.Dispose();File.Move(path,dest);}
        else if(op=="delete"){guard.Dispose();File.Delete(path);}
        else{
            var tmp=Path.Combine(Path.GetDirectoryName(path),Guid.NewGuid().ToString("N")+".tmp");
            using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                try {f.Write(enc.GetPreamble());f.Write(enc.GetBytes(content));f.Flush(true);}
                catch{f.Dispose();File.Delete(tmp);throw;}
            }
            guard.Dispose();
            try {File.Move(tmp,path,op=="edit");} finally{File.Delete(tmp);}
        }
        return action+" — выполнено: "+rel;
    }
}
