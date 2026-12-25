using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;

namespace Survival;

// Only the supplied mark and the launcher illustration are compiled in.
// The game keeps its original executable, resources and on-disk icon.
internal static class Brand {
    internal const string Name="H1Z1 Launcher";
    static Uri Resource(string path)=>new("pack://application:,,,/"+path,UriKind.Absolute);
    static BitmapSource Picture(string path){
        var src=new BitmapImage();
        src.BeginInit();src.CacheOption=BitmapCacheOption.OnLoad;src.UriSource=Resource(path);
        src.EndInit();src.Freeze();return src;
    }
    static readonly Lazy<BitmapSource> logo=new(()=>Picture("Brand/Mark.jpg"));
    static readonly Lazy<BitmapSource> road=new(()=>Picture("Brand/Highway.png"));
    static readonly Lazy<BitmapFrame> badge=new(()=>{
        var decoder=BitmapDecoder.Create(Resource("launcher.ico"),BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
        var frame=decoder.Frames.OrderByDescending(f=>f.PixelWidth).First();
        frame.Freeze();return frame;
    });
    internal static BitmapSource Road=>road.Value;
    internal static BitmapSource Logo=>logo.Value;
    internal static BitmapFrame App=>badge.Value;
    internal static Image Emblem(double size,bool soft=false){
        var image=new Image{Source=Logo,Width=size,Height=size,Stretch=Stretch.Uniform,
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false};
        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
        if(soft){
            var fade=new RadialGradientBrush{RadiusX=.546,RadiusY=.55};
            fade.GradientStops.Add(new GradientStop(Colors.White,.83));
            fade.GradientStops.Add(new GradientStop(Colors.Transparent,1));
            image.OpacityMask=fade;
        }
        return image;
    }
    internal static ImageBrush Scene(double position=.5){
        var source=Road;
        // Each ribbon shows the same stretch of the highway and skyline.
        var view=new Rect(0,0,1,1);
        if(position!=.5)view=new Rect(0,position-.19,1,.38);
        var brush=new ImageBrush(source){Stretch=Stretch.UniformToFill,AlignmentX=AlignmentX.Right,
            AlignmentY=AlignmentY.Center,Viewbox=view,ViewboxUnits=BrushMappingMode.RelativeToBoundingBox};
        brush.Freeze();return brush;
    }
    internal static Brush Grain {get;}=Texture();
    static Brush Texture(){
        const int size=192;
        var random=new Random(295110);
        var samples=new byte[size*size*4];
        for(int p=0;p<samples.Length;p+=4){
            if(random.Next(4)==0)samples[p]=samples[p+1]=samples[p+2]=255;
            samples[p+3]=(byte)(random.Next(45)==0?random.Next(100,245):random.Next(3,72));
        }
        var bitmap=BitmapSource.Create(size,size,96,96,PixelFormats.Bgra32,null,samples,size*4);
        bitmap.Freeze();
        var brush=new ImageBrush(bitmap){TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,size,size)};
        brush.Freeze();return brush;
    }
    internal static byte[] IconFrame(int size){
        using var stream=Application.GetResourceStream(Resource("game.ico"))!.Stream;
        using var memory=new MemoryStream();
        stream.CopyTo(memory);
        var data=memory.ToArray().AsSpan();
        int frames=BinaryPrimitives.ReadUInt16LittleEndian(data[4..]);
        for(int i=0;i<frames;i++){
            var row=data.Slice(6+16*i,16);
            if((row[0]==0?256:row[0])!=size)continue;
            int length=BinaryPrimitives.ReadInt32LittleEndian(row[8..]);
            int offset=BinaryPrimitives.ReadInt32LittleEndian(row[12..]);
            return data.Slice(offset,length).ToArray();
        }
        throw new InvalidDataException("Missing game icon frame.");
    }
}

// Send standard caption and icon messages only to the verified game window.
// Keep our two handles alive while the client can still reference them.
internal sealed class GameBadge : IDisposable {
    const uint GetIcon=0x7f,SetIcon=0x80,SetText=0x0c;
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")] static extern IntPtr CreateIconFromResourceEx(byte[] data,uint length,bool icon,uint version,int w,int h,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowTextW(IntPtr hwnd,StringBuilder buffer,int length);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr SendMessageTimeoutW(IntPtr hwnd,uint message,IntPtr key,string value,uint flags,uint ms,out IntPtr result);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr SendMessageTimeoutW(IntPtr hwnd,uint message,IntPtr key,IntPtr value,uint flags,uint ms,out IntPtr result);
    IntPtr small,large,current;
    int tries,skipChecks;
    internal static string Caption(IntPtr hwnd){
        var text=new StringBuilder(260);
        return GetWindowTextW(hwnd,text,text.Capacity)>0?text.ToString():"";
    }
    static IntPtr Icon(int size){
        var frame=Brand.IconFrame(size);
        return CreateIconFromResourceEx(frame,(uint)frame.Length,true,0x00030000,size,size,0);
    }
    static bool Matches(IntPtr hwnd,int flag,IntPtr icon)=>
        icon!=IntPtr.Zero&&SendMessageTimeoutW(hwnd,GetIcon,flag,IntPtr.Zero,2,150,out var seen)!=IntPtr.Zero&&seen==icon;
    internal bool Both(IntPtr hwnd)=>Matches(hwnd,0,small)&&Matches(hwnd,1,large);
    internal bool Apply(IntPtr hwnd,int pid){
        if(hwnd==IntPtr.Zero||GetWindowThreadProcessId(hwnd,out uint id)==0||id!=pid)return false;
        string title=Caption(hwnd);
        if(title!="H1Z1"){
            if(!title.StartsWith("H1Z1 v0.195.4.147586",StringComparison.OrdinalIgnoreCase))return false;
            if(SendMessageTimeoutW(hwnd,SetText,IntPtr.Zero,"H1Z1",2,150,out _)==IntPtr.Zero)return false;
        }
        // The client can recreate its main window or reset the icons after a
        // display change. Recheck periodically, never on every frame.
        if(current!=hwnd){current=hwnd;tries=skipChecks=0;}
        if(skipChecks>0){skipChecks--;return tries==0;}
        if(Both(hwnd)){tries=0;skipChecks=7;return true;}
        if(++tries>3){skipChecks=40;tries=1;return false;}
        if(small==IntPtr.Zero)small=Icon(32);
        if(large==IntPtr.Zero)large=Icon(256);
        if(small==IntPtr.Zero||large==IntPtr.Zero)return false;
        if(SendMessageTimeoutW(hwnd,SetIcon,0,small,2,150,out _)==IntPtr.Zero||
           SendMessageTimeoutW(hwnd,SetIcon,1,large,2,150,out _)==IntPtr.Zero||!Both(hwnd))return false;
        tries=0;skipChecks=7;return true;
    }
    public void Dispose(){
        if(small!=IntPtr.Zero)DestroyIcon(small);
        if(large!=IntPtr.Zero)DestroyIcon(large);
        small=large=current=IntPtr.Zero;
    }
}
