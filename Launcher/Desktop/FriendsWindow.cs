using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
namespace Survival;
internal record SavedSurvivor(string Slot,string Name);
internal record HostOptions(int MaxPlayers=8) {
    internal static string Settings=>Path.Combine(Files.State("coop"),"hosting.json");
    internal static bool TryRead(string text,out int limit){
        text=text.Trim();
        if(string.IsNullOrEmpty(text)){limit=0;return true;}
        return int.TryParse(text,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out limit)&&limit>=0;
    }
}
// Manage the server's saved logins. Player names are for display only.
internal sealed class FriendsWindow:Shell {
    readonly ListBox names=new(){Height=386};
    readonly TextBox search=new(){Height=38,MaxLength=70};
    readonly ComboBox filter=new(){Height=38,VerticalContentAlignment=VerticalAlignment.Center};
    readonly TextBlock note=Text("",13,Muted),total=LabelOf("Players"),mode=Text("",13,Muted);
    readonly TextBlock identity=Text("",21,TextColor,true),character=Text("",14,Muted);
    readonly TextBlock activity=Text("",13,Muted),role=Text("",13,TextColor,true),explain=Text("",13,Muted);
    readonly TextBlock empty=Text("No matching players",15,Muted,true);
    readonly Button grant,strip,reset,kick,ban,revoke,restore;
    readonly string directory;
    string FileName=>Path.Combine(directory,"friends.json");
    readonly string? address;
    readonly bool preview;
    readonly Func<string,bool>? confirmFixture;
    readonly DispatcherTimer? update;
    List<FriendInfo> people=[];
    HostPerson[] members=[];
    PlayerRules rules=PlayerRules.Initial;
    JoinBoard? board;
    bool locked,refreshing,working,unavailable;
    string? pendingRevision,pendingKick;
    long sent;
    HostPerson? Selected=>(names.SelectedItem as ListBoxItem)?.Tag as HostPerson;
    internal FriendsWindow(string? ip,bool hosting,bool preview=false,string? dataPath=null,Func<string,bool>? confirmation=null):base(904,676){
        Title=Brand.Name+"   /   Players";WindowStartupLocation=WindowStartupLocation.CenterOwner;ShowInTaskbar=false;
        directory=dataPath??Files.State("coop");
        confirmFixture=dataPath==null?null:confirmation;
        locked=hosting;address=ip;this.preview=preview;
        foreach(var option in new[]{"All players","Online","Admins","Banned","Offline"})filter.Items.Add(option);
        filter.SelectedIndex=0;filter.ToolTip="Show a group of players";
        System.Windows.Automation.AutomationProperties.SetName(filter,"Player filter");
        System.Windows.Automation.AutomationProperties.SetName(search,"Find player or survivor");
        search.ToolTip="Search by name, survivor or player number";
        var hint=Text("Find player or survivor",13,Muted);
        hint.IsHitTestVisible=false;hint.VerticalAlignment=VerticalAlignment.Center;
        var field=new Grid();field.Children.Add(search);field.Children.Add(Gap(hint,l:12));
        search.TextChanged+=(_,_)=>{hint.Visibility=search.Text.Length>0?Visibility.Hidden:Visibility.Visible;Render(first:true);};
        filter.SelectionChanged+=(_,_)=>Render(first:true);
        var list=new Grid();list.Children.Add(names);list.Children.Add(empty);
        empty.IsHitTestVisible=false;empty.HorizontalAlignment=HorizontalAlignment.Center;empty.VerticalAlignment=VerticalAlignment.Center;
        names.SelectionChanged+=(_,_)=>{if(!refreshing)Details();};
        grant=ButtonOf("Promote",()=>Change(RuleChange.Promote),true);
        strip=ButtonOf("Revoke admin",()=>Change(RuleChange.Revoke));
        reset=ButtonOf("Use default",()=>Change(RuleChange.Reset));
        foreach(var command in new[]{grant,strip,reset})command.Padding=new(5,4,5,4);
        kick=ButtonOf("Kick",Kick);
        ban=ButtonOf("Ban",()=>Change(Selected!=null&&rules.Banned.Contains(Selected.Slot)?RuleChange.Unban:RuleChange.Ban));
        ban.Foreground=Notice;
        revoke=ButtonOf("Revoke login",()=>Login(false));
        restore=ButtonOf("Copy recovery code",()=>Login(true));
        foreach(var line in new[]{identity,character,role,activity}){
            line.TextTrimming=TextTrimming.CharacterEllipsis;line.TextWrapping=TextWrapping.NoWrap;
        }
        note.MinHeight=38;note.MaxHeight=38;note.TextTrimming=TextTrimming.CharacterEllipsis;
        mode.VerticalAlignment=VerticalAlignment.Center;
        total.VerticalAlignment=VerticalAlignment.Center;
        explain.Height=40;explain.TextTrimming=TextTrimming.CharacterEllipsis;
        var left=Stack(Pair(Gap(field,r:8),filter,143),Gap(list,10));
        var right=Card(Stack(identity,Gap(character,3),Gap(activity,7,14),
            new Border{Background=Line,Height=1},Gap(role,12,6),explain,Gap(Across(grant,strip,reset),8),
            Gap(Across(kick,ban),8,15),new Border{Height=1,Background=Line},Gap(LabelOf("Login recovery"),12,5),
            Text("Stop hosting to replace a lost login. Recovery preserves the survivor and invalidates the old code.",12.5,Muted),
            Gap(Pair(Gap(revoke,r:8),restore,191),10)),16);
        var header=Hero("Manage access to your hosted world",99,"Players",horizon:.26);
        var done=ButtonOf("Done",Close);done.IsCancel=true;
        var content=Stack(Pair(total,mode),Gap(Pair(Gap(left,r:15),right,392),11),Gap(Pair(Gap(note,r:8),done,128),15));
        SetBody(Stack(header,Gap(content,14,8,22,22)));
        if(preview){Example();return;}
        Refresh();
        update=Clock(800,Refresh);
        Closed+=(_,_)=>update.Stop();
    }
    void Example(){
        string Id(char c)=>"friend"+new string(c,20)+"2e7"+c;
        string a=Id('4'),b=Id('8'),c=Id('1'),d=Id('6'),e=Id('3');
        const long date=1482422340000;
        var ids=new[]{a,b,c,d,e};
        var labels=new[]{"Robin","Jules","Willow","Austin","Taylor"};
        people=ids.Select((id,i)=>new FriendInfo(id,labels[i],"",date-i*3600000,false)).ToList();
        rules=PlayerRules.Initial.WithPlayer(b,RuleChange.Promote).WithPlayer(d,RuleChange.Ban);
        board=new("sample",[a,b],Connections:[new(a,"a"),new(b,"b")]);
        members=HostPerson.Merge(people,[new("host","Harbor"),new(a,"Maple"),new(b,"Juniper"),new(c,"Birch"),new(d,"Ash")],
            ids.Select((id,i)=>new PlayerVisit(id,labels[i],date-i*3600000,date+9000000-i*60000)).ToArray(),board,
            new Roster("sample",date,[new("host","Harbor","",false,true,[],true),new(a,"Maple","",false,true,[],true),
                new(b,"Juniper","",true,true,[],true)]),rules);
        Render(a);
        Note(note,"Everyone joins in normal survival mode. Promoted players can type /admin to enable F8.");
    }
    internal void PreviewBanned(string file){
        if(!preview)throw new InvalidOperationException();
        filter.SelectedIndex=3;
        Note(note,"A ban blocks this login on this server. The survivor stays saved.");
        Preview(file);
    }
    List<T> Rows<T>(string name){
        var file=Path.Combine(directory,name+".json");
        return File.Exists(file)?Files.Read<List<T>>(file)??throw new IOException("Could not load player history."):[];
    }
    internal void Refresh(){
        if(working||preview)return;
        try{
            var owner=Files.Read<Lease>(Path.Combine(directory,"owner.json"));
            var held=owner!=null||File.Exists(Path.Combine(directory,"owner.json"))||File.Exists(Path.Combine(directory,"operation.json"));
            var live=owner==null?null:Files.Read<JoinBoard>(Path.Combine(directory,"pending.json"));
            if(live?.Server!=owner?.Id)live=null;
            if(live?.PolicyError==true)throw new IOException("Host paused guest access. Check the saved player rules.");
            var roster=live==null?null:Files.Read<Roster>(Path.Combine(directory,"players.json"));
            if(roster!=null&&Files.Now-roster.At>3500)roster=null;
            var active=PlayerRules.Load(directory);
            var guests=Rows<FriendInfo>("friends");
            var list=HostPerson.Merge(guests,Rows<SavedSurvivor>("seats"),Rows<PlayerVisit>("visits"),live,roster,active);
            bool changed=unavailable||held!=locked||rules.Revision!=active.Revision||board?.Server!=live?.Server||!members.SequenceEqual(list);
            board=live;people=guests;rules=active;locked=held;members=list;
            if(unavailable||note.Text=="")Note(note,"Everyone joins in normal survival mode. Promoted players can type /admin to enable F8.");
            unavailable=false;
            if(changed||names.Items.Count==0&&search.Text==""&&filter.SelectedIndex==0)Render();
            if(pendingKick!=null&&board?.Kick?.Id==pendingKick){
                pendingKick=null;
                Note(note,board.Kick.Ok?"Player kicked. They can reconnect.":"The selected connection is no longer active.",!board.Kick.Ok);
                Details();
            }
            if(pendingRevision!=null&&(board?.Revision==pendingRevision||!locked)){
                pendingRevision=null;
                Note(note,locked?"Server confirmed the new player permissions.":"Player permissions saved for the next start.");
                Details();
            }
            if((pendingKick!=null||pendingRevision!=null)&&Files.Now-sent>12000){
                Note(note,"The host has not confirmed this action. Check the server log and player list.",true);
                pendingKick=pendingRevision=null;Details();
            }
        }catch(Exception e){
            unavailable=true;Note(note,e.Message,true);Details();
        }
    }
    void Render(string? preferred=null,bool first=false){
        var selected=preferred??Selected?.Slot;
        refreshing=true;
        try{
            names.Items.Clear();
            string query=search.Text.Trim();
            total.Text=members.Count(p=>p.Connected)+" ONLINE     /     "+members.Length+" SAVED";
            mode.Text=rules.AllowEveryone?"Everyone can use /admin unless revoked":"Only the host and promoted players can use /admin";
            mode.Foreground=rules.AllowEveryone?Notice:Muted;
            foreach(var p in members){
                if(query.Length>0&&!($"{p.Name} {p.Survivor} {p.Identifier}".Contains(query,StringComparison.OrdinalIgnoreCase)))continue;
                bool visible=filter.SelectedIndex switch{
                    1=>p.Connected,2=>p.Host||rules.Admins.Contains(p.Slot)||p.Active,
                    3=>rules.Banned.Contains(p.Slot),4=>!p.Connected,_=>true
                };
                if(!visible)continue;
                var title=Text(p.Name,15,TextColor,true);
                title.TextWrapping=TextWrapping.NoWrap;title.TextTrimming=TextTrimming.CharacterEllipsis;
                var state=Text(p.State(rules),12.5,rules.Banned.Contains(p.Slot)||p.LoginRevoked?Notice:p.Connected?Green:Muted,true);
                state.HorizontalAlignment=HorizontalAlignment.Right;
                var info=Text((p.Survivor??"No survivor yet")+"    /    "+p.Role(rules)+(p.Host?"":"    ·    "+p.Identifier),12.5,Muted);
                info.TextWrapping=TextWrapping.NoWrap;info.TextTrimming=TextTrimming.CharacterEllipsis;
                var row=new ListBoxItem{Tag=p,Content=Stack(Pair(Gap(title,r:8),state),Gap(info,2))};
                System.Windows.Automation.AutomationProperties.SetName(row,p.Name+" "+info.Text+" "+state.Text);
                names.Items.Add(row);
                if(p.Slot==selected)names.SelectedItem=row;
            }
            empty.Text=members.Length==0?"Players appear after they connect":"No matching players";
            empty.Visibility=names.Items.Count==0?Visibility.Visible:Visibility.Collapsed;
            if(names.SelectedIndex<0&&names.Items.Count>0&&(first||selected==null))names.SelectedIndex=0;
            if(names.SelectedIndex>=0)names.ScrollIntoView(names.SelectedItem);
        }finally{refreshing=false;}
        Details();
    }
    void Details(){
        var p=Selected;
        bool banned=p!=null&&rules.Banned.Contains(p.Slot);
        bool canEdit=p is {Host:false}&&!unavailable&&pendingRevision==null&&pendingKick==null;
        bool allowed=p!=null&&rules.Allowed(p.Slot);
        bool custom=p!=null&&(rules.Admins.Contains(p.Slot)||rules.Denied.Contains(p.Slot));
        identity.Text=p==null?"Select a player":p.Name+"    "+p.Identifier;
        identity.ToolTip=identity.Text;
        character.Text=p==null?"Find a login in the player list.":"Survivor    "+(p.Survivor??"None yet");
        character.ToolTip=character.Text;
        activity.Text=p==null?"":p.State(rules)+"     ·     "+(p.Connected||p.Last<=0?"First joined   "+Date(p.First):"Last joined   "+Date(p.Last));
        activity.ToolTip=p==null?null:"First joined   "+Date(p.First)+"\nLast joined   "+Date(p.Last);
        role.Text=p==null?"Admin access":banned?"Banned":p.LoginRevoked?"Login revoked":p.Active?"Admin mode active":
            allowed?"Can use /admin":"Normal survival";
        role.Foreground=banned||p?.LoginRevoked==true?Notice:allowed?Green:TextColor;
        explain.Text=p==null?"Promote, revoke, kick or ban a player here.":
            p.Host?"You always keep access to /admin as the local host.":
            banned?"This login cannot join. Unbanning restores access to the saved survivor.":
            p.LoginRevoked?"This login needs a recovery code before joining.":
            !custom&&rules.AllowEveryone?"Promote keeps access when you turn off Allow everyone. Revoke admin blocks it now.":
            allowed?"Revoke admin turns off F8 and blocks /admin even when everyone else has access.":
            "Promote this player to let them type /admin and use F8. They still spawn in survival mode.";
        bool editable=canEdit&&!banned&&p?.LoginRevoked==false;
        grant.IsEnabled=editable&&!rules.Admins.Contains(p!.Slot);
        Accent(grant,grant.IsEnabled);
        strip.IsEnabled=editable&&allowed;
        reset.IsEnabled=editable&&custom;
        reset.ToolTip="Follow the server’s Allow everyone setting. Remove this player’s individual admin rule.";
        ban.Content=banned?"Unban":"Ban";ban.IsEnabled=canEdit;
        kick.IsEnabled=canEdit&&!banned&&p?.Session!=null;
        kick.ToolTip="End only this connection. They may rejoin.";
        ban.ToolTip=banned?"Allow this login to return.":"Block this login until you lift the ban.";
        restore.IsEnabled=canEdit&&!locked&&!banned&&address!=null;
        revoke.IsEnabled=canEdit&&!locked&&!banned&&!p!.LoginRevoked;
    }
    static string Date(long value)=>value>0&&value<=253402300799999?DateTimeOffset.FromUnixTimeMilliseconds(value).ToLocalTime().ToString("MMM d, yyyy   HH:mm"):"Unknown";
    void Confirm(string question,string detail,Action action){
        if(working||preview||unavailable||pendingKick!=null||pendingRevision!=null||Selected is not {Host:false} p)return;
        working=true;
        try{
            string prompt=question+" "+p.Name+" "+p.Identifier+"?\n\n"+detail;
            if(!(confirmFixture?.Invoke(prompt)??(MessageBox.Show(this,prompt,Brand.Name,
                MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)))return;
            action();
        }catch(Exception e){Note(note,e.Message,true);}
        finally{working=false;Refresh();}
    }
    void Change(RuleChange change){
        if(Selected is not HostPerson p)return;
        var (question,detail)=change switch{
            RuleChange.Promote=>("Grant admin access to","They can enable F8 and change the world and server settings, even with Allow everyone off."),
            RuleChange.Revoke=>("Revoke admin for","This turns off active admin mode and blocks /admin until you change their access."),
            RuleChange.Reset=>("Use the server default for","Their admin access will follow Allow everyone."),
            RuleChange.Ban=>("Ban","This disconnects the player and blocks this login until you unban it. Their survivor stays saved. A different installation can use a new login."),
            _=>("Unban","They can reconnect using this login. The server’s default admin rule applies.")
        };
        Confirm(question,detail,()=>{
            var next=rules.WithPlayer(p.Slot,change).Save(directory);
            pendingRevision=next.Revision;sent=Files.Now;
            Note(note,"Saved. Waiting for the server to apply this change…");
        });
    }
    void Kick(){
        if(Selected is not {Session:string session} p||board==null)return;
        var server=board.Server;
        Confirm("Kick","This ends their current connection. They can join again.",()=>{
            pendingKick=PlayerRules.Kick(directory,server,p.Slot,session);sent=Files.Now;
            Note(note,"Waiting for the server to disconnect this player…");Details();
        });
    }
    void Login(bool recovery){
        if(Selected is not {Host:false} chosen||locked||rules.Banned.Contains(chosen.Slot))return;
        Confirm(recovery?"Replace login and copy a recovery code for":"Revoke login for",
          "Their old login will stop working. Their survivor stays saved."+(recovery?" Send the code privately to its original owner.":""),()=>{
            using var gate=FriendGate.Enter(directory);
            var host=Invite.Load();
            using var certificate=X509Certificate2.CreateFromPem(host.Cert);
            string pin=certificate.GetCertHashString(HashAlgorithmName.SHA256).ToLowerInvariant();
            string token="";
            if(chosen.Legacy){
                int index=int.Parse(chosen.Slot[5..])-1;
                Invite.Rotate(index);
                token=Invite.Load().Secrets[index];
            }else{
                var latest=Files.Read<List<FriendInfo>>(FileName)??throw new IOException("Refresh the player list.");
                if(!latest.SequenceEqual(people))throw new IOException("The player list changed. Review it and try again.");
                int i=people.FindIndex(v=>v.Slot==chosen.Slot);
                if(i<0)throw new IOException("This login is unavailable.");
                var item=people[i] with {Access=Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)),Revoked=!recovery};
                if(recovery)token=Invite.FriendToken(host,item);
                latest[i]=item;Files.Write(FileName,latest);
            }
            if(recovery){
                Clipboard.SetText(new Invite(address!,chosen.Slot,pin,token).Code);
                Note(note,"Private recovery code copied. Ask them to use Multiplayer → Edit → Paste beside the IP, then Save.");
            }else Note(note,"Previous login revoked. Use Ban to block this login on the server.");
        });
    }
}

// Only the local host can change access. The setting is independent of
// the live Max players field, config presets and gameplay admin rights.
internal sealed class HostPasswordWindow:Shell {
    readonly PasswordBox first=Input(),repeat=Input();
    readonly TextBlock status=Text("",13,Muted);
    readonly Button save,cancel;
    readonly Button? remove;
    bool busy;
    internal static PasswordBox Input()=>new(){MaxLength=128,Background=Ink,Foreground=TextColor,CaretBrush=TextColor,
        BorderBrush=Line,Padding=new(10,6,10,6),VerticalContentAlignment=VerticalAlignment.Center,MinHeight=40};
    internal HostPasswordWindow(bool current):base(510,current?466:420){
        Title="H1Z1 Launcher   /   Server password";
        WindowStartupLocation=WindowStartupLocation.CenterOwner;ShowInTaskbar=false;
        save=ButtonOf(current?"Change password":"Set password",()=>_=Change(false),true);save.IsDefault=true;
        cancel=ButtonOf("Cancel",Close);
        var label=Text(current?"Change server password":"Set a server password",23,TextColor,true);
        var help=Text("Players enter it at the H1Z1 main menu. Share it privately. Admin access is managed separately.",14,Muted);
        status.MinHeight=47;
        Note(status,"Use a unique phrase with at least 12 characters. Don’t reuse your Steam password.");
        var panel=Stack(label,Gap(help,7,12),LabelOf(current?"New password":"Server password"),Gap(first,5,10),
            LabelOf("Type it again"),Gap(repeat,5),Gap(status,9,5),Across(cancel,save));
        if(current){
            remove=ButtonOf("Remove password",()=>_=Change(true));
            panel.Children.Add(Gap(remove,8));
        }
        SetBody(Gap(panel,16,8,22,22));
        Loaded+=(_,_)=>first.Focus();
        Closing+=(_,e)=>{if(busy)e.Cancel=true;};
        Closed+=(_,_)=>{first.Clear();repeat.Clear();};
        PreviewKeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Escape){e.Handled=true;if(!busy)Close();}};
    }
    async Task Change(bool clearing){
        if(busy)return;
        if(clearing&&MessageBox.Show(this,"Anyone who can reach this server can request a login. Remove the password?",
            "Remove password",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        if(!clearing&&first.Password!=repeat.Password){Note(status,"The two passwords don’t match. Type them again.",true);repeat.SelectAll();repeat.Focus();return;}
        busy=true;save.IsEnabled=cancel.IsEnabled=repeat.IsEnabled=first.IsEnabled=false;
        if(remove!=null)remove.IsEnabled=false;
        try{
            var value=clearing?null:first.Password;
            Note(status,"Saving access settings…");
            await Task.Run(()=>{
                var entry=value==null?null:ServerLock.From(value);
                using var gate=FriendGate.Enter(Files.State("coop"));
                Invite.ChangePassword(entry);
            });
            busy=false;DialogResult=true;
        }catch(FormatException e){Note(status,e.Message,true);}
        catch(Exception){Note(status,"Couldn’t save the password. Stop the host and check the installation folder.",true);}
        finally{
            busy=false;save.IsEnabled=cancel.IsEnabled=repeat.IsEnabled=first.IsEnabled=true;
            if(remove!=null)remove.IsEnabled=true;
        }
    }
}
