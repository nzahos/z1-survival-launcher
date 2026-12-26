using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media.Animation;
using static Survival.Shell;
namespace Survival;

// Entering this page is synchronous. World validation, backup and map
// initialization happen on the other end of the game menu pipe.
internal sealed class WorldLoading:ClientMenu {
    readonly TextBlock step,clock;
    readonly DispatcherTimer ticker;
    readonly Stopwatch elapsed=Stopwatch.StartNew();
    internal WorldLoading(string world,string survivor,MenuArt? art=null,bool multiplayer=false):base(1210,736,art){
        GameBackground();
        var shade=new LinearGradientBrush();
        shade.StartPoint=new Point(0,0);shade.EndPoint=new Point(0,1);
        shade.GradientStops.Add(new(Color.FromArgb(12,0,0,0),0));
        shade.GradientStops.Add(new(Color.FromArgb(28,0,0,0),.48));
        shade.GradientStops.Add(new(Color.FromArgb(214,0,0,0),.91));
        shade.GradientStops.Add(new(Color.FromArgb(230,0,0,0),1));
        Underlay(new Border{Background=shade,IsHitTestVisible=false});
        var mode=Caption(multiplayer?"MULTIPLAYER":"SINGLE PLAYER",20);
        var tab=new Border{Background=(Brush)FindResource("MenuHeading"),Padding=new(14,6,14,6),Child=mode,HorizontalAlignment=HorizontalAlignment.Left};
        var title=Caption(world,49);
        var who=Caption(survivor.Length==0?"Z1   /   SURVIVAL":"Z1   /   SURVIVAL      •      "+survivor,18,true,Ash);
        step=Caption(multiplayer?"Connecting…":"Opening your world…",22);
        AutomationProperties.SetLiveSetting(step,AutomationLiveSetting.Polite);
        clock=Caption("0:00",18,true,Ash);
        var move=new TranslateTransform();
        var bar=new Grid{Background=Paint("#333333"),ClipToBounds=true,Height=6};
        var beam=new LinearGradientBrush();
        beam.GradientStops.Add(new(Colors.DarkRed,0));
        beam.GradientStops.Add(new(Color.FromRgb(245,64,37),.72));
        beam.GradientStops.Add(new(Color.FromRgb(255,199,168),1));
        bar.Children.Add(new Border{Width=256,Background=beam,HorizontalAlignment=HorizontalAlignment.Left,RenderTransform=move});
        var line=new Border{Height=1,Background=Paint("#68FFFFFF")};
        var block=Stack(tab,Gap(title,11),Gap(who,2),Gap(line,23),Gap(Pair(step,clock),21),Gap(bar,14));
        block.VerticalAlignment=VerticalAlignment.Bottom;
        var content=new Grid();
        var logo=Wordmark(310);logo.VerticalAlignment=VerticalAlignment.Top;logo.HorizontalAlignment=HorizontalAlignment.Right;
        content.Children.Add(logo);content.Children.Add(Gap(block,b:30));
        Page(content);
        ticker=Clock(250,()=>clock.Text=elapsed.Elapsed.ToString(@"m\:ss"));
        Loaded+=(_,_)=>move.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(-256,DesignW,TimeSpan.FromSeconds(1.65)){RepeatBehavior=RepeatBehavior.Forever});
        Closing+=(_,e)=>e.Cancel=true;
        Closed+=(_,_)=>{ticker.Stop();move.BeginAnimation(TranslateTransform.XProperty,null);};
    }
    internal void Step(string text){if(!Ended)step.Text=text;}
}

// The survivor choices map to the five distinct appearances supported by
// the installed December solo server. Existing survivors are never rebuilt.
internal sealed class WorldEditor:ClientMenu {
    readonly TextBox name,player;
    readonly TextBlock notice,appearance;
    readonly SavedWorld? source;
    readonly bool rename;
    int option;
    static readonly (int Head,string Text)[] Models=[
        (1,"Man   /   Brown hair"),(2,"Man   /   Shaved head"),(5,"Man   /   Dark skin, shaved head"),
        (3,"Woman   /   Hair in a bun"),(6,"Woman   /   Short hair")];
    internal string WorldName=>name.Text.Trim();
    internal string Character=>player.Text.Trim();
    internal int Head=>Models[option].Head;
    internal WorldEditor(SavedWorld? world,bool rename,MenuArt art):base(rename?650:1070,rename?482:635,art){
        this.rename=rename;source=world;
        GameBackground();
        var title=Caption(rename?"RENAME WORLD":world==null?"CREATE WORLD":"CREATE SURVIVOR",36);
        TextBox Edit(string label,int length)=>Field(new TextBox{MaxLength=length,Height=40,FontSize=20,
            CaretBrush=Brushes.White,SelectionBrush=Brushes.DarkRed,TextWrapping=TextWrapping.NoWrap},label);
        name=Edit("World name",36);player=Edit("Survivor name",20);
        name.Text=world?.Name??"";
        name.IsReadOnly=world!=null&&!rename;name.IsTabStop=!name.IsReadOnly;
        var text=Caption("WORLD NAME",16);
        var form=Stack(text,Gap(name,6));
        appearance=Caption(Models[0].Text,18);appearance.TextAlignment=TextAlignment.Center;
        var card=new Image{Stretch=Stretch.Uniform,Width=300,Height=225,RenderTransformOrigin=new(.5,.5),RenderTransform=new RotateTransform(-6)};
        RenderOptions.SetBitmapScalingMode(card,BitmapScalingMode.HighQuality);
        card.Effect=new System.Windows.Media.Effects.DropShadowEffect{ShadowDepth=6,BlurRadius=10,Opacity=.83};
        var choices=new List<Border>();
        void ShowModel(int index){
            option=(index+Models.Length)%Models.Length;
            appearance.Text=Models[option].Text;card.Source=Art.Portrait(Head);
            for(int i=0;i<choices.Count;i++){
                choices[i].BorderBrush=i==option?Paint("#F45B21"):Paint("#423F40");
                choices[i].Opacity=i==option?1:.76;
                AutomationProperties.SetItemStatus(choices[i].Child,i==option?"Selected":"");
            }
        }
        if(!rename){
            form.Children.Add(Gap(Caption("SURVIVOR NAME",16),22));
            form.Children.Add(Gap(player,6));
            form.Children.Add(Gap(Caption("APPEARANCE",16),22));
            Button Arrow(string direction,int change){
                var b=CommandButton(direction,()=>ShowModel(option+change));
                b.Width=49;b.Height=39;b.FontSize=24;
                AutomationProperties.SetName(b,change>0?"Next appearance":"Previous appearance");return b;
            }
            var selector=Pair(Arrow("‹",-1),Pair(appearance,Arrow("›",1)),49,true);
            var lineup=new System.Windows.Controls.Primitives.UniformGrid{Rows=1};
            for(int i=0;i<Models.Length;i++){
                int index=i;
                var face=CommandButton((i+1).ToString(),()=>ShowModel(index));
                face.Height=76;face.Padding=new(0);face.FontSize=19;
                if(Resources["Head"+Models[i].Head] is System.Windows.Media.Imaging.BitmapSource portrait){
                    var brush=new ImageBrush(portrait){Stretch=Stretch.UniformToFill};
                    face.Content=new Border{Width=88,Height=73,Background=brush,IsHitTestVisible=false};
                }
                AutomationProperties.SetName(face,Models[i].Text);
                var border=new Border{BorderThickness=new(3),Margin=new(0,0,i<Models.Length-1?8:0,0),Child=face};
                choices.Add(border);lineup.Children.Add(border);
            }
            ShowModel(0);
            form.Children.Add(Gap(lineup,9));
            form.Children.Add(Gap(new Border{Background=Paint("#252525"),Child=selector},8));
        }
        var accept=CommandButton(rename?"SAVE NAME":"CREATE & PLAY",Accept,"MenuLarge");
        accept.Height=55;accept.FontSize=23;accept.Width=239;accept.IsDefault=true;
        var cancel=CommandButton("CANCEL",Close);
        cancel.FontSize=17;cancel.Height=42;cancel.Width=144;
        var footer=Pair(cancel,accept,144,true);accept.HorizontalAlignment=HorizontalAlignment.Right;
        notice=Info(rename?"Only the name changes. Your save stays where it is.":"Your world and survivor will be saved on this computer.",50,16);
        var band=new Border{Background=(Brush)FindResource("MenuHeading"),Height=8};
        var plate=new Border{Background=Paint("#F40D0D0D"),Padding=new(28,23,28,24),Child=Stack(form,Gap(notice,6,7),footer)};
        var formSide=Stack(Gap(title,b:17),band,plate);
        FrameworkElement body=formSide;
        if(!rename){
            var desk=new Grid{Height=324,ClipToBounds=true,Background=Art.Desk!=null?new ImageBrush(Art.Desk){Stretch=Stretch.UniformToFill}:Paint("#191817")};
            desk.Children.Add(card);
            var preview=Stack(Wordmark(264),Gap(Section("IDENTIFICATION",desk),20));
            preview.VerticalAlignment=VerticalAlignment.Center;
            body=Pair(Gap(preview,r:27),formSide,418,true);
        }
        body.VerticalAlignment=VerticalAlignment.Center;
        var page=new Grid();page.Children.Add(body);Page(page);
        Loaded+=(_,_)=>{if(name.IsReadOnly)player.Focus();else{name.Focus();name.SelectAll();}};
    }
    void Accept(){
        if((source==null||rename)&&!System.Text.RegularExpressions.Regex.IsMatch(WorldName,@"\A[\p{L}\p{N}][\p{L}\p{M}\p{N} _'.’()-]{0,35}\z")){
            Note(notice,"Start with a letter or number. Use up to 36 characters.",true);
            name.Focus();return;
        }
        if(!rename&&!System.Text.RegularExpressions.Regex.IsMatch(Character,@"\A[A-Za-z][A-Za-z0-9]{2,19}\z")){
            Note(notice,"Use 3 to 20 letters or numbers for your survivor. Start with a letter.",true);
            player.Focus();return;
        }
        DialogResult=true;
    }
}

internal sealed class SoloBackups:ClientMenu {
    sealed record Option(string Id){
        string Reason=>Id.EndsWith("-startup")?"Before play":Id.EndsWith("-shutdown")?"After play":Id.EndsWith("-manual")?"Manual":
            Id.EndsWith("-recovery")?"Recovery":"Before restore";
        public string Spoken=>LocalDate(Id)+"     /     "+Reason;
        public Brush Color=>Brushes.White;
    }
    readonly ListBox list;
    internal string? Choice=>(list.SelectedItem as Option)?.Id;
    internal SoloBackups(string title,string[] ids,MenuArt art):base(744,565,art){
        GameBackground();
        var label=Caption("WORLD BACKUPS",36);
        var head=new Border{Height=43,Background=(Brush)FindResource("MenuHeading"),Child=Gap(Caption(title,20),l:18,r:12)};
        list=new ListBox{Style=(Style)FindResource("MenuList"),ItemContainerStyle=(Style)FindResource("MenuItem"),
            Height=328,ItemTemplate=(DataTemplate)FindResource("BackupRow"),FontSize=18,ItemsSource=ids.Select(id=>new Option(id)).ToArray()};
        AutomationProperties.SetName(list,"World backups");
        if(ids.Length>0)list.SelectedIndex=0;
        var table=new Grid{Height=328,Background=Paint("#F5080808")};
        table.Children.Add(list);
        if(ids.Length==0)table.Children.Add(Info("Your first backup will appear here after you play.",48,17));
        var cancel=CommandButton("BACK",Close);
        cancel.Height=36;cancel.Width=131;cancel.FontSize=16;
        var copy=CommandButton("RESTORE AS COPY",()=>{if(Choice!=null)DialogResult=true;},"MenuLarge");
        copy.Width=247;copy.Height=51;copy.FontSize=21;copy.IsEnabled=ids.Length>0;
        var hint=Info("Creates a separate world. Your current save stays as it is.",42,16);
        var tray=new Border{Background=Paint("#222222"),Padding=new(18,0,18,15),Child=Stack(hint,Pair(cancel,copy))};
        Page(Stack(Gap(label,b:17),head,table,tray));
    }
}

internal sealed class SoloMenu:ClientMenu {
    readonly WorldService service;
    readonly ListBox list=new(){Height=460};
    readonly TextBlock heading,empty,help,status;
    readonly ContentControl dossier=new(){HorizontalContentAlignment=HorizontalAlignment.Stretch};
    SavedWorld? displayed;
    bool painted;
    readonly Button back,archive,rename,toggle,create,play,backups;
    SavedWorld[] worlds=[];
    bool archived,busy,closed;
    SavedWorld? Selected=>list.SelectedItem as SavedWorld;
    internal SavedWorld? Confirmation{get;private set;}
    internal bool Entered{get;private set;}
    internal SoloMenu(WorldService service,MenuArt? art=null):base(1234,700,art){
        this.service=service;
        GameBackground();
        var title=Caption("SINGLE PLAYER",40);
        var subtitle=Caption("Worlds saved on this computer",17,true,Ash);
        back=CommandButton("‹    MAIN MENU",Close);
        back.Width=157;back.Height=34;back.FontSize=15;
        var headline=Stack(title,Gap(subtitle,2));
        list.Style=(Style)FindResource("MenuList");
        list.ItemContainerStyle=(Style)FindResource("WorldItem");
        list.ItemTemplate=(DataTemplate)FindResource("WorldRow");
        AutomationProperties.SetName(list,"Saved worlds");
        heading=Caption("SAVED WORLDS",18);
        var last=Caption("LAST PLAYED",17);
        var titles=new Border{Height=44,Padding=new(19,0,32,0),Background=(Brush)FindResource("MenuHeading"),Child=Pair(heading,last)};
        var table=new Grid{Height=460,Background=Paint("#E3090909")};
        var dim=Stack();dim.IsHitTestVisible=false;
        for(int i=0;i<5;i++)dim.Children.Add(new Border{BorderThickness=new(0,0,0,1),Height=92,BorderBrush=Paint("#292929")});
        empty=Caption("READING SAVES…",22);empty.TextAlignment=TextAlignment.Center;
        help=Caption("",17,true,Ash);help.TextAlignment=TextAlignment.Center;
        var hint=Stack(empty,Gap(help,9));hint.VerticalAlignment=VerticalAlignment.Center;hint.IsHitTestVisible=false;
        table.Children.Add(dim);table.Children.Add(list);table.Children.Add(hint);
        status=Info("",31,15);
        create=CommandButton("CREATE WORLD",()=>_=Edit(null,false),"MenuAction");
        create.Width=174;create.Height=45;create.FontSize=17;
        rename=CommandButton("RENAME",()=>{if(Selected!=null)_=Edit(Selected,true);});
        archive=CommandButton("ARCHIVE",()=>_=Archive());
        toggle=CommandButton("ARCHIVED",()=>{archived=!archived;Bind();});
        backups=CommandButton("BACKUPS",()=>_=Backups());
        backups.Width=106;backups.Height=35;backups.FontSize=15;
        foreach(var b in new[]{rename,archive,toggle}){b.Height=35;b.Width=b==toggle?148:101;b.FontSize=15;}
        var tools=new StackPanel{Orientation=Orientation.Horizontal};
        foreach(var b in new[]{create,rename,backups,archive})tools.Children.Add(Gap(b,r:9));
        toggle.VerticalAlignment=VerticalAlignment.Center;
        toggle.HorizontalAlignment=HorizontalAlignment.Right;
        var navigation=Pair(toggle,back,172);
        var header=Pair(headline,navigation);
        header.Height=95;
        play=CommandButton("PLAY WORLD",()=>_=Play(),"MenuLarge");
        play.Width=228;play.Height=59;play.FontSize=24;
        var actions=Pair(tools,play);
        var footer=new Border{Background=Paint("#222222"),Height=99,Padding=new(14,0,14,9),Child=Stack(status,actions)};
        var board=new Border{BorderThickness=new(1),BorderBrush=Paint("#393939"),Child=Stack(titles,table,footer)};
        var body=new Grid();body.Children.Add(Stack(header,board));Page(Rail(body,dossier));
        list.SelectionChanged+=(_,_)=>Controls();
        list.MouseDoubleClick+=(_,e)=>{
            if(play.IsEnabled&&e.OriginalSource is DependencyObject source&&ItemsControl.ContainerFromElement(list,source) is ListBoxItem){
                e.Handled=true;_=Play();
            }
        };
        list.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;if(play.IsEnabled)_=Play();}};
        Closing+=(_,e)=>e.Cancel=busy;
        Closed+=(_,_)=>closed=true;
        Controls();
    }
    internal async Task Open(){
        if(busy||closed)return;
        Busy(true);
        try{Set(await service(new("list"),null));}
        catch(Exception e){if(!closed){Bind();Note(status,Message(e),true);}}
        finally{Busy(false);}
    }
    void Busy(bool value){busy=value;if(!closed)Controls();}
    void Details(){
        var row=Selected;
        if(painted&&row==displayed)return;
        displayed=row;painted=true;
        var content=new StackPanel();
        bool saved=row is {Problem:null,Survivor.Length:>0};
        var photo=new Grid{Height=181,ClipToBounds=true,Background=Paint("#191817")};
        if(saved&&Art.Desk!=null)
            photo.Background=new ImageBrush(Art.Desk){Stretch=Stretch.UniformToFill};
        var picture=saved?Art.Portrait(row!.Head):Art.BrightForest??Art.Forest;
        if(picture!=null){
            var card=new Image{Source=picture,Stretch=saved?Stretch.Uniform:Stretch.UniformToFill};
            if(saved){
                card.Margin=new(21,17,21,17);card.RenderTransformOrigin=new(.5,.5);card.RenderTransform=new RotateTransform(-6);
                card.Effect=new System.Windows.Media.Effects.DropShadowEffect{ShadowDepth=5,BlurRadius=9,Opacity=.9};
            }
            RenderOptions.SetBitmapScalingMode(card,BitmapScalingMode.HighQuality);
            photo.Children.Add(card);
        }
        content.Children.Add(photo);
        var details=new StackPanel{Margin=new(16,14,16,17)};
        var title=Caption(saved?row!.Survivor:"Z1",24);
        details.Children.Add(title);
        if(saved){
            if(row!.Respawning)details.Children.Add(Gap(Caption("Ready to respawn",16,true,Ash),6));
            details.Children.Add(new Border{Height=11});
            details.Children.Add(DetailLine("Time played",row.Duration,114));
            details.Children.Add(DetailLine("Zombies killed",row.Zombies.ToString("N0"),114));
            details.Children.Add(DetailLine("Wildlife killed",row.Wildlife.ToString("N0"),114));
        }else{
            var text=Caption(row?.Problem!=null?"Check your saved backups.":row==null?"Choose a world or create a new one.":"Choose your survivor to begin.",17,true,Ash);
            text.TextWrapping=TextWrapping.Wrap;
            details.Children.Add(Gap(text,8));
        }
        content.Children.Add(details);
        dossier.Content=Section(saved?"SURVIVOR":"JUST SURVIVE",content);
    }
    void Controls(){
        Details();
        bool ok=Selected is {Problem:null}&&!busy;
        back.IsEnabled=list.IsEnabled=!busy;
        play.IsEnabled=ok&&!archived;
        play.Content=Selected is {Survivor.Length:0,Problem:null}?"SET UP WORLD":"PLAY WORLD";
        create.IsEnabled=!busy&&!archived;
        toggle.IsEnabled=!busy;
        toggle.Visibility=archived||worlds.Any(w=>w.Archived)?Visibility.Visible:Visibility.Collapsed;
        backups.IsEnabled=!busy&&Selected!=null;
        rename.IsEnabled=archive.IsEnabled=ok;
        if(!busy)Note(status,Selected?.Problem??(archived?"Restore a world to play it again.":""),Selected?.Problem!=null);
    }
    void Set(WorldResult result,string? key=null){
        if(closed)return;
        worlds=result.Rows??throw new IOException("Could not read your saved worlds.");
        Bind(key??result.Key);
    }
    void Bind(string? key=null){
        var shown=worlds.Where(w=>w.Archived==archived).ToList();
        int count=worlds.Length-shown.Count;
        heading.Text=(archived?"ARCHIVED WORLDS":"SAVED WORLDS")+"     "+shown.Count;
        toggle.Content=archived?"SAVED WORLDS":"ARCHIVED ("+count+")";
        archive.Content=archived?"RESTORE":"ARCHIVE";
        list.ItemsSource=shown;
        list.SelectedItem=shown.FirstOrDefault(w=>w.Key==key)??shown.FirstOrDefault(w=>w.Problem==null)??shown.FirstOrDefault();
        if(Selected!=null)list.ScrollIntoView(Selected);
        empty.Text=shown.Count!=0?"":archived?"NO ARCHIVED WORLDS":"NO SAVED WORLDS";
        help.Text=shown.Count!=0?"":archived?"Archived worlds are kept on this computer.":"Choose Create World to start a new survivor on Z1.";
        Controls();
    }
    internal void Example(params SavedWorld[] sample){worlds=sample;Bind();}
    static string Message(Exception e)=>e is IOException?e.Message:"Could not open the world. Return to the main menu and try again.";
    async Task Backups(){
        if(closed||busy||Selected==null||Host?.Current!=this)return;
        var row=Selected;
        Busy(true);
        try{
            var result=await service(new("backups",row.Key),null);
            if(closed)return;
            var menu=new SoloBackups(row.Name,result.Backups??[],Art);
            if(!await Prompt(menu)||closed||menu.Choice==null){Busy(false);return;}
            Note(status,"Verifying your backup and creating a separate world…");
            var copy=await service(new("copy",row.Key,menu.Choice),null);
            if(closed)return;
            archived=false;Set(copy);Busy(false);
            Note(status,"Backup verified. The restored copy is selected.");
        }catch(Exception e){Busy(false);if(!closed)Note(status,Message(e),true);}
    }
    async Task Archive(){
        if(closed||busy||Selected is not {Problem:null} row)return;
        Busy(true);
        try{
            var result=await service(new(archived?"restore":"archive",row.Key),null);
            if(closed)return;
            if(archived)archived=false;
            Set(result,row.Key);
            Busy(false);
            Note(status,row.Archived?"World restored.":"World archived. Open Archived to bring it back.");
        }catch(Exception e){Busy(false);if(!closed)Note(status,Message(e),true);}
    }
    async Task Edit(SavedWorld? row,bool renameOnly){
        if(closed||busy||Host?.Current!=this)return;
        var editor=new WorldEditor(row,renameOnly,Art);
        Busy(true);
        try{
            bool confirmed=await Prompt(editor);
            if(closed||!confirmed){Busy(false);return;}
            if(renameOnly){
                var result=await service(new("rename",row!.Key,editor.WorldName),null);
                Set(result,row.Key);Busy(false);return;
            }
            var choice=row??new SavedWorld("",editor.WorldName,"",0,0,0,false);
            await Start(choice,editor.Character,editor.Head);
        }catch(Exception e){Busy(false);if(!closed)Note(status,Message(e),true);}
    }
    async Task Play(){
        if(closed||busy||archived||Selected is not {Problem:null} row||Host?.Current!=this)return;
        if(row.Survivor.Length==0){await Edit(row,false);return;}
        Busy(true);await Start(row,null,0);
    }
    async Task Start(SavedWorld row,string? character,int head){
        if(closed||Host?.Current!=this){Busy(false);return;}
        var loading=new WorldLoading(row.Name,character??row.Survivor,Art);
        try{
            // Push before the first await, even on a new world or a slow disk.
            Host.Push(loading);
            if(row.Key==""){
                var created=await service(new("create",Name:row.Name),null);
                if(closed)return;
                Set(created);
                row=worlds.Single(w=>w.Key==created.Key);
            }
            var answer=await service(new("play",row.Key,Name:row.Name,Survivor:row.Survivor,Character:character,Head:head),loading.Step);
            if(closed)return;
            if(answer.Entered){Entered=true;return;} // GameSession removes the page at handoff.
            if(!answer.Manual)throw new IOException("H1Z1 did not confirm the connection.");
            Confirmation=row with {Survivor=character??row.Survivor};
            loading.DismissTree();Busy(false);Close();
        }catch(Exception e){
            if(closed)return;
            loading.DismissTree();
            try{Set(await service(new("list"),null),row.Key);}catch{}
            Busy(false);if(!closed)Note(status,Message(e),true);
        }
    }
}

// Only used when the original client has not accepted a prepared ticket.
// The clear rectangle exposes its actual Join button. The user's click
// goes to H1Z1 itself. No synthetic input, window messages or global hooks.
internal sealed class SoloReady:ClientMenu {
    internal SoloReady(SavedWorld world,Action home,MenuArt? art=null):base(924,500,art){
        GameBackground();
        var title=Caption("SINGLE PLAYER",36);
        var back=CommandButton("‹    MAIN MENU",home);back.Width=156;back.Height=33;back.FontSize=15;
        var box=Stack(Caption(world.Name,40),Gap(Caption("Survivor     "+world.Survivor,20,true,Ash),7),
            Gap(Caption("Your world is ready. Choose Join Server below to enter.",20),31));
        var band=new Border{Background=(Brush)FindResource("MenuHeading"),Height=7};
        var info=new Border{Padding=new(28,24,28,30),Background=Paint("#EB070707"),Child=box};
        var page=Stack(Pair(title,back),Gap(band,20),info);page.VerticalAlignment=VerticalAlignment.Center;
        var content=new Grid();content.Children.Add(page);Page(content);
        Closing+=(_,e)=>e.Cancel=true;
    }
    internal static Rect ButtonArea(MenuFrame frame,double sx,double sy){
        double s=frame.StageScale;
        return new((frame.Width/2d+205*s)/sx,(frame.Height/2d+350*s)/sy,190*s/sx,62*s/sy);
    }
    internal override void LayoutForGame(MenuFrame frame,double sx,double sy){
        base.LayoutForGame(frame,sx,sy);
        var stage=new RectangleGeometry(new Rect(0,0,frame.Width/sx,frame.Height/sy));
        Clip=new CombinedGeometry(GeometryCombineMode.Exclude,stage,new RectangleGeometry(ButtonArea(frame,sx,sy)));
    }
}
