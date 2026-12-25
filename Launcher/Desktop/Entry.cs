using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
namespace Survival;
internal static class Entry {
    [STAThread]
    public static int Main(string[] args) {
        string mode=args.FirstOrDefault()??"";
        bool service=mode is not ("" or "--play" or "--setup");
        try{
            if(mode is "--certificate" or "--identity"){Invite.IssueCertificate(mode=="--identity");return 0;}
            if(mode is "--probe" or "--pair-test" or "--info-test")
                GuestEndpoint.UseLoopbackFixture(args.Contains("--forwarded"));
            if(mode=="--probe")return Probe().GetAwaiter().GetResult();
            if(mode is "--pair-test" or "--info-test")return TestDiscovery(mode=="--pair-test").GetAwaiter().GetResult();
            if(mode=="--update-test"&&Files.IsHost){UpdateInstall.Check();return 0;}
            if(mode=="--rehearse-update"&&!Files.IsHost){UpdateInstall.Rehearse();return 0;}
            if(mode=="--verify-latest"){
                string target=Path.Combine(Files.Root,"State","AppTests","Releases");
                var proof=Z1Delivery.Release.VerifyLatest(target).GetAwaiter().GetResult();
                using var output=Console.OpenStandardOutput();
                output.Write(Encoding.UTF8.GetBytes(proof));
                return 0;
            }
            if(mode=="--verify"){Files.CheckDependencies();Depot.CheckClient(Files.Work,true);return 0;}
            if(mode=="--component-test"&&Files.IsHost){ComponentChecks.Run();return 0;}
            if(mode=="--guide"){using var stream=Console.OpenStandardOutput();stream.Write(Encoding.UTF8.GetBytes(Guide.Text));return 0;}
            if(mode=="--package-test"){ComponentChecks.Package();return 0;}
            if(mode=="--test-catalog"&&Files.IsHost){SetupChecks.CheckLocalCatalog();return 0;}
            if(mode=="--test-server"&&Files.IsHost){
                var target=Path.Combine(Files.Root,"State","AppTests","server-"+Guid.NewGuid().ToString("N"));
                SetupFlow.Install(new InstallChoice(target,ServerOnly:true),new Progress<(double,string)>(),
                    new Progress<byte[]?>(),CancellationToken.None,null,null).GetAwaiter().GetResult();
                if(!SetupFlow.HostOnly(target))throw new IOException("Missing standalone server.");
                return 0;
            }
            if(mode=="--test-install"&&Files.IsHost){
                string destination=Path.Combine(Files.Root,"State","AppTests","install-"+Guid.NewGuid().ToString("N"));
                // Full local installation through the normal coordinator. This check
                // cannot authenticate, show a prompt or install system components.
                SetupFlow.Install(new InstallChoice(destination,Path.Combine(Files.Root,"Client","Original")),
                    new Progress<(double,string)>(),new Progress<byte[]?>(),CancellationToken.None,null,null).GetAwaiter().GetResult();
                return 0;
            }
            if(mode=="--shortcut"&&Files.IsHost) {
                LauncherShortcut.Install(Files.Exe);
                return 0;
            }
            if(service&&mode is not ("--render-test" or "--launch" or "--apply-update"))throw new InvalidOperationException("Unavailable command.");
            var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
            app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("Skin.xaml",UriKind.Relative)});
            if(mode=="--render-test"&&Files.IsHost){Preview();return 0;}
            if(mode=="--launch"&&Files.IsHost&&args.Length==4){
                string profile=args[1],slot=args[2];
                if(profile is not ("solo" or "coop" or "lab")||!(slot=="host"||slot=="second"&&profile=="lab"))throw new InvalidOperationException();
                var status=Files.Read<HostState>(Path.Combine(Files.State(profile),"status.json"));
                if(status?.Id!=args[3]||status.State!="ready"||Files.Now-status.Updated>12000||status.SaveFailed)throw new Exception("Server not ready.");
                using var host=Process.GetProcessById(status.Pid);
                if(host.HasExited||host.ProcessName!="node")throw new Exception("The local server stopped.");
                app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
                var client=new GameSession(profile,new LocalTools(profile,slot,status.Id));
                var result=client.Start();
                result.ContinueWith(t=>app.Dispatcher.BeginInvoke(()=>app.Shutdown(t.IsCompletedSuccessfully?t.Result:1)),TaskScheduler.Default);
                return app.Run();
            }
            if(mode=="--apply-update"&&args.Length==3&&int.TryParse(args[2],out int pid)&&pid>0){
                return app.Run(new FinishUpdate(args[1],pid));
            }
            if(service)throw new InvalidOperationException("Unavailable command in this installation.");
            if(!Files.IsHost||mode=="--setup")return app.Run(new InstallWindow());
            // --play survives only as a compatibility alias for old links.
            using var instance=LauncherInstance.Acquire(Files.Exe);
            if(instance==null)return 0;
            using var session=UpdateInstall.Session(Files.Root);
            var window=new Dashboard();
            if(LauncherShortcut.Migrate() is string warning)window.ShortcutNotice(warning);
            window.Loaded+=(_,_)=>instance.Listen(()=>{
                if(window.Dispatcher.HasShutdownStarted)return;
                _=window.Dispatcher.InvokeAsync(()=>{
                    if(!window.IsVisible)return;
                    if(window.WindowState==WindowState.Minimized)window.WindowState=WindowState.Normal;
                    var front=window.OwnedWindows.OfType<Window>().LastOrDefault(w=>w.IsVisible)??window;
                    front.Activate();
                });
            });
            return app.Run(window);
        }catch(Exception ex){
            try{
                if(service){using var err=Console.OpenStandardError();err.Write(Encoding.UTF8.GetBytes(ex.ToString()));}
                else MessageBox.Show(ex.Message,Brand.Name,MessageBoxButton.OK,MessageBoxImage.Error);
            }catch{}
            return 1;
        }
    }
    static async Task<int> TestDiscovery(bool pair) {
        if(!Console.IsInputRedirected||!Console.IsOutputRedirected)return 1;
        using var output=new StreamWriter(Console.OpenStandardOutput()){AutoFlush=true};
        var row=Book.New("Loopback test",GuestEndpoint.Fixture!);
        var info=await Discovery.Query(row);
        if(!pair){await output.WriteLineAsync($"{info.Total}/{info.Capacity}/{info.Available}");return 0;}
        if(!info.Fresh||info.Password)return 5;
        var key=await Discovery.Access(row,info,null,CancellationToken.None);
        var book=new Book(Path.Combine(Files.Root,"State","AppTests",Guid.NewGuid().ToString("N")+".json"));
        var linked=row.Paired(key);
        book.Save(linked);
        if(book.List().Single().Access()!=key)return 2;
        var renamed=Book.New("Named host",row.Address+":31117",linked);
        book.Save(renamed,linked);
        var verified=await Discovery.Query(book.List().Single());
        if(!verified.Paired||verified.Pin!=info.Pin||book.List().Single().Access()!=key)return 3;
        book.Remove(renamed);if(book.List().Count!=0)return 4;
        await output.WriteLineAsync(key.Slot);
        return 0;
    }
    static async Task<int> Probe() {
        if(!Console.IsInputRedirected||!Console.IsOutputRedirected)return 1;
        using var input=new StreamReader(Console.OpenStandardInput());
        using var output=new StreamWriter(Console.OpenStandardOutput()){AutoFlush=true};
        var invite=Invite.Parse((await input.ReadLineAsync())!);
        if(invite.Address!=GuestEndpoint.Fixture)throw new InvalidOperationException("Loopback test only.");
        using var link=new Link();
        await link.Start(invite,true);
        await output.WriteLineAsync(link.Port(1)+" "+link.Port(2));
        using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(12));
        while(await input.ReadLineAsync(deadline.Token) is string op&&op!="done"){
            if(op=="access"){
                var p=link.Roster?.Players.FirstOrDefault(p=>p.Slot==link.Slot&&p.InWorld);
                await output.WriteLineAsync(p==null?"loading":$"{(Permissions.Current(link)!=null?1:0)} {link.Menu?.Rows.Length??0}");
            }else if(op=="preview"){
                var p=Permissions.Current(link);
                if(p==null||link.Menu is not MenuData menu){await output.WriteLineAsync("denied");continue;}
                var result=await link.Send(new Request(menu.Server,Guid.NewGuid().ToString("N"),p.Id,"lighting-afternoon",1,false,null));
                await output.WriteLineAsync(result.Ok?"preview":"denied");
            }else return 1;
        }
        if(!link.Connected)throw new IOException(link.Error??"Probe disconnected.");
        return link.Connected?0:1;
    }
    sealed class Sim(MenuData data):ITools {
        public string Slot=>"host";
        public Roster Roster=>new(data.Server,Files.Now,[new("host","Harbor","player",true,true,[10,41,700])]);
        public MenuData Menu=>data;
        public Task<Reply> Send(Request request)=>throw new InvalidOperationException();
    }
    static void Preview(){
        var files=Path.Combine(Files.Root,"State","Build");
        Directory.CreateDirectory(files);
        new Dashboard().CheckNavigation(files);
        var host=new Dashboard();host.ExampleHost();host.Preview(Path.Combine(files,"host.png"));
        var forwarded=new Dashboard();forwarded.ExampleHost(true);forwarded.Preview(Path.Combine(files,"internet.png"));
        new HostPasswordWindow(false).Preview(Path.Combine(files,"set-password.png"));
        new HostPasswordWindow(true).Preview(Path.Combine(files,"change-password.png"));
        new ServerPassword(new Bookmark("Pleasant Valley","192.168.1.21"),CancellationToken.None,
            (_,_)=>Task.CompletedTask).Preview(Path.Combine(files,"password.png"));
        new PlayMenu(()=>{},()=>{}).Preview(Path.Combine(files,"play-menu.png"));
        new MenuNavigation(_=>{}).Preview(Path.Combine(files,"server-button.png"));
        var players=new FriendsWindow("192.168.1.25",true,true);
        players.Preview(Path.Combine(files,"friends.png"));
        players.PreviewBanned(Path.Combine(files,"players-banned.png"));
        new NetworkWindow("192.168.1.25",null).Preview(Path.Combine(files,"network-lan.png"));
        new NetworkWindow("192.168.1.25","203.0.113.27").Preview(Path.Combine(files,"network.png"));
        new RestoreWindow("Solo world",["2020-01-01T10-30-00-000Z-12345678-shutdown"]).Preview(Path.Combine(files,"restore.png"));
        new UpgradeWindow("1.6.0").Preview(Path.Combine(files,"updates.png"));
        new InstallWindow().PreviewSetup(Path.Combine(files,"setup.png"));
        new MultiplayerMenu().Preview(Path.Combine(files,"empty-servers.png"));
        var directory=new MultiplayerMenu();directory.Example();directory.Preview(Path.Combine(files,"servers.png"));
        new ServerDetails().Preview(Path.Combine(files,"edit.png"));
        new GraphicsWindow().Preview(Path.Combine(files,"graphics.png"));
        var data=Files.Read<MenuData>(Path.Combine(Files.State("lab"),"menu.json"))!;
        new AdminTools(new Sim(data)).Preview(Path.Combine(files,"tools.png"));
        var fixture=Files.Read<SettingsData>(Path.Combine(Files.State("lab"),"settings.json"));
        if(fixture!=null)new AdminSettings(new Sim(data),"player",data.Server,fixture).Examples(files);
    }
}
