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
    internal readonly BitmapSource? Plate,Forest,Logo,Studio,Wire,ForestTitle,Desk,Hazard,GreenMan,GrayMan,BrightForest;
    readonly BitmapSource? FaceBrown,FaceBald,FaceFemale,FaceDark,FaceShort;
    internal BitmapSource? Portrait(int head)=>head switch{
        1=>FaceBrown,2=>FaceBald,3=>FaceFemale,5=>FaceDark,6=>FaceShort,_=>null
    };
    static BitmapSource? ReadSheet(string root,string file,int offset,int width,int height,string expected){
        try{
            using var stream=new FileStream(Path.Combine(root,"Resources","Assets",file),FileMode.Open,FileAccess.Read,FileShare.ReadWrite);
            int count=checked(128+width*height);
            if(offset<0||stream.Length-offset<count)return null;
            stream.Position=offset;
            byte[] data=GC.AllocateUninitializedArray<byte>(count);
            stream.ReadExactly(data);
            if(Convert.ToHexString(SHA256.HashData(data))!=expected)return null;
            return DecodePlate(data.AsSpan(128),width,height);
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException){return null;}
    }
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
        Logo=ReadSheet(client,"Assets_005.pack",13986742,1024,512,
                "A82E8F6BEDC4E8298E6D890C2E3F18AF7869F4436CEB7F4A7FC9B9016E642390");
        Studio=ReadSheet(client,"Assets_006.pack",15225626,512,512,
                "1E98144A40192E91371A1D90C7BE7F8A8394394A0820F7CFD16834660EA9D9BC");
        Wire=ReadSheet(client,"Assets_213.pack",13667782,1920,1080,
                "91BCCDB018A9F7701484777B114F1B04C7B71A58B6CE4D606B2EA6E35B02E85B");
        ForestTitle=ReadSheet(client,"Assets_200.pack",13014985,2048,1024,
                "D8F1B409585F71EDF0EC5678B8369530905D3F914A88A25C424AFAF9B50F38E0");
        Desk=ReadSheet(client,"Assets_053.pack",14358414,1024,1024,
                "6C6B332808FF436CCD971A757C253F2D1621129BA11FAB0497DDD753D7686B94");
        Hazard=ReadSheet(client,"Assets_173.pack",26403224,128,128,
                "F5FDA6FCB51080C889491CEFDBCD446DDC6BBE79775778D582336DA5CE31ADB3");
        GreenMan=ReadSheet(client,"Assets_028.pack",19843850,32,32,
                "A9E354A708973778963C59495AB4B672E44D68E8910560B6064585EEE431664F");
        GrayMan=ReadSheet(client,"Assets_143.pack",25500439,32,32,
                "51ABD6BCBD74F9B2A6E36BAED5EF45E7A75C14AEA507312AF55D9EE9D2612CD0");
        Plate=ReadSheet(client,"Assets_245.pack",19626204,256,256,
                "28C560D2EE1145C7E2C874EA136699ABDF8CA869EB9DFC390C6D3979EDF15638");
        BrightForest=ReadSheet(client,"Assets_086.pack",19892098,2048,1024,
                "8C795FA20CCE0A70BCB2D4839418341B7C3876269396D2F08E83C45AAAFE0E8D");
        FaceBrown=ReadSheet(client,"Assets_044.pack",16870870,1024,512,
                "72536975B0625E3C1C9D8E9D28D6CCCA6F40E596BBF929B46E99D4A6E025E855");
        FaceBald=ReadSheet(client,"Assets_017.pack",13289525,512,512,
                "4384928AF3D707614B18BE22ACEFC7CD748A4BC0BDFACDC01FB7D5DFA45710BD");
        FaceFemale=ReadSheet(client,"Assets_116.pack",8748306,1024,512,
                "01085DA231A8A6CA7F4F0A651568CCFEB3B9C039F9D3E54AF42D17D8DB834802");
        FaceDark=ReadSheet(client,"Assets_214.pack",35951881,1024,512,
                "DFA9AEB848D109FB449A0440A5988B85003FF3B5F85080BAD47A55EB7479CF3C");
        FaceShort=ReadSheet(client,"Assets_233.pack",20044650,1024,512,
                "A3F53034FB7FC1AF5555536F723669C9188E067EC4D6CF6A41FCF2AEC7B3649D");
    }
    // Only fixed, pinned, non-mipmapped BC3 textures from the user's
    // verified December packs are accepted. No standalone retail artwork.
    static BitmapSource DecodePlate(ReadOnlySpan<byte> blocks,int w,int h){
        byte[] pixels=new byte[w*h*4];
        Span<int> alpha=stackalloc int[8],rgb=stackalloc int[12];
        for(int y=0;y<h;y+=4)for(int x=0;x<w;x+=4,blocks=blocks[16..]){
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
                int p=4*((y+i/4)*w+x+i%4),c=3*(int)(cbits&3);
                pixels[p]=(byte)rgb[c];pixels[p+1]=(byte)rgb[c+1];pixels[p+2]=(byte)rgb[c+2];
                pixels[p+3]=(byte)alpha[(int)(abits&7)];
            }
        }
        var image=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,pixels,w*4);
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
    // All pages sharing these local textures can also share the frozen
    // crops and plate brushes. Never retain a page or its resource map.
    readonly Dictionary<string,object> artResources=new();
    internal void Apply(ResourceDictionary resources){
        if(artResources.Count==0)BuildResources(artResources);
        foreach(var (key,value) in artResources)resources[key]=value;
    }
    void BuildResources(Dictionary<string,object> resources){
        resources["MainType"]=Face;resources["BodyType"]=Body;
        foreach(int id in new[]{1,2,3,5,6}){
            var card=Portrait(id);
            if(card==null)continue;
            // Crops use only the face on the matching local passport or photo.
            var crop=id switch{
                1=>new Int32Rect(24,105,306,258),2=>new Int32Rect(34,29,444,369),
                3=>new Int32Rect(581,49,379,304),5=>new Int32Rect(38,87,309,309),
                _=>new Int32Rect(36,104,317,319)
            };
            var face=new CroppedBitmap(card,crop);
            face.Freeze();resources["Head"+id]=face;
        }
        if(Hazard!=null)resources["WorldBadge"]=Hazard;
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
        var scene=this is WorldLoading?Art.ForestTitle??Art.Forest:Art.Wire??Art.Forest;
        if(scene!=null){
            var texture=new ImageBrush(scene){Stretch=Stretch.UniformToFill,
                AlignmentX=this is WorldLoading?AlignmentX.Left:AlignmentX.Center};
            background.Children.Add(new Border{Background=texture});
        }
        else background.Background=Paint("#17191A");
        if(this is not WorldLoading){
            var fade=new LinearGradientBrush{StartPoint=new(0,0),EndPoint=new(0,1)};
            fade.GradientStops.Add(new(Color.FromArgb(36,0,0,0),0));
            fade.GradientStops.Add(new(Color.FromArgb(0,0,0,0),.55));
            fade.GradientStops.Add(new(Color.FromArgb(95,0,0,0),1));
            background.Children.Add(new Border{Background=fade});
        }
        Underlay(background);
    }
    protected FrameworkElement Wordmark(double width){
        if(Art.Logo==null){
            var plain=Caption("H1Z1",width*.245);
            plain.TextAlignment=TextAlignment.Center;plain.FontFamily=new FontFamily("Impact");
            return new Border{Width=width,Height=width*.5,Child=plain};
        }
        var mark=new Image{Source=Art.Logo,Width=width,Height=width*.5,Stretch=Stretch.Uniform,
            Effect=new System.Windows.Media.Effects.DropShadowEffect{Opacity=.91,BlurRadius=14,ShadowDepth=4}};
        AutomationProperties.SetName(mark,"H1Z1 Just Survive");
        RenderOptions.SetBitmapScalingMode(mark,BitmapScalingMode.HighQuality);
        return mark;
    }
    protected Grid Rail(FrameworkElement board,FrameworkElement details){
        var side=new Grid{Width=284};
        side.RowDefinitions.Add(new RowDefinition{Height=new GridLength(151)});
        side.RowDefinitions.Add(new RowDefinition());
        side.Children.Add(Wordmark(270));
        Grid.SetRow(details,1);side.Children.Add(details);
        return Pair(Gap(side,r:24),board,308,true);
    }
    protected Border Section(string text,FrameworkElement part){
        var heading=Caption(text,18);
        var title=new Border{Height=44,Padding=new(16,0,16,0),Background=(Brush)FindResource("MenuHeading"),Child=heading};
        return new Border{BorderThickness=new(1),BorderBrush=Paint("#50393939"),Background=Paint("#D9000000"),
            Child=Stack(title,part),VerticalAlignment=VerticalAlignment.Top};
    }
    protected Border DetailLine(string label,string value,double valueWidth=135){
        var number=Caption(value,17);number.MaxWidth=valueWidth;
        var line=Pair(Caption(label,16,true,Ash),number);
        return new Border{BorderThickness=new(0,1,0,0),BorderBrush=Paint("#503A3A3A"),Child=line,
            Padding=new(0,11,0,9)};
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

// The game renders its own initial loading screen. When character selection
// becomes available, keep its studio and title artwork in the game window
// for a full sequence. Only an actual click dismisses it ahead of time.
internal sealed class OpeningLogos:ClientMenu {
    readonly Stopwatch elapsed=new();
    readonly DispatcherTimer clock=new(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(16)};
    readonly FrameworkElement studio,title;
    bool pressed;
    internal const int StudioMs=2950,TitleMs=2950;
    internal OpeningLogos(MenuArt art):base(1500,853,art){
        Underlay(new Border{Background=Brushes.Black});
        var body=new Grid{Background=Brushes.Transparent};
        studio=new Image{Source=Art.Studio,Stretch=Stretch.Uniform,Width=377,Height=377};
        title=Wordmark(760);
        var hint=Caption("CLICK TO SKIP",16,true,Paint("#B1B1B1"));
        hint.HorizontalAlignment=HorizontalAlignment.Right;
        hint.VerticalAlignment=VerticalAlignment.Bottom;
        body.Children.Add(studio);body.Children.Add(title);body.Children.Add(Gap(hint,b:13,r:12));
        Page(body);Draw(0);
        clock.Tick+=(_,_)=>Draw(elapsed.ElapsedMilliseconds);
        Loaded+=(_,_)=>SetActive(true);
        Closed+=(_,_)=>{clock.Stop();elapsed.Stop();};
        PreviewKeyDown+=(_,e)=>e.Handled=true;
        PreviewMouseLeftButtonDown+=(_,e)=>{pressed=true;e.Handled=true;};
        PreviewMouseLeftButtonUp+=(_,e)=>{e.Handled=true;if(pressed)Skip();};
        MouseLeave+=(_,_)=>pressed=false;
    }
    internal void SetActive(bool visible){
        if(Ended)return;
        if(!visible){pressed=false;clock.Stop();elapsed.Stop();}
        else if(IsLoaded&&!elapsed.IsRunning){elapsed.Start();clock.Start();}
    }
    internal void Draw(long at){
        if(Ended)return;
        var duration=Art.Studio==null?0:StudioMs;
        static double Fade(long t,long length)=>Math.Clamp(Math.Min(t/340d,(length-t)/390d),0,1);
        studio.Opacity=Fade(at,duration);title.Opacity=Fade(at-duration,TitleMs);
        if(at>=duration+TitleMs)Close();
    }
    internal void Skip(){if(!Ended)Close();}
}

// The title menu never starts a server or joins a player on its own.
internal sealed class PlayMenu:ClientMenu {
    readonly Button solo,online,exit;
    readonly TextBlock feedback;
    internal PlayMenu(Action singlePlayer,Action multiplayer,MenuArt? art=null,Action? quit=null):base(1240,720,art){
        GameBackground();
        var mark=Wordmark(410);
        mark.HorizontalAlignment=HorizontalAlignment.Right;
        solo=CommandButton("SINGLE PLAYER",singlePlayer,"PlayChoice");
        online=CommandButton("MULTIPLAYER",multiplayer,"PlayChoice");
        exit=CommandButton("EXIT GAME",quit??Close,"PlayChoice");
        feedback=Info("",57,17);feedback.TextAlignment=TextAlignment.Right;
        var options=Stack(Gap(mark,0,38,r:22),solo,Gap(online,9),Gap(exit,9),Gap(feedback,17,r:40));
        options.Width=454;options.HorizontalAlignment=HorizontalAlignment.Left;
        options.VerticalAlignment=VerticalAlignment.Center;
        var page=new Grid();page.Children.Add(options);Page(page);
        PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape)e.Handled=true;
            if(e.Key==Key.Down||e.Key==Key.Up){
                var order=new[]{solo,online,exit};
                int at=Array.FindIndex(order,b=>b.IsKeyboardFocusWithin);
                if(at<0)at=e.Key==Key.Down?-1:0;
                order[(at+(e.Key==Key.Down?1:2))%3].Focus();
                e.Handled=true;
            }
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
    readonly TextBlock count;
    internal void Population(string value){if(count.Text!=value)count.Text=value;}
    internal MenuNavigation(Action<bool> open,MenuArt? art=null,Action? home=null,string? server=null,string population=""):base(DesignWidth,DesignHeight,art){
        var back=CommandButton("MAIN MENU",home??Close,"MenuLarge");
        var add=CommandButton("ADD SERVER",()=>open(true));
        var saved=CommandButton("MULTIPLAYER",()=>open(false));
        var options=Across(add,saved);
        options.Width=234;
        count=Caption(population,13);count.MaxWidth=109;
        if(string.IsNullOrEmpty(server)){Page(Stack(back,Gap(options,2)));return;}
        // The native 2016 row can use a blank localization key or a
        // generic population. Keep the real selection in the free strip.
        var summary=Pair(Caption(server,14),Gap(count,l:6));
        var title=new Border{Background=Paint("#F3101010"),Padding=new(7,1,7,2),Height=24,Child=summary};
        back.Height=45;back.FontSize=23;
        Page(Stack(title,back,Gap(options,2)));
    }
}
