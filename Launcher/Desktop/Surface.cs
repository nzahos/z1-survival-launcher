using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using System.Globalization;
namespace Survival;
internal class Shell:Window {
    internal static SolidColorBrush Paint(string hex){
        var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));b.Freeze();return b;
    }
    internal static readonly Brush Red=Paint("#BE141B"),Notice=Paint("#FF8B80"),Ink=Paint("#101012"),TextColor=Paint("#F4F1EC"),Muted=Paint("#B8B5B4"),
        PanelColor=Paint("#1B1B1E"),Clear=Brushes.Transparent,Line=Paint("#39383B"),Green=Paint("#93D0AB"),Error=Paint("#FF9C91");
    const int BarHeight=34;
    readonly System.Windows.Shell.WindowChrome chrome=new(){
        CaptionHeight=BarHeight,ResizeBorderThickness=new(0),GlassFrameThickness=new(0),
        CornerRadius=new(0),UseAeroCaptionButtons=false
    };
    protected Shell(double w,double h) {
        Title=Brand.Name;Background=Ink;Foreground=TextColor;FontFamily=new FontFamily("Segoe UI");FontSize=14;
        Icon=Brand.App;WindowStyle=WindowStyle.None;
        System.Windows.Shell.WindowChrome.SetWindowChrome(this,chrome);
        Width=w;Height=h;WindowStartupLocation=WindowStartupLocation.CenterScreen;
        MinWidth=w;MinHeight=h;ResizeMode=ResizeMode.CanMinimize;UseLayoutRounding=true;
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
    }
    // Windows provides title dragging, snapping and the system menu.
    protected Grid Frame(FrameworkElement page) {
        var root=new Grid{Background=Ink,ClipToBounds=true};
        root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(BarHeight)});
        root.RowDefinitions.Add(new RowDefinition());
        var stamp=new Image{Source=Brand.App,Height=22,Width=22,VerticalAlignment=VerticalAlignment.Center};
        RenderOptions.SetBitmapScalingMode(stamp,BitmapScalingMode.HighQuality);
        var label=Text(Title,12.5,TextColor,true);
        label.VerticalAlignment=VerticalAlignment.Center;
        var title=Pair(Gap(stamp,l:11,r:8),label,41,true);
        var controls=new StackPanel{Orientation=Orientation.Horizontal};
        void CaptionButton(string name,string data,Action action){
            var icon=new System.Windows.Shapes.Path{Data=Geometry.Parse(data),Stroke=TextColor,StrokeThickness=1.2,
                HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            var b=new Button{Content=icon,Style=(Style)FindResource("CaptionButton"),ToolTip=name,
                Tag=name,Focusable=false,IsTabStop=false};
            System.Windows.Automation.AutomationProperties.SetName(b,name);
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(b,true);
            b.Click+=(_,_)=>action();controls.Children.Add(b);
        }
        if(ResizeMode!=ResizeMode.NoResize&&ShowInTaskbar)CaptionButton("Minimize","M 0 0.5 L 11 0.5",()=>WindowState=WindowState.Minimized);
        CaptionButton("Close","M 0.5,0.5 L 10.5,10.5 M 10.5,0.5 L 0.5,10.5",Close);
        var bar=new Border{Background=Paint("#0A0A0C"),BorderBrush=Paint("#362426"),BorderThickness=new(0,0,0,1),
            Child=Pair(title,controls)};
        Grid.SetRow(page,1);
        root.Children.Add(bar);root.Children.Add(page);
        return root;
    }
    protected void SizePage(FrameworkElement page,double width,double height,Rect work){
        double factor=Math.Min(1,Math.Min(Math.Max(1,work.Width-16)/width,Math.Max(1,work.Height-18)/height));
        page.LayoutTransform=factor<1?new ScaleTransform(factor,factor):Transform.Identity;
        chrome.CaptionHeight=BarHeight*factor;
        MinWidth=MinHeight=0;
        MinWidth=Width=Math.Ceiling(width*factor);MinHeight=Height=Math.Ceiling(height*factor);
        Content=page;
    }
    protected void SetBody(FrameworkElement page)=>SizePage(Frame(page),Width-16,Height-39+BarHeight,SystemParameters.WorkArea);
    internal static T Gap<T>(T el,double t=0,double b=0,double l=0,double r=0) where T:FrameworkElement {
        el.Margin=new Thickness(l,t,r,b);return el;
    }
    internal static TextBlock Text(string text,double size=14,Brush? color=null,bool bold=false) =>
        new() {Text=text,FontSize=size,Foreground=color??TextColor,FontFamily=new FontFamily(bold?"Segoe UI Semibold":"Segoe UI"),TextWrapping=TextWrapping.Wrap};
    internal static TextBlock LabelOf(string text) => Text(text.ToUpperInvariant(),11.7,Muted,true);
    internal static Button ButtonOf(string label,Action action,bool primary=false){
        var b=new Button{Content=label};
        if(primary)Accent(b,true);
        b.Click+=(_,_)=>action();return b;
    }
    internal static void Accent(Button b,bool on) {
        b.Background=on?Red:Paint("#29292D");b.BorderBrush=on?Paint("#E02C2E"):Paint("#4B494B");b.Foreground=TextColor;
    }
    internal static Border Card(UIElement child,double padding=15)=>new(){
        Background=PanelColor,BorderBrush=Line,BorderThickness=new(1),CornerRadius=new(2),Padding=new(padding),Child=child};
    internal static StackPanel Stack(params UIElement[] elements) {
        var box=new StackPanel();foreach(var el in elements)box.Children.Add(el);return box;
    }
    internal static UniformGrid Across(params FrameworkElement[] controls){
        var panel=new UniformGrid{Rows=1};
        for(int i=0;i<controls.Length;i++)panel.Children.Add(Gap(controls[i],l:i==0?0:4,r:i==controls.Length-1?0:4));
        return panel;
    }
    internal static Grid Pair(FrameworkElement a,FrameworkElement b,double width=0,bool first=false) {
        var host=new Grid();var star=new GridLength(1,GridUnitType.Star);var fixedLength=width>0?new GridLength(width):GridLength.Auto;
        host.ColumnDefinitions.Add(new ColumnDefinition{Width=first?fixedLength:star});host.ColumnDefinitions.Add(new ColumnDefinition{Width=first?star:fixedLength});
        Grid.SetColumn(a,0);Grid.SetColumn(b,1);host.Children.Add(a);host.Children.Add(b);return host;
    }
    internal static Grid Hero(string subtitle,double height=122,string heading="INSTALL H1Z1",string eyebrow="H 1 Z 1    /    L A U N C H E R",double horizon=.34) {
        var panel=new Grid{Height=height,ClipToBounds=true,Background=Brand.Scene(horizon)};
        var fade=new LinearGradientBrush();
        fade.GradientStops.Add(new GradientStop(Color.FromRgb(12,12,14),0));
        fade.GradientStops.Add(new GradientStop(Color.FromArgb(238,12,12,14),.32));
        fade.GradientStops.Add(new GradientStop(Color.FromArgb(52,12,12,14),.8));
        fade.GradientStops.Add(new GradientStop(Color.FromArgb(120,12,12,14),1));
        panel.Children.Add(new Border{Background=fade,BorderBrush=Red,BorderThickness=new(0,0,0,2)});
        var name=Text(heading.ToUpperInvariant(),height>112?35:30);
        name.FontFamily=new FontFamily("Impact");
        var box=Stack(Text(eyebrow,10.5,Notice,true),Gap(name,1,2),Text(subtitle,13,TextColor,true));
        box.VerticalAlignment=VerticalAlignment.Center;box.HorizontalAlignment=HorizontalAlignment.Left;
        panel.Children.Add(Gap(box,l:24));
        return panel;
    }
    internal static DispatcherTimer Clock(int ms,Action action) {
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};timer.Tick+=(_,_)=>action();timer.Start();return timer;
    }
    protected void Note(TextBlock where,string text,bool error=false) {where.Foreground=error?Error:Muted;where.Text=text;where.ToolTip=text;}
    internal static string LocalDate(string key) {
        if(DateTime.TryParseExact(key[..Math.Min(key.Length,24)],"yyyy-MM-dd'T'HH-mm-ss-fff'Z'",CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out var dt))
            return dt.ToLocalTime().ToString("MMM d, yyyy   ·   h:mm:ss tt");
        return key;
    }
    internal void Preview(string file){
        var page=(FrameworkElement)Content;
        var size=new Size(Width,Height);
        page.Measure(size);page.Arrange(new Rect(size));page.UpdateLayout();
        var target=new RenderTargetBitmap((int)size.Width,(int)size.Height,96,96,PixelFormats.Pbgra32);
        var under=new DrawingVisual();using(var dc=under.RenderOpen()){dc.DrawRectangle(Ink,null,new Rect(size));}
        target.Render(under);target.Render(page);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(target));using var output=File.Create(file);png.Save(output);
    }
}
