using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows.Input;
using static Survival.Shell;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using System.Windows.Automation;

namespace Survival;

// The installed December client supplies its own UI type and artwork.
// The local character-selection backdrop and button plate are read in
// memory, never exported, installed as fonts or included in a release.
internal sealed class MenuArt {
    static readonly Lazy<MenuArt> local=new(()=>new MenuArt(Files.Work));
    internal static MenuArt Current=>local.Value;
    internal readonly FontFamily Face,Body;
    internal readonly BitmapSource? Plate,Forest;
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
        try{Forest=Backdrop(client);}catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException){}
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
    static BitmapSource Backdrop(string client){
        using var data=File.OpenRead(Path.Combine(client,"Resources","Assets","Assets_217.pack"));
        data.Position=20213753;
        var block=new byte[1152128];data.ReadExactly(block);
        if(Convert.ToHexString(SHA256.HashData(block))!="DBC7939CD2CD88D3B32B47CD85860511C30535A2CF7DA7474898ACC8A81BFDD4")
            throw new InvalidDataException("Unknown background layout.");
        // Only the original, verified 1920 x 1200 BC1 surface is accepted.
        const int w=1920,h=1200;
        byte[] pixels=new byte[w*h*4];
        var bytes=block.AsSpan(128);
        Span<int> colors=stackalloc int[12];
        for(int y=0;y<h;y+=4)for(int x=0;x<w;x+=4,bytes=bytes[8..]){
            int c0=BinaryPrimitives.ReadUInt16LittleEndian(bytes),c1=BinaryPrimitives.ReadUInt16LittleEndian(bytes[2..]);
            uint selectors=BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]);
            for(int j=0;j<2;j++){
                int value=j==0?c0:c1;
                colors[j*3]=(value&31)*255/31;
                colors[j*3+1]=(value>>5&63)*255/63;
                colors[j*3+2]=(value>>11)*255/31;
            }
            for(int j=0;j<3;j++){
                int a=colors[j],b=colors[3+j];
                colors[6+j]=c0>c1?(a*2+b+1)/3:(a+b)/2;
                colors[9+j]=c0>c1?(a+2*b+1)/3:0;
            }
            for(int i=0;i<16;i++,selectors>>=2){
                int dest=4*((y+i/4)*w+x+i%4),start=3*(int)(selectors&3);
                for(int j=0;j<3;j++)pixels[dest+j]=(byte)colors[start+j];
                pixels[dest+3]=255;
            }
        }
        var image=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,pixels,w*4);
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
// Keep the navigation controls in the clear strip to the left of NameMovie.
// Only this strip is a hit target while the original survivor list is visible.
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
            (int)Math.Round(MenuNavigation.DesignWidth*s),(int)Math.Round(MenuNavigation.DesignHeight*s));
    }
}

// Client controls use the player's installed menu artwork and type.
internal abstract class ClientMenu:GamePage {
    internal readonly MenuArt Art;
    protected static readonly Brush Ash=Paint("#BFBFBF"),Warning=Paint("#FF8075");
    protected ClientMenu(int width,int height,MenuArt? art=null):base(width,height){
        Art=art??MenuArt.Current;
        FontFamily=Art.Face;FontWeight=FontWeights.Bold;FontSize=18;Foreground=Brushes.White;
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Ideal);
        UseLayoutRounding=false;Art.Apply(Resources);
        Resources[typeof(ScrollBar)]=FindResource("MenuScroll");
        KeyDown+=(_,e)=>{if(e.Key==Key.Escape&&!Ended){e.Handled=true;Close();}};
    }
    protected void Page(FrameworkElement body)=>Fill(body);
    protected void Fields(FrameworkElement body){
        Fill(new Border{Background=Paint("#222222"),BorderBrush=Paint("#505050"),BorderThickness=new(0,1,0,0),
            Child=body,Padding=new(18,10,18,10)});
    }
    protected void GameBackground(){
        var background=new Grid{Background=Brushes.Black,IsHitTestVisible=false};
        if(Art.Forest!=null)background.Children.Add(new Image{
            Source=Art.Forest,Stretch=Stretch.UniformToFill,
            HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch});
        else background.Background=Paint("#17191A");
        Underlay(background);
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
        yes.Style=(Style)FindResource("MenuAction");
        var cancel=CommandButton(no,Close);cancel.IsCancel=true;cancel.Height=32;cancel.FontSize=14;
        var row=Across(yes,cancel);
        row.Width=316;row.HorizontalAlignment=HorizontalAlignment.Center;
        return row;
    }
}

// This page appears only when the retail login service has reached the
// character menu. It never creates a survivor or submits a Join request.
internal sealed class PlayMenu:ClientMenu {
    readonly Button solo,online,exit;
    readonly TextBlock feedback;
    internal PlayMenu(Action singlePlayer,Action multiplayer,MenuArt? art=null,Action? quit=null):base(660,556,art){
        GameBackground();
        TextBlock Center(string name,int size,Brush? color=null){
            var label=Caption(name,size,false,color);label.HorizontalAlignment=HorizontalAlignment.Center;return label;
        }
        var title=Center("H1Z1",106);title.FontFamily=new FontFamily("Impact");title.FontWeight=FontWeights.Normal;
        var subtitle=Center("J U S T   S U R V I V E",21);
        Border Rule()=>new(){Height=1,Width=65,Background=Paint("#99FFFFFF"),VerticalAlignment=VerticalAlignment.Center};
        var band=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
        band.Children.Add(Rule());band.Children.Add(Gap(subtitle,l:15,r:15));band.Children.Add(Rule());
        solo=CommandButton("SINGLE PLAYER",singlePlayer,"MenuLarge");
        online=CommandButton("MULTIPLAYER",multiplayer,"MenuLarge");
        foreach(var item in new[]{solo,online}){item.Height=84;item.Width=340;}
        feedback=Info("",44,17);
        var one=Center("Your saved world on this computer",16,Ash);
        var many=Center("Join a server or add one by IP",16,Ash);
        exit=CommandButton("EXIT GAME",quit??Close);exit.Width=175;exit.Height=32;exit.FontSize=14;
        Page(Stack(title,Gap(band,-4),Gap(solo,44),Gap(one,1),Gap(online,21),Gap(many,1),Gap(exit,36),Gap(feedback,16)));
        PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape){e.Handled=true;if(solo.IsEnabled)Close();}
        };
    }
    internal void Waiting(bool wait,string message="",bool error=false){
        solo.IsEnabled=online.IsEnabled=exit.IsEnabled=!wait;
        Note(feedback,message,error);
    }
}

internal sealed class MenuNavigation:ClientMenu {
    internal const int DesignWidth=248,DesignHeight=96;
    internal override bool Passive=>true;
    internal override MenuFrame Position(MenuFrame frame)=>frame.Actions();
    internal MenuNavigation(Action<bool> open,MenuArt? art=null,Action? home=null):base(DesignWidth,DesignHeight,art){
        var back=CommandButton("MAIN MENU",home??Close,"MenuLarge");
        var add=CommandButton("ADD SERVER",()=>open(true));
        var saved=CommandButton("MULTIPLAYER",()=>open(false));
        var options=Across(add,saved);
        options.Width=234;
        Page(Stack(back,Gap(options,2)));
    }
}
