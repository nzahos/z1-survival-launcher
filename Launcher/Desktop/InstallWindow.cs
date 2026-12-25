using Microsoft.Win32;
using System.ComponentModel;
namespace Survival;
internal sealed class InstallWindow:Shell {
    readonly TextBox source=new(){Text=Depot.Guess()},dest=new(){Text=Files.GuestPath};
    readonly TextBlock status=Text("Sign in to Steam with the account that owns Just Survive. Setup gets the server tools for you. Allow 28 GB for the download and installation.",13,Muted);
    readonly Button action,watch;
    readonly StackPanel form;
    readonly ProgressBar bar=new(){Minimum=0,Maximum=100,Height=5,Background=Line,Foreground=Red,BorderThickness=new(0)};
    readonly DispatcherTimer timer;
    readonly CancellationTokenSource cancel=new();
    bool checking,installing,finished,waiting;
    public InstallWindow():base(666,684) {
        Title="H1Z1 Launcher Setup";
        status.MinHeight=46;
        action=ButtonOf("Install H1Z1",()=>_=Install(),true);
        watch=ButtonOf("Copy command & open Steam",OpenSteam);
        var header=Hero("December 22, 2016     /     Solo and private multiplayer",122);
        var command=new TextBox{Text=Depot.Command,IsReadOnly=true,FontFamily=new FontFamily("Consolas"),FontSize=14};
        var manual=Stack(Text("1    Get the December 2016 game from Steam",18,TextColor,true),
            Gap(Text("Click the button below. In Steam, press Ctrl+V and then Enter. If you already have this version, go to step 2.",13,Muted),4,10),
            command,Gap(watch,8,1));
        form=Stack(manual,Gap(Text("2    Install H1Z1 and the launcher",18,TextColor,true),17,10),
            LabelOf("Steam download folder   /   depot_295111"),Gap(Browse(source,false),4,10),LabelOf("New install folder"),Gap(Browse(dest,true),4,0));
        FrameworkElement buttons=action;
        if(Files.MissingDirectX() is string dll){
            Note(status,"This PC needs a legacy DirectX component ("+dll+"). Use Microsoft’s installer, then return here.",true);
            buttons=Across(ButtonOf("Microsoft DirectX download",()=>{
                try {Files.Open("https://www.microsoft.com/en-us/download/details.aspx?id=35");}
                catch(Exception e){Note(status,e.Message,true);}
            }),action);
        }else Loaded+=(_,_)=>{waiting=true;_=Probe();};
        SetBody(Stack(header,Gap(Stack(form,Gap(bar,16,10),status,Gap(buttons,5)),18,8,24,24)));
        timer=Clock(4000,()=>_=Probe());
        Closing+=ClosingCheck;Closed+=(_,_)=>timer.Stop();
    }
    internal void PreviewSetup(string file){
        source.Text=@"C:\Program Files (x86)\Steam\steamapps\content\app_295110\depot_295111";
        dest.Text=@"D:\Games\H1Z1 - December 2016";
        Preview(file);
    }
    FrameworkElement Browse(TextBox field,bool destination) =>Pair(Gap(field,r:8),ButtonOf("Browse",()=>{
        var select=new OpenFolderDialog{Title=destination?"Choose the parent folder for H1Z1":"Select depot_295111"};
        if(select.ShowDialog(this)==true)field.Text=destination?Path.Combine(select.FolderName,"H1Z1 - December 2016"):select.FolderName;
    }));
    async Task Probe(){
        if(!waiting||installing||checking||finished)return;
        checking=true;
        try{
            var path=source.Text;
            if(await Task.Run(()=>Depot.Present(path))&&waiting&&!installing&&path==source.Text) {
                waiting=false;Note(status,"Found the December 2016 files. If Steam has finished downloading, click Install H1Z1.");
                action.Focus();
            }
        }finally{checking=false;}
    }
    void OpenSteam(){
        try {
            Clipboard.SetText(Depot.Command);
            Files.Open("steam://open/console");
            waiting=true;
            Note(status,"In the Steam Console, press Ctrl+V and then Enter. Wait for “Depot download complete”. Setup will check for your files.");
        } catch(Exception e){Note(status,e.Message,true);}
    }
    void ClosingCheck(object? sender,CancelEventArgs e) {
        if(installing){e.Cancel=true;cancel.Cancel();Note(status,"Stopping the copy safely…");}
    }
    async Task Install(){
        if(installing)return;
        if(finished){
            try{Files.Open(Path.Combine(dest.Text,"H1Z1 Launcher.exe"));Close();}catch(Exception e){Note(status,e.Message,true);}
            return;
        }
        try {
            Files.CheckDependencies();Files.NeedSteam();
            var depot=source.Text.Trim().Trim('"');var folder=Path.GetFullPath(dest.Text.Trim().Trim('"'));
            string installed=Path.Combine(folder,"H1Z1 Launcher.exe");
            if(File.Exists(installed))throw new IOException("This destination already has a launcher. Open the existing installation or select a new folder.");
            installing=true;form.IsEnabled=action.IsEnabled=false;waiting=false;
            var report=new Progress<(double value,string text)>(v=>{if(!finished){bar.Value=v.value;Note(status,v.text);}});
            await Task.Run(()=>Depot.Install(depot,folder,report,cancel.Token));
            finished=true;bar.Value=100;dest.Text=folder;
            LauncherShortcut.Install(installed);
            Note(status,"Installed and verified. Open H1Z1 Launcher and choose Launch Game or Host Server.");
        } catch(OperationCanceledException){installing=false;Close();}
          catch(Exception e){Note(status,e.Message,true);}
        finally{installing=false;form.IsEnabled=!finished;action.IsEnabled=true;action.Content=finished?"Open H1Z1 Launcher":"Install H1Z1";}
    }
}
