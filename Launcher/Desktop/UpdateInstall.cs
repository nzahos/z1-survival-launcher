using System.Reflection;
using System.Text.RegularExpressions;
using Z1Delivery;
namespace Survival;

// The only files the updater owns are the setup's embedded program files,
// its two guides and the launcher itself. No save or settings tree is scanned.
internal static class UpdateInstall {
    internal const string Program="H1Z1 Launcher.exe";
    const string LockFile="State/Updates/access.lock",Pending="State/Updates/pending.json";
    static readonly Assembly Payload=typeof(UpdateInstall).Assembly;
    internal static readonly Version Current=Payload.GetName().Version!;
    internal static string Label=>Current.ToString(3);
    internal static bool Development(string root)=>Path.Exists(Path.Combine(root,".git"))||File.Exists(Path.Combine(root,"Launcher/Desktop/Desktop.csproj"));
    internal static bool Active(string root){
        foreach(string profile in new[]{"State","State/Coop/State","State/Lab/State","State/Trial/State"})
            foreach(string name in new[]{"owner.json","operation.json","client.json"}){
                if(!File.Exists(Path.Combine(root,profile,name)))continue;
                if(name!="client.json")return true;
                var client=Files.Read<Lease>(Path.Combine(root,profile,name));
                if(client!=null&&client.Pid>0)try{using var process=Process.GetProcessById(client.Pid);if(!process.HasExited)return true;}catch(ArgumentException){}
            }
        return false;
    }
    static void Idle(string root){
        if(Active(root)||Files.Running("H1Z1"))
            throw new IOException("Exit the game and stop all worlds before updating. Resolve any interrupted saves first.");
    }
    static string Safe(string root,string path){
        // All callers supply product constants or names checked by Allowed.
        var parts=path.Split('/');
        var file=Path.GetFullPath(root);
        if(!Directory.Exists(file)||File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("The install directory must be an ordinary local folder.");
        foreach(var part in parts){
            if(part is "" or "." or ".."||part.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
                throw new IOException("Invalid update path.");
            file=Path.Combine(file,part);
            try{if(File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint))throw new IOException("The installer cannot update a linked file or folder.");}
            catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
        }
        return file;
    }
    static FileStream Lock(string root,bool exclusive){
        string path=Safe(root,LockFile);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try{return new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,exclusive?FileShare.None:FileShare.ReadWrite);}
        catch(IOException e){throw new IOException("Close any other launcher or update window and try again.",e);}
    }
    internal static FileStream Session(string root){
        if(File.Exists(Safe(root,Pending))){
            using var guard=Lock(root,true);
            if(File.Exists(Safe(root,Pending))){Idle(root);Recover(root);}
        }
        var use=Lock(root,false);
        if(File.Exists(Safe(root,Pending))){use.Dispose();throw new IOException("Update in progress. Reopen the launcher in a moment.");}
        return use;
    }
    static bool Allowed(string path)=>path is Program or "READ ME.txt" or "HOW TO HOST.txt" or
        "Server/Config/survival.example.yaml" or "Launcher/height.wasm" or "Tools/verify-client.cjs" or
        "Tests/observe.cjs" or "Tests/meeting.cjs" or "Tests/slots.cjs"||
        Regex.IsMatch(path,@"\ALauncher/[a-z][a-z0-9-]*\.cjs\z");
    static void Validate(string root,Version target){
        if(!Path.IsPathFullyQualified(root)||root.StartsWith(@"\\")||Development(root))
            throw new IOException("Automatic updates are available only in a regular local installation. Use the build tools for a source checkout.");
        if(!File.Exists(Safe(root,"Launcher/control.cjs"))||!File.Exists(Safe(root,"Server/Config/solo.yaml")))
            throw new IOException("The selected folder does not contain an installed server.");
        string file=Safe(root,Program);
        var app=FileVersionInfo.GetVersionInfo(file);
        if(app.ProductName is not ("Z1 Survival Launcher" or "H1Z1 Launcher")||!Version.TryParse(app.FileVersion,out var old)||old>=target)
            throw new IOException("This update does not apply to the installed launcher.");
        foreach(var (path,digest) in new[]{
            ("Client/depot.tsv","C0DDECC9670325FFE4F677B09081C90E1F8A2EB0357172467E00330FCC1820C4"),
            ("Server/Runtime/package-lock.json","81CD7A1F09AF82F8B8E4B16B2AD251ACAFAB443DFBE0F719BBA598CA1C4420CD"),
            ("Dependencies/node-v24.24.0-win-x64/node.exe","48D1892809AC34D21AED7B21B3FBF6D6A4273B34A6637215E02F2D8FCEFCB38E")
        })if(!File.Exists(Safe(root,path))||Depot.Digest(Safe(root,path))!=digest)
            throw new IOException("The installed runtime or depot index differs. Keep this folder and install the new release separately.");
    }
    internal static void DownloadReady(string root,Release release){
        Idle(root);
        Validate(root,release.Number);
    }
    internal static ProcessStartInfo Handoff(Release release,string file,string root,int pid){
        release.VerifyApp(file);
        var spec=new ProcessStartInfo(file){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(file)!};
        spec.ArgumentList.Add("--apply-update");
        spec.ArgumentList.Add(root);
        spec.ArgumentList.Add(pid.ToString());
        return spec;
    }
    internal static string Install(string destination,int parentId){
        var root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        var release=Release.Read(File.ReadAllBytes(Path.Combine(Files.Root,Release.Feed)));
        release.VerifyApp(Files.Exe);
        if(release.Number!=Current||parentId<1||parentId==Environment.ProcessId)throw new InvalidDataException("Invalid update request.");
        try{
            using var parent=Process.GetProcessById(parentId);
            if(!parent.WaitForExit(30000))throw new IOException("The previous launcher is still open. Please retry.");
        }catch(ArgumentException){}
        using var session=Lock(root,true);
        Idle(root);
        Validate(root,release.Number);
        Apply(root);
        release.VerifyApp(Safe(root,Program));
        return Safe(root,Program);
    }
    internal record Change(string Name,string? Before,string After);
    internal record Plan(string Id,Change[] Changes);
    static string Hash(string path)=>Depot.Digest(path);
    static string Dir(string id)=>"State/Updates/"+id;
    static void MovePlan(string root,Plan plan,string end){
        File.Move(Safe(root,Pending),Safe(root,Dir(plan.Id)+"/"+end+".json"));
    }
    static string? Existing(string file)=>File.Exists(file)?Hash(file):null;
    static void Recover(string root){
        var plan=Files.Read<Plan>(Safe(root,Pending))??throw new IOException("The update record is incomplete. Keep the files in State/Updates for recovery.");
        if(!Guid.TryParseExact(plan.Id,"N",out _)||plan.Changes.Length is 0 or >1024||
            plan.Changes.Any(c=>!Allowed(c.Name))||plan.Changes.Select(c=>c.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=plan.Changes.Length)
            throw new IOException("Invalid recovery record. No files changed.");
        // The launcher is installed last. Power loss after that final move
        // is a completed update if every recorded digest matches.
        if(plan.Changes.All(c=>Existing(Safe(root,c.Name))==c.After)){
            MovePlan(root,plan,"installed");
            return;
        }
        var folder=Dir(plan.Id);
        foreach(var item in plan.Changes.Reverse()){
            var dest=Safe(root,item.Name);
            string? now=Existing(dest);
            if(now==item.Before)continue;
            if(now!=item.After)throw new IOException("File changed during recovery. Preserve State/Updates and check "+item.Name+".");
            string copy=Safe(root,folder+"/replaced/"+item.Name);
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            if(item.Before==null)File.Move(dest,copy);
            else{
                var old=Safe(root,folder+"/previous/"+item.Name);
                if(Existing(old)!=item.Before)throw new IOException("Backup verification failed. Keep State/Updates for recovery.");
                var temp=Safe(root,folder+"/restore-"+Guid.NewGuid().ToString("N"));
                File.Copy(old,temp);
                File.Replace(temp,dest,copy);
            }
            if(Existing(dest)!=item.Before)throw new IOException("Could not confirm the previous file. Keep State/Updates.");
        }
        MovePlan(root,plan,"rolled-back");
    }
    static void WriteNew(string path,Stream stream){
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        stream.CopyTo(output);
        output.Flush(true);
    }
    static void Apply(string root,Action<int>? afterFile=null){
        if(File.Exists(Safe(root,Pending)))throw new IOException("Reopen your installed launcher to finish its previous update.");
        ComponentChecks.Package();
        string id=Guid.NewGuid().ToString("N"),folder=Dir(id);
        List<Change> list=[];
        void Stage(string name,Stream source){
            using(source){
                if(!Allowed(name))throw new IOException("Unexpected update entry.");
                string target=Safe(root,name),next=Safe(root,folder+"/next/"+name);
                if(Directory.Exists(target))throw new IOException("A folder is in the way of "+name+".");
                WriteNew(next,source);
                string? before=Existing(target);
                string after=Hash(next);
                if(before==after)return;
                if(before!=null){
                    string previous=Safe(root,folder+"/previous/"+name);
                    using var old=File.OpenRead(target);
                    WriteNew(previous,old);
                    if(Hash(previous)!=before)throw new IOException("Backup check failed for "+name+".");
                }
                list.Add(new(name,before,after));
            }
        }
        foreach(var item in Payload.GetManifestResourceNames().Where(n=>n.StartsWith("files/",StringComparison.Ordinal)).OrderBy(s=>s,StringComparer.Ordinal))
            Stage(item[6..],Payload.GetManifestResourceStream(item)!);
        Stage("READ ME.txt",new MemoryStream(Encoding.UTF8.GetBytes(Guide.Text)));
        Stage(Program,File.OpenRead(Files.Exe));
        if(list.Count==0)return;
        var plan=new Plan(id,list.ToArray());
        var journal=Safe(root,folder+"/installing.json");
        WriteNew(journal,new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(plan,Files.Options)));
        File.Move(journal,Safe(root,Pending));
        try{
            Idle(root);
            int i=0;
            foreach(var item in list){
                var next=Safe(root,folder+"/next/"+item.Name);
                string destination=Safe(root,item.Name);
                if(Existing(destination)!=item.Before||Hash(next)!=item.After)
                    throw new IOException("The installation changed during update. Close other programs and retry.");
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                if(item.Before==null)File.Move(next,destination);
                else File.Replace(next,destination,null);
                if(Hash(destination)!=item.After)throw new IOException("Installed file check failed.");
                afterFile?.Invoke(++i);
            }
            MovePlan(root,plan,"installed");
        }catch(Exception failure){
            try{Recover(root);}
            catch(Exception recovery){throw new IOException("Keep State/Updates and reopen the launcher to recover. "+recovery.Message,failure);}
            throw;
        }
    }
    // Restricted to a self-contained maintainer fixture. Never take a
    // user-supplied destination, open a window or start the updated program.
    internal static void Rehearse(){
        var folder=new DirectoryInfo(Files.Root);
        if(!Regex.IsMatch(folder.Name,@"\Arehearsal-[0-9a-f]{32}\z")||folder.Parent?.Name!="Tests"||
            folder.Parent.Parent?.Name!="Publisher"||folder.Parent.Parent.Parent?.Name!="State")
            throw new IOException("Missing update test folder.");
        string root=Safe(Files.Root,"previous");
        if(!int.TryParse(File.ReadAllText(Safe(Files.Root,"exited.txt")),out int exited)||exited<=0||
            File.ReadAllText(Safe(root,"World/test.txt"))!="temporary")throw new IOException("Missing temporary data.");
        var release=Release.Read(File.ReadAllBytes(Safe(Files.Root,Release.Feed)));
        DownloadReady(root,release);
        var next=Handoff(release,Files.Exe,root,exited);
        if(next.ArgumentList[0]!="--apply-update"||next.FileName!=Files.Exe)throw new IOException("Update handoff failed.");
        string app=Install(next.ArgumentList[1],int.Parse(next.ArgumentList[2]));
        using var session=Session(root);
        release.VerifyApp(app);
        if(File.Exists(Safe(root,Pending))||File.ReadAllText(Safe(root,"World/test.txt"))!="temporary")
            throw new IOException("Review signed upgrade.");
    }
    // Entirely disposable tree. No launching the installer or a game process.
    internal static void Check(){
        static void Require(bool ok){if(!ok)throw new IOException("Update safety test failed.");}
        var root=Path.Combine(Files.Root,"State","AppTests","upgrade-"+Guid.NewGuid().ToString("N"));
        ServerSetup.LoadApp(root);
        string Put(string local,string value){
            string path=Safe(root,local);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path,value);return path;
        }
        var keep=new[]{"Client/Working/UserOptions.ini","State/Coop/State/host.dpapi","Server/Config/solo.yaml",
            "State/servers.json","State/Coop/State/hosting.json","State/Coop/Server/Config/solo.yaml","World/save","Backups/archive",
            "State/Coop/World/save","State/Coop/State/friends.json","Launcher/local-notes.txt"};
        foreach(string key in keep){Require(!Allowed(key));Put(key,"preserve me");}
        using(var dashboard=Session(root)){
            bool refused=false;
            try{using var other=Lock(root,true);}catch(IOException){refused=true;}
            Require(refused);
        }
        var held=Put("State/Coop/State/owner.json","{}");
        bool busy=false;
        try{Idle(root);}catch(IOException){busy=true;}
        Require(busy);
        File.Move(held,held+".released");
        string control=Put("Launcher/control.cjs","previous"),app=Put(Program,"old app");
        string doc=Put("READ ME.txt","old docs"),fresh=Safe(root,"HOW TO HOST.txt");
        File.Move(fresh,fresh+".test");
        using(var guard=Lock(root,true)){
            bool fault=false;
            try{Apply(root,n=>{if(n==2)throw new IOException("Simulated write failure.");});}
            catch(IOException e)when(e.Message=="Simulated write failure."){fault=true;}
            Require(fault&&!File.Exists(Safe(root,Pending))&&!File.Exists(fresh));
            Require(File.ReadAllText(control)=="previous"&&File.ReadAllText(doc)=="old docs"&&File.ReadAllText(app)=="old app");
            Require(Directory.GetFiles(Safe(root,"State/Updates"),"rolled-back.json",SearchOption.AllDirectories).Length==1);
        }
        // Simulate a power cut after moving one file. Session must repair it.
        string id=Guid.NewGuid().ToString("N");
        string copy=Put(Dir(id)+"/previous/Launcher/control.cjs","previous");
        Put("Launcher/control.cjs","partial");
        Files.Write(Safe(root,Pending),new Plan(id,[new("Launcher/control.cjs",Hash(copy),Hash(control)),new("READ ME.txt",Hash(doc),"never committed")]));
        using(var use=Session(root))Require(File.ReadAllText(control)=="previous");
        using(var guard=Lock(root,true))Apply(root);
        Require(File.ReadAllText(doc)==Guide.Text&&File.Exists(fresh)&&Hash(app)==Hash(Files.Exe));
        Require(Directory.GetFiles(Safe(root,"State/Updates"),"installed.json",SearchOption.AllDirectories).Length==1);
        foreach(string key in keep)Require(File.ReadAllText(Safe(root,key))=="preserve me");
        Require(!Allowed("Launcher/../server.cjs")&&!Allowed("Server/Config/solo.yaml")&&!Allowed("Launcher/test.exe"));
        bool same=false;
        try{Validate(root,Current);}catch(IOException){same=true;}
        Require(same);
    }
}
