using System.Buffers;
using System.Security.Cryptography;
using SteamKit2;
using Chunk=SteamKit2.DepotManifest.ChunkData;
using ContentFile=SteamKit2.DepotManifest.FileData;

namespace Survival;

// The installer takes names and file digests from the embedded catalog.
// The network manifest supplies only the transfer layout for known files.
internal static class DepotTransfer {
    const int Limit=1024*1024;
    internal delegate Task<int> Fetch(Chunk part,byte[] bytes,CancellationToken token);
    internal record Download(Depot.Row Row,Chunk[] Parts);
    static SetupProblem WrongBuild()=>new("Steam returned a different game build. Setup stopped before installing it.");
    internal static Download[] Validate(DepotManifest manifest,IReadOnlyList<Depot.Row> expected){
        if(manifest.ManifestGID!=Depot.ManifestId||manifest.DepotID!=Depot.DepotId||manifest.FilenamesEncrypted||
            manifest.Files==null||manifest.Files.Count!=expected.Count||
            manifest.TotalUncompressedSize!=(ulong)expected.Where(r=>r.Length>=0).Sum(r=>r.Length))throw WrongBuild();
        var actual=new Dictionary<string,ContentFile>(StringComparer.OrdinalIgnoreCase);
        foreach(var item in manifest.Files){
            if(string.IsNullOrEmpty(item.FileName)||!string.IsNullOrEmpty(item.LinkTarget)||
               !actual.TryAdd(item.FileName.Replace('/','\\'),item))throw WrongBuild();
        }
        var entries=new List<Download>();
        foreach(var row in expected){
            if(!actual.TryGetValue(row.Name,out var item)||Path.IsPathRooted(row.Name)||row.Name.Contains(':')||
               row.Name.Split('\\').Any(s=>s is "." or ".." or ""))throw WrongBuild();
            if(row.Length<0){
                if(item.Flags!=EDepotFileFlag.Directory)throw WrongBuild();
                continue;
            }
            if(item.Flags!=0||item.TotalSize!=(ulong)row.Length||item.Chunks==null)throw WrongBuild();
            var blocks=item.Chunks.OrderBy(x=>x.Offset).ToArray();
            ulong offset=0;
            foreach(var chunk in blocks){
                if(chunk.Offset!=offset||chunk.UncompressedLength is 0 or >Limit||
                   chunk.CompressedLength is 0 or >Limit*2||chunk.ChunkID?.Length!=20)throw WrongBuild();
                offset+=chunk.UncompressedLength;
            }
            if(offset!=(ulong)row.Length)throw WrongBuild();
            entries.Add(new(row,blocks));
        }
        return entries.OrderByDescending(d=>d.Row.Length).ToArray();
    }
    internal static void PlainFolder(string folder){
        string full=Path.GetFullPath(folder);
        // Check ancestors before descending into them, including on resume.
        if(Path.GetDirectoryName(full) is string parent)PlainFolder(parent);
        if(Directory.CreateDirectory(full).Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new SetupProblem("Choose a local folder outside a linked or synced directory.");
    }
    static void CheckPath(string path){
        if(Path.Exists(path)&&(File.GetAttributes(path)&(FileAttributes.ReparsePoint|FileAttributes.Directory))!=0)
            throw new SetupProblem("Unexpected link in the game download. Choose a different installation folder.");
    }
    static bool Verified(string file,Depot.Row row){
        CheckPath(file);
        return File.Exists(file)&&new FileInfo(file).Length==row.Length&&Depot.Digest(file)==row.Digest;
    }

    // Commit one whole verified file at a time. Cancel, retry and power loss
    // can never turn a partially downloaded file into a successful install.
    internal static async Task Receive(string cache,DepotManifest manifest,IReadOnlyList<Depot.Row> expected,Fetch fetch,
                                       IProgress<(double,string)> progress,CancellationToken cancel){
        var plan=Validate(manifest,expected);
        cancel.ThrowIfCancellationRequested();
        PlainFolder(cache);
        foreach(var row in expected.Where(r=>r.Length<0))PlainFolder(Path.Combine(cache,row.Name));
        long total=plan.Sum(p=>p.Row.Length),done=0,last=0;
        var gate=new object();
        void Report(long bytes){
            lock(gate){
                done+=bytes;
                if(done!=total&&Files.Now-last<140)return;
                last=Files.Now;
                progress.Report((done*100d/total,$"Getting Just Survive from Steam     {done/1e9:0.0} of {total/1e9:0.0} GB"));
            }
        }
        var options=new ParallelOptions{CancellationToken=cancel,MaxDegreeOfParallelism=6};
        await Parallel.ForEachAsync(plan,options,async (entry,stop)=>{
            string file=Path.Combine(cache,entry.Row.Name);
            if(Verified(file,entry.Row)){Report(entry.Row.Length);return;}
            string temporary=Path.Combine(Path.GetDirectoryName(file)!,"."+Guid.NewGuid().ToString("N")+".part");
            var buffer=ArrayPool<byte>.Shared.Rent(Limit);
            bool own=false;
            try{
                using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true)){
                    own=true;
                    foreach(var part in entry.Parts){
                        stop.ThrowIfCancellationRequested();
                        int count=await fetch(part,buffer,stop);
                        if(count!=part.UncompressedLength)throw new SetupProblem("A Steam file was incomplete. Select Retry to resume.");
                        hash.AppendData(buffer,0,count);
                        await output.WriteAsync(buffer.AsMemory(0,count),stop);
                        Report(count);
                    }
                }
                if(Convert.ToHexString(hash.GetHashAndReset())!=entry.Row.Digest)
                    throw new SetupProblem("A Steam file failed verification. Select Retry to get a clean copy.");
                stop.ThrowIfCancellationRequested();
                CheckPath(file);
                if(File.Exists(file))File.Replace(temporary,file,temporary+".bak");
                else File.Move(temporary,file);
                own=false;
            }finally{
                ArrayPool<byte>.Shared.Return(buffer);
                if(own&&File.Exists(temporary))File.Delete(temporary);
            }
        });
        if(done!=total)throw WrongBuild();
    }
}
