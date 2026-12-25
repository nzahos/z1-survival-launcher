using System.Security.Cryptography;
using SteamKit2;
using ContentFile=SteamKit2.DepotManifest.FileData;
using Chunk=SteamKit2.DepotManifest.ChunkData;

namespace Survival;

// Offline tests. These use made-up bytes, a scratch directory and a download
// delegate. They never start Steam, a real login, DirectX, or a game.
internal static class SetupChecks {
    sealed class Meter:IProgress<(double,string)> {
        internal double Last;
        public void Report((double,string) step){
            if(step.Item1<Last||step.Item1>100)throw new InvalidOperationException("Invalid setup progress.");
            Last=step.Item1;
        }
    }
    static void Require(bool condition,string error){
        if(!condition)throw new InvalidDataException(error);
    }
    static async Task Reject<T>(Func<Task> run) where T:Exception {
        try{await run();}catch(T){return;}
        throw new InvalidOperationException("Expected "+typeof(T).Name);
    }
    internal static async Task Run(string root){
        var sandbox=Directory.CreateDirectory(Path.Combine(root,"Owner's copy – 日本語")).FullName;
        string dest=Path.Combine(sandbox,"H1Z1"),cache=SetupFlow.Cache(dest);
        var noStop=CancellationToken.None;
        var progress=new Meter();
        var prompt=new Progress<byte[]?>();
        var content="12abcdef"u8.ToArray();
        var digest=Convert.ToHexString(SHA256.HashData(content));
        Depot.Row[] rows=[new("data",-1,"-"),new(@"data\sample.bin",8,digest)];
        var sample=Path.Combine(cache,rows[1].Name);
        var directory=new ContentFile{FileName="data",Flags=EDepotFileFlag.Directory};
        var first=new Chunk{ChunkID=new byte[20],Offset=0,UncompressedLength=2,CompressedLength=2};
        var last=new Chunk{ChunkID=new byte[20],Offset=2,UncompressedLength=6,CompressedLength=6};
        var entry=new ContentFile{FileName="data/sample.bin",TotalSize=8,Chunks=[last,first]};
        var manifest=new DepotManifest{DepotID=Depot.DepotId,ManifestGID=Depot.ManifestId,Files=[entry,directory],TotalUncompressedSize=8};
        int calls=0;
        Task<int> Read(Chunk part,byte[] buffer,CancellationToken token){
            token.ThrowIfCancellationRequested();
            Interlocked.Increment(ref calls);
            Array.Copy(content,(int)part.Offset,buffer,0,(int)part.UncompressedLength);
            return Task.FromResult((int)part.UncompressedLength);
        }
        Task Receive(DepotTransfer.Fetch action)=>DepotTransfer.Receive(cache,manifest,rows,action,new Meter(),noStop);
        manifest.ManifestGID++;
        await Reject<SetupProblem>(()=>Receive(Read));manifest.ManifestGID--;
        manifest.DepotID++;
        await Reject<SetupProblem>(()=>Receive(Read));manifest.DepotID--;
        manifest.FilenamesEncrypted=true;
        await Reject<SetupProblem>(()=>Receive(Read));manifest.FilenamesEncrypted=false;
        last.Offset=3;
        await Reject<SetupProblem>(()=>Receive(Read));last.Offset=2;
        entry.LinkTarget="elsewhere";
        await Reject<SetupProblem>(()=>Receive(Read));entry.LinkTarget=null;
        entry.FileName="../sample.bin";
        await Reject<SetupProblem>(()=>Receive(Read));entry.FileName="data/sample.bin";
        manifest.Files.Add(entry);
        await Reject<SetupProblem>(()=>Receive(Read));manifest.Files.RemoveAt(2);
        Require(!Path.Exists(cache)&&calls==0,"Wrote to disk or fetched data before validating the build.");
        await Reject<SetupProblem>(()=>Receive((_,_,_)=>Task.FromResult(1)));
        await Reject<SetupProblem>(()=>Receive((part,buffer,_)=>{
            Array.Clear(buffer,0,8);return Task.FromResult((int)part.UncompressedLength);
        }));
        Require(!File.Exists(sample),"Published a partial or incorrect download.");
        using(var cancel=new CancellationTokenSource()){
            await Reject<OperationCanceledException>(()=>DepotTransfer.Receive(cache,manifest,rows,(part,buffer,ct)=>{
                var result=Read(part,buffer,ct);cancel.Cancel();return result;
            },new Meter(),cancel.Token));
        }
        Require(!File.Exists(sample)&&!Directory.EnumerateFiles(cache,"*.part",SearchOption.AllDirectories).Any(),"Partial file retained.");
        calls=0;
        await DepotTransfer.Receive(cache,manifest,rows,Read,progress,noStop);
        Require(calls==2&&Depot.Digest(sample)==digest&&progress.Last==100,"Clean download.");
        await Receive(Read);
        Require(calls==2&&Depot.Digest(sample)==digest,"Verified file downloaded again.");
        File.WriteAllText(sample,"tampered");
        await Receive(Read);
        Require(calls==4&&Depot.Digest(sample)==digest&&Directory.EnumerateFiles(cache,"*.bak",SearchOption.AllDirectories)
            .Any(f=>File.ReadAllText(f)=="tampered"),"Changed file did not recover safely.");

        var steam=Path.Combine(sandbox,"Steam");
        var library=Path.Combine(sandbox,"Játékok");
        var settings=Directory.CreateDirectory(Path.Combine(steam,"steamapps"));
        string vdf="\"path\" \""+library.Replace("\\","\\\\")+"\"\n\"path\" \"relative\"\n";
        File.WriteAllText(Path.Combine(settings.FullName,"libraryfolders.vdf"),vdf+vdf);
        var locations=SetupFlow.Sources(sandbox,steam).ToArray();
        Require(locations.Length==4&&locations.Last()==Path.Combine(library,@"steamapps\content\app_295110\depot_295111"),"Steam library detection.");
        Require(SetupFlow.Find(null,locations,noStop)==null,"Guessed an incomplete library.");
        await Reject<SetupProblem>(()=>Task.FromResult(SetupFlow.Find(cache,locations,noStop)));
        await Reject<SetupProblem>(()=>SetupFlow.Install(new(sandbox),new Meter(),prompt,noStop,null,null));
        Require(!Directory.Exists(dest),"Overwrote a destination or installed an incomplete copy.");
        Directory.CreateDirectory(Path.Combine(dest,"Client"));
        File.WriteAllText(SetupFlow.HostMarker(dest),"fixture");
        Require(SetupFlow.HostOnly(dest),"Server-only discovery.");
        Directory.CreateDirectory(Path.Combine(dest,"Client","Working"));
        Require(!SetupFlow.HostOnly(dest),"Installed copy still classified as host only.");
    }

    internal static void CheckLocalCatalog(){
        string file=Path.Combine(Files.Root,"Client",Depot.DepotId+"_"+Depot.ManifestId+".manifest");
        var plan=DepotTransfer.Validate(DepotManifest.LoadFromFile(file)??throw new IOException("Missing local manifest."),Depot.Rows);
        Require(plan.Length==3331&&plan.Sum(v=>v.Row.Length)==Depot.Size&&plan.Sum(v=>v.Parts.Length)==15698,
            "Unexpected December transfer plan.");
        var source=Path.Combine(Files.Root,"Client","Original");
        Require(SetupFlow.Find(null,[source],CancellationToken.None)==source,"Local depot not discovered.");
    }
}
