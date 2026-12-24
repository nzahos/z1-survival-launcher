using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using System.Globalization;
namespace Survival;
internal class Shell:Window {
    protected static SolidColorBrush Paint(string hex){
        var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));b.Freeze();return b;
    }
    protected static readonly Brush Gold=Paint("#F6B956"),Ink=Paint("#0F181B"),TextColor=Paint("#F6F5ED"),Muted=Paint("#ABBDBC"),
        PanelColor=Paint("#182428"),Clear=Brushes.Transparent,Line=Paint("#334346"),Green=Paint("#83DEBA"),Error=Paint("#FFAF94");
    protected Shell(double w,double h) {
        Title="Z1 Survival Launcher";Background=Ink;Foreground=TextColor;FontFamily=new FontFamily("Segoe UI");FontSize=14;
        Icon=BitmapFrame.Create(new Uri("pack://application:,,,/mountains.ico",UriKind.Absolute));
        Width=w;Height=h;WindowStartupLocation=WindowStartupLocation.CenterScreen;
        MinWidth=w;MinHeight=h;ResizeMode=ResizeMode.CanMinimize;UseLayoutRounding=true;
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
    }
    // These are owned by the game window and do not have a separate
    // taskbar entry or replacement splash art.
    protected void AsMenu(){
        Title="H1Z1";WindowStyle=WindowStyle.None;ShowInTaskbar=false;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        if(Height>100){MinWidth=Width-16;MinHeight=Height-39;Width=MinWidth;Height=MinHeight;}
        ResizeMode=ResizeMode.NoResize;BorderBrush=Line;BorderThickness=new Thickness(1);
    }
    protected void SetBody(FrameworkElement page){
        if(SystemParameters.WorkArea.Width<Width||SystemParameters.WorkArea.Height<Height){
            double factor=Math.Min((SystemParameters.WorkArea.Width-16)/Width,(SystemParameters.WorkArea.Height-20)/Height);
            page.LayoutTransform=new ScaleTransform(factor,factor);
            MinWidth=Width=Math.Ceiling(Width*factor+5);MinHeight=Height=Math.Ceiling((Height-40)*factor+40);
        }
        Content=page;
    }
    protected static T Gap<T>(T el,double t=0,double b=0,double l=0,double r=0) where T:FrameworkElement {
        el.Margin=new Thickness(l,t,r,b);return el;
    }
    protected static TextBlock Text(string text,double size=14,Brush? color=null,bool bold=false) =>
        new() {Text=text,FontSize=size,Foreground=color??TextColor,FontFamily=new FontFamily(bold?"Segoe UI Semibold":"Segoe UI"),TextWrapping=TextWrapping.Wrap};
    protected static TextBlock LabelOf(string text) => Text(text.ToUpperInvariant(),11.7,Muted,true);
    protected static Button ButtonOf(string label,Action action,bool primary=false){
        var b=new Button{Content=label};
        if(primary)Accent(b,true);
        b.Click+=(_,_)=>action();return b;
    }
    protected static void Accent(Button b,bool on) {
        b.Background=on?Gold:Paint("#243235");b.BorderBrush=on?Gold:Paint("#3A4C4F");b.Foreground=on?Ink:TextColor;
    }
    protected static Border Card(UIElement child,double padding=15)=>new(){
        Background=PanelColor,BorderBrush=Line,BorderThickness=new(1),CornerRadius=new(8),Padding=new(padding),Child=child};
    protected static StackPanel Stack(params UIElement[] elements) {
        var box=new StackPanel();foreach(var el in elements)box.Children.Add(el);return box;
    }
    protected static UniformGrid Across(params FrameworkElement[] controls){
        var panel=new UniformGrid{Rows=1};
        for(int i=0;i<controls.Length;i++)panel.Children.Add(Gap(controls[i],l:i==0?0:4,r:i==controls.Length-1?0:4));
        return panel;
    }
    protected static Grid Pair(FrameworkElement a,FrameworkElement b,double width=0,bool first=false) {
        var host=new Grid();var star=new GridLength(1,GridUnitType.Star);var fixedLength=width>0?new GridLength(width):GridLength.Auto;
        host.ColumnDefinitions.Add(new ColumnDefinition{Width=first?fixedLength:star});host.ColumnDefinitions.Add(new ColumnDefinition{Width=first?star:fixedLength});
        Grid.SetColumn(a,0);Grid.SetColumn(b,1);host.Children.Add(a);host.Children.Add(b);return host;
    }
    protected static Grid Hero(string subtitle,double height=146,string heading="H1Z1",string eyebrow="Z 1     /     S U R V I V A L") {
        var panel=new Grid{Height=height,ClipToBounds=true};
        panel.Children.Add(new Ridge());
        var logo=Text(heading,height>125?57:43);logo.FontFamily=new FontFamily("Impact");
        var box=Stack(Text(eyebrow,11,Gold,true),Gap(logo,0,1),Text(subtitle,13,TextColor,true));
        box.VerticalAlignment=VerticalAlignment.Center;box.HorizontalAlignment=HorizontalAlignment.Left;box.Margin=new Thickness(25,0,0,1);
        panel.Children.Add(box);return panel;
    }
    protected static DispatcherTimer Clock(int ms,Action action) {
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};timer.Tick+=(_,_)=>action();timer.Start();return timer;
    }
    protected void Note(TextBlock where,string text,bool error=false) {where.Foreground=error?Error:Muted;where.Text=text;where.ToolTip=text;}
    protected static string LocalDate(string key) {
        if(DateTime.TryParseExact(key[..Math.Min(key.Length,24)],"yyyy-MM-dd'T'HH-mm-ss-fff'Z'",CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out var dt))
            return dt.ToLocalTime().ToString("MMM d, yyyy   ·   h:mm:ss tt");
        return key;
    }
    internal void Preview(string file){
        var page=(FrameworkElement)Content;
        var size=WindowStyle==WindowStyle.None?new Size(Width,Height):new Size(Width-16,Height-39);
        page.Measure(size);page.Arrange(new Rect(size));page.UpdateLayout();
        var target=new RenderTargetBitmap((int)size.Width,(int)size.Height,96,96,PixelFormats.Pbgra32);
        var under=new DrawingVisual();using(var dc=under.RenderOpen()){dc.DrawRectangle(Ink,null,new Rect(size));}
        target.Render(under);target.Render(page);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(target));using var output=File.Create(file);png.Save(output);
    }
}
// A scalable, locally drawn Cascade skyline. No game or third-party art.
internal sealed class Ridge:FrameworkElement {
    protected override void OnRender(DrawingContext dc){
        double w=ActualWidth,h=ActualHeight;if(w<=0||h<=0)return;
        Color C(string c)=>(Color)ColorConverter.ConvertFromString(c);
        Brush B(string c)=>new SolidColorBrush(C(c));
        dc.PushTransform(new ScaleTransform(w/800,h/150));
        var sky=new LinearGradientBrush(C("#32484F"),C("#F4AE66"),90);
        sky.GradientStops.Add(new GradientStop(C("#A78470"),.49));
        dc.DrawRectangle(sky,null,new Rect(0,0,800,150));
        dc.DrawEllipse(B("#FFD48A"),null,new Point(w>845?472:625,71),36,36);
        var rand=new Random(63);
        void Shape(IEnumerable<Point> pts,Brush color){
            var g=new StreamGeometry();using(var c=g.Open()){
                c.BeginFigure(pts.First(),true,true);c.PolyLineTo(pts.Skip(1).ToList(),true,true);
            }
            dc.DrawGeometry(color,null,g);
        }
        void Layer(double y,double height,string rgb,int freq){
            var points=new List<Point>{new(0,153)};
            for(int i=0;i<=800;i+=4)points.Add(new Point(i,y+height*Math.Sin((i+freq)*.017)+height*.45*Math.Sin(i*.042+freq)+rand.NextDouble()*4));
            points.Add(new(800,153));Shape(points,B(rgb));
        }
        Layer(80,17,"#657071",20);Layer(96,14,"#425459",95);Layer(114,12,"#293F43",111);
        for(int i=0;i<205;i++){
            double x=rand.NextDouble()*800,y=120+Math.Sin(x*.018)*10+rand.NextDouble()*22;
            double a=rand.NextDouble()*23+8+Math.Max(0,x-681)*.42;
            var brush=B(i<106?"#22393A":"#182C2F");
            dc.DrawLine(new Pen(brush,a*.023),new Point(x,y-a),new Point(x,y+10));
            for(int k=1;k<=5;k++){
                var top=y-a+a*.121*(k-1);var span=a*(.029+.021*k);
                Shape(new Point[]{new(x,top),new(x-span,top+.34*a),new(x+span,top+.34*a)},brush);
            }
        }
        Layer(137,8,"#122124",151);
        var shade=new LinearGradientBrush(C("#0E191E"),C("#000D171A"),0);
        shade.GradientStops.Add(new GradientStop(C("#DB0E191E"),.27));shade.GradientStops.Add(new GradientStop(C("#120E191E"),.76));
        dc.DrawRectangle(shade,null,new Rect(0,0,800,150));dc.Pop();
    }
}
