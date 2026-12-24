using System.Runtime.InteropServices;
using System.Windows.Interop;
namespace Survival;
internal static class Native {
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint id);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr SendMessageTimeoutW(IntPtr hwnd,uint msg,IntPtr first,string value,uint flags,uint ms,out IntPtr result);
    [DllImport("user32.dll",SetLastError=true)] internal static extern bool RegisterHotKey(IntPtr window,int id,uint modifiers,uint key);
    [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr window,int id);
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr window);
    internal static bool BelongsTo(IntPtr hwnd,int process) => hwnd!=IntPtr.Zero&&GetWindowThreadProcessId(hwnd,out uint id)!=0&&id==process;
    internal static void Caption(Process game){
        var hwnd=game.MainWindowHandle;
        if(!BelongsTo(hwnd,game.Id))return;
        string old=game.MainWindowTitle;
        if(old.StartsWith("H1Z1 v0.195.4.147586",StringComparison.OrdinalIgnoreCase))
            _=SendMessageTimeoutW(hwnd,0x000C,IntPtr.Zero,"H1Z1",2,150,out _);
    }
}
// A button owned by the game, anchored to the top of its client area.
// It never captures input outside the button or covers a full-screen
// background. The real menu and its art remain the player's own client.
internal sealed class ServerButton:Shell {
    [StructLayout(LayoutKind.Sequential)]
    struct Area { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct Pixel { public int X,Y; }
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd,out Area rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd,ref Pixel point);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    internal IntPtr ParentHandle{get;private set;}
    internal IntPtr Handle{get;private set;}
    internal ServerButton(Action open):base(172,42){
        AsMenu();
        WindowStartupLocation=WindowStartupLocation.Manual;ShowActivated=false;
        ResizeMode=ResizeMode.NoResize;BorderThickness=new(0);
        var b=ButtonOf("SERVERS     F7",open);
        b.Foreground=Gold;b.FontSize=14;b.MinHeight=0;b.Padding=new(7,3,7,3);
        b.ToolTip="Add a server, enter a password or manage saved addresses";
        Content=b;
    }
    internal static (int X,int Y) Position(int x,int y,int width,int buttonWidth,int margin)=>
        (x+Math.Max(0,(width-buttonWidth)/2),y+margin);
    internal void Place(IntPtr game){
        if(game==IntPtr.Zero||IsIconic(game)||!GetClientRect(game,out var area)||area.Right<420||area.Bottom<280){Hide();return;}
        var origin=new Pixel();if(!ClientToScreen(game,ref origin)){Hide();return;}
        if(Handle==IntPtr.Zero){
            var native=new WindowInteropHelper(this){Owner=game};
            ParentHandle=game;Handle=native.EnsureHandle();
        }
        var scale=VisualTreeHelper.GetDpi(this);
        int width=(int)Math.Ceiling(Width*scale.DpiScaleX),height=(int)Math.Ceiling(Height*scale.DpiScaleY);
        var at=Position(origin.X,origin.Y,area.Right,width,(int)Math.Round(10*scale.DpiScaleY));
        // NOZORDER | NOACTIVATE | NOOWNERZORDER. Only move our button.
        if(!SetWindowPos(Handle,IntPtr.Zero,at.X,at.Y,width,height,0x214)){Hide();return;}
        if(!IsVisible)Show();
    }
}
internal sealed class GameSession {
    const int Hotkey=0x5A18,BrowserKey=0x5A17;
    readonly string mode;
    readonly ITools link;
    readonly string logfile;
    SettingsCopy? before;
    Process? game;
    HwndSource? source;
    DispatcherTimer? timer;
    ToolsWindow? tools;
    ServersWindow? browser;
    ServerButton? serverButton;
    bool f7;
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
        // The owning product's real ID only. Limit the context to this child.
        // Steam still runs normally and determines ownership. Do not launch
        // a Steam URL or ask Steam to install the retired public branch.
        spec.Environment["SteamAppId"]="295110";
        spec.Environment["SteamGameId"]="295110";
        return spec;
    }
    public Task<int> Start() {
        Files.NeedSteam();Files.CheckDependencies();
        if(Files.Running("H1Z1")&&!(mode=="lab"&&link.Slot=="second"))throw new Exception("Close the other game before launching.");
        Depot.CheckClient(Files.Work);
        try{before=GraphicsStore.Live.Capture("Before play");}catch(Exception e){Log("Graphics history: "+e.Message);}
        var spec=LaunchSettings(link is NativeSession);
        // A message-only window handles hotkeys while our game is in
        // front. No keyboard hook, game code injection, or client patch.
        source=new HwndSource(new HwndSourceParameters("H1Z1"){ParentWindow=new IntPtr(-3),Width=0,Height=0,WindowStyle=0});
        source.AddHook(Hot);
        try {game=Process.Start(spec)??throw new Exception("Windows did not start the game.");}
        catch{source.Dispose();throw;}
        Log("Process "+game.Id+" started. Just Survive 295110, matching child app and game IDs, "+(link is NativeSession?"native menu.":"lab or direct server."));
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
    void BrowseKey(bool on){
        if(source==null||f7==on)return;
        if(!on){Native.UnregisterHotKey(source.Handle,BrowserKey);f7=false;}
        else f7=Native.RegisterHotKey(source.Handle,BrowserKey,0x4000,0x76);
    }
    void Tick(){
        if(done||game==null)return;
        try{
            if(game.HasExited){
                done=true;timer?.Stop();Key(false);BrowseKey(false);tools?.Close();browser?.Dismiss();serverButton?.Close();source?.Dispose();
                try{Log(GraphicsStore.Diff(before,GraphicsStore.Live.Capture("After exit")));}catch(Exception e){Log("Graphics history: "+e.Message);}
                int code=game.ExitCode;Log("Client closed with exit code "+code+".");game.Dispose();exit.TrySetResult(code);return;
            }
            if(Files.Now>=nextCheck) {
                game.Refresh();
                Native.Caption(game);
                nextCheck=Files.Now+700;
                if(!captionVerified&&game.MainWindowTitle=="H1Z1"){Log("Window title verified.");captionVerified=true;}
            }
            tools?.RefreshAccess();
            bool front=Native.BelongsTo(Native.GetForegroundWindow(),game.Id);
            bool hot=front&&tools==null&&browser==null;
            bool menu=link is NativeSession {AtMenu:true};
            BrowseKey(hot&&menu);
            bool buttonFocused=serverButton!=null&&serverButton.Handle==Native.GetForegroundWindow();
            ShowServerButton(menu&&(hot||buttonFocused)&&browser==null&&tools==null);
            if(!menu&&browser!=null)browser.Dismiss();
            Key(hot&&Permissions.Current(link)!=null);
        }catch(Exception e){Log("Window check: "+e.Message);Key(false);BrowseKey(false);}
    }
    void ShowServerButton(bool show){
        if(!show||game==null){
            if(serverButton?.IsVisible==true)serverButton.Hide();
            return;
        }
        var hwnd=game.MainWindowHandle;
        if(!Native.BelongsTo(hwnd,game.Id))return;
        if(serverButton!=null&&serverButton.ParentHandle!=hwnd)serverButton.Close();
        if(serverButton==null){
            var created=new ServerButton(OpenServers);
            created.Closed+=(_,_)=>{if(serverButton==created)serverButton=null;};
            serverButton=created;
        }
        serverButton.Place(hwnd);
    }
    void OpenServers(){
        if(game==null||done||game.HasExited||tools!=null||browser!=null||link is not NativeSession {AtMenu:true} session)return;
        var front=Native.GetForegroundWindow();
        if(!Native.BelongsTo(front,game.Id)&&front!=serverButton?.Handle)return;
        var hwnd=game.MainWindowHandle;
        if(!Native.BelongsTo(hwnd,game.Id))return;
        Key(false);BrowseKey(false);
        try{
            ShowServerButton(false);
            var panel=new ServersWindow();
            new WindowInteropHelper(panel).Owner=hwnd;
            browser=panel;
            panel.Closed+=(_,_)=>{
                browser=null;
                if(done||game.HasExited)return;
                session.Changed();
                if(Native.BelongsTo(game.MainWindowHandle,game.Id))Native.SetForegroundWindow(game.MainWindowHandle);
            };
            panel.Show();panel.Activate();Log("Main menu server browser opened.");
        }catch(Exception e){browser=null;Log("Servers: "+e.Message);}
    }
    IntPtr Hot(IntPtr hwnd,int message,IntPtr id,IntPtr data,ref bool handled) {
        if(message==0x0312&&id.ToInt32()==BrowserKey){
            handled=true;
            OpenServers();
            return IntPtr.Zero;
        }
        if(message!=0x0312||id.ToInt32()!=Hotkey)return IntPtr.Zero;
        handled=true;
        if(game==null||done||!Native.BelongsTo(Native.GetForegroundWindow(),game.Id)||tools!=null||browser!=null||
           Permissions.Current(link)==null||link.Menu==null)return IntPtr.Zero;
        Key(false);
        try{
            tools=new ToolsWindow(link);
            tools.Closed+=(_,_)=>{
                tools=null;
                if(!done&&!game.HasExited&&Native.BelongsTo(game.MainWindowHandle,game.Id))Native.SetForegroundWindow(game.MainWindowHandle);
            };
            tools.Show();tools.Activate();Log("F8 opened for an administrator.");
        }catch(Exception e){tools=null;Log("F8: "+e.Message);}
        return IntPtr.Zero;
    }
}
