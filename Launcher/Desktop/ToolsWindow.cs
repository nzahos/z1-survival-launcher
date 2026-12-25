using System.Windows.Input;
using System.Windows.Controls.Primitives;
using static Survival.Shell;
namespace Survival;
internal sealed class AdminTools:GamePage {
    readonly ITools link;
    readonly MenuData data;
    readonly string who;
    readonly ListBox rows=new(){Height=454};
    readonly TextBox query=new(){MaxLength=80};
    readonly TextBox quantity=new(){Text="1",MaxLength=4,Width=66,TextAlignment=TextAlignment.Center};
    readonly CheckBox ground=new(){Content="Drop nearby",VerticalAlignment=VerticalAlignment.Center};
    readonly TextBlock status=Text("Select an entry. Changes to your world may persist.",13,Muted);
    readonly TextBlock count=Text("",12,Muted,true);
    readonly TextBlock position=Text("",13,Green,true);
    readonly TextBlock amount=Text("",12,Muted);
    readonly Dictionary<string,Button> categories=[];
    readonly Button go,settings;
    string group="Items",peers="";
    bool busy;
    public AdminTools(ITools tools):base(824,754){
        status.MaxHeight=36;status.TextTrimming=TextTrimming.CharacterEllipsis;
        link=tools;
        var self=Permissions.Current(tools)??throw new InvalidOperationException("Only admins can open this menu.");
        who=self.Id;
        data=tools.Menu??throw new InvalidOperationException("Waiting for the admin catalogue.");
        if(link.Roster?.Server!=data.Server)throw new InvalidOperationException("This session ended.");
        go=ButtonOf("Give item",()=>_=Run(),true);go.Width=169;
        settings=ButtonOf("Server settings",()=>_=OpenSettings());
        var bar=Pair(Stack(Text("ADMIN TOOLS",22,TextColor,true),Gap(position,3)),
            Pair(Gap(settings,r:9),ButtonOf("F8   ·   Back to game",Close)));
        var search=Pair(Gap(query,r:12),Gap(count,10));
        query.TextChanged+=(_,_)=>RefreshRows();
        query.ToolTip="Filter by name, item ID or type. Use Ctrl+F to focus.";
        rows.ItemTemplate=(DataTemplate)FindResource("ToolRow");
        rows.SelectionChanged+=(_,_)=>Selected();
        var nav=new StackPanel();
        foreach(string name in new[]{"Items","Crates","Chests","Vehicles","NPCs","Entities","Props","Kits","Teleport","Players","World"}){
            var button=ButtonOf(name,()=>{
                group=name;query.Clear();RefreshRows();
            });
            button.MinHeight=38;button.Height=39;button.Padding=new Thickness(8,3,8,3);
            categories.Add(name,button);nav.Children.Add(Gap(button,b:4));
        }
        var contents=Pair(Gap(nav,r:16),Stack(LabelOf("Find by name, ID or type"),Gap(search,7,10),rows),154,true);
        var controls=Pair(Gap(ground,l:12),Gap(go,l:8));
        var left=Pair(Stack(LabelOf("Count"),Gap(amount,1)),Gap(quantity,l:12));
        var commands=Pair(Gap(left,r:9),controls,205,true);
        var lower=Card(Stack(commands,Gap(status,9)),13);
        SetBody(Gap(Stack(bar,Gap(contents,18,10),lower),18,16,22,22));
        PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape||e.Key==Key.F8){e.Handled=true;if(!e.IsRepeat)Close();}
            else if(e.Key==Key.F&&Keyboard.Modifiers==ModifierKeys.Control){query.Focus();query.SelectAll();e.Handled=true;}
        };
        RefreshRows();RefreshAccess();Loaded+=(_,_)=>query.Focus();
    }
    public void RefreshAccess(){
        var roster=link.Roster;
        var me=roster?.Players.FirstOrDefault(p=>p.Slot==link.Slot&&p.Ready&&p.Admin);
        if(roster==null||me==null||me.Id!=who||roster.Server!=data.Server){Close();return;}
        position.Text="ADMIN    /    "+me.Name+"    /    "+string.Join("   ",me.Pos.Select((v,i)=>"XYZ"[i]+" "+v.ToString("0.0")));
        string keys=string.Join(",",roster.Players.Where(x=>x.Ready).Select(p=>p.Id));
        if(group=="Players"&&keys!=peers)RefreshRows();
        peers=keys;
    }
    void RefreshRows(){
        foreach(var b in categories)Accent(b.Value,b.Key==group);
        IEnumerable<MenuRow> source=data.Rows.Where(r=>r.Group==group);
        if(group=="Players"){
            source=(link.Roster?.Players??[]).Where(p=>p.Id!=who&&p.Ready).SelectMany(p=>new[]{
                new MenuRow("Players","visit-"+p.Id,"Travel to "+p.Name,"Teleport next to this survivor","Travel",1,false),
                new MenuRow("Players","meet-"+p.Id,"Bring "+p.Name+" here","Place this survivor beside you","Bring here",1,false)});
        }
        string q=query.Text.Trim();
        var filtered=source.Where(r=>q.Length==0||r.Name.Contains(q,StringComparison.OrdinalIgnoreCase)||r.Info.Contains(q,StringComparison.OrdinalIgnoreCase)
            ||r.Id.Contains(q,StringComparison.OrdinalIgnoreCase)).OrderBy(x=>x.Name).ToList();
        rows.ItemsSource=filtered;
        if(filtered.Count>0){rows.SelectedIndex=0;rows.ScrollIntoView(filtered[0]);}
        count.Text=filtered.Count+(filtered.Count==1?" result":" results");
        if(filtered.Count==0)Note(status,group=="Players"?"No other survivor is ready.":"No results. Try another search.");
        else if(group=="Crates")Note(status,"Crates last for this life. Unlocked cosmetics stay in your local save.");
        else if(group is "Entities" or "Props" or "Vehicles" or "Chests")Note(status,"Use level, open ground. Leave enough space beside you.");
        else Note(status,"Select an entry. Changes to your world may persist.");
        Selected();
    }
    void Selected(){
        var entry=rows.SelectedItem as MenuRow;
        quantity.Text="1";quantity.IsEnabled=entry?.Max>1;
        amount.Text="Max "+(entry?.Max??1);
        ground.IsEnabled=entry?.Ground==true;ground.IsChecked=false;
        go.Content=entry?.Verb??"Select an entry";go.IsEnabled=entry!=null&&!busy;
    }
    async Task OpenSettings(){
        if(busy||Ended)return;
        if(Permissions.Current(link)?.Id!=who||link.Roster?.Server!=data.Server){Close();return;}
        busy=true;go.IsEnabled=settings.IsEnabled=false;
        Note(status,"Reading this world’s settings…");
        try{
            var response=await link.Send(new(data.Server,Guid.NewGuid().ToString("N"),who,"settings.read",1,false,null));
            if(Ended||Permissions.Current(link)?.Id!=who||link.Roster?.Server!=data.Server){Close();return;}
            if(!response.Ok||response.Settings==null){Note(status,response.Text,true);return;}
            var editor=new AdminSettings(link,who,data.Server,response.Settings);
            await Prompt(editor);
            if(Ended)return;
            if(editor.ReturnToGame){Close();return;}
            Note(status,"Server settings closed. Changes apply to this world only.");
        }catch(Exception e){Note(status,e.Message,true);}
        finally{busy=false;settings.IsEnabled=true;go.IsEnabled=rows.SelectedItem!=null;}
    }
    async Task Run(){
        if(busy||Ended||rows.SelectedItem is not MenuRow row)return;
        if(Ended||Permissions.Current(link)?.Id!=who||link.Roster?.Server!=data.Server){Close();return;}
        if(!int.TryParse(quantity.Text,out var n)||n<1||n>row.Max){Note(status,"Choose a count between 1 and "+row.Max+".",true);return;}
        busy=true;go.IsEnabled=settings.IsEnabled=false;
        try{
            string id=row.Id;string? target=null;
            if(row.Group=="Players"){var parts=id.Split('-',2);id=parts[0];target=parts[1];}
            Note(status,"Waiting for the server…");
            var result=await link.Send(new(data.Server,Guid.NewGuid().ToString("N"),who,id,n,ground.IsChecked==true,target));
            Note(status,result.Text,!result.Ok);
            if(result.Ok)status.Foreground=Green;
        }catch(Exception e){Note(status,e.Message,true);}
        finally{busy=false;settings.IsEnabled=true;go.IsEnabled=rows.SelectedItem!=null;}
    }
}
