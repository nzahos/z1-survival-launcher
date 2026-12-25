using System.Globalization;
using System.Windows.Input;
using static Survival.Shell;
namespace Survival;

// The server owns the schema and validates the complete batch independently.
// Keep the draft local until the administrator reviews a diff and applies it.
internal sealed class AdminSettings:GamePage {
    const string Quick="Quick controls";
    readonly ITools link;
    readonly string who,server;
    SettingsData data;
    readonly Dictionary<int,string> draft=[];
    readonly Dictionary<string,Button> nav=[];
    readonly Dictionary<int,Action> sync=[];
    readonly TextBox search=new(){MaxLength=60,Width=225};
    readonly TextBlock header=Text("",19,TextColor,true),summary=Text("",13,Green,true);
    readonly TextBlock status=Text("",13,Muted,true),detail=Text("",12,Muted);
    readonly TextBlock scope=Text("",12,Green,true);
    readonly StackPanel list=new(),navigation=new();
    readonly ScrollViewer scroll;
    readonly Button apply,discard,undo,defaults,back,reload,clear;
    readonly Grid content;
    string section=Quick;
    bool review,busy,resetting,discardConfirm;
    public bool ReturnToGame{get;private set;}
    static readonly CultureInfo English=CultureInfo.InvariantCulture;
    static readonly Brush Active=Paint("#442025"),ActiveLine=Paint("#E64548");
    static Brush Inactive=>Paint("#343337");
    static string Num(decimal value)=>value.ToString("0.######",English);
    static bool Numeric(string raw,out decimal value)=>decimal.TryParse(raw.Trim().Replace(',','.'),
        NumberStyles.AllowDecimalPoint,English,out value);
    static string Normal(SettingRow r,string value)=>r.Kind=="number"&&Numeric(value,out var n)?Num(n):value.Trim();
    static string Format(SettingRow row,string value){
        if(row.Kind=="toggle")return value=="true"?"On":"Off";
        if(row.Kind=="choice"&&row.Choices!=null&&row.Labels!=null){
            int i=Array.IndexOf(row.Choices,value);
            if(i>=0&&i<row.Labels.Length)return row.Labels[i];
        }
        if(row.Kind=="text")return value.Length==0?"(empty)":value;
        return value+(row.Unit.Length>0?" "+row.Unit:"");
    }
    static Button Small(string label,Action action,double width=0){
        var btn=ButtonOf(label,action);btn.Padding=new Thickness(7,3,7,3);btn.MinHeight=34;btn.Height=35;btn.FontSize=13;
        if(width>0)btn.Width=width;
        return btn;
    }
    static StackPanel LineOf(params UIElement[] elements){
        var host=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        foreach(var item in elements)host.Children.Add(item);
        return host;
    }
    static void Check(SettingsData value) {
        if(value.Rows==null||value.Rows.Length is <1 or >200||string.IsNullOrWhiteSpace(value.Revision)||
            value.Rows.Select(r=>r.Key).Distinct().Count()!=value.Rows.Length||
            value.Rows.Where((r,i)=>i!=r.Index||string.IsNullOrEmpty(r.Group)||r.Name==null||r.Help==null||r.Value==null||
                r.Standard==null||r.Unit==null||r.Kind is not ("toggle" or "number" or "text" or "choice")||
                r.Kind=="number"&&(r.Min==null||r.Max==null||r.Min>r.Max||r.Step<=0)||
                r.Kind=="choice"&&(r.Choices==null||r.Labels==null||r.Choices.Length==0||r.Labels.Length!=r.Choices.Length)).Any())
            throw new InvalidDataException("This host sent incompatible settings. Update both launchers.");
    }
    bool Allowed()=>!Ended&&Permissions.Current(link)?.Id==who&&link.Roster?.Server==server;
    public AdminSettings(ITools tools,string character,string instance,SettingsData settings):base(994,792){
        link=tools;who=character;server=instance;
        if(!Allowed())throw new InvalidOperationException("Admin mode ended.");
        Check(settings);data=settings;
        undo=Small("Undo last apply",()=>Restore(true),119);
        undo.ToolTip="Review the settings from before the last saved change.";
        defaults=Small("All defaults",()=>Restore(false),101);
        defaults.ToolTip="Prepare a review of the original survival settings for every category.";
        back=Small("Back to tools",()=>Leave(false),115);
        var top=Pair(Stack(Text("SERVER SETTINGS",24,TextColor,true),Gap(scope,3)),
            LineOf(undo,Gap(defaults,l:8),Gap(back,l:14)));
        scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Content=list,CanContentScroll=false};
        search.ToolTip="Search all settings by name, section, description or key. Ctrl+F";
        search.TextChanged+=(_,_)=>{if(!resetting){review=false;ShowList(true);}};
        clear=Small("×",()=>{search.Clear();search.Focus();},32);
        clear.ToolTip="Clear search";
        var find=LineOf(Gap(Text("Find",12,Muted,true),10,0,0,7),search,Gap(clear,l:6));
        header.VerticalAlignment=VerticalAlignment.Center;
        var right=new Grid();
        right.RowDefinitions.Add(new RowDefinition{Height=new GridLength(44)});
        right.RowDefinitions.Add(new RowDefinition{Height=new GridLength(42)});
        right.RowDefinitions.Add(new RowDefinition());
        var title=Pair(header,find);right.Children.Add(title);
        summary.VerticalAlignment=VerticalAlignment.Center;
        Grid.SetRow(summary,1);right.Children.Add(summary);Grid.SetRow(scroll,2);right.Children.Add(scroll);
        var navScroll=new ScrollViewer{Content=navigation,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        content=Pair(Gap(navScroll,r:16),right,205,true);content.Height=558;
        reload=Small("Reload",()=>_=Submit(false),74);
        reload.ToolTip="Read the latest saved values. Pending edits are kept for comparison.";
        discard=Small("Discard",Discard,90);
        apply=ButtonOf("Review changes",Commit,true);apply.Width=172;apply.Height=41;apply.Padding=new Thickness(6,4,6,4);
        status.MaxHeight=36;status.TextTrimming=TextTrimming.CharacterEllipsis;detail.MaxHeight=33;
        var bar=Card(Pair(Gap(Stack(status,Gap(detail,3)),r:12),LineOf(reload,Gap(discard,l:7),Gap(apply,l:10))),12);
        SetBody(Gap(Stack(top,Gap(content,15,13),bar),17,15,22,22));
        PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape||e.Key==Key.F8){
                e.Handled=true;if(e.IsRepeat)return;
                if(review&&e.Key==Key.Escape){review=false;ShowList(true);}
                else Leave(e.Key==Key.F8);
            }
            if(e.Key==Key.F&&Keyboard.Modifiers==ModifierKeys.Control&&!busy){
                if(review){review=false;ShowList(true);}
                search.Focus();search.SelectAll();e.Handled=true;
            }
        };
        BuildNavigation();ShowList(true);
    }
    void BuildNavigation(){
        navigation.Children.Clear();nav.Clear();
        scope.Text="F8    /    ADMIN    ·    "+data.Profile.ToUpperInvariant()+"    /    "+data.Rows.Length+" SETTINGS";
        foreach(string group in new[]{Quick}.Concat(data.Rows.Select(x=>x.Group).Distinct())){
            var button=Small(group,()=>SelectGroup(group));button.Height=38;button.FontSize=13.6;
            nav[group]=button;navigation.Children.Add(Gap(button,b:4));
        }
    }
    void SelectGroup(string group){
        if(busy)return;
        resetting=true;search.Clear();resetting=false;section=group;review=false;ShowList(true);
    }
    string Current(SettingRow row)=>draft.GetValueOrDefault(row.Index,row.Value);
    void Change(SettingRow row,string input){
        if(busy||resetting)return;
        var value=Normal(row,input);
        if(value==row.Value)draft.Remove(row.Index);else draft[row.Index]=value;
        sync.GetValueOrDefault(row.Index)?.Invoke();
        Footer();
    }
    string? ErrorFor(SettingRow r){
        var v=Current(r);
        if(r.Kind=="number"&&(!Numeric(v,out var n)||n<r.Min||n>r.Max||
            (decimal.Truncate(r.Step)==r.Step&&decimal.Truncate(n)!=n)))
            return r.Name+" needs "+Num(r.Min!.Value)+"–"+Num(r.Max!.Value)+" "+r.Unit+".";
        if(r.Kind=="text"&&(v.Length>120||v.Contains('<')||v.Contains('>')||v.Any(char.IsControl)))return "Use plain text for "+r.Name+".";
        return null;
    }
    string Summary(){
        string Get(string k){
            var r=data.Rows.FirstOrDefault(f=>f.Key==k);
            return r==null?"":Current(r);
        }
        decimal N(string k)=>Numeric(Get(k),out var n)&&n>=0&&n<=100000?n:0;
        string Span(decimal min)=>min>=1440?Num(decimal.Round(min/1440,2))+" days":min>=60?Num(decimal.Round(min/60,2))+" h":Num(min)+" min";
        if(review)return "Check the old and new values. Applying updates this world for every player.";
        if(search.Text.Trim().Length>0)return "Searching every section. Edits stay in your draft until you apply them.";
        if(section=="Decay & upkeep"||section==Quick){
            var tick=N("decay.decayTickInterval");
            string home=Get("survivalRules.structureDecay")=="true"?
                "Base lifetime ≈ "+Span(tick*N("decay.constructionDamageTicks")*N("decay.ticksToFullDecay")):"Base decay off";
            string car=Get("survivalRules.vehicleDecay")=="true"?"Vehicle wear every "+Span(tick*N("decay.vehicleDamageTicks")):"Vehicle decay off";
            return home+"     /     "+car+"     ·     active server time";
        }
        return section switch{
            "Time & weather"=>"World-wide lighting. Turn dynamic weather off to choose a fixed sky.",
            "Repair box"=>"Enter the cost of one repair. Use zero to omit an ingredient. Keep at least one.",
            "Loot & cleanup"=>Get("worldobjects.hasCustomLootRespawnTime")=="true"?"Custom restocking is on. Existing loot expires on the cleanup schedule.":"Restock timing currently follows player population.",
            "Zombies & AI"=>"Population limits affect new spawns. Reducing a cap leaves existing NPCs alive.",
            "Building"=>"Building rules apply to new placements. Existing structures stay in place.",
            _=>"These settings apply to everyone in this world. Individual rows show when they take effect."
        };
    }

    void Footer(){
        discardConfirm=false;
        int n=draft.Count;
        var problem=data.Rows.Where(r=>draft.ContainsKey(r.Index)).Select(ErrorFor).FirstOrDefault(s=>s!=null);
        summary.Text=Summary();
        foreach(var (group,button) in nav){
            int changed=data.Rows.Count(r=>(group==Quick?r.Popular:r.Group==group)&&draft.ContainsKey(r.Index));
            button.Content=group+(changed==0?"":"  ·  "+changed);
            Accent(button,!review&&search.Text.Length==0&&section==group);
        }
        undo.IsEnabled=!busy&&data.Rows.Any(r=>r.Previous!=null&&r.Previous!=r.Value);
        defaults.IsEnabled=reload.IsEnabled=back.IsEnabled=!busy;
        apply.IsEnabled=!busy&&n>0&&(!review||problem==null);
        apply.Content=review?"Apply to world":n==0?"Review changes":"Review "+n+(n==1?" change":" changes");
        discard.Content=review?"Edit draft":"Discard";
        discard.IsEnabled=!busy&&(review||n>0);
        content.IsEnabled=!busy;
        Note(status,problem??(n==0?"All changes saved":n+(n==1?" pending change":" pending changes")),problem!=null);
        if(n==0)status.Foreground=Green;
        detail.Text=review?"Select a row to edit it. Esc returns to your draft.":"Ctrl+F searches all settings. F8 returns to H1Z1.";
    }
    FrameworkElement Editor(SettingRow row,Action changed){
        var initial=Current(row);
        if(row.Kind=="toggle"){
            var b=Small("",()=>{
                Change(row,Current(row)=="true"?"false":"true");
            },104);
            void PaintState(){
                bool on=Current(row)=="true";
                b.Content=on?"●   On":"○   Off";b.Background=on?Active:Ink;
                b.Foreground=on?TextColor:Muted;b.BorderBrush=on?ActiveLine:Inactive;
            }
            sync[row.Index]=()=>{PaintState();changed();};PaintState();
            return b;
        }
        if(row.Kind=="choice"){
            var choices=row.Choices!;
            // Inline choices keep every setting inside the client surface.
            int index=Math.Max(0,Array.IndexOf(choices,initial));
            var label=Text(row.Labels![index],13,TextColor,true);
            label.TextAlignment=TextAlignment.Center;label.Width=148;label.VerticalAlignment=VerticalAlignment.Center;
            void Switch(int direction){
                index=(index+direction+choices.Length)%choices.Length;
                label.Text=row.Labels![index];Change(row,choices[index]);
            }
            var prev=Small("‹",()=>Switch(-1),32);var next=Small("›",()=>Switch(1),32);
            System.Windows.Automation.AutomationProperties.SetName(prev,"Previous "+row.Name);
            System.Windows.Automation.AutomationProperties.SetName(next,"Next "+row.Name);
            return LineOf(prev,Gap(label,l:4,r:4),next);
        }
        if(row.Kind=="text"){
            var field=new TextBox{Text=initial,Width=236,MaxLength=120,ToolTip=row.Help};
            field.TextChanged+=(_,_)=>Change(row,field.Text);return field;
        }
        var input=new TextBox{Text=initial,Width=90,TextAlignment=TextAlignment.Center,MaxLength=12,
            ToolTip=Num(row.Min!.Value)+"–"+Num(row.Max!.Value)+" "+row.Unit};
        input.TextChanged+=(_,_)=>Change(row,input.Text);
        void Step(int direction){
            decimal v=Numeric(input.Text,out var n)?n:decimal.Parse(row.Value,English);
            input.Text=Num(Math.Clamp(v+direction*row.Step,row.Min.Value,row.Max.Value));
        }
        input.PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Up||e.Key==Key.Down){Step(e.Key==Key.Up?1:-1);e.Handled=true;}
        };
        var minus=Small("−",()=>Step(-1),32);minus.FontSize=19;
        var plus=Small("+",()=>Step(1),32);plus.FontSize=18;
        var stepper=LineOf(minus,Gap(input,l:4,r:4),plus);
        var unit=Text(row.Unit,12,Muted,true);unit.VerticalAlignment=VerticalAlignment.Center;
        return LineOf(stepper,Gap(unit,l:8));
    }
    FrameworkElement BuildRow(SettingRow row){
        var name=Text(row.Name,15,TextColor,true);
        var help=Text(row.Help,12.8,Muted);
        var tag=Text("",11.5,Muted,true);
        var reset=Small("Reset",()=>{
            Change(row,row.Standard);ShowList(false);
        },58);
        reset.ToolTip="Default  ·  "+Format(row,row.Standard);
        var left=Stack(name,Gap(help,3),Gap(tag,5));
        var area=new ContentControl{VerticalAlignment=VerticalAlignment.Center};
        var box=Card(Pair(Gap(left,r:12),LineOf(area,Gap(reset,l:12))),12);
        void StyleRow(){
            bool changed=draft.ContainsKey(row.Index);
            var error=ErrorFor(row);
            box.BorderBrush=error!=null?Error:changed?Notice:Line;
            name.Foreground=changed?Notice:TextColor;
            tag.Foreground=error!=null?Error:changed?Notice:Muted;
            tag.Text=error??((row.When=="Live"?"LIVE":row.When.ToUpperInvariant())+
                "    ·    "+(changed?"Saved  "+Format(row,row.Value):"Default  "+Format(row,row.Standard)));
            reset.IsEnabled=Current(row)!=row.Standard;
        }
        sync[row.Index]=StyleRow;
        area.Content=Editor(row,StyleRow);
        StyleRow();
        return Gap(box,b:7,r:6);
    }
    FrameworkElement Diff(SettingRow row){
        var old=Text(Format(row,row.Value),14,Muted,true);
        var after=Text(Format(row,Current(row)),14,Green,true);
        var summaryLine=Pair(Gap(old,r:12),Pair(Gap(Text("→",17,Muted),r:12),after,30,true),235,true);
        var block=Stack(Text(row.Group.ToUpperInvariant()+"    /    "+row.Name,14,TextColor,true),Gap(summaryLine,6),
            Gap(Text(ErrorFor(row)??row.When,12,ErrorFor(row)==null?Muted:Error),4));
        var edit=Small("Edit",()=>FocusRow(row),65);
        var item=Card(Pair(Gap(block,r:12),edit),13);
        item.Cursor=Cursors.Hand;
        item.MouseLeftButtonUp+=(_,e)=>{if(!e.Handled){FocusRow(row);e.Handled=true;}};
        return Gap(item,b:7,r:6);
    }
    void FocusRow(SettingRow row){
        SelectGroup(row.Group);
        int i=Array.IndexOf(data.Rows.Where(r=>r.Group==row.Group).ToArray(),row);
        if(i>=0&&i<list.Children.Count)((FrameworkElement)list.Children[i]).BringIntoView();
    }
    void ShowList(bool start){
        double offset=start?0:scroll.VerticalOffset;
        sync.Clear();list.Children.Clear();
        string q=search.Text.Trim();
        bool Match(string s)=>s.Contains(q,StringComparison.OrdinalIgnoreCase);
        var matches=data.Rows.Where(r=>review?draft.ContainsKey(r.Index):
            q.Length>0?Match(r.Name)||Match(r.Group)||Match(r.Help)||Match(r.Key)||Match(r.Unit):
            section==Quick?r.Popular:r.Group==section).ToList();
        header.Text=review?"Review changes":q.Length>0?"Search results  ·  "+matches.Count:section+"  ·  "+matches.Count;
        search.IsEnabled=!review;clear.IsEnabled=!review&&q.Length>0;
        foreach(var row in matches)list.Children.Add(review?Diff(row):BuildRow(row));
        if(matches.Count==0)list.Children.Add(Card(Text(review?"No changes to review.":"No matches. Try “decay”, “zombie” or “time”.",15,Muted)));
        scroll.ScrollToVerticalOffset(offset);Footer();
    }
    void Restore(bool previous){
        if(busy)return;
        draft.Clear();
        foreach(var row in data.Rows){
            var v=previous?row.Previous:row.Standard;
            if(v!=null&&v!=row.Value)draft[row.Index]=v;
        }
        review=draft.Count>0;ShowList(true);
        Note(status,review?(previous?"Review previous values":"Review original defaults"):"Already at the requested settings.");
    }
    void Commit(){
        if(busy||draft.Count==0)return;
        if(!review){review=true;ShowList(true);return;}
        _=Submit(true);
    }
    void Discard(){
        if(review){review=false;ShowList(true);return;}
        draft.Clear();ShowList(false);
    }
    void Leave(bool game){
        if(busy)return;
        if(draft.Count>0&&!discardConfirm){
            discardConfirm=true;
            Note(status,"Unsaved changes. Repeat to leave without applying.",true);
            return;
        }
        ReturnToGame=game;Close();
    }
    async Task Submit(bool save){
        if(busy||!Allowed())return;
        var pending=draft.ToDictionary(i=>i.Key.ToString(English),i=>i.Value);
        var request=new Request(server,Guid.NewGuid().ToString("N"),who,save?"settings.apply":"settings.read",1,false,null,
            save?data.Revision:null,save?pending:null);
        if(JsonSerializer.SerializeToUtf8Bytes(new{op="action",request},Files.Options).Length>4096){
            Note(status,"Too much text for one update. Shorten the message or apply fewer edits.",true);return;
        }
        busy=true;Footer();Note(status,save?"Applying changes…":"Checking current settings…");
        string message="";bool success=false;
        try {
            var reply=await link.Send(request);
            if(!Allowed()||!IsVisible)return;
            message=reply.Text;
            if(reply.Ok&&reply.Settings!=null){
                Check(reply.Settings);
                if(reply.Settings.Rows.Length!=data.Rows.Length||
                    data.Rows.Any(r=>reply.Settings.Rows[r.Index].Key!=r.Key))throw new InvalidDataException("Settings changed. Reopen the menu.");
                data=reply.Settings;
                if(save)draft.Clear();
                else foreach(int i in draft.Keys.ToArray())if(draft[i]==data.Rows[i].Value)draft.Remove(i);
                review=!save&&draft.Count>0;
                BuildNavigation();
                if(!save&&review)message="Latest values loaded. Review the draft against them.";
                success=true;
            }
        }catch(Exception ex){message=ex.Message;}
        finally{
            busy=false;
            if(IsVisible){
                ShowList(success);Note(status,message,!success);
                if(success)status.Foreground=Green;
                else detail.Text="Reload before retrying. Your draft is still here.";
            }
        }
    }
    // File-only layout fixtures. Never open a window or send a request.
    internal void Examples(string folder){
        Preview(Path.Combine(folder,"settings.png"));
        SelectGroup("Decay & upkeep");
        Change(data.Rows.First(r=>r.Key=="decay.decayTickInterval"),"10");
        Change(data.Rows.First(r=>r.Key=="survivalRules.vehicleDecay"),"false");
        ShowList(true);Preview(Path.Combine(folder,"decay.png"));
        SelectGroup("Time & weather");Preview(Path.Combine(folder,"sky.png"));
        review=true;ShowList(true);Preview(Path.Combine(folder,"review.png"));
    }
}
