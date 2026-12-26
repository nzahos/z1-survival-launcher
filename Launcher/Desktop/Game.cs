using System.Runtime.InteropServices;
using System.Windows.Interop;
namespace Survival;
internal static class Native {
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint id);
    [DllImport("user32.dll",SetLastError=true)] internal static extern bool RegisterHotKey(IntPtr window,int id,uint modifiers,uint key);
    [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr window,int id);
    internal static bool BelongsTo(IntPtr hwnd,int process) => hwnd!=IntPtr.Zero&&GetWindowThreadProcessId(hwnd,out uint id)!=0&&id==process;
}
internal sealed class GameSession {
    const int Hotkey=0x5A18;
    readonly string mode;
    readonly ITools link;
    readonly GameBadge badge=new();
    bool iconVerified,openingShown;
    readonly string logfile;
    SettingsCopy? before;
    Process? game;
    HwndSource? source;
    DispatcherTimer? timer;
    GameSurface? surface;
    PlayFlow? flow;
    SessionDisplay? display;
    long retryAt;
    bool keyActive,done,captionVerified,failedHotkey;
    long nextCheck;
    readonly TaskCompletionSource<int> exit=new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal GameSession(string profile,ITools access) {
        mode=profile;link=access;
        var logs=Path.Combine(Files.Base(mode),"Logs");
        Directory.CreateDirectory(logs);
        logfile=Path.Combine(logs,"game-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+access.Slot+"-"+Environment.ProcessId+".log");
    }
    void Log(string text){
        try{File.AppendAllText(logfile,DateTime.UtcNow.ToString("o")+" "+text+Environment.NewLine);}catch(IOException){}
    }
    internal static ProcessStartInfo LaunchSettings(bool useMenu) {
        var spec=new ProcessStartInfo {
            FileName=Path.Combine(Files.Work,"H1Z1.exe"),WorkingDirectory=Files.Work,
            Arguments="sessionid={\"sessionId\":\"0\",\"gameVersion\":2} server=127.0.0.1:"+(useMenu?"1125":"1115"),
            UseShellExecute=false,WindowStyle=ProcessWindowStyle.Normal
        };
        // Setup owns platform sign-in. Launch the verified game directly,
        // inherit the normal Windows environment and let the original client
        // manage any platform requirements of its own.
        return spec;
    }
    public Task<int> Start() {
        Files.CheckDependencies();
        if(Files.Running("H1Z1")&&!(mode=="lab"&&link.Slot=="second"))throw new Exception("Close the other game before launching.");
        Depot.CheckClient(Files.Work);
        // Acquire the local menu sheet before the client opens its packs.
        if(link is NativeSession&&MenuArt.Current.Plate==null)
            Log("Using the plain menu buttons. Could not read the December UI sheet.");
        try{before=GraphicsStore.Live.Capture("Before play");}catch(Exception e){Log("Graphics history: "+e.Message);}
        var spec=LaunchSettings(link is NativeSession);
        if(link is NativeSession session){
            flow=new PlayFlow(session.Worlds,row=>row.Local?session.ChooseHost():session.ChooseSaved(row.Data,row.Info),
                session.Changed,Quit,()=>Log("Multiplayer page embedded."));
            flow.Navigate+=Navigate;
        }
        // A message-only window handles hotkeys while our game is in
        // front. No keyboard hook, game code injection, or client patch.
        source=new HwndSource(new HwndSourceParameters("H1Z1"){ParentWindow=new IntPtr(-3),Width=0,Height=0,WindowStyle=0});
        source.AddHook(Hot);
        try{
            if(flow!=null){
                display=new SessionDisplay(Path.Combine(Files.Work,"UserOptions.ini"),Path.Combine(Files.State("solo"),"Graphics"));
                display.Begin();
                if(display.Applied)Log("Using borderless fullscreen for the embedded menu.");
            }
            game=Process.Start(spec)??throw new Exception("Windows did not start the game.");
        }catch{source.Dispose();RestoreDisplay();throw;}
        Log("Process "+game.Id+" started. Just Survive 295110, direct launch, "+(link is NativeSession?"native menu.":"lab or direct server."));
        try{Files.Write(Path.Combine(Files.State(mode),"game-"+link.Slot+".json"),new {pid=game.Id,monitor=Environment.ProcessId,began=Files.Now});}catch(Exception ex){Log(ex.Message);}
        timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(130)};
        timer.Tick+=(_,_)=>Tick();timer.Start();
        return exit.Task;
    }
    void Key(bool on){
        if(keyActive==on||source==null)return;
        if(!on){Native.UnregisterHotKey(source.Handle,Hotkey);keyActive=false;}
        else {
            keyActive=Native.RegisterHotKey(source.Handle,Hotkey,0x4000,0x77);
            if(!keyActive&&!failedHotkey){Log("F8 in use by another application.");failedHotkey=true;}
        }
    }
    void RestoreDisplay(){
        try{display?.Dispose();}catch(Exception e){Log("Restore display mode: "+e.Message);}
    }
    void Quit(){
        try{
            if(!done&&game!=null&&!game.HasExited&&Native.BelongsTo(game.MainWindowHandle,game.Id)&&game.CloseMainWindow())
                surface?.Root?.Close();
        }catch(Exception ex){Log("Close game: "+ex.Message);}
    }
    void Navigate(){
        if(done||game==null||link is not NativeSession {AtMenu:true})return;
        // Do not pull a full page into the small survivor-screen button.
        // Finish this input event, then lay it out across the client.
        var dock=surface;
        source?.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(()=>{
            if(surface!=dock||dock?.Root is not (MenuNavigation or SoloReady))return;
            Drop();Tick();
        }));
    }
    void Drop(){
        var old=surface;surface=null;
        try{old?.Dispose();}catch(Exception ex){Log("Release menu: "+ex.Message);}
    }
    void Finish(){
        done=true;timer?.Stop();Key(false);Drop();source?.Dispose();
        RestoreDisplay();
        try{Log(GraphicsStore.Diff(before,GraphicsStore.Live.Capture("After exit")));}catch(Exception e){Log("Graphics history: "+e.Message);}
        int code=game!.ExitCode;badge.Dispose();Log("Client closed with exit code "+code+".");game.Dispose();exit.TrySetResult(code);
    }
    void Tick(){
        if(done||game==null)return;
        try{
            if(game.HasExited){Finish();return;}
            if(Files.Now>=nextCheck) {
                game.Refresh();
                try{
                    if(badge.Apply(game.MainWindowHandle,game.Id)&&!iconVerified){
                        Log("Game window icons verified.");iconVerified=true;
                    }
                }catch(Exception e) when(e is IOException or InvalidDataException or ArgumentException){
                    if(!iconVerified){Log("Game icon unavailable: "+e.Message);iconVerified=true;}
                }
                if(surface?.Current is MenuNavigation dock&&link is NativeSession {AtMenu:true} chosen&&chosen.Population() is string count)
                    dock.Population(count);
                nextCheck=Files.Now+700;
                if(!captionVerified&&game.MainWindowTitle=="H1Z1"){Log("Window title verified.");captionVerified=true;}
            }
            var parent=game.MainWindowHandle;
            var front=Native.GetForegroundWindow();
            bool active=Native.BelongsTo(parent,game.Id)&&(front==parent||front==surface?.Handle);
            var session=link as NativeSession;
            bool opening=session?.OpeningServer==true;
            bool menu=session?.AtMenu==true||opening;
            bool startPage=opening||session?.PendingWorld!=null;
            if(surface?.Root is AdminTools tools)tools.RefreshAccess();
            if(surface?.Current is OpeningLogos logos)logos.SetActive(active);
            if(surface!=null&&(surface.Closed||surface.ParentHandle!=parent||menu!=(surface.Root is ClientMenu)))Drop();
            if(surface!=null&&menu&&(surface.Current is WorldLoading)!=startPage&&
               (opening||surface.Root is WorldLoading||startPage))Drop();
            Key(active&&!menu&&surface==null&&Permissions.Current(link)!=null&&link.Menu!=null);
            if(!active||Files.Now<retryAt||MenuFrame.Read(parent) is not MenuFrame frame)return;
            if(surface!=null&&!surface.Place(frame))Drop();
            if(menu&&surface==null&&flow!=null){
                GamePage page=startPage?flow.Loading(session!.PendingWorld,session.PendingSurvivor):flow.Next();
                surface=new GameSurface(parent,frame,page);
                flow.Opening(surface);
                if(!openingShown&&page is PlayMenu home&&surface.Current==home){
                    openingShown=true;
                    if(home.Art.Logo!=null){
                        var intro=new OpeningLogos(home.Art);
                        intro.Closed+=(_,_)=>Log("Opening logos finished.");
                        surface.Push(intro);Log("Opening logos visible. Left-click to skip.");
                    }
                }
                Log((page switch{PlayMenu=>"Play menu",WorldLoading=>"Loading screen",SoloReady=>"Solo confirmation",_=>"Survivor navigation"})+" embedded. "+frame.Width+"x"+frame.Height+".");
            }
            if(opening&&surface?.Current is WorldLoading wait)wait.Step(session!.ServerStage);
        }catch(Exception e){
            Key(false);Drop();
            if(Files.Now>=retryAt){Log("Window check: "+e.Message);retryAt=Files.Now+1800;}
        }
    }
    IntPtr Hot(IntPtr hwnd,int message,IntPtr id,IntPtr data,ref bool handled) {
        if(message!=0x0312||id.ToInt32()!=Hotkey)return IntPtr.Zero;
        handled=true;
        if(!keyActive||game==null||done||surface!=null||link is NativeSession {AtMenu:true})return IntPtr.Zero;
        try{
            var parent=game.MainWindowHandle;
            if(!Native.BelongsTo(parent,game.Id)||Native.GetForegroundWindow()!=parent||
               Permissions.Current(link)==null||link.Menu==null||MenuFrame.Read(parent) is not MenuFrame frame)return IntPtr.Zero;
            Key(false);
            surface=new GameSurface(parent,frame,new AdminTools(link));
            Log("F8 opened for an administrator.");
        }catch(Exception e){Drop();Log("F8: "+e.Message);}
        return IntPtr.Zero;
    }
}
