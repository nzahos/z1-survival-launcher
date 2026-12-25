using System.Windows.Controls.Primitives;
namespace Survival;
internal record Receipt(string Text,string Stage,long At,string Command,string Log);

internal sealed class Dashboard:Shell {
    readonly TextBlock status=Text("",14,Muted),head=Text("",22,TextColor,true);
    readonly TextBlock counts=Text("",13,Muted),signal=Text("",12,Green,true),backupLabel=Text("",12.5,Muted);
    readonly TextBlock online=Text("0 / 1",28,TextColor,true),uptime=Text("—",19,TextColor,true),logTitle=LabelOf("Server log");
    readonly TextBlock lastSave=Text("No saves this session",12.5,Muted),accessState=Text("",14,Notice,true);
    readonly TextBlock note=Text("",13,Muted),description=Text("",13.5,Muted);
    readonly TextBlock roster=Text("",13,Green,true),limitHint=Text("",12.5,Muted);
    readonly ListBox events=new(){Height=204,IsHitTestVisible=true};
    readonly Button version,play,start,stop,restart,backup,restore,config,friends,copy,network,saveLimit,password,recover;
    readonly CheckBox everyone=new(){Content="Allow everyone to use /admin"};
    PlayerRules permissions=PlayerRules.Initial;
    bool permissionsError;
    readonly TextBlock networkMode=Text("",14,TextColor,true);
    string? localIp;
    readonly TextBox limit=new(){MaxLength=10,Text="8",TextAlignment=TextAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center};
    int maxPlayers=8;
    bool passwordSet,identityError;
    bool hasSettingsError;
    readonly ComboBox saves=new(){VerticalContentAlignment=VerticalAlignment.Center,Height=32,Width=138};
    readonly StackPanel privateControls;
    readonly Border offlineHelp,joinHelp;
    readonly DispatcherTimer timer;
    string mode="coop",job="",last="",profileTitle="",eventKey="";
    string? publicIp;
    Process? controller;
    bool busy,playing,done;
    HostState? info;
    const int HomeWidth=960,HomeHeight=574,HostWidth=958,HostHeight=836;
    const string HomeHint="Just Survive     /     December 22, 2016";
    readonly Grid homePage,hostPage;
    readonly StackPanel maintenance;
    readonly Button launchGame,hostServer,back,more;
    readonly TextBlock homeStatus=Text(HomeHint,14,Muted),homeVersion=Text("",12.5,Muted);
    readonly TextBlock launchLabel=Text("Launch Game",19,TextColor,true),hostLabel=Text("Host Server",19,TextColor,true);
    bool hostingPage,hostSettingsLoaded;
    string? serverHint;
    string Storage=>saves.SelectedIndex switch{1=>"solo",2=>"lab",_=>"coop"};
    string StorageDir=>Files.Base(Storage);
    string Dir=>Files.State(mode);

    string Backups=>Path.Combine(StorageDir,"Backups");
    string Config=>Path.Combine(StorageDir,"Server","Config","solo.yaml");
    public Dashboard():base(HomeWidth,HomeHeight){
        Title=Brand.Name;
        var hero=Hero("Just Survive     /     December 2016",112,"Host server",horizon:.275);
        start=ButtonOf("Start Hosting",()=>Run("start"),true);
        stop=ButtonOf("Stop host",()=>Run("stop"));
        restart=ButtonOf("Restart",()=>Run("restart"));
        ToolTipService.SetShowOnDisabled(stop,true);ToolTipService.SetShowOnDisabled(restart,true);
        backup=ButtonOf("Backup world",()=>Run("backup"));
        restore=ButtonOf("Restore world",Restore);
        config=ButtonOf("Configuration",()=>Try(()=>Files.Open(Path.Combine(Environment.SystemDirectory,"notepad.exe"),Config)));
        var logs=ButtonOf("View logs",()=>Try(()=>{var dir=Path.Combine(StorageDir,"Logs");Directory.CreateDirectory(dir);Files.Open(dir);}));
        var graphics=ButtonOf("Graphics",()=>Try(()=>{
            if(SetupFlow.HostOnly(Files.Root))throw new IOException("Add the game through Launch Game before changing graphics.");
            new GraphicsWindow{Owner=this}.ShowDialog();
        }));
        launchGame=HomeAction("LaunchGame",launchLabel,"M2 0 L20 11 L2 22 Z",()=>_=Launch(),true);
        hostServer=HomeAction("HostServer",hostLabel,
            "F0 M1 1 H23 V10 H1 Z M4 4 H7 V7 H4 Z M10 4 H20 V7 H10 Z M1 14 H23 V23 H1 Z M4 17 H7 V20 H4 Z M10 17 H20 V20 H10 Z",
            OpenHosting,false);
        launchGame.ToolTip="Open the H1Z1 main menu";
        hostServer.ToolTip="Set up your server or manage a running host";
        var choices=Stack(launchGame,Gap(hostServer,12));
        choices.Width=288;
        var backdrop=new Grid{Background=Brand.Scene(),ClipToBounds=true};
        var rim=new LinearGradientBrush(Color.FromArgb(72,0,0,0),Color.FromArgb(0,0,0,0),0);
        rim.GradientStops.Add(new GradientStop(Color.FromArgb(0,0,0,0),.56));
        backdrop.Children.Add(new Border{Background=rim});
        var caption=Text("J U S T   S U R V I V E",15,TextColor,true);
        caption.HorizontalAlignment=HorizontalAlignment.Center;
        var rule=new Border{Background=Red,Height=2,Width=35};
        var rule2=new Border{Background=Red,Height=2,Width=35};
        var lockup=Pair(rule,Pair(caption,rule2,40),40,true);lockup.Width=248;
        var controls=Stack(Brand.Emblem(210,true),Gap(lockup,2,32),choices);
        controls.VerticalAlignment=VerticalAlignment.Center;
        controls.HorizontalAlignment=HorizontalAlignment.Left;
        controls.Margin=new Thickness(58,0,0,38);
        backdrop.Children.Add(controls);
        homeStatus.MaxHeight=40;homeStatus.TextTrimming=TextTrimming.CharacterEllipsis;
        homeStatus.VerticalAlignment=homeVersion.VerticalAlignment=VerticalAlignment.Center;
        homeVersion.FontFamily=new FontFamily("Consolas");
        var homeFoot=Pair(Gap(homeStatus,r:10),homeVersion);
        var foot=new Border{VerticalAlignment=VerticalAlignment.Bottom,Height=46,BorderBrush=Paint("#45504A49"),
            BorderThickness=new(0,1,0,0),Background=Paint("#DC09090A"),Padding=new(24,0,24,0),Child=homeFoot};
        backdrop.Children.Add(foot);
        homePage=Frame(backdrop);
        play=ButtonOf("Launch Game",()=>_=Launch(),true);
        play.FontSize=16;play.Height=46;play.Width=152;
        play.VerticalAlignment=VerticalAlignment.Center;play.HorizontalAlignment=HorizontalAlignment.Right;
        hero.Children.Add(Gap(play,r:24));
        friends=ButtonOf("Manage players",ManageFriends);
        everyone.Style=(Style)FindResource("Switch");
        everyone.ToolTip="When off, only you and promoted players can use /admin. Individual revocations still apply.";
        everyone.Click+=(_,_)=>ChangeEveryone();
        copy=ButtonOf("Copy IP",CopyIp);
        password=ButtonOf("Set password",ChangePassword);
        ToolTipService.SetShowOnDisabled(password,true);
        saveLimit=ButtonOf("Apply",()=>Try(()=>StoreLimit(true)));
        limit.ToolTip="Total players, including you. Enter 0 or leave blank for Unlimited.";
        limit.TextChanged+=(_,_)=>ShowLimit();
        limit.PreviewKeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Enter){e.Handled=true;Try(()=>StoreLimit(true));}};
        ShowLimit();
        recover=ButtonOf("Check interrupted save",()=>Run("recover"));
        network=ButtonOf("Network setup",ChooseNetwork);
        networkMode.VerticalAlignment=VerticalAlignment.Center;
        var hostRow=Pair(Gap(networkMode,r:8),Across(network,copy),277);
        var title=Text("Max players",14,TextColor,true);
        title.VerticalAlignment=VerticalAlignment.Center;
        var entry=Pair(Gap(limit,r:8),saveLimit,135);
        var limitRow=Pair(title,entry,277);
        var adminRow=Pair(Gap(everyone,r:8),friends,164);
        accessState.VerticalAlignment=VerticalAlignment.Center;
        var accessLabel=Text("Who can join",14,TextColor,true);
        accessLabel.VerticalAlignment=VerticalAlignment.Center;
        var accessRow=Pair(Pair(accessLabel,accessState,121,true),password,164);
        privateControls=Stack(Gap(hostRow,9,0),Gap(accessRow,8),Gap(limitRow,8,3),limitHint,Gap(adminRow,5));
        saves.Items.Add("Host backups");saves.Items.Add("First solo world");
        if(UpdateInstall.Development(Files.Root))saves.Items.Add("Test backups");
        saves.SelectedIndex=0;
        saves.ToolTip="Choose Backups in Single Player for any solo world. These tools cover the host and the first solo save.";
        saves.SelectionChanged+=(_,_)=>Update();
        var top=Pair(head,Gap(signal,8));
        var view=Card(Stack(top,Gap(counts,2,6),description,privateControls,
            Gap(Across(start,stop,restart),12)),15);
        saves.HorizontalAlignment=HorizontalAlignment.Left;
        more=ButtonOf("Backups and maintenance",ToggleMaintenance);
        more.MinHeight=30;more.Height=30;more.FontSize=12.5;more.Padding=new(8,3,8,3);
        maintenance=Stack(Gap(Pair(saves,Gap(backupLabel,6)),8,6),Across(backup,restore),Gap(Across(config,logs,graphics),6));
        maintenance.Visibility=Visibility.Collapsed;
        recover.MinHeight=30;recover.Height=30;recover.FontSize=12.5;recover.Padding=new(10,3,10,3);
        var joinLabel=LabelOf("Joining your world");
        joinLabel.Foreground=Notice;
        joinHelp=Card(Stack(joinLabel,
            Gap(Text("You",13,TextColor,true),3,0),
            Text("Launch Game  →  Multiplayer  →  My private server",13,Muted),
            Gap(Text("Friends",13,TextColor,true),3,0),
            Text("Multiplayer  →  Add Server  →  Enter the IP you share",13,Muted)),10);
        var actions=Stack(view,Gap(Pair(more,Gap(recover,l:6)),9),maintenance,Gap(joinHelp,9));
        var counter=Pair(Stack(LabelOf("Players in world"),online),Stack(LabelOf("Uptime"),Gap(uptime,5)),121);
        var log=Pair(logTitle,Gap(lastSave));
        events.BorderThickness=new(0);events.FontSize=12.5;events.IsHitTestVisible=true;
        var style=new Style(typeof(ListBoxItem),(Style)FindResource(typeof(ListBoxItem)));
        style.Setters.Add(new Setter(PaddingProperty,new Thickness(4,4,4,5)));
        style.Setters.Add(new Setter(FontSizeProperty,12.5));events.ItemContainerStyle=style;
        events.Height=319;
        offlineHelp=Card(note,10);offlineHelp.Background=Ink;offlineHelp.BorderThickness=new(0);
        roster.TextTrimming=TextTrimming.CharacterEllipsis;roster.MaxHeight=36;roster.TextWrapping=TextWrapping.NoWrap;
        var panel=Card(Stack(counter,Gap(roster,0,10),log,Gap(events,8,12),offlineHelp),15);
        var body=Pair(Gap(actions,r:16),panel,363);
        status.MinHeight=40;status.MaxHeight=40;status.TextTrimming=TextTrimming.CharacterEllipsis;
        version=ButtonOf("",()=>_=Updates());version.FontSize=12.5;version.MinHeight=29;version.Height=30;
        version.Padding=new Thickness(11,2,11,3);
        RefreshVersion();
        back=ButtonOf("‹   Back",ShowHome);back.MinHeight=30;back.Height=30;back.Width=90;back.Padding=new(8,3,8,3);
        back.HorizontalAlignment=HorizontalAlignment.Left;
        var help=Pair(back,version);
        hostPage=Frame(Stack(hero,Gap(Stack(help,Gap(body,9),Gap(Card(status,10),12)),9,6,22,22)));
        Present(false);
        SetNetwork(null);
        Note(status,"Hosted and single-player worlds save separately.");
        PreviewKeyDown+=(_,e)=>{
            if(hostingPage&&e.Key==System.Windows.Input.Key.Escape&&!saves.IsDropDownOpen){
                e.Handled=true;ShowHome();
            }
        };
        timer=Clock(530,Update);
        Loaded+=(_,_)=>_=OpenDashboard();
        Closing+=(_,e)=>{if(playing||busy){e.Cancel=true;WindowState=WindowState.Minimized;}};
        Closed+=(_,_)=>{leaving=true;timer.Stop();controller?.Dispose();};
        Update();
    }
    Button HomeAction(string name,TextBlock label,string icon,Action action,bool primary){
        var button=ButtonOf("",action);
        button.Name=name;button.Style=(Style)FindResource("HomeButton");
        button.Background=(Brush)FindResource(primary?"PlayRed":"HostBlack");
        button.BorderBrush=Paint(primary?"#DF3739":"#756F70");
        button.Tag=Brand.Grain;
        var mark=new System.Windows.Shapes.Path{Data=Geometry.Parse(icon),Fill=TextColor,
            Stretch=Stretch.Uniform,Height=20,Width=20,VerticalAlignment=VerticalAlignment.Center};
        var arrow=new System.Windows.Shapes.Path{Data=Geometry.Parse("M 0 0 L 6 6 0 12"),Stroke=TextColor,
            StrokeThickness=1.7,Opacity=.82,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
        label.FontFamily=new FontFamily("Impact");label.FontSize=23;label.VerticalAlignment=VerticalAlignment.Center;
        label.Text=label.Text.ToUpperInvariant();
        button.Content=Gap(Pair(Pair(mark,label,39,true),arrow,16),l:22,r:18);
        System.Windows.Automation.AutomationProperties.SetName(button,primary?"Launch Game":"Host Server");
        return button;
    }
    void LaunchMessage(string text,bool error=false){
        Note(homeStatus,text,error);Note(status,text,error);
    }
    internal void ShortcutNotice(string warning)=>Note(homeStatus,warning,true);

    // Both paths stay in this dashboard. The expansion stays centered on
    // the current monitor even after a player moved the smaller window.
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct MonitorInfo{
        public int Size,Left,Top,Right,Bottom,WorkLeft,WorkTop,WorkRight,WorkBottom,Flags;
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern IntPtr MonitorFromWindow(IntPtr window,int flags);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool GetMonitorInfoW(IntPtr monitor,ref MonitorInfo info);
    void Present(bool host){
        bool place=IsVisible&&WindowState==WindowState.Normal;
        var work=SystemParameters.WorkArea;
        double x=Left+ActualWidth/2,y=Top+ActualHeight/2;
        if(place){
            var handle=new System.Windows.Interop.WindowInteropHelper(this).Handle;
            var area=new MonitorInfo{Size=System.Runtime.InteropServices.Marshal.SizeOf<MonitorInfo>()};
            if(GetMonitorInfoW(MonitorFromWindow(handle,2),ref area)){
                var dpi=VisualTreeHelper.GetDpi(this);
                work=new Rect(area.WorkLeft/dpi.DpiScaleX,area.WorkTop/dpi.DpiScaleY,
                    (area.WorkRight-area.WorkLeft)/dpi.DpiScaleX,(area.WorkBottom-area.WorkTop)/dpi.DpiScaleY);
            }
        }
        hostingPage=host;
        var page=host?hostPage:homePage;
        double width=host?HostWidth:HomeWidth,height=host?HostHeight:HomeHeight;
        SizePage(page,width,height,work);
        if(place){
            Left=Math.Clamp(x-Width/2,work.Left,Math.Max(work.Left,work.Right-Width));
            Top=Math.Clamp(y-Height/2,work.Top,Math.Max(work.Top,work.Bottom-Height));
        }
    }
    void OpenHosting(){
        if(hostingPage||busy||checkingPlay||leaving)return;
        // Local play does not need a LAN adapter, host credentials or
        // any backup enumeration. Load those only in the hosting flow.
        if(!hostSettingsLoaded){
            if(File.Exists(HostOptions.Settings)){
                var preferences=Files.Read<HostOptions>(HostOptions.Settings);
                if(preferences is {MaxPlayers:>=0})maxPlayers=preferences.MaxPlayers;
                else hasSettingsError=true;
            }
            limit.Text=maxPlayers.ToString();
            hostSettingsLoaded=true;
        }
        ReadAccess();ReadPermissions();
        if(localIp==null){
            try{localIp=Invite.Addresses().FirstOrDefault();}
            catch(System.Net.NetworkInformation.NetworkInformationException){localIp=null;}
        }
        Present(true);Update();
    }
    void ShowHome(){
        if(!hostingPage||busy||checkingPlay||leaving)return;
        if(maintenance.Visibility==Visibility.Visible)ToggleMaintenance();
        Present(false);Update();
    }
    void ToggleMaintenance(){
        bool show=maintenance.Visibility!=Visibility.Visible;
        maintenance.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        joinHelp.Visibility=show?Visibility.Collapsed:Visibility.Visible;
        more.Content=show?"Hide backup tools":"Backups and maintenance";
        if(!show)saves.SelectedIndex=0;
        Update();
    }
    // Exercise the real controls without creating or displaying a window.
    void CheckLayout(){
        var page=hostingPage?hostPage:homePage;
        var w=hostingPage?HostWidth:HomeWidth;
        var h=hostingPage?HostHeight:HomeHeight;
        static IEnumerable<FrameworkElement> Interactive(DependencyObject parent){
            foreach(var child in LogicalTreeHelper.GetChildren(parent).OfType<FrameworkElement>()){
                if(child.Visibility!=Visibility.Visible)continue;
                if(child is Button or ComboBox or TextBox or CheckBox)yield return child;
                else foreach(var nested in Interactive(child))yield return nested;
            }
        }
        var sizes=new[]{new Size(1920,1040),new Size(1366,690),new Size(1024,610),new Size(800,530)};
        foreach(var work in sizes){
            SizePage(page,w,h,new Rect(work));
            var bounds=new Size(Width,Height);
            page.Measure(bounds);page.Arrange(new Rect(bounds));page.UpdateLayout();
            if(Width>work.Width||Height>work.Height)throw new InvalidOperationException("Window exceeds work area.");
            var expected=new Rect(-1,-1,Width+2,Height+2);
            foreach(var child in Interactive(page)){
                var hit=child.TransformToAncestor(page).TransformBounds(new Rect(child.RenderSize));
                hit=page.LayoutTransform.TransformBounds(hit);
                if(hit.Width<20||hit.Height<17||!expected.Contains(hit))
                    throw new InvalidOperationException("Launcher control outside the window: "+child.GetType().Name+" "+hit);
            }
            var footer=hostingPage?status:homeStatus;
            var text=footer.TransformToAncestor(page).TransformBounds(new Rect(footer.RenderSize));
            if(page.LayoutTransform.TransformBounds(text).Bottom>Height-3)throw new InvalidOperationException("Launcher footer clipped.");
        }
        SizePage(page,w,h,SystemParameters.WorkArea);
    }
    internal void CheckNavigation(string files){
        void Click(Button target)=>target.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,target));
        CheckHome();CheckLayout();
        Preview(Path.Combine(files,"dashboard.png"));
        Click(hostServer);
        if(!hostingPage||Content!=hostPage||maintenance.Visibility!=Visibility.Collapsed)
            throw new InvalidOperationException("Host setup did not open in the dashboard.");
        CheckLayout();Preview(Path.Combine(files,"host-setup.png"));
        Click(more);
        if(maintenance.Visibility!=Visibility.Visible)throw new InvalidOperationException("Missing backup tools.");
        CheckLayout();Preview(Path.Combine(files,"maintenance.png"));
        Click(back);
        CheckHome();
    }
    void CheckHome(){
        static IEnumerable<Button> Actions(DependencyObject page){
            if(page is Button b){yield return b;yield break;}
            foreach(var child in LogicalTreeHelper.GetChildren(page).OfType<DependencyObject>())
                foreach(var other in Actions(child))yield return other;
        }
        if(hostingPage||Content!=homePage||Title!=Brand.Name||!Actions(homePage.Children[1]).SequenceEqual(new[]{launchGame,hostServer})||
           homePage.IsAncestorOf(saves)||homePage.IsAncestorOf(version)||maintenance.Visibility==Visibility.Visible)
            throw new InvalidOperationException("Unexpected launcher home screen.");
    }
    void SetNetwork(string? outside){
        publicIp=outside;
        bool remote=publicIp!=null;
        head.Text="Host a game";
        networkMode.Text=remote?"Internet":"Same network";
        networkMode.ToolTip=remote?outside:localIp;
        HostGuide(false);
        copy.Content=remote?"Copy public IP":"Copy LAN IP";
        ShowAccess();
    }
    void HostGuide(bool ready){
        head.Text=ready?"Your server":"Host a game";
        if(ready)description.Text=publicIp!=null?
            "Copy your public IP and share it privately. Keep TCP 31117 forwarded to this PC while you host.":
            "Copy your LAN IP for friends on this network. For other networks, choose Internet via router in Network setup.";
        else description.Text=publicIp!=null?
            "Forward TCP 31117 to this PC, then click Start Hosting. Network setup shows the exact router settings.":
            "For friends on another network, choose Network setup → Internet via router. To play on this network, click Start Hosting.";
    }
    void ChooseNetwork()=>Try(()=>{
        if(localIp is not string local)throw new IOException("Choose a local IPv4 network first.");
        bool locked=File.Exists(Path.Combine(Dir,"owner.json"));
        var window=new NetworkWindow(local,publicIp,locked,Invite.Addresses()){Owner=this};
        if(window.ShowDialog()!=true||locked)return;
        localIp=window.Local;
        SetNetwork(window.Result);
        Note(status,publicIp!=null?"Internet mode selected. Set up TCP 31117 to "+localIp+" and click Start Hosting. Consider a password.":
            "LAN mode selected. This host will accept private network connections only.");
    });
    void Try(Action what){try{what();}catch(Exception ex){Note(status,ex.Message,true);}}
    Task? lookup;
    Z1Delivery.Release? available;
    long checkedAt;
    bool later,checkingPlay,leaving;
    void RefreshVersion(){
        version.Content=available==null?"v"+UpdateInstall.Label+"   ·   Updates":"Update to "+available.Label;
        version.ToolTip=available==null?"Check GitHub for a newer release":"Update launcher and private server";
        homeVersion.Text=available==null?"v"+UpdateInstall.Label:"Update available";
        homeVersion.Foreground=available==null?Muted:Notice;
        Accent(version,available!=null);
    }
    async Task CheckVersion(bool manual=false){
        if(lookup!=null){await lookup;return;}
        if(!manual&&Files.Now-checkedAt<300000)return;
        async Task Look(){
            using var timer=new CancellationTokenSource(TimeSpan.FromSeconds(manual?12:4));
            version.Content="Checking…";version.IsEnabled=false;
            try{
                var release=await Task.Run(()=>Z1Delivery.Release.Latest(timer.Token)).WaitAsync(timer.Token);
                if(release.Number>UpdateInstall.Current){
                    if(available?.Number!=release.Number)later=false;
                    available=release;
                }
                if(manual&&available==null)Note(status,"Version "+UpdateInstall.Label+" is up to date.");
            }catch(Exception e){
                if(manual)Note(status,"Could not check GitHub. You can keep playing. "+(timer.IsCancellationRequested?"The request timed out.":e.Message),true);
            }finally{checkedAt=Files.Now;RefreshVersion();version.IsEnabled=!busy&&!playing&&!checkingPlay;}
        }
        try{lookup=Look();await lookup;}finally{lookup=null;}
    }
    bool Offer(){
        if(available==null||leaving||!IsVisible)return false;
        var offer=new UpgradeWindow(available.Label,available){Owner=this};
        offer.ShowDialog();
        later=true;
        if(!offer.Started)return false;
        leaving=true;Close();return true;
    }
    async Task Updates(){
        if(busy||playing||checkingPlay)return;
        if(available==null)await CheckVersion(true);
        if(!busy&&!playing&&!checkingPlay&&available!=null)Offer();
    }
    async Task OpenDashboard(){
        Update();
        await CheckVersion();
    }
    async Task Launch(){
        if(busy||playing||checkingPlay||leaving)return;
        checkingPlay=true;Update();
        try{
            await CheckVersion();
            if(leaving||busy||playing)return;
            if(!later&&available!=null&&Offer())return;
        }finally{checkingPlay=false;Update();}
        if(leaving||!IsVisible||busy||playing)return;
        if(SetupFlow.HostOnly(Files.Root)){
            new InstallWindow(true){Owner=this}.ShowDialog();
            if(!SetupFlow.HostOnly(Files.Root))LaunchMessage("Game installed. Choose Launch Game to play.");
            return;
        }
        playing=true;Update();
        LaunchMessage("Checking the game files and opening H1Z1…");
        try{
            Files.CheckDependencies();Files.NeedSteam();
            if(Files.Running("H1Z1"))throw new IOException("H1Z1 is already open.");
            using var session=new NativeSession(LaunchMessage);
            await session.RunMenu(()=>new GameSession("solo",session).Start());
        }catch(Exception e){LaunchMessage(e.Message,true);}
        finally{
            playing=false;Update();
            if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
        }
    }
    string[] Snapshots(){
        if(!Directory.Exists(Backups))return [];
        return Directory.GetDirectories(Backups).Select(x=>Path.GetFileName(x)).Where(n=>System.Text.RegularExpressions.Regex.IsMatch(n,@"^\d{4}-\d\d-\d\dT[\d-]+Z-[a-f0-9]{8}-(startup|shutdown|manual|recovery|before-restore)$"))
            .OrderDescending(StringComparer.Ordinal).ToArray();
    }

    void Update(){
        try {
            string lease=Path.Combine(Dir,"owner.json");
            bool idle=!File.Exists(lease);
            var owner=idle?null:Files.Read<Lease>(lease);
            var v=idle&&!hostingPage?null:Files.Read<HostState>(Path.Combine(Dir,"status.json"));
            info=owner!=null&&v?.Id==owner.Id&&v.Pid==owner.Pid?v:null;
            bool ready=info?.State=="ready"&&Files.Now-info.Updated<12000&&!info.SaveFailed;
            if(busy)Poll();
            version.IsEnabled=!busy&&!playing&&!checkingPlay&&lookup==null;
            play.IsEnabled=launchGame.IsEnabled=!busy&&!playing&&!checkingPlay;
            string action=playing?"Game running":checkingPlay?"Checking…":"Launch Game";
            play.Content=action;launchLabel.Text=action.ToUpperInvariant();
            System.Windows.Automation.AutomationProperties.SetName(launchGame,action);
            hostServer.IsEnabled=back.IsEnabled=!busy&&!checkingPlay;
            more.IsEnabled=!busy;
            hostLabel.Text=idle?"HOST SERVER":"MANAGE SERVER";
            System.Windows.Automation.AutomationProperties.SetName(hostServer,hostLabel.Text);
            var summary=idle?null:ready?"Server online     •     "+info!.InWorld+" / "+(info.Capacity==0?"∞":info.Capacity.ToString())+" players":
                info?.State=="starting"?"Starting your server…":info?.State=="stopping"?"Saving your server…":"Check server status under Manage Server.";
            if(serverHint!=summary){
                if(!playing&&(summary!=null||homeStatus.Text==serverHint))Note(homeStatus,summary??HomeHint);
                serverHint=summary;
            }
            if(!hostingPage)return;
            bool empty=ready&&info!.Clients==0&&info.Players==0;
            bool other=new[]{"solo","coop","lab"}.Where(m=>m!=mode).Any(m=>File.Exists(Path.Combine(Files.State(m),"owner.json")));
            bool coop=mode=="coop";
            signal.Text=ready?"●  ONLINE":idle?"○  STOPPED":info?.State=="starting"?"●  STARTING":info?.State=="stopping"?"●  SAVING":"●  CHECK LOGS";
            signal.Foreground=ready?Green:idle?Muted:Notice;
            counts.Text=ready?$"{info!.Npcs} NPCs     /     {info.Vehicles} vehicles"+(coop?"     /     "+info.Guests+" connected remotely":""):
                other?"Another world is running. Stop it before switching.":coop?"A persistent world for you and your friends":"This computer only   /   Z1";
            bool canHost=!coop||localIp!=null;
            bool connected=ready&&coop&&info!.Guests>0;
            bool worldIdle=!busy&&!playing&&!File.Exists(Path.Combine(Files.State(Storage),"owner.json"));
            saves.IsEnabled=!busy;
            profileTitle=Storage switch {"coop"=>"Private world","lab"=>"Test world",_=>"First solo world"};
            start.IsEnabled=!busy&&!playing&&idle&&!other&&canHost&&!identityError&&!permissionsError;
            stop.IsEnabled=!busy&&!playing&&empty&&!connected;
            restart.IsEnabled=stop.IsEnabled&&canHost;
            network.IsEnabled=!busy&&canHost&&(idle||ready);
            copy.IsEnabled=ready;
            friends.IsEnabled=!busy&&(idle||ready);
            everyone.IsEnabled=friends.IsEnabled&&!permissionsError;
            password.IsEnabled=!busy&&idle&&!identityError;
            password.ToolTip=idle?"Leave the server open or set a password for players.":"Stop the host to change its password.";
            limit.IsEnabled=!busy&&(idle||ready);
            ShowLimit();

            backup.IsEnabled=worldIdle&&Directory.Exists(Path.Combine(StorageDir,"World","h1emu","worlddata"));
            var versions=maintenance.Visibility==Visibility.Visible?Snapshots():[];
            restore.IsEnabled=worldIdle&&versions.Length>0;
            config.IsEnabled=worldIdle&&File.Exists(Config);
            var recoveryOwner=Files.Read<Lease>(Path.Combine(Files.State(Storage),"owner.json"));
            var recoveryState=Files.Read<HostState>(Path.Combine(Files.State(Storage),"status.json"));
            recover.Visibility=!busy&&!playing&&recoveryOwner?.Mode=="server"&&(recoveryState==null||Files.Now-recoveryState.Updated>25000)?Visibility.Visible:Visibility.Collapsed;
            backupLabel.Text=versions.Length==0?"No backups yet":"Latest   "+LocalDate(versions[0]);
            if(coop&&ready){
                var address=Files.Read<Invites>(Path.Combine(Dir,"invitations.json"));
                string? ip=address?.Server==info?.Id?address?.Ip:null;
                if(ip!=null&&(publicIp!=address?.PublicIp||ip!=localIp)){
                    localIp=ip;SetNetwork(address?.PublicIp);
                }
            }
            if(!playing&&coop&&!canHost&&idle)Note(status,"No private IPv4 adapter found. Connect to a LAN or private mesh network, then reopen the launcher.",true);
            HostGuide(ready);
            if(!idle&&!ready)description.Text=info?.State switch{
                "starting"=>"Starting your world. Wait for Online before sharing your IP.",
                "stopping"=>"Saving the world. Keep the launcher open until the host stops.",
                _=>"Open View logs to check the server. Leave the world files in place."};
            if(ready){
                string reason=playing?"Exit H1Z1 first.":connected||!empty?"Ask everyone to leave the world first.":"";
                stop.ToolTip=reason.Length>0?reason:"Save the world and take the host offline.";
                restart.ToolTip=reason.Length>0?reason:"Save and restart your host.";
            }
            PaintServer(ready?v:null,v);
            CapacityStatus();
        }catch(Exception ex){Note(status,ex.Message,true);}
    }
    void PaintServer(HostState? server,HostState? previous=null){
        int cap=mode=="coop"?server?.Capacity??maxPlayers:mode=="lab"?2:1;
        online.Text=(server?.InWorld??0)+" / "+(cap==0?"∞":cap.ToString());
        online.FontSize=online.Text.Length>17?13:online.Text.Length>12?18:online.Text.Length>9?22:28;
        online.ToolTip=cap==0?"Unlimited players":online.Text+" in the world";
        var elapsed=TimeSpan.FromMilliseconds(Math.Max(0,Files.Now-(server?.Started??Files.Now)));
        uptime.Text=server!=null?$"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}":"—";
        var value=server??previous;
        lastSave.Text=value?.LastSave is long at?"Saved "+Time(at):"";
        logTitle.Text=server==null&&previous?.Events?.Length>0?"Recent server log":"Server log";
        var players=server==null?null:Files.Read<Roster>(Path.Combine(Dir,"players.json"));
        var names=players!=null&&players.Server==server?.Id&&Files.Now-players.At<3000?
           string.Join("  ·  ",players.Players.Select(p=>p.Name+(p.Admin?" (admin)":""))):"";
        roster.Text=names.Length>0?names:server==null?"Server offline":server.Clients>0?"Connecting…":"Waiting for players";
        roster.Foreground=server==null?Muted:Green;
        roster.ToolTip=roster.Text;
        string version=value?.Id+"-"+value?.Events?.FirstOrDefault()?.At;
        if(version!=eventKey){
            eventKey=version;events.Items.Clear();
            if(value?.Events?.Length>0)foreach(var entry in value.Events){
                var line=Text(Time(entry.At)+"    "+entry.Text,12.5,Muted);
                line.TextWrapping=TextWrapping.NoWrap;line.TextTrimming=TextTrimming.CharacterEllipsis;
                line.ToolTip=entry.Text;events.Items.Add(line);
            }
            if(events.Items.Count==0)events.Items.Add(Text("Server events will appear here.",13,Muted));
            events.ScrollIntoView(events.Items[0]);
        }
        static string Time(long ms)=>DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime().ToString("HH:mm:ss");
    }
    void ShowLimit(){
        bool valid=HostOptions.TryRead(limit.Text,out int value);
        bool unstable=value==0||value>8;
        limitHint.Text=!valid?"Use a whole number, or leave blank for Unlimited.":
            hasSettingsError?"Check your previous settings. Apply to save a new limit.":
            value==1?"Only you can join. Raise the limit to invite friends.":
            unstable?(value==0?"Unlimited. ":"")+"Above 8 players, lag or instability is more likely.":
            "You + "+(value-1)+(value==2?" friend.":" friends.")+" Enter 0 for Unlimited.";
        limitHint.Foreground=!valid||unstable||hasSettingsError?Notice:Muted;
        saveLimit.IsEnabled=limit.IsEnabled&&valid&&(value!=maxPlayers||hasSettingsError);
    }
    void StoreLimit(bool explicitClick){
        if(!HostOptions.TryRead(limit.Text,out int value))throw new IOException("Enter a whole number of players, or 0 for Unlimited.");
        if(hasSettingsError&&!explicitClick)throw new IOException("Review Max players and click Apply to replace the unreadable setting.");
        if(value==maxPlayers&&!hasSettingsError)return;
        int present=info?.Guests??0;
        bool lowering=present>0&&value!=0&&value<=present;
        Files.Write(HostOptions.Settings,new HostOptions(value));maxPlayers=value;hasSettingsError=false;
        ShowLimit();
        if(explicitClick)Note(status,lowering?"Limit set to "+value+". New joins are paused until enough players leave. Everyone connected can keep playing.":value==0?"Unlimited players. Above 8 players, lag or instability is more likely.":
            "Player limit set to "+value+" including you. Changing this limit keeps every saved character.");
    }
    void ManageFriends()=>Try(()=>{
        string? share=publicIp??localIp;
        new FriendsWindow(share,File.Exists(Path.Combine(Dir,"owner.json"))){Owner=this}.ShowDialog();
        ReadPermissions();
    });
    void ReadPermissions(){
        try{
            permissions=PlayerRules.Load(Dir);
            permissionsError=false;
        }catch(Exception e){permissionsError=true;Note(status,e.Message,true);}
        everyone.IsChecked=permissions.AllowEveryone;ShowAccess();
    }
    void ChangeEveryone(){
        var enable=everyone.IsChecked==true;
        try{
            if(enable&&MessageBox.Show(this,"Allow all players to use /admin and F8?\n\nThey can spawn items and change your world and server settings. Individual admin revocations still apply.",
                Brand.Name,MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            permissions=(permissions with {AllowEveryone=enable}).Save(Dir);
            Note(status,enable?"Everyone can enable /admin except players you explicitly revoked.":"Only you and promoted players can use /admin. Other active admin sessions will end.");
        }catch(Exception e){Note(status,e.Message,true);}
        finally{ReadPermissions();}
    }
    void ReadAccess(){
        try{passwordSet=Invite.HasPassword;identityError=false;}
        catch{identityError=true;}
        ShowAccess();
    }
    void ShowAccess(){
        accessState.Text=identityError?"Check saved access":passwordSet?"Password required":"Open to anyone";
        accessState.Foreground=identityError?Error:passwordSet?Green:Notice;
        password.Content=passwordSet?"Change password":"Set password";
        note.Text=identityError?"This Windows user can’t read the host identity. Hosting is disabled to protect the world.":
            permissionsError?"Check the saved player rules before hosting.":
            permissions.AllowEveryone?"Everyone can use /admin and F8 unless you revoke their admin access.":
            "Only you and promoted players can use /admin. Everyone starts in survival mode.";
        note.Foreground=permissions.AllowEveryone||permissionsError||identityError?Notice:Muted;
    }
    void ChangePassword()=>Try(()=>{
        ReadAccess();
        if(identityError)throw new IOException("Could not read the saved host identity.");
        var window=new HostPasswordWindow(passwordSet){Owner=this};
        if(window.ShowDialog()!=true)return;
        ReadAccess();
        if(identityError)throw new IOException("Could not verify the saved access setting.");
        Note(status,passwordSet?"Password saved. Friends enter it in the game’s main menu.":"Password removed. Open access does not change admin permissions.");
    });
    void CapacityStatus(){
        var board=mode=="coop"&&info!=null?Files.Read<JoinBoard>(Path.Combine(Dir,"pending.json")):null;
        if(board==null||board.Server!=info?.Id)return;
        if(board.PolicyError){Note(status,"Host paused guest access. Check the saved player rules.",true);}
        if(passwordSet!=board.Password){passwordSet=board.Password;ShowAccess();}
        if(board.Requested!=board.Capacity){
            limitHint.Text="New joins paused until the group fits your limit of "+board.Requested+".";
            limitHint.Foreground=Notice;
        }
    }
    void CopyIp()=>Try(()=>{
        var data=Files.Read<Invites>(Path.Combine(Dir,"invitations.json"));
        if(data==null||data.Server!=info?.Id)throw new IOException("Start the host first.");
        Clipboard.SetText(data.Share);
        Note(status,(data.PublicIp!=null?"Public IP":"LAN IP")+" copied. Friends choose Add Server in the H1Z1 menu.");
    });
    internal void ExampleHost(bool internet=false){
        OpenHosting();
        passwordSet=internet;identityError=false;SetNetwork(internet?"203.0.113.27":null);password.IsEnabled=false;

        localIp="192.168.1.25";HostGuide(true);
        copy.IsEnabled=play.IsEnabled=true;start.IsEnabled=stop.IsEnabled=restart.IsEnabled=false;
        signal.Text="●  ONLINE";signal.Foreground=Green;counts.Text="112 NPCs     /     36 vehicles     /     2 connected remotely";
        var now=Files.Now;
        string[] lines=["Entered the world","Character sent","Character loaded","Zone login","Entering Z1","Character selection","Server list requested","Login received"];
        PaintServer(new("preview",0,"ready","",3,3,112,36,3,now,false,false,3,now-962000,now-26000,lines.Select((t,i)=>new ServerEvent(now-2000-i*3100,t)).ToArray(),0));
        roster.Text="Harbor   ·   Juniper   ·   Maple";
        Note(status,"Your server is online. Ask everyone to leave the world before stopping or restarting it.");
        if(internet){maxPlayers=0;limit.Text="0";online.Text="3 / ∞";}
    }
    void Run(string command,string? arg=null){
        if(busy||playing)return;
        Try(()=>{
            if(!File.Exists(Files.Node)||!File.Exists(Files.Controller))throw new FileNotFoundException("The project runtime is missing. See INSTALLATION.md.");
            var file=Guid.NewGuid().ToString("N");
            string target=command is "start" or "stop" or "restart"?"coop":Storage;
            job=Path.Combine(Files.State(target),file+".job.json");
            var spec=new ProcessStartInfo(Files.Node){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Files.Root};
            spec.ArgumentList.Add(Files.Controller);spec.ArgumentList.Add(command);
            if(arg!=null)spec.ArgumentList.Add(arg);
            if(target!="solo")spec.ArgumentList.Add("--"+target);
            if(target=="coop"&&command is "start" or "restart") {
                ReadAccess();
                if(identityError)throw new IOException("Could not read this PC’s host login. Hosting stopped.");
                StoreLimit(false);
                if(localIp is not string ip)throw new Exception("Select this PC’s local IPv4 first.");
                spec.ArgumentList.Add("--bind="+ip);
                if(publicIp!=null)spec.ArgumentList.Add("--public-ip="+OutsideAddress.Parse(publicIp));
            }
            spec.ArgumentList.Add("--job="+file);
            controller=Process.Start(spec)??throw new Exception("Could not start the local controller.");
            busy=true;done=false;last="";
            Note(status,"Checking the installation…");Update();
        });
    }
    void Poll(){
        if(controller==null)return;
        var receipt=Files.Read<Receipt>(job);
        if(receipt!=null&&last!=receipt.Text){
            last=receipt.Text;done=receipt.Stage is "error" or "done";Note(status,receipt.Text,receipt.Stage=="error");

        }
        if(!controller.HasExited)return;
        if(!done){
            receipt=Files.Read<Receipt>(job);
            if(receipt?.Stage is "error" or "done")Note(status,receipt.Text,receipt.Stage=="error");
            else Note(status,"Controller ended without a confirmation. Check the logs.",true);
        }
        busy=false;controller.Dispose();controller=null;
    }
    void Restore()=>Try(()=>{
        var ids=Snapshots();
        if(ids.Length==0)return;
        var dialog=new RestoreWindow(profileTitle,ids){Owner=this};
        if(dialog.ShowDialog()==true&&dialog.Choice!=null)Run("restore",dialog.Choice);
    });
}
internal sealed class RestoreWindow:Shell {
    internal string? Choice;
    public RestoreWindow(string title,string[] keys):base(500,470) {
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var list=new ListBox{Height=220};
        foreach(var key in keys)list.Items.Add(LocalDate(key)+"     /     "+key[34..]);
        list.SelectedIndex=0;
        var footer=Across(ButtonOf("Cancel",Close),ButtonOf("Restore selected",()=>{
            if(list.SelectedIndex<0)return;
            Choice=keys[list.SelectedIndex];DialogResult=true;
        },true));
        SetBody(Gap(Stack(Text("Restore "+title.ToLowerInvariant(),22,TextColor,true),
            Gap(Text("This replaces the active world and server settings. The launcher verifies the backup and keeps a copy of the current world first.",14,Muted),9,15),list,Gap(footer,16)),22,14,22,22));
    }
}
