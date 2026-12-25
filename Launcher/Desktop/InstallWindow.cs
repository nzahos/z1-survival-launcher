using Microsoft.Win32;
using System.ComponentModel;
using System.Windows.Media.Imaging;
namespace Survival;

internal sealed class InstallWindow:Shell {
    readonly TextBlock status=Text("",13.5,Muted),location=PathLabel(),source=PathLabel(),destination=PathLabel();
    readonly TextBlock description=Text("",14),requirement=Text("",13,Muted);
    readonly Button action,options,chooseFiles,reset,chooseDestination;
    readonly CheckBox hostOnly=new(){Content="Server only     /     No game or Steam required"};
    readonly ProgressBar bar=new(){Minimum=0,Maximum=100,Height=5,Background=Line,Foreground=Red,BorderThickness=new(0)};
    readonly Image qr=new(){Width=214,Height=214,Stretch=Stretch.Uniform};
    readonly FrameworkElement home,advanced,approval;
    readonly bool add;
    readonly DispatcherTimer watch=new(){Interval=TimeSpan.FromSeconds(2)};
    string folder;
    string? selected;
    bool open,finished,closeWhenStopped,retry;
    bool? steam;
    CancellationTokenSource? job;
    bool ServerOnly=>!add&&hostOnly.IsChecked==true;

    internal InstallWindow(bool addGame=false):base(646,566){
        add=addGame;
        folder=add?Files.Root:Files.GuestPath;
        Title="H1Z1 Launcher Setup";
        var hero=Hero("Just Survive     /     December 2016",126,add?"Add game files":"Install H1Z1");
        action=ButtonOf("Install H1Z1",()=>_=Install(),true);
        action.Height=46;action.FontSize=16;
        options=ButtonOf("Options",()=>{open=!open;Refresh(Files.SteamRunning());});
        options.Width=116;options.Height=46;
        chooseFiles=ButtonOf("Browse",()=>Choose(false));
        chooseDestination=ButtonOf("Change",()=>Choose(true));
        reset=ButtonOf("Use automatic",()=>{selected=null;Refresh(Files.SteamRunning());});
        chooseDestination.IsEnabled=!add;
        hostOnly.Style=(Style)FindResource("Switch");hostOnly.Visibility=add?Visibility.Collapsed:Visibility.Visible;
        hostOnly.Click+=(_,_)=>Refresh(Files.SteamRunning());
        var title=Text(add?"Play on this PC":"Play solo or host for friends",21,TextColor,true);
        var folderLine=Stack(LabelOf("Install location"),Gap(location,3));
        home=Stack(title,Gap(description,8),Gap(new Border{Background=Line,Height=1},15,13),folderLine,Gap(requirement,15));
        var manual=Pair(Gap(source,r:8),Pair(Gap(reset,r:6),chooseFiles));
        var target=Pair(Gap(destination,r:8),chooseDestination);
        advanced=Stack(LabelOf("Install location"),Gap(target,2,9),LabelOf("Original game files"),Gap(manual,2,8),hostOnly);
        RenderOptions.SetBitmapScalingMode(qr,BitmapScalingMode.NearestNeighbor);
        var help=Stack(Text("Approve in Steam Mobile",20,TextColor,true),
            Gap(Text("Open Steam Guard on your phone and scan this code with the account that owns Just Survive.",14),9),
            Gap(Text("Confirm H1Z1 Launcher Setup for this PC. Your download starts automatically.",14,Muted),10),
            Gap(Text("Keep this code private.",13,Notice,true),9));
        help.VerticalAlignment=VerticalAlignment.Center;
        approval=Pair(Gap(qr,r:16),help,234,true);
        var pages=new Grid{Height=216};
        foreach(var part in new[]{home,advanced,approval}){part.VerticalAlignment=VerticalAlignment.Center;pages.Children.Add(part);}
        status.Height=48;status.VerticalAlignment=VerticalAlignment.Center;
        SetBody(Stack(hero,Gap(Stack(Card(pages,14),Gap(bar,16,9),status,
            Gap(Pair(Gap(options,r:10),action,0,true),4)),16,8,22,22)));
        Refresh(true);
        Loaded+=(_,_)=>{Refresh(Files.SteamRunning());watch.Start();};
        watch.Tick+=(_,_)=>{
            if(job!=null||finished)return;
            bool now=Files.SteamRunning();
            if(steam!=now)Refresh(now);
        };
        Closing+=ClosingCheck;
        Closed+=(_,_)=>{watch.Stop();qr.Source=null;};
    }
    static TextBlock PathLabel()=>new(){
        FontSize=13.5,Foreground=TextColor,TextTrimming=TextTrimming.CharacterEllipsis,
        TextWrapping=TextWrapping.NoWrap,VerticalAlignment=VerticalAlignment.Center
    };
    void ShowPage(FrameworkElement page){
        foreach(var part in new[]{home,advanced,approval})part.Visibility=part==page?Visibility.Visible:Visibility.Collapsed;
    }
    void Refresh(bool running){
        steam=running;
        location.Text=destination.Text=folder;location.ToolTip=destination.ToolTip=folder;
        source.Text=selected??"Automatic";source.ToolTip=source.Text;
        reset.Visibility=selected==null?Visibility.Collapsed:Visibility.Visible;
        reset.IsEnabled=!ServerOnly;
        chooseFiles.IsEnabled=!ServerOnly;
        options.Content=open?"Back":"Options";
        ShowPage(open?advanced:home);
        description.Text=ServerOnly?"Install the private server and launcher. You can add the game later from Launch Game.":
            "Setup checks for your files first. For a new download, scan once with Steam Mobile and approve the request.";
        requirement.Text=ServerOnly?"2 GB free. Server-only mode uses navigation surfaces for NPCs until you add the game files.":
            "Allow 28 GB free for a new download. Setup reuses verified files and includes the server tools.";
        action.IsEnabled=action.IsDefault=running||ServerOnly;
        action.Content=!action.IsEnabled?"Waiting for Steam":retry?"Retry":ServerOnly?"Install server":add?"Add game files":"Install H1Z1";
        if(!action.IsEnabled)Note(status,"Open Steam and sign in with the account that owns Just Survive. Setup will detect Steam automatically.",true);
        else if(!ServerOnly&&Files.MissingDirectX()!=null)Note(status,"This PC needs legacy DirectX. Microsoft’s installer will open during setup. Approve it to continue.");
        else Note(status,ServerOnly?"Ready to install the server.":"Steam is open. Keep it signed in to your Just Survive account when you play.");
    }
    void Choose(bool target){
        var select=new OpenFolderDialog{Title=target?"Choose where to install H1Z1":"Choose the original December 2016 folder"};
        if(select.ShowDialog(this)!=true)return;
        if(target)folder=Path.Combine(select.FolderName,"H1Z1 - December 2016");
        else selected=select.FolderName;
        Refresh(Files.SteamRunning());
    }
    void ShowCode(byte[]? png){
        qr.Source=null;
        if(png==null){ShowPage(home);return;}
        using var stream=new MemoryStream(png);
        var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;
        image.StreamSource=stream;image.EndInit();image.Freeze();
        qr.Source=image;ShowPage(approval);
        Note(status,"Waiting for your approval in Steam Mobile…");
    }
    void ClosingCheck(object? sender,CancelEventArgs e){
        if(job!=null){e.Cancel=true;closeWhenStopped=true;Cancel();}
    }
    void Cancel(){
        if(job==null)return;
        action.IsEnabled=false;qr.Source=null;ShowPage(home);Note(status,"Stopping setup safely…");job.Cancel();
    }
    void OpenInstalled(){
        string app=Path.Combine(folder,"H1Z1 Launcher.exe");
        using var locked=File.OpenRead(app);
        if(File.GetAttributes(app).HasFlag(FileAttributes.ReparsePoint)||Depot.Digest(app)!=Depot.Digest(Files.Exe))
            throw new IOException("The installed launcher changed. Check the installation folder before opening it.");
        using var process=Process.Start(new ProcessStartInfo(app){WorkingDirectory=folder,UseShellExecute=false})
            ??throw new IOException("Open the H1Z1 Launcher shortcut to continue.");
        Close();
    }
    async Task Install(){
        if(job!=null){Cancel();return;}
        if(finished){
            if(add){Close();return;}
            try{OpenInstalled();}catch(Exception e){Note(status,e.Message,true);}
            return;
        }
        if(!ServerOnly&&!Files.SteamRunning()){Refresh(false);return;}
        var choice=new InstallChoice(folder,selected,ServerOnly,add);
        using var current=new CancellationTokenSource();
        job=current;open=false;ShowPage(home);options.Visibility=Visibility.Collapsed;
        action.IsDefault=false;action.Content="Cancel";Accent(action,false);bar.Value=0;
        bool Active()=>job==current&&!current.IsCancellationRequested;
        var report=new Progress<(double value,string text)>(v=>{if(Active()){bar.Value=v.value;Note(status,v.text);}});
        var code=new Progress<byte[]?>(png=>{if(Active())ShowCode(png);});
        string? problem=null;
        try{
            await Task.Run(()=>SetupFlow.Install(choice,report,code,current.Token,SteamInstall.Acquire,SetupFlow.DirectX));
            finished=true;bar.Value=100;watch.Stop();
            if(!add){
                try{LauncherShortcut.Install(Path.Combine(folder,"H1Z1 Launcher.exe"));}
                catch(Exception){problem="Installed. We kept your other shortcuts. Choose Open H1Z1 Launcher to continue.";}
            }
        }catch(OperationCanceledException){problem="Setup paused. Choose Retry to resume. Verified downloads are saved.";}
        catch(Exception e){problem=e.Message;}
        finally{
            job=null;ShowCode(null);Accent(action,true);action.IsEnabled=true;
            if(finished){
                action.Content=add?"Return to launcher":"Open H1Z1 Launcher";
                description.Text=ServerOnly?"Server installed. Open the launcher and choose Host Server to start your world.":
                    "Installation verified. Choose Launch Game to pick Single Player or Multiplayer in H1Z1.";
                requirement.Text=ServerOnly?"You can host without Steam.":"Keep Steam open and signed in while playing.";
                Note(status,problem??"Installation complete.",problem!=null);
            }else{
                retry=true;options.Visibility=Visibility.Visible;Refresh(Files.SteamRunning());
                if(problem!=null&&action.IsEnabled)Note(status,problem,true);
            }
            if(closeWhenStopped)Close();
            else if(finished&&problem==null&&!current.IsCancellationRequested){
                if(add)Close();
                else try{OpenInstalled();}catch(Exception e){Note(status,e.Message,true);}
            }
        }
    }
    internal void PreviewSetup(string file){
        // These previews do not start Steam or a real sign-in.
        folder=@"D:\Games\H1Z1 - December 2016";
        string Here(string name)=>Path.Combine(Path.GetDirectoryName(file)!,name+".png");
        void Require(bool value){if(!value)throw new InvalidDataException("Check setup navigation.");}
        Require(!open&& !ServerOnly&&advanced.Visibility==Visibility.Collapsed);
        Refresh(false);
        Require(!action.IsEnabled&&action.Content.Equals("Waiting for Steam")&&status.Text.Contains("Open Steam"));
        hostOnly.IsChecked=true;Refresh(false);
        Require(action.IsEnabled&&action.Content.Equals("Install server"));
        hostOnly.IsChecked=false;Refresh(true);
        Require(action.IsEnabled&&action.Content.Equals("Install H1Z1")&&home.Visibility==Visibility.Visible);
        Refresh(true);Preview(file);
        Refresh(false);Preview(Here("setup-steam"));
        open=true;Refresh(true);Preview(Here("setup-options"));
        open=false;Refresh(true);options.Visibility=Visibility.Collapsed;action.Content="Cancel";Accent(action,false);
        ShowCode(QRCoder.PngByteQRCodeHelper.GetQRCode("H1Z1 installer preview. This is not a Steam sign-in.",QRCoder.QRCodeGenerator.ECCLevel.M,8));
        Note(status,"Preview only. No Steam session has been started.");
        Preview(Here("setup-approval"));
        ShowCode(null);
    }
}
