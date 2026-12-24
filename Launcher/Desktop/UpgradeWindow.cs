using Z1Delivery;
namespace Survival;
internal sealed class UpgradeWindow:Shell {
    readonly TextBlock status=Text("",13.5,Muted);
    readonly Button update,later;
    readonly ProgressBar progress=new(){Height=5,Background=Line,Foreground=Gold,BorderThickness=new(0)};
    readonly CancellationTokenSource cancel=new();
    bool busy;
    internal bool Started{get;private set;}
    internal UpgradeWindow(string next,Release? release=null):base(512,378){
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Title="Z1 Survival Launcher   /   Update";
        var heading=Hero("Installed   "+UpdateInstall.Label+"       /       Available   "+next,108,"Update available","Z 1    /    S U R V I V A L");
        later=ButtonOf("Later",()=>{if(busy)cancel.Cancel();else Close();});
        update=ButtonOf("Update and restart",()=>{if(release!=null)_=Download(release);},true);
        var intro=Text("Update the launcher and private server together. Your game files, worlds, friends and settings stay in place.",15,TextColor);
        status.MinHeight=54;status.MaxHeight=65;status.TextTrimming=TextTrimming.CharacterEllipsis;
        if(release!=null&&(UpdateInstall.Active(Files.Root)||UpdateInstall.Development(Files.Root))){
            Note(status,UpdateInstall.Development(Files.Root)?
                "This is a source checkout. Use the project build tools to update it without overwriting local edits.":
                "Stop the server and exit the game to update. You can keep playing on your current version.");
            update.IsEnabled=false;
        }else Note(status,"The signed release will download from GitHub. Your current version will be backed up first.");
        SetBody(Stack(heading,Gap(Stack(intro,Gap(progress,15,12),status,Gap(Across(later,update),14)),17,8,23,23)));
        Closing+=(_,e)=>{if(busy){e.Cancel=true;cancel.Cancel();}};
    }
    async Task Download(Release release){
        if(busy)return;
        busy=true;update.IsEnabled=false;later.Content="Cancel";
        cancel.CancelAfter(TimeSpan.FromMinutes(15));
        try{
            Note(status,"Preparing the update…");
            await Task.Run(()=>UpdateInstall.DownloadReady(Files.Root,release));
            var report=new Progress<long>(n=>{
                if(!busy)return;
                progress.Value=n*100d/release.ArchiveSize;
                Note(status,n==release.ArchiveSize?"Checking the archive and installer…":$"Downloading   {n/1e6:F1} of {release.ArchiveSize/1e6:F1} MB");
            });
            string file=await Task.Run(()=>release.Fetch(Release.Cache,(n,_)=>((IProgress<long>)report).Report(n),cancel.Token));
            cancel.Token.ThrowIfCancellationRequested();
            using var hold=File.OpenRead(file);
            var spec=await Task.Run(()=>UpdateInstall.Handoff(release,file,Files.Root,Environment.ProcessId));
            cancel.Token.ThrowIfCancellationRequested();
            using var child=Process.Start(spec)??throw new IOException("Windows could not start setup.");
            Started=true;
        }catch(Exception e){
            Note(status,cancel.IsCancellationRequested?"Update cancelled.":e.Message,true);
        }finally{
            busy=false;
            if(Started||cancel.IsCancellationRequested)Close();
            else{later.Content="Later";update.Content="Retry";update.IsEnabled=true;}
        }
    }
}

internal sealed class FinishUpdate:Shell {
    readonly TextBlock status=Text("Installing verified files…",14,Muted);
    readonly Button finish;
    bool applying=true;
    internal FinishUpdate(string root,int parent):base(510,292){
        Title="Z1 Survival Launcher   /   Updating";
        finish=ButtonOf("Close",Close);finish.IsEnabled=false;
        status.MinHeight=80;
        SetBody(Stack(Hero("Version "+UpdateInstall.Label,99,"Updating","Z 1    /    S U R V I V A L"),
            Gap(Stack(status,Gap(finish,8)),12,8,23,23)));
        Closing+=(_,e)=>e.Cancel=applying;
        Loaded+=async (_,_)=>{
            try{
                var app=await Task.Run(()=>UpdateInstall.Install(root,parent));
                using var hold=File.OpenRead(app);
                var release=Release.Read(File.ReadAllBytes(Path.Combine(Files.Root,Release.Feed)));
                release.VerifyApp(app);
                using var p=Process.Start(new ProcessStartInfo(app){UseShellExecute=false,WorkingDirectory=root})
                    ??throw new IOException("Update installed. Open the launcher from its desktop shortcut.");
                applying=false;Close();
            }catch(Exception e){Note(status,e.Message,true);finish.IsEnabled=true;applying=false;}
        };
    }
}
