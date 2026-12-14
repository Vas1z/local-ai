using System.Security.Cryptography;

namespace LocalAI;

// Архив GitHub содержит части модели рядом с папкой приложения.
public static class PortableModel {
    public const string Hash="3d0b790534fe4b79525fc3692950408dca41171676ed7e21db57af5c65ef6ab6";
    public const long Size=1359279776L;
    public const int PartBytes=48*1024*1024;
    public static async Task Prepare(IProgress<int> progress,CancellationToken cancel){
        var target=Path.GetFullPath("models/blobs/sha256-"+Hash);
        if(File.Exists(target) && new FileInfo(target).Length==Size)return;
        var dir=Path.GetFullPath("../model-parts");
        if(!Directory.Exists(dir) || !File.Exists("models/manifests/registry.ollama.ai/library/qwen3/1.7b"))return;
        if(File.Exists(target))throw new IOException("Повреждён файл Qwen3 1.7B. Распакуйте сборку в новую папку.");
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        var parts=Enumerable.Range(1,(int)((Size+PartBytes-1)/PartBytes))
            .Select(i=>Path.Combine(dir,$"qwen3-1.7b.gguf.{i:D3}")).ToArray();
        await Join(parts,target,Size,Hash,progress,cancel);
    }

    public static async Task Join(string[] parts,string target,long size,string hash,IProgress<int> progress,CancellationToken cancel){
        long length=0;
        foreach(var name in parts){
            var file=new FileInfo(name);
            if(!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Не найдена часть модели "+file.Name+". Полностью распакуйте архив.");
            length=checked(length+file.Length);
        }
        if(length!=size)throw new IOException("Неверный размер файлов модели. Проверьте полноту архива.");
        var tmp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        using var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer=new byte[1024*1024];
        long done=0;
        progress?.Report(0);
        try {
            await using(var destination=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true)){
                foreach(string part in parts){
                    await using var source=new FileStream(part,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true);
                    int n;
                    while((n=await source.ReadAsync(buffer.AsMemory(),cancel).ConfigureAwait(false))>0){
                        done+=n;
                        if(done>size)throw new InvalidDataException("Содержимое частей модели изменилось.");
                        sha.AppendData(buffer,0,n);
                        await destination.WriteAsync(buffer.AsMemory(0,n),cancel).ConfigureAwait(false);
                    }
                    progress?.Report((int)(100*done/size));
                }
                await destination.FlushAsync(cancel).ConfigureAwait(false);
            }
            cancel.ThrowIfCancellationRequested();
            if(done!=size || !Convert.ToHexString(sha.GetHashAndReset()).Equals(hash,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Не совпала контрольная сумма SHA-256 модели Qwen3 1.7B.");
            File.Move(tmp,target);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
}
