using System.Security.Authentication;
using System.ComponentModel;
using System.Windows.Input;
using System.Windows.Data;
using System.Collections.ObjectModel;
using static Survival.Shell;
namespace Survival;

// Keep guest passwords confined to the prompt and the current connection.
internal sealed class ServerPassword:ClientMenu {
    readonly PasswordBox input;
    readonly TextBlock status;
    readonly Button unlock;
    readonly CancellationTokenSource stop;
    readonly Func<string,CancellationToken,Task> verify;
    bool busy,closed;
    internal ServerPassword(Bookmark server,CancellationToken parent,Func<string,CancellationToken,Task> callback,
        MenuArt? art=null):base(816,166,art){
        verify=callback;
        stop=CancellationTokenSource.CreateLinkedTokenSource(parent);
        input=Field(new PasswordBox{MaxLength=128,CaretBrush=Brushes.White,SelectionBrush=Brushes.DarkRed},"Server password");
        var name=Caption(server.Name,20,true);name.TextAlignment=TextAlignment.Center;
        var host=Caption(server.Address,14,true,Ash);host.TextAlignment=TextAlignment.Center;
        unlock=CommandButton("UNLOCK",()=>_=Submit());unlock.IsDefault=true;
        status=Info("Enter the server password.\nNever enter your Steam password.");
        var field=Stack(Caption("SERVER PASSWORD",15),Gap(input,5));
        var details=Stack(name,Gap(host,4));
        Fields(Stack(Pair(Gap(details,5,r:22),field,374),Gap(status,9,1),Choices(unlock)));
        Loaded+=(_,_)=>input.Focus();
        Closed+=(_,_)=>{closed=true;input.Clear();stop.Cancel();stop.Dispose();};
    }
    async Task Submit(){
        if(busy||closed)return;
        if(string.IsNullOrWhiteSpace(input.Password)){Note(status,"Enter the server password.",true);input.Focus();return;}
        busy=true;
        input.IsEnabled=unlock.IsEnabled=false;
        try{
            Note(status,"Checking the password…");
            await verify(input.Password,stop.Token);
            if(!closed)DialogResult=true;
        }catch(PasswordRequired e){if(!closed)Note(status,e.Message,true);}
        catch(AuthenticationException){if(!closed)Note(status,"The server identity changed. Check the address with the host.",true);}
        catch(OperationCanceledException){if(!closed)Note(status,"The server took too long. Check the address and try again.",true);}
        catch(Exception e){if(!closed)Note(status,e is IOException?e.Message:"Couldn’t contact the server. Check the host and try again.",true);}
        finally{
            busy=false;
            if(!closed){input.Clear();input.IsEnabled=unlock.IsEnabled=true;input.Focus();}
        }
    }
}

internal sealed class ServerDetails:ClientMenu {
    readonly TextBox name,address;
    readonly TextBlock status;
    Invite? recovery;
    internal Bookmark? Result;
    readonly Bookmark? old;
    internal ServerDetails(Bookmark? edit=null,MenuArt? art=null):base(816,166,art){
        old=edit;
        TextBox Box(int max,string title)=>Field(new TextBox{MaxLength=max,CaretBrush=Brushes.White,
            SelectionBrush=Brushes.DarkRed,TextWrapping=TextWrapping.NoWrap},title);
        name=Box(40,"Server name (optional)");address=Box(32,"IP address");
        if(edit!=null){name.Text=edit.Name;address.Text=edit.Address;}
        status=Info("Enter the host’s IP address with or without :31117.");
        var paste=CommandButton("PASTE",()=>{
            try{PasteAddress(Clipboard.GetText());}
            catch(Exception){Note(status,"Copy the address or recovery code first.",true);}
        });
        paste.Width=75;
        paste.ToolTip="Paste an IP address or a survivor recovery code from your host.";
        // A private code must never appear in either visible field, even
        // briefly or as a truncated prefix after a normal Ctrl+V.
        foreach(var field in new[]{address,name}){
            DataObject.AddPastingHandler(field,(_,e)=>{
                if(e.DataObject.GetData(DataFormats.UnicodeText) is not string text||!text.Contains('|'))return;
                e.CancelCommand();
                PasteAddress(text);
            });
        }
        address.TextChanged+=(_,_)=>{
            if(recovery!=null&&address.Text!=recovery.Address){
                recovery=null;
                Note(status,"The address changed. Paste the recovery code again to restore a survivor.");
            }
        };
        var ok=CommandButton(edit==null?"ADD SERVER":"SAVE",Save);ok.IsDefault=true;
        var ip=Stack(Caption("IP ADDRESS",15),Gap(Pair(address,Gap(paste,l:7)),5));
        var alias=Stack(Caption("SERVER NAME (OPTIONAL)",15),Gap(name,5));
        Fields(Stack(Pair(Gap(ip,r:20),alias,350),Gap(status,9,1),Choices(ok)));
        Loaded+=(_,_)=>{address.Focus();address.SelectAll();};
        Closed+=(_,_)=>recovery=null;
    }
    internal void PasteAddress(string text){
        try{
            if(text.Contains('|')){
                var key=Invite.Parse(text);
                recovery=key;address.Text=key.Address;
                Note(status,"Recovery code ready. Save to restore your survivor.");
            }else{
                var row=Book.New("",text);
                recovery=null;address.Text=row.Address;
                Note(status,"Check the address and choose a server name.");
            }
            name.Focus();
        }catch(FormatException){Note(status,"Copy an IP address or a complete recovery code from your host.",true);}
    }
    void Save(){
        try{
            var row=Book.New(name.Text,string.IsNullOrWhiteSpace(address.Text)?recovery?.Address??"":address.Text,old,recovery);
            row=row with {LastPlayed=Files.Now};
            Book.Local.Save(row,old);Result=row;DialogResult=true;
        }catch(Exception e){Note(status,e.Message,true);}
    }
}
internal sealed class RemoveServer:ClientMenu {
    internal RemoveServer(Bookmark row,MenuArt? art=null):base(816,166,art){
        var name=Caption(row.Name,20,true);name.TextAlignment=TextAlignment.Center;
        var host=Caption(row.Address,14,true,Ash);host.TextAlignment=TextAlignment.Center;
        var ok=CommandButton("REMOVE",()=>DialogResult=true);
        var ask=Info("Remove this server from your list?\nThis PC keeps your protected player login for this host.",55,15);
        var choices=Choices(ok);
        Fields(Stack(name,Gap(host,2),Gap(ask,0,4),choices));
        // Make the safe action the keyboard default for this destructive choice.
        Loaded+=(_,_)=>choices.Children[1].Focus();
    }
}
internal sealed class MultiplayerMenu:ClientMenu {
    internal sealed class Row(Bookmark data,bool local=false):INotifyPropertyChanged {
        public bool Local{get;}=local;
        public string Address=>Local?"This computer":Data.Address;
        public Bookmark Data{get;}=data;
        public string Name=>Data.Name;
        public string Access=>Info==null?Status:Info.Banned?"Banned":Local&&Info.Password?"Password protected":Info.Password?Info.Paired?"Password entered":"Password required":"Open";
        public string Spoken=>$"{Name}, {Address}, {Status}, {Access}, {Count} players, {Latency}";
        public Visibility Lock=>Info?.Password==true?Visibility.Visible:Visibility.Collapsed;
        public string Status{get;private set;}="Checking…";
        public string Count=>Info?.Population??"—";
        public string Latency=>Local?"Local":Info==null?"—":Info.Ms+" ms";
        public Brush Color{get;private set;}=Ash;
        public ServerInfo? Info{get;private set;}
        public event PropertyChangedEventHandler? PropertyChanged;
        long allowAt;
        public void Show(ServerInfo? info,string? reason=null){
            allowAt=info is {WaitSeconds:>0}?Environment.TickCount64+1000L*info.WaitSeconds:0;
            Update(info,reason);
        }
        internal bool Countdown(long now){
            if(Info is not {WaitSeconds:>0} value)return false;
            int remaining=(int)Math.Clamp((allowAt-now+999)/1000,0,value.WaitSeconds);
            if(remaining==value.WaitSeconds)return false;
            Update(value with {WaitSeconds=remaining},null);return true;
        }
        void Update(ServerInfo? info,string? reason){
            Info=info;
            Status=info==null?reason??"Offline":info.Banned?"Banned":info.Available==0?"Full":info.Taken?"In use":
                info.WaitSeconds>0?$"Wait {info.WaitSeconds}s":"Online";
            Color=info?.Banned==true?Warning:info!=null?Brushes.White:reason==null?Paint("#999999"):Warning;
            PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(null));
        }
    }
    internal static Row? ThisHost(){
        var state=Files.State("coop");
        var owner=Files.Read<Lease>(Path.Combine(state,"owner.json"));
        if(owner?.Mode!="server")return null;
        var host=Files.Read<HostState>(Path.Combine(state,"status.json"));
        var row=new Row(new Bookmark("My private server","127.0.0.1"),true);
        if(host==null||host.Id!=owner.Id||host.Pid!=owner.Pid||Files.Now-host.Updated>13000||host.SaveFailed){
            row.Show(null,"Unavailable");return row;
        }
        if(host.State!="ready"){row.Show(null,host.State=="starting"?"Starting…":"Saving…");return row;}
        var access=Files.Read<Invites>(Path.Combine(state,"invitations.json"));
        int room=host.Capacity==0?1:Math.Max(0,host.Capacity-host.InWorld);
        row.Show(new ServerInfo("info",1,1537083,host.InWorld,host.Capacity,room){
            Direct=true,Paired=true,Password=access is {Password:true}&&access.Server==host.Id,Taken=host.LocalPresent,WaitSeconds=host.WaitSeconds
        });
        return row;
    }
    readonly Func<Row?> local;
    readonly Func<List<Bookmark>> savedServers;
    readonly Func<Row,Task>? selectServer;
    readonly ListBox list=new(){Height=533};
    readonly Grid table=new(){Background=Paint("#111111"),Height=536,ClipToBounds=true};
    readonly ContentControl commands=new(){HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
    readonly Border footer;
    readonly ContentControl details=new(){HorizontalContentAlignment=HorizontalAlignment.Stretch};
    (Row? Row,ServerInfo? Info,string? Status)? lastDetails;
    GamePage? fields;
    internal GamePage? FieldsInUse=>fields;
    readonly ObservableCollection<Row> rows=[];
    readonly ListCollectionView view;
    readonly List<Button> headings=[];
    readonly TextBlock message,empty;
    readonly Button add,edit,remove,copy,connect,refresh,cancel;
    readonly DispatcherTimer timer;
    readonly CancellationTokenSource lifetime=new();
    CancellationTokenSource? waiting;
    CancellationTokenSource? scan;
    bool busy,closed,dialogOpen,selecting;
    internal bool DirectoryChanged{get;private set;}
    int order=-1;
    bool descending;
    string? noticeFor;
    Row? Selected=>list.SelectedItem as Row;
    public MultiplayerMenu(bool addNow=false,MenuArt? art=null,Func<Row,Task>? select=null,Func<Row?>? readLocal=null,Func<List<Bookmark>>? saved=null):base(1126,738,art) {
        selectServer=select;local=readLocal??ThisHost;savedServers=saved??Book.Local.List;
        GameBackground();
        add=CommandButton("ADD SERVER",()=>Edit(null),"MenuAction");
        edit=CommandButton("EDIT",()=>Edit(Selected?.Data));
        remove=CommandButton("REMOVE",Remove);
        copy=CommandButton("COPY IP",Copy);
        connect=CommandButton("ENTER PASSWORD",()=>_=OpenSelected(),"MenuAction");
        cancel=CommandButton("CANCEL",Back);
        refresh=CommandButton("REFRESH",()=>{noticeFor=null;_=Refresh(true);});
        list.Style=(Style)FindResource("MenuList");
        list.ItemContainerStyle=(Style)FindResource("MenuItem");
        list.ItemTemplate=(DataTemplate)FindResource("ServerRow");
        view=new ListCollectionView(rows);list.ItemsSource=view;
        message=Info("",32,15);
        list.SelectionChanged+=(_,_)=>Controls();
        list.MouseDoubleClick+=(_,e)=>{
            if(connect.IsEnabled&&e.OriginalSource is DependencyObject source&&ItemsControl.ContainerFromElement(list,source) is ListBoxItem)
                _=OpenSelected();
        };
        list.PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Enter){e.Handled=true;if(connect.IsEnabled)_=OpenSelected();}
        };
        var header=new StackPanel{Orientation=Orientation.Horizontal,Background=Brushes.Black};
        header.Children.Add(new Border{Width=40,Background=(Brush)FindResource("MenuHeading"),
            BorderBrush=Paint("#111111"),BorderThickness=new(0,0,1,0)});
        foreach(var (caption,width) in new[]{("NAME",256),("IP ADDRESS",170),("STATUS",126),("PLAYERS",126),("PING",82)}){
            int column=headings.Count;
            var button=CommandButton(caption,()=>Sort(column),"MenuHeader");
            button.Width=width;headings.Add(button);header.Children.Add(button);
        }
        empty=Caption("NO SAVED SERVERS",18,false,Ash);empty.HorizontalAlignment=HorizontalAlignment.Center;
        empty.IsHitTestVisible=false;
        var shade=new StackPanel{IsHitTestVisible=false};
        for(int i=0;i<13;i++)shade.Children.Add(new Border{Height=40,Margin=new(0,0,0,1),Background=Brushes.Black});
        list.VerticalAlignment=VerticalAlignment.Top;
        table.Children.Add(shade);table.Children.Add(list);table.Children.Add(empty);
        var bar=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center,Orientation=Orientation.Horizontal};
        foreach(var (button,width) in new[]{(add,147),(edit,76),(remove,91),(copy,94),(refresh,94),(connect,178),(cancel,87)}){
            button.Width=width;
            if(button!=add&&button!=connect){button.Height=31;button.FontSize=14;}
            bar.Children.Add(Gap(button,l:4,r:4));
        }
        footer=new Border{Height=82,Background=Paint("#222222"),Padding=new(10,4,10,6),Child=Stack(message,Gap(bar,3))};
        commands.Content=footer;
        var board=new Border{BorderThickness=new(1),BorderBrush=Paint("#333333"),Background=Brushes.Black,
            Child=Stack(header,table,commands)};
        var home=CommandButton("‹    MAIN MENU",()=>{
            if(selecting)return;
            waiting?.Cancel();DismissTree();
        });
        home.Width=158;home.Height=32;home.FontSize=15;
        var title=Caption("MULTIPLAYER",37);
        var heading=Pair(title,home);heading.Height=78;
        Page(Rail(Stack(heading,board),details));
        PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape){e.Handled=true;Back();}
        };
        Closing+=(_,e)=>{if(busy){e.Cancel=true;waiting?.Cancel();}};
        // Keep a two-second admission delay from looking like a twelve-
        // second freeze. Count locally, then let the host verify admission.
        long nextRefresh=Environment.TickCount64+12000;
        timer=Clock(500,()=>{
            if(!IsVisible||busy||dialogOpen||fields!=null)return;
            long now=Environment.TickCount64;bool changed=false;
            foreach(var row in rows)changed|=row.Countdown(now);
            if(changed)Controls();
            if(now>=nextRefresh){nextRefresh=now+12000;_=Refresh(true);}
        });
        Closed+=(_,_)=>{closed=true;fields?.DismissTree();lifetime.Cancel();timer.Stop();};
        Loaded+=async (_,_)=>{
            Load();
            if(addNow){await Dispatcher.Yield(DispatcherPriority.Loaded);if(!closed)Edit(null);return;}
            if(Selected!=null)list.Focus();else add.Focus();
            await Refresh();
        };
        Controls();
    }
    void Back(){
        if(selecting)return;
        if(fields!=null){fields.Close();return;}
        if(busy)waiting?.Cancel();else if(!closed)Close();
    }
    // The same table stays on screen. The command strip expands in place
    // into address, password or removal fields. No desktop popup is used.
    internal Task<bool> ShowFields(GamePage form){
        if(fields!=null||closed||form.Ended)throw new InvalidOperationException("This menu is no longer available.");
        fields=form;
        table.Height=452;list.Height=449;list.IsEnabled=false;
        foreach(var button in headings)button.IsEnabled=false;
        commands.Content=form;
        if(Selected!=null)list.ScrollIntoView(Selected);
        form.Closed+=(_,_)=>{
            fields=null;
            commands.Content=footer;
            table.Height=536;list.Height=533;
            if(!closed){Controls();if(Selected!=null)list.Focus();else add.Focus();}
        };
        return form.Completion;
    }
    void Sort(int column){
        if(busy)return;
        descending=order==column&&!descending;order=column;
        for(int i=0;i<headings.Count;i++)headings[i].Tag=i!=column?null:descending?"down":"up";
        var selected=Selected;
        view.CustomSort=Comparer<Row>.Create((a,b)=>{
            static uint Ip(Bookmark row){
                uint value=0;
                foreach(var part in row.Address.Split('.'))value=(value<<8)+byte.Parse(part);
                return value;
            }
            int compare=column switch{
                1=>Ip(a.Data).CompareTo(Ip(b.Data)),
                2=>string.CompareOrdinal(a.Status,b.Status),
                3=>Nullable.Compare(a.Info?.Total,b.Info?.Total),
                4=>Nullable.Compare(a.Info?.Ms,b.Info?.Ms),
                _=>StringComparer.CurrentCultureIgnoreCase.Compare(a.Name,b.Name)
            };
            return compare==0?string.CompareOrdinal(a.Data.Address,b.Data.Address):descending?-compare:compare;
        });
        if(selected!=null){list.SelectedItem=selected;list.ScrollIntoView(selected);}
    }
    void Tell(string text,bool error=false){
        noticeFor=Selected?.Data.Address??"";
        Note(message,text,error);
    }
    void Details(){
        var row=Selected;
        var info=row?.Info;
        var state=(row,info,row?.Status);
        if(lastDetails==state)return;
        lastDetails=state;
        var scene=new Grid{Height=175,ClipToBounds=true,Background=Paint("#191817")};
        if((Art.BrightForest??Art.Forest) is {} view){
            scene.Background=new ImageBrush(view){Stretch=Stretch.UniformToFill,AlignmentX=AlignmentX.Right};
        }
        if(row!=null){
            var status=Caption(row.Status,18);
            var band=new StackPanel{Orientation=Orientation.Horizontal};
            var person=info==null||info.Banned?Art.GrayMan:Art.GreenMan;
            if(person!=null)band.Children.Add(new Image{Source=person,Width=28,Height=28,Margin=new(0,0,4,0)});
            band.Children.Add(status);
            scene.Children.Add(new Border{Child=band,VerticalAlignment=VerticalAlignment.Bottom,Background=Paint("#BA000000"),
                Padding=new(10,5,16,5),HorizontalAlignment=HorizontalAlignment.Left});
        }
        var body=new StackPanel{Margin=new(16,16,16,15)};
        var title=Caption(row?.Name??"Play with friends",23);
        title.TextWrapping=TextWrapping.Wrap;title.MaxHeight=57;
        title.LineHeight=28;title.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;
        body.Children.Add(title);
        if(row!=null)body.Children.Add(Gap(Caption(row.Address,16,true,Ash),5));
        body.Children.Add(new Border{Height=15});
        if(row==null||info==null){
            var advice=Caption(row==null?"Choose Add Server and paste the address from your host.":
                row.Status=="Checking…"?"Checking this server…":
                row.Status=="Identity changed"?"Check the address with your host before reconnecting.":
                row.Status=="Wrong version"?"Check that everyone has the same game version.":
                row.Local?"Wait for your server to finish starting or saving.":"Make sure your host is online, then choose Refresh.",17,true,Ash);
            advice.TextWrapping=TextWrapping.Wrap;
            body.Children.Add(advice);
        }else{
            body.Children.Add(DetailLine("Map","Z1"));
            body.Children.Add(DetailLine("Players",info.Capacity==0?info.Total+" online":info.Total+" of "+info.Capacity,164));
            body.Children.Add(DetailLine("Access",info.Banned?"Banned":info.Password?
                (info.Paired&&!row.Local?"Unlocked":"Password"):"Open"));
            if(!row.Local&&info.Paired&&!info.Banned){
                string name=info.Avatar?.Name??"";
                if(name.Length is >0 and <=20&&!name.Any(char.IsControl))
                    body.Children.Add(DetailLine("Survivor",name,168));
                else if(info.Avatar==null)body.Children.Add(DetailLine("Survivor","Create new"));
            }
        }
        details.Content=Section("SERVER DETAILS",Stack(scene,body));
    }
    void Controls(){
        bool chosen=Selected!=null;
        Details();
        if(fields!=null)return;
        add.Style=(Style)FindResource(chosen?"MenuSmall":"MenuAction");
        add.Height=chosen?31:37;add.FontSize=chosen?14:18;
        edit.IsEnabled=copy.IsEnabled=remove.IsEnabled=Selected is {Local:false}&&!busy;
        list.IsEnabled=add.IsEnabled=!busy;
        foreach(var button in headings)button.IsEnabled=!busy;
        refresh.IsEnabled=!busy&&scan==null;
        var info=Selected?.Info;
        bool ready=info?.Paired==true;
        connect.Content=selecting?"LOADING…":busy?"CHECKING…":info?.Banned==true?"BANNED":ready?"SELECT SERVER":
            info==null?"CHECK SERVER":info.Password?"ENTER PASSWORD":"CONNECT";
        connect.Visibility=chosen?Visibility.Visible:Visibility.Collapsed;
        cancel.Visibility=busy&&!selecting?Visibility.Visible:Visibility.Collapsed;
        foreach(var button in new[]{edit,copy,remove})
            button.Visibility=chosen&&!busy&&Selected?.Local!=true?Visibility.Visible:Visibility.Collapsed;
        refresh.Visibility=chosen&&!busy?Visibility.Visible:Visibility.Collapsed;
        connect.IsEnabled=chosen&&!busy&&(Selected?.Local!=true||info!=null)&&info is not {Banned:true} and not {Available:0} and not {Taken:true} and not {WaitSeconds:>0};
        empty.Visibility=rows.Count==0?Visibility.Visible:Visibility.Collapsed;
        if(noticeFor!=null&&noticeFor!=(Selected?.Data.Address??""))noticeFor=null;
        if(!busy&&noticeFor==null){
            string description=!chosen?"Use ADD SERVER to save a server by IP address.":
                info==null?Selected!.Status=="Checking…"?"Checking server status…":"Check the address or try again when the host is online.":
                info.Banned?"The host has banned this login. Only the host can lift the ban.":
                info.Taken?"Your survivor is already in the game.":info.Available==0?"This server is full.":
                info.WaitSeconds>0?"Wait for the next connection slot.":
                ready?"Select this server to choose a survivor and join.":
                info.Password?"This server requires a password.":"Connect to add your survivor on the main menu.";
            Note(message,description);
        }
    }
    void Load(string? select=null){
        try{
            var prior=rows.ToDictionary(x=>x.Data);
            var host=local();
            List<Bookmark> entries;
            try{entries=savedServers();}
            catch(IOException ex){
                rows.Clear();if(host!=null)rows.Add(host);
                if(host!=null)list.SelectedItem=host;
                Tell(ex.Message,true);Controls();return;
            }
            if(entries.SequenceEqual(rows.Where(r=>!r.Local).Select(r=>r.Data))&&Selected?.Data.Address==select&&
               (host==null)==!rows.Any(r=>r.Local)){
                if(host!=null)rows.Single(r=>r.Local).Show(host.Info,host.Status);
                return;
            }
            rows.Clear();
            if(host!=null)rows.Add(host);
            foreach(var e in entries)rows.Add(prior.GetValueOrDefault(e)??new Row(e));
            list.SelectedItem=rows.FirstOrDefault(r=>r.Data.Address==select)??list.Items.Cast<Row>().FirstOrDefault();
            if(Selected!=null)list.ScrollIntoView(Selected);
        }catch(Exception e){Tell(e.Message,true);}
        Controls();
    }
    async Task Refresh(bool reload=false,bool restart=false){
        if(busy||closed||scan!=null&&!restart)return;
        var previous=scan;
        using var batch=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        scan=batch;previous?.Cancel();
        if(reload)Load(Selected?.Data.Address);
        Controls();
        try{
            await Discovery.Scan(list.Items.Cast<Row>().Where(row=>!row.Local).ToArray(),r=>r.Data,(row,info,error)=>
                row.Show(info,error switch{AuthenticationException=>"Identity changed",InvalidDataException=>"Wrong version",_=>null}),
                Controls,batch.Token);
        }catch(OperationCanceledException){}
        finally{
            if(scan==batch){
                scan=null;
                if(!closed){
                    if(order>=2&&!busy&&!dialogOpen){
                        var selected=Selected;view.Refresh();
                        if(selected!=null)list.SelectedItem=selected;
                    }
                    Controls();
                }
            }
        }
    }
    async void Edit(Bookmark? row){
        if(busy||closed||dialogOpen||fields!=null||row!=null&&Selected?.Local==true)return;
        dialogOpen=true;
        try{
            var edit=new ServerDetails(row,Art);
            if(await ShowFields(edit)&&!closed&&edit.Result!=null){
                DirectoryChanged=true;
                Load(edit.Result.Address);
                if(Selected?.Data==edit.Result)_=OpenSelected(true);
            }
        }finally{dialogOpen=false;}
    }
    void Copy(){
        try{
            if(Selected==null)return;
            Clipboard.SetText(Selected.Data.Address);Tell("Copied "+Selected.Data.Address+".");
        }catch(Exception e){Tell(e.Message,true);}
    }
    async void Remove(){
        if(dialogOpen||busy||fields!=null||Selected is not Row row||row.Local)return;
        dialogOpen=true;
        try{
            if(!await ShowFields(new RemoveServer(row.Data,Art))||closed)return;
            Book.Local.Remove(row.Data);DirectoryChanged=true;Load();Tell("Server removed from this list.");
        }catch(Exception e){Tell(e.Message,true);}
        finally{dialogOpen=false;}
    }
    internal void Example(){
        int i=0;
        foreach(var (name,online,n) in new[]{("Pleasant Valley",true,3),("Ranchito",false,0),("Pine Ridge",true,0),("The Old Mill",true,8),("Cranberry",true,5)}){
            var r=new Row(new(name,"192.168.1."+(++i+20)));
            int limit=i==1?12:i==3?0:i==5?32:8;
            r.Show(online?new ServerInfo("info",1,1537083,n,limit,n==8?0:4){Ms=3+i*13,Direct=true,Password=i is 1 or 4 or 5,Paired=i==5||i==3}:null);rows.Add(r);
        }
        list.SelectedIndex=0;Controls();
    }
    async Task SelectServer(Row row,CancellationToken token){
        token.ThrowIfCancellationRequested();
        Tell("Loading survivors…");
        selecting=true;Controls();
        try{if(selectServer!=null)await selectServer(row);}
        finally{selecting=false;}
    }
    async Task OpenSelected(bool savedNow=false){
        if(busy||closed)return;
        if(Selected is not Row row){Close();return;}
        if(fields!=null||row.Info is {Banned:true} or {Available:0} or {Taken:true} or {WaitSeconds:>0})return;
        bool returnToMenu=false;
        busy=true;scan?.Cancel();Controls();
        using var session=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        waiting=session;
        try{
            var data=row.Data;
            if(row.Local||row.Info?.Paired==true&&!savedNow){
                if(row.Info==null)throw new IOException("Wait for the host to come online.");
                await SelectServer(row,session.Token);returnToMenu=true;return;
            }
            Tell("Checking "+row.Name+"…");
            var info=await Discovery.Query(data,session.Token);
            session.Token.ThrowIfCancellationRequested();
            row.Show(info);
            if(info.Banned)throw new IOException("The host has banned this login.");
            if(info.Taken)throw new IOException("Your survivor is already in the game.");
            if(info.WaitSeconds>0)throw new IOException("The host is loading another player. Wait for the countdown to finish.");
            if(info.Available==0)throw new IOException("Server full. Try again when someone leaves.");
            if(!info.Paired){
                async Task Grant(string? value,CancellationToken ct){
                    var unlocked=await Discovery.Unlock(Book.Local,data,info,value,ct);
                    ct.ThrowIfCancellationRequested();
                    DirectoryChanged=true;
                    Load(unlocked.Row.Address);Selected?.Show(unlocked.Info);
                }
                if(info.Password){
                    Tell("This server requires a password.");
                    var prompt=new ServerPassword(data,session.Token,Grant,Art);
                    if(!await ShowFields(prompt)){
                        if(!closed)Tell("The server is saved. Enter its password when you’re ready.");
                        return;
                    }
                }else await Grant(null,session.Token);
            }
            if(closed)return;
            if(Selected is not {Info.Paired:true} selected||selected.Data.Address!=data.Address)
                throw new IOException("The server selection changed. Check the list and try again.");
            await SelectServer(selected,session.Token);
            returnToMenu=true;
        }catch(OperationCanceledException){
            if(!closed)Tell(session.IsCancellationRequested?"Cancelled.":"Check the host address and TCP 31117.",!session.IsCancellationRequested);
        }catch(AuthenticationException){if(!closed)Tell("Server identity changed. Check the address with the host.",true);}
        catch(Exception e){if(!closed)Tell(e is IOException?e.Message:"Server offline. Try Refresh after the host starts.",true);}
        finally{
            waiting=null;busy=false;
            // A user cancellation during a network operation must not
            // swallow the normal close after a successful unlock.
            if(!closed&&returnToMenu)Close();
            else if(!closed){Controls();_=Refresh(true,true);}
        }
    }
}
