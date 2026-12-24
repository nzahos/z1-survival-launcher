using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows.Interop;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using System.Windows.Automation;

namespace Survival;

// The installed December client supplies its own UI type and artwork.
// Read just the pinned button sheet. Never extract a pack, install fonts,
// change the client, or put any of those files into the distribution.
internal sealed class MenuArt {
    static readonly Lazy<MenuArt> local=new(()=>new MenuArt(Files.Work));
    internal static MenuArt Current=>local.Value;
    internal readonly FontFamily Face,Body;
    internal readonly BitmapSource? Plate;
    internal MenuArt(string client){
        string path=Path.Combine(client,"UI","Resource","Fonts");
        FontFamily Font(string name,string hash){
            try{
                var file=Path.Combine(path,name);
                using var stream=File.OpenRead(file);
                if(stream.Length<250000&&Convert.ToHexString(SHA256.HashData(stream))==hash){
                    var folder=new Uri(Path.GetFullPath(path)+Path.DirectorySeparatorChar);
                    return new FontFamily(folder,"./"+name+"#Roboto");
                }
            }catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException){}
            return new FontFamily("Arial");
        }
        Face=Font("Roboto-Bold.ttf","9287925CAE90AC480804094FF0876832065E2DB116470DA1F524D79ED9C18B70");
        Body=Font("Roboto-Medium.ttf","D0C8F44A774B8490CEEE29889CDABC72381FA35FB621619A78FD28211D90241C");
        try{
            using var stream=File.OpenRead(Path.Combine(client,"Resources","Assets","Assets_245.pack"));
            stream.Position=19626204;
            byte[] sheet=new byte[65664];stream.ReadExactly(sheet);
            if(Convert.ToHexString(SHA256.HashData(sheet))=="28C560D2EE1145C7E2C874EA136699ABDF8CA869EB9DFC390C6D3979EDF15638")
                Plate=DecodePlate(sheet.AsSpan(128));
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
    }
    // This single 256x256 BC3 surface has no mip chain. Decoding in
    // memory avoids depending on an optional Windows DDS codec.
    static BitmapSource DecodePlate(ReadOnlySpan<byte> blocks){
        const int size=256;
        byte[] pixels=new byte[size*size*4];
        Span<int> alpha=stackalloc int[8],rgb=stackalloc int[12];
        for(int y=0;y<size;y+=4)for(int x=0;x<size;x+=4,blocks=blocks[16..]){
            ulong abits=BinaryPrimitives.ReadUInt64LittleEndian(blocks)>>16;
            uint cbits=BinaryPrimitives.ReadUInt32LittleEndian(blocks[12..]);
            alpha[0]=blocks[0];alpha[1]=blocks[1];
            int n=alpha[0]>alpha[1]?7:5;
            alpha[6]=0;alpha[7]=255;
            for(int i=1;i<n;i++)alpha[1+i]=((n-i)*alpha[0]+i*alpha[1]+n/2)/n;
            for(int c=0;c<2;c++){
                int v=BinaryPrimitives.ReadUInt16LittleEndian(blocks[(8+2*c)..]);
                int b=v&31,g=(v>>5)&63,r=v>>11;
                rgb[3*c]=(b<<3)|(b>>2);rgb[3*c+1]=(g<<2)|(g>>4);rgb[3*c+2]=(r<<3)|(r>>2);
            }
            for(int k=0;k<3;k++){
                rgb[6+k]=(2*rgb[k]+rgb[k+3]+1)/3;
                rgb[9+k]=(rgb[k]+2*rgb[k+3]+1)/3;
            }
            for(int i=0;i<16;i++,abits>>=3,cbits>>=2){
                int p=4*((y+i/4)*size+x+i%4),c=3*(int)(cbits&3);
                pixels[p]=(byte)rgb[c];pixels[p+1]=(byte)rgb[c+1];pixels[p+2]=(byte)rgb[c+2];
                pixels[p+3]=(byte)alpha[(int)(abits&7)];
            }
        }
        var image=BitmapSource.Create(size,size,96,96,PixelFormats.Bgra32,null,pixels,size*4);
        image.Freeze();return image;
    }
    internal void Apply(ResourceDictionary resources){
        resources["MainType"]=Face;resources["BodyType"]=Body;
        if(Plate==null)return;
        string[] names=["PlateOver","PlateUp","PlateOff"];
        for(int i=0;i<names.Length;i++){
            var brush=new ImageBrush(Plate){ViewboxUnits=BrushMappingMode.RelativeToBoundingBox,
                Viewbox=new Rect(0,i/3d,1,1/3d),Stretch=Stretch.Fill};
            brush.Freeze();resources[names[i]]=brush;
        }
    }
}

// Scaleform's server selection stage is centered in a 1920 x 1080 frame.
// Keep the two new actions in the clear strip to the left of NameMovie.
// Only this strip is a hit target until a player explicitly opens a dialog.
internal readonly record struct MenuFrame(int X,int Y,int Width,int Height){
    [StructLayout(LayoutKind.Sequential)] struct Area{public int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)] struct Pixel{public int X,Y;}
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd,out Area rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd,ref Pixel point);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    internal static MenuFrame? Read(IntPtr hwnd)=>Bounds(hwnd) is {Width:>=420,Height:>=280} frame?frame:null;
    internal static MenuFrame? Bounds(IntPtr hwnd){
        Pixel p=new();
        if(hwnd==IntPtr.Zero||IsIconic(hwnd)||!GetClientRect(hwnd,out var area)||area.Right<1||area.Bottom<1||
            !ClientToScreen(hwnd,ref p))return null;
        return new(p.X,p.Y,area.Right,area.Bottom);
    }
    internal double StageScale=>Math.Min(Width/1920d,Height/1080d);
    internal MenuFrame Actions(){
        double s=StageScale;
        return new(X+(int)Math.Round(Width/2d-408*s),Y+(int)Math.Round(Height/2d+346*s),
            (int)Math.Round(ServerButton.DesignWidth*s),(int)Math.Round(ServerButton.DesignHeight*s));
    }
}

// A game-owned, borderless surface. The standard launcher and F8 keep
// their own theme. No desktop positioning or screen capture is needed.
internal abstract class ClientMenu:Shell {
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int width,int height,uint flags);
    readonly Grid layer=new();
    readonly Viewbox viewport=new(){Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
    internal readonly MenuArt Art;
    internal readonly double DesignW,DesignH;
    internal IntPtr ParentHandle{get;private set;}
    internal IntPtr Handle{get;private set;}
    MenuFrame? last;
    double lastDpi;
    protected static readonly Brush Ash=Paint("#BFBFBF"),Warning=Paint("#FF8075");
    protected ClientMenu(int width,int height,MenuArt? art=null):base(width,height){
        DesignW=width;DesignH=height;Art=art??MenuArt.Current;
        Title="H1Z1";WindowStyle=WindowStyle.None;ShowInTaskbar=false;
        AllowsTransparency=true;Background=Brushes.Transparent;BorderThickness=new(0);
        ResizeMode=ResizeMode.NoResize;WindowStartupLocation=WindowStartupLocation.Manual;MinWidth=MinHeight=0;
        FontFamily=Art.Face;FontWeight=FontWeights.Bold;FontSize=18;Foreground=Brushes.White;
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Ideal);
        UseLayoutRounding=false;Art.Apply(Resources);
        Resources[typeof(ToolTip)]=FindResource("MenuTip");
        Resources[typeof(ScrollBar)]=FindResource("MenuScroll");
        RenderOptions.SetBitmapScalingMode(viewport,BitmapScalingMode.HighQuality);
        layer.Children.Add(viewport);Content=layer;
    }
    protected void Page(FrameworkElement body,bool dialog=false){
        FrameworkElement page=dialog?new Border{Child=body,Background=(Brush)FindResource("MenuGlass"),
            BorderBrush=Paint("#66666666"),BorderThickness=new(1.5),Padding=new(13,9,13,11)}:body;
        page.Width=DesignW;page.Height=DesignH;
        viewport.Child=page;
    }
    protected void ShowPage(bool on)=>viewport.Visibility=on?Visibility.Visible:Visibility.Hidden;
    internal void Attach(IntPtr owner,MenuFrame frame){
        if(Handle==IntPtr.Zero){
            ParentHandle=owner;
            var native=new WindowInteropHelper(this){Owner=owner};
            Handle=native.EnsureHandle();
        }
        if(!Place(frame))throw new InvalidOperationException("Cannot position the game menu.");
    }
    internal void LayoutForGame(MenuFrame frame,double sx,double sy){
        if(this is ServerButton)return;
        // Block click-through only over the game while the menu is open.
        layer.Background=Paint(this is ServersWindow?"#70000000":"#82000000");
        double scale=Math.Min(Math.Max(.90,frame.StageScale),Math.Min((frame.Width-24)/DesignW,(frame.Height-24)/DesignH));
        viewport.Width=DesignW*scale/sx;viewport.Height=DesignH*scale/sy;
        // The native header starts at (552,214), including the stage's
        // two-pixel vertical offset. Fit exactly over the existing table.
        viewport.Margin=new Thickness(0,this is ServersWindow?6*scale/sy:0,0,0);
        viewport.Stretch=Stretch.Uniform;
    }
    internal bool Place(MenuFrame frame){
        var dpi=VisualTreeHelper.GetDpi(this);
        if(last!=frame||dpi.DpiScaleX!=lastDpi){
            bool buttons=this is ServerButton;
            MenuFrame window=buttons?frame.Actions():frame;
            LayoutForGame(frame,dpi.DpiScaleX,dpi.DpiScaleY);
            // Coordinates come from the client in the same DPI context as
            // SetWindowPos. Never scale the physical origin a second time.
            if(!SetWindowPos(Handle,IntPtr.Zero,window.X,window.Y,window.Width,window.Height,0x214))return false;
            last=frame;lastDpi=dpi.DpiScaleX;
        }
        foreach(var child in OwnedWindows.OfType<ClientMenu>())if(!child.Place(frame))return false;
        return true;
    }
    protected bool Prompt(ClientMenu dialog){
        dialog.Owner=this;
        if(last is MenuFrame frame){
            dialog.Handle=new WindowInteropHelper(dialog).EnsureHandle();
            if(!dialog.Place(frame)){dialog.Close();throw new InvalidOperationException("Cannot position the prompt.");}
        }else dialog.WindowStartupLocation=WindowStartupLocation.CenterOwner;
        return dialog.ShowDialog()==true;
    }
    protected TextBlock Caption(string label,double size=18,bool body=false,Brush? color=null){
        return new TextBlock{Text=label,Foreground=color??Brushes.White,FontSize=size,FontFamily=body?Art.Body:Art.Face,
            FontWeight=body?FontWeights.Medium:FontWeights.Bold,TextWrapping=TextWrapping.NoWrap,
            TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
    }
    protected TextBlock Info(string label,double height=40,double size=14){
        var t=Caption(label,size,true);t.TextWrapping=TextWrapping.Wrap;t.TextAlignment=TextAlignment.Center;t.Height=height;
        return t;
    }
    protected new void Note(TextBlock where,string text,bool error=false){
        where.Foreground=error?Warning:Brushes.White;
        where.Text=text;
        AutomationProperties.SetLiveSetting(where,System.Windows.Automation.AutomationLiveSetting.Polite);
    }
    protected Button CommandButton(string label,Action action,string style="MenuSmall"){
        var b=new Button{Content=label,Style=(Style)FindResource(style)};
        b.Click+=(_,_)=>action();return b;
    }
    protected T Field<T>(T field,string label) where T:Control{
        field.Style=(Style)FindResource("MenuField");
        // Keep the standard paste shortcuts without bringing up a Windows
        // edit menu. The IP address also has its own visible Paste button.
        field.ContextMenu=null;
        AutomationProperties.SetName(field,label);
        return field;
    }
    protected UniformGrid Choices(Button yes,string no="CANCEL"){
        var cancel=CommandButton(no,Close);cancel.IsCancel=true;
        var row=Across(yes,cancel);
        row.Width=264;row.HorizontalAlignment=HorizontalAlignment.Center;
        return row;
    }
}

internal sealed class ServerButton:ClientMenu {
    internal const int DesignWidth=248,DesignHeight=96;
    internal ServerButton(Action<bool> open,MenuArt? art=null):base(DesignWidth,DesignHeight,art){
        ShowActivated=false;
        var add=CommandButton("ADD SERVER",()=>open(true),"MenuLarge");
        var saved=CommandButton("SAVED SERVERS    [F7]",()=>open(false));
        saved.Width=213;
        Page(Stack(add,Gap(saved,2)));
    }
}
