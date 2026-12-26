using System.ComponentModel;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using static Survival.Shell;

namespace Survival;

// All menu pages are ordinary controls. The only native surface is a
// WS_CHILD inside the game client. Stacking a prompt never opens a dialog,
// creates a taskbar button or transfers focus to a second application.
internal abstract class GamePage : UserControl {
    readonly Grid layer=new() {ClipToBounds=true};
    readonly Viewbox viewport=new(){Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Center,
        VerticalAlignment=VerticalAlignment.Center};
    readonly TaskCompletionSource<bool> answer=new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal readonly int DesignW,DesignH;
    internal GameSurface? Host {get;set;}
    internal bool Ended=>answer.Task.IsCompleted;
    internal Task<bool> Completion=>answer.Task;
    internal event EventHandler? Closed;
    internal event CancelEventHandler? Closing;
    internal virtual bool Passive=>false;
    internal virtual bool ReplaceBelow=>true;
    internal virtual MenuFrame Position(MenuFrame frame)=>frame;
    protected GamePage(int width,int height){
        DesignW=width;DesignH=height;
        HorizontalContentAlignment=HorizontalAlignment.Stretch;
        VerticalContentAlignment=VerticalAlignment.Stretch;
        Foreground=TextColor;FontFamily=new FontFamily("Segoe UI");FontSize=14;
        FontWeight=FontWeights.Normal;Background=Brushes.Transparent;BorderThickness=new(0);
        Cursor=Cursors.Arrow;Focusable=true;IsTabStop=false;ClipToBounds=true;
        KeyboardNavigation.SetTabNavigation(this,KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetControlTabNavigation(this,KeyboardNavigationMode.Cycle);
        ToolTipOpening+=(_,e)=>e.Handled=true;
        ContextMenuOpening+=(_,e)=>e.Handled=true;
        RenderOptions.SetBitmapScalingMode(viewport,BitmapScalingMode.HighQuality);
        layer.Children.Add(viewport);Content=layer;
    }
    internal virtual void LayoutForGame(MenuFrame frame,double sx,double sy){
        if(Passive)return;
        bool native=this is ClientMenu;
        layer.Background=this is OpeningLogos or PlayMenu or MultiplayerMenu or SoloMenu or WorldLoading or WorldEditor or SoloReady or SoloBackups?Brushes.Transparent:
            Paint(native?"#82000000":"#88000000");
        double fit=Math.Min((frame.Width-24d)/DesignW,(frame.Height-24d)/DesignH);
        double preferred=native&&DesignW>=1000?frame.StageScale*1.17:frame.StageScale;
        double scale=Math.Min(Math.Max(native ? .90 : .87,preferred),Math.Max(.1,fit));
        viewport.Width=DesignW*scale/sx;viewport.Height=DesignH*scale/sy;
        viewport.Margin=new Thickness(0);
    }
    protected void Underlay(UIElement item)=>layer.Children.Insert(layer.Children.Count-1,item);
    protected void ShowPage(bool on)=>viewport.Visibility=on?Visibility.Visible:Visibility.Hidden;
    protected void Fill(FrameworkElement page){
        page.Width=DesignW;page.Height=DesignH;
        viewport.Child=page;
    }
    protected void SetBody(FrameworkElement body){
        // F8 stays translucent at the edges so the world is always visible.
        var surface=new Border{Child=body,Background=Paint("#F5101012"),BorderBrush=Paint("#7B999597"),
            BorderThickness=new(1),CornerRadius=new(7),ClipToBounds=true};
        Fill(surface);
    }
    protected void Note(TextBlock where,string text,bool error=false){
        where.Foreground=error?Error:Muted;where.Text=text;
    }
    protected Task<bool> Prompt(GamePage panel){
        if(Ended||Host==null||Host.Current!=this)throw new InvalidOperationException("This menu is closed.");
        Host.Push(panel);
        return panel.Completion;
    }
    protected bool DialogResult{set=>Finish(value,false);}
    internal void Close()=>Finish(false,false);
    internal void DismissTree()=>Finish(false,true);
    void Finish(bool result,bool force){
        if(Ended)return;
        if(!force){
            var args=new CancelEventArgs();
            Closing?.Invoke(this,args);if(args.Cancel||Ended)return;
        }
        answer.TrySetResult(result);
        Host?.Pop(this);
        Closed?.Invoke(this,EventArgs.Empty);
    }
    internal void Preview(string file){
        var page=(FrameworkElement)Content;
        var size=new Size(DesignW,DesignH);
        page.Measure(size);page.Arrange(new Rect(size));page.UpdateLayout();
        var target=new RenderTargetBitmap(DesignW,DesignH,96,96,PixelFormats.Pbgra32);
        target.Render(page);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(target));using var output=File.Create(file);png.Save(output);
    }
}

internal sealed class GameSurface : IDisposable {
    const int Child=0x40000000, ClipSiblings=0x04000000, ClipChildren=0x02000000;
    const int Layered=0x00080000;
    const uint NoActivate=0x10,ShowChild=0x40,NoOwnerZOrder=0x200;
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr hwnd,int key);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr GetFocus();
    [DllImport("user32.dll")] static extern IntPtr SetFocus(IntPtr hwnd);
    [DllImport("user32.dll",SetLastError=true)] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
    readonly HwndSource source;
    readonly Grid layer=new(){Background=Brushes.Transparent,ClipToBounds=true};
    readonly List<GamePage> pages=[];
    readonly Dictionary<GamePage,IInputElement> restore=[];
    MenuFrame? last;
    double lastX,lastY;
    bool disposed,closing;
    internal IntPtr ParentHandle {get;}
    internal IntPtr Handle {get;}
    internal GamePage? Root=>pages.FirstOrDefault();
    internal GamePage? Current=>pages.LastOrDefault();
    internal bool Closed=>disposed||source.IsDisposed||!IsWindow(Handle);
    internal bool Embedded=>!Closed&&GetParent(Handle)==ParentHandle&&(GetWindowLongW(Handle,-16)&unchecked((int)0xC0C00000))==Child;
    internal int Depth=>pages.Count;
    internal GameSurface(IntPtr parent,MenuFrame frame,GamePage root){
        if(parent==IntPtr.Zero||!IsWindow(parent))throw new InvalidOperationException("H1Z1 is no longer available.");
        ParentHandle=parent;
        var bounds=root.Position(frame);
        var options=new HwndSourceParameters("Z1 client UI",bounds.Width,bounds.Height){
            ParentWindow=parent,WindowStyle=Child|ClipSiblings|ClipChildren,ExtendedWindowStyle=0,
            PositionX=bounds.X-frame.X,PositionY=bounds.Y-frame.Y,
            UsesPerPixelTransparency=true,AdjustSizingForNonClientArea=false,TreatAsInputRoot=true
        };
        source=new HwndSource(options);Handle=source.Handle;
        try{
            if(!Embedded||(GetWindowLongW(Handle,-20)&Layered)==0)
                throw new InvalidOperationException("The client could not create a transparent embedded control.");
            source.SizeToContent=SizeToContent.Manual;
            source.CompositionTarget.BackgroundColor=Colors.Transparent;
            source.RootVisual=layer;
            source.Disposed+=Destroyed;
            Push(root);
            if(!Place(frame))throw new Win32Exception(Marshal.GetLastWin32Error(),"The client could not size its menu.");
            if(!root.Passive)FocusPanel(root);
        }catch{Dispose();throw;}
    }
    void Destroyed(object? sender,EventArgs args){
        // Windows can release the child first when the game closes or
        // recreates its rendering surface after a display change.
        if(!disposed)Dispose();
    }
    internal bool Place(MenuFrame frame){
        if(!Embedded||Root==null)return false;
        var dpi=VisualTreeHelper.GetDpi(layer);
        if(last==frame&&dpi.DpiScaleX==lastX&&dpi.DpiScaleY==lastY)return true;
        MenuFrame area=Root.Position(frame);
        if(!SetWindowPos(Handle,IntPtr.Zero,area.X-frame.X,area.Y-frame.Y,area.Width,area.Height,NoActivate|ShowChild|NoOwnerZOrder))return false;
        last=frame;lastX=dpi.DpiScaleX;lastY=dpi.DpiScaleY;
        foreach(var page in pages)page.LayoutForGame(frame,lastX,lastY);
        return true;
    }
    void FocusPanel(GamePage page){
        if(closing||Closed||page.Passive||Current!=page||GetForegroundWindow()!=ParentHandle)return;
        if(GetFocus()!=Handle)SetFocus(Handle);
        if(restore.Remove(page,out var remembered)&&remembered is UIElement el&&el.IsVisible&&el.IsEnabled) {
            if(el.Focus())return;
        }
        if(!page.IsKeyboardFocusWithin)page.Focus();
    }
    internal void Push(GamePage panel){
        if(closing||Closed||panel.Host!=null||panel.Ended)throw new InvalidOperationException("Cannot open this panel.");
        if(Current is GamePage previous){
            if(previous.IsKeyboardFocusWithin&&Keyboard.FocusedElement is {} active)restore[previous]=active;
            previous.IsEnabled=false;
            if(panel.ReplaceBelow)previous.Visibility=Visibility.Hidden;
        }
        pages.Add(panel);panel.Host=this;
        if(last is MenuFrame frame)panel.LayoutForGame(frame,lastX,lastY);
        layer.Children.Add(panel);
        if(last!=null)FocusPanel(panel);
    }
    internal void Pop(GamePage panel){
        int index=pages.IndexOf(panel);
        if(index<0)return;
        bool nested=closing;closing=true;
        try{
            while(pages.Count>index+1)pages[^1].DismissTree();
            restore.Remove(panel);pages.RemoveAt(index);layer.Children.Remove(panel);panel.Host=null;
        }finally{closing=nested;}
        if(closing)return;
        if(Current is GamePage next){
            next.Visibility=Visibility.Visible;next.IsEnabled=true;
            FocusPanel(next);
        }else Dispose();
    }
    public void Dispose(){
        if(disposed)return;
        disposed=closing=true;
        bool returnInput=GetForegroundWindow()==ParentHandle&&GetFocus()==Handle;
        while(Current is GamePage p)p.DismissTree();
        restore.Clear();
        if(returnInput&&IsWindow(ParentHandle))SetFocus(ParentHandle);
        source.Disposed-=Destroyed;
        if(!source.IsDisposed){source.RootVisual=null;source.Dispose();}
    }
}

// Direct3D exclusive fullscreen hides normal child controls. Only change
// the working display mode for this play session. Never rewrite unrelated
// keys or discard settings written by the game while it was running.
internal sealed class SessionDisplay(string path,string history):IDisposable {
    const string Borderless="WindowedFullscreen";
    string? previous;
    internal bool Applied=>previous!=null;
    public void Begin(){
        if(Applied)return;
        previous=Change("Fullscreen",Borderless);
    }
    public void Dispose(){
        if(previous==null)return;
        Change(Borderless,previous);
        previous=null;
    }
    string? Change(string from,string to){
        if(!File.Exists(path))return null;
        var file=new FileInfo(path);
        if((file.Attributes&FileAttributes.ReparsePoint)!=0||file.Length>1_048_576)return null;
        var original=File.ReadAllBytes(path);
        var ini=Encoding.Latin1.GetString(original);
        var lines=Regex.Matches(ini,@"[^\r\n]+");
        Group? mode=null;bool display=false;
        foreach(Match line in lines){
            string value=line.Value;
            if(line.Index==0&&value.StartsWith("\u00ef\u00bb\u00bf",StringComparison.Ordinal))value=value[3..];
            if(value.TrimStart().StartsWith('[')){
                display=Regex.IsMatch(value,@"^\s*\[Display\]\s*(?:[;#].*)?$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
                continue;
            }
            if(!display||!Regex.IsMatch(value,@"^\s*Mode\s*=",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))continue;
            var key=Regex.Match(value,@"^\s*Mode\s*=\s*([A-Za-z]+)\s*(?:[;#].*)?$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            if(!key.Success||mode!=null)return null;
            mode=key.Groups[1];
            if(!mode.Value.Equals(from,StringComparison.OrdinalIgnoreCase))return null;
            ini=ini.Remove(line.Index+mode.Index,mode.Length).Insert(line.Index+mode.Index,to);
        }
        if(mode==null)return null;
        Directory.CreateDirectory(history);
        string id=Guid.NewGuid().ToString("N"),tmp=path+"."+id+".tmp";
        try{
            File.WriteAllBytes(tmp,Encoding.Latin1.GetBytes(ini));
            if(!File.ReadAllBytes(path).SequenceEqual(original))throw new IOException("Display settings changed during launch or exit.");
            File.Replace(tmp,path,Path.Combine(history,"display-"+id+".ini.bak"));
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
        return mode.Value;
    }
}

// The title page has distinct routes for local saves and network servers.
internal sealed class PlayFlow(WorldService worlds,Func<MultiplayerMenu.Row,Task> select,Action changed,Action quit,Action? opened=null){
    internal bool AtHome{get;private set;}=true;
    bool? openBrowser;
    SavedWorld? confirmation;
    string? server;
    string population="";
    // The original Join button can finish a solo entry as well as a
    // multiplayer one. Keep the chosen slot through that last request.
    internal WorldLoading Loading(string? pending,string survivor){
        if(pending!=null)return new(pending,survivor);
        if(confirmation!=null)return new(confirmation.Name,confirmation.Survivor);
        return new(server??"JOINING GAME","",multiplayer:true);
    }
    internal GamePage Next(){
        if(!AtHome)return confirmation!=null?new SoloReady(confirmation,()=>ShowHome(null)):new MenuNavigation(ChooseBrowser,home:()=>ShowHome(null),server:server,population:population);
        PlayMenu? page=null;
        page=new PlayMenu(()=>Solo(page!),()=>Servers(page!,false),quit:quit);
        page.Closing+=(_,_)=>AtHome=false;
        return page;
    }
    // Recreating the renderer retains the selected navigation mode.
    internal void Opening(GameSurface surface){
        if(surface.Root is not PlayMenu page)return;
        if(openBrowser is bool add){openBrowser=null;Servers(page,add);}
    }
    internal event Action? Navigate;
    void ShowHome(bool? add){
        AtHome=true;openBrowser=add;confirmation=null;server=null;population="";
        Navigate?.Invoke();
    }
    void ChooseBrowser(bool add)=>ShowHome(add);
    void Solo(PlayMenu page){
        if(page.Ended||page.Host?.Current!=page)return;
        var list=new SoloMenu(worlds,page.Art);
        list.Closed+=(_,_)=>{
            if(page.Ended||list.Confirmation==null)return;
            confirmation=list.Confirmation;page.Close();
        };
        page.Host.Push(list);
        _=list.Open();
    }
    void Servers(PlayMenu page,bool add){
        if(page.Ended||page.Host?.Current!=page)return;
        bool chosen=false;
        var list=new MultiplayerMenu(add,page.Art,async row=>{
            await select(row);
            if(page.Ended)return;
            server=row.Name;population=row.Count;
            chosen=true;
        });
        list.Closed+=(_,_)=>{
            if(page.Ended)return;
            if(chosen)page.Close();
            else if(list.DirectoryChanged)changed();
        };
        page.Host.Push(list);
        opened?.Invoke();
    }
}
