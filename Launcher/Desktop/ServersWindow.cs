using System.Security.Authentication;
using System.ComponentModel;
using System.Windows.Input;
using System.Windows.Data;
using System.Collections.ObjectModel;
namespace Survival;

// Keep guest passwords confined to the prompt and the current connection.
internal sealed class EnterPasswordWindow:ClientMenu {
    readonly PasswordBox input;
    readonly TextBlock status;
    readonly Button unlock;
    readonly CancellationTokenSource stop;
    readonly Func<string,CancellationToken,Task> verify;
    bool busy,closed;
    internal EnterPasswordWindow(Bookmark server,CancellationToken parent,Func<string,CancellationToken,Task> callback,
        MenuArt? art=null):base(380,213,art){
        verify=callback;
        stop=CancellationTokenSource.CreateLinkedTokenSource(parent);
        input=Field(new PasswordBox{MaxLength=128,CaretBrush=Brushes.White,SelectionBrush=Brushes.DarkRed},"Server password");
        var name=Caption(server.Name,20,true);name.TextAlignment=TextAlignment.Center;
        var host=Caption(server.Address,14,true,Ash);host.TextAlignment=TextAlignment.Center;
        unlock=CommandButton("UNLOCK",()=>_=Submit());unlock.IsDefault=true;
        status=Info("Enter the server password.\nNever enter your Steam password.");
        Page(Stack(Caption("SERVER PASSWORD"),Gap(name,9),Gap(host,0,10),input,Gap(status,7,6),Choices(unlock)),true);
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

internal sealed class EditServerWindow:ClientMenu {
    readonly TextBox name,address;
    readonly TextBlock status;
    Invite? recovery;
    internal Bookmark? Result;
    readonly Bookmark? old;
    internal EditServerWindow(Bookmark? edit=null,MenuArt? art=null):base(400,246,art){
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
        Page(Stack(Caption(edit==null?"ADD SERVER":"EDIT SERVER"),Gap(Caption("IP ADDRESS",14),15,4),Pair(address,Gap(paste,l:7)),
            Gap(Caption("SERVER NAME (OPTIONAL)",14),10,4),name,Gap(status,10,0),Choices(ok)),true);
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
internal sealed class RemoveServerWindow:ClientMenu {
    internal RemoveServerWindow(Bookmark row,MenuArt? art=null):base(400,214,art){
        var name=Caption(row.Name,20,true);name.TextAlignment=TextAlignment.Center;
        var host=Caption(row.Address,14,true,Ash);host.TextAlignment=TextAlignment.Center;
        var ok=CommandButton("REMOVE",()=>DialogResult=true);
        var ask=Info("Remove this server from your list?\nYou’ll need a recovery code from the host to use the same survivor again.",67,15);
        var choices=Choices(ok);
        Page(Stack(Caption("REMOVE SERVER"),Gap(name,10),host,Gap(ask,10,8),choices),true);
        // Make the safe action the keyboard default for this destructive choice.
        Loaded+=(_,_)=>choices.Children[1].Focus();
    }
}
internal sealed class ServersWindow:ClientMenu {
    internal sealed class Row(Bookmark data):INotifyPropertyChanged {
        public Bookmark Data{get;}=data;
        public string Name=>Data.Name;
        public string Access=>Info==null?Status:Info.Password?Info.Paired?"Password entered":"Password required":"Open";
        public string Spoken=>$"{Name}, {Data.Address}, {Status}, {Access}, {Count} players, {Latency}";
        public Visibility Lock=>Info?.Password==true?Visibility.Visible:Visibility.Collapsed;
        public string Status{get;private set;}="Checking…";
        public string Count=>Info?.Population??"—";
        public string Latency=>Info==null?"—":Info.Ms+" ms";
        public Brush Color{get;private set;}=Ash;
        public ServerInfo? Info{get;private set;}
        public event PropertyChangedEventHandler? PropertyChanged;
        public void Show(ServerInfo? info,string? reason=null){
            Info=info;
            Status=info==null?reason??"Offline":info.Available==0?"Full":info.Taken?"In use":
                info.WaitSeconds>0?$"Wait {info.WaitSeconds}s":"Online";
            Color=info!=null?Brushes.White:reason==null?Paint("#999999"):Warning;
            PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(null));
        }
    }
    readonly ListBox list=new(){Height=533};
    readonly ObservableCollection<Row> rows=[];
    readonly ListCollectionView view;
    readonly List<Button> headings=[];
    readonly TextBlock message,empty;
    readonly Button add,edit,remove,copy,connect,refresh,cancel;
    readonly DispatcherTimer timer;
    readonly CancellationTokenSource lifetime=new();
    CancellationTokenSource? waiting;
    CancellationTokenSource? scan;
    bool busy,closed,dialogOpen;
    internal bool DirectoryChanged{get;private set;}
    int order=-1;
    bool descending;
    string? noticeFor;
    Row? Selected=>list.SelectedItem as Row;
    public ServersWindow(bool addNow=false,MenuArt? art=null):base(818,660,art) {
        add=CommandButton("ADD SERVER",()=>Edit(null));
        edit=CommandButton("EDIT",()=>Edit(Selected?.Data));
        remove=CommandButton("REMOVE",Remove);
        copy=CommandButton("COPY IP",Copy);
        connect=CommandButton("ENTER PASSWORD",()=>_=OpenSelected());
        cancel=CommandButton("BACK",Back);
        refresh=CommandButton("REFRESH",()=>{noticeFor=null;_=Refresh(true);});
        list.Style=(Style)FindResource("MenuList");
        list.ItemContainerStyle=(Style)FindResource("MenuItem");
        list.ItemTemplate=(DataTemplate)FindResource("ServerRow");
        view=new ListCollectionView(rows);list.ItemsSource=view;
        message=Info("",40);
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
        var table=new Grid{Background=Paint("#111111"),Height=536};
        var shade=new StackPanel{IsHitTestVisible=false};
        for(int i=0;i<13;i++)shade.Children.Add(new Border{Height=40,Margin=new(0,0,0,1),Background=Brushes.Black});
        list.VerticalAlignment=VerticalAlignment.Top;
        table.Children.Add(shade);table.Children.Add(list);table.Children.Add(empty);
        var bar=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center,Orientation=Orientation.Horizontal};
        foreach(var (button,width) in new[]{(add,115),(edit,72),(remove,82),(copy,80),(refresh,89),(connect,147),(cancel,92)}){
            button.Width=width;bar.Children.Add(Gap(button,l:4,r:4));
        }
        var footer=new Border{Height=82,Background=Paint("#222222"),Padding=new(10,4,10,6),Child=Stack(message,Gap(bar,3))};
        Page(new Border{BorderThickness=new(1),BorderBrush=Paint("#333333"),Background=Brushes.Black,
            Child=Stack(header,table,footer)});
        PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape||e.Key==Key.F7){e.Handled=true;Back();}
        };
        Closing+=(_,e)=>{if(busy){e.Cancel=true;waiting?.Cancel();}};
        timer=Clock(12000,()=>{if(IsVisible&&WindowState!=WindowState.Minimized&&!busy&&!dialogOpen)_=Refresh(true);});
        Closed+=(_,_)=>{closed=true;lifetime.Cancel();timer.Stop();};
        if(addNow)ShowPage(false);
        Loaded+=async (_,_)=>{
            Load();
            if(addNow){await Dispatcher.Yield(DispatcherPriority.Loaded);Edit(null,true);return;}
            if(Selected!=null)list.Focus();else add.Focus();
            await Refresh();
        };
        Controls();
    }
    void Back(){if(busy)waiting?.Cancel();else if(!closed)Close();}
    internal void Dismiss(){
        if(closed)return;
        lifetime.Cancel();waiting?.Cancel();busy=false;
        foreach(Window child in OwnedWindows.Cast<Window>().ToArray())child.Close();
        Close();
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
    void Controls(){
        bool chosen=Selected!=null;
        edit.IsEnabled=copy.IsEnabled=remove.IsEnabled=chosen&&!busy;
        list.IsEnabled=add.IsEnabled=!busy;
        foreach(var button in headings)button.IsEnabled=!busy;
        refresh.IsEnabled=!busy&&scan==null;
        var info=Selected?.Info;
        bool ready=info?.Paired==true;
        connect.Content=busy?"CHECKING…":ready?"MAIN MENU":
            info==null?"CHECK SERVER":info.Password?"ENTER PASSWORD":"CONNECT";
        connect.Visibility=chosen?Visibility.Visible:Visibility.Collapsed;
        cancel.Visibility=ready&&!busy?Visibility.Collapsed:Visibility.Visible;
        connect.IsEnabled=chosen&&!busy&&(ready||info is not {Available:0} and not {Taken:true});
        cancel.Content=busy?"CANCEL":"BACK";
        empty.Visibility=rows.Count==0?Visibility.Visible:Visibility.Collapsed;
        if(noticeFor!=null&&noticeFor!=(Selected?.Data.Address??""))noticeFor=null;
        if(!busy&&noticeFor==null){
            string description=!chosen?"Use ADD SERVER to save a server by IP address.":
                info==null?Selected!.Status=="Checking…"?"Checking server status…":"Check the address or try again when the host is online.":
                info.Taken?"Your survivor is already in the game.":info.Available==0?"This server is full.":
                info.WaitSeconds>0?"Wait for the next connection slot.":
                ready?"Select your survivor and choose JOIN GAME on the main menu.":
                info.Password?"This server requires a password.":"Connect to add your survivor on the main menu.";
            Note(message,description);
        }
    }
    void Load(string? select=null){
        try{
            var prior=rows.ToDictionary(x=>x.Data);
            var entries=Book.Local.List();
            if(entries.SequenceEqual(rows.Select(r=>r.Data))&&Selected?.Data.Address==select)return;
            rows.Clear();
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
            await Discovery.Scan(list.Items.Cast<Row>().ToArray(),r=>r.Data,(row,info,error)=>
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
    void Edit(Bookmark? row,bool direct=false){
        if(busy||closed||dialogOpen)return;
        dialogOpen=true;
        try{
            var edit=new EditServerWindow(row,Art);
            if(Prompt(edit)&&!closed&&edit.Result!=null){
                DirectoryChanged=true;
                ShowPage(true);
                Load(edit.Result.Address);
                if(Selected?.Data==edit.Result)_=OpenSelected(true);
            }else if(direct&&!closed)Close();
        }finally{dialogOpen=false;}
    }
    void Copy(){
        try{
            if(Selected==null)return;
            Clipboard.SetText(Selected.Data.Address);Tell("Copied "+Selected.Data.Address+".");
        }catch(Exception e){Tell(e.Message,true);}
    }
    void Remove(){
        if(dialogOpen||busy||Selected is not Row row)return;
        dialogOpen=true;
        try{
            if(!Prompt(new RemoveServerWindow(row.Data,Art))||closed)return;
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
    async Task OpenSelected(bool savedNow=false){
        if(busy||closed)return;
        if(Selected is not Row row){Close();return;}
        if(row.Info?.Paired==true&&!savedNow){Close();return;}
        bool returnToMenu=false;
        busy=true;scan?.Cancel();Controls();
        using var session=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        waiting=session;
        try{
            var data=row.Data;
            Tell("Checking "+row.Name+"…");
            var info=await Discovery.Query(data,session.Token);
            session.Token.ThrowIfCancellationRequested();
            row.Show(info);
            if(info.Taken)throw new IOException("Your survivor is already in the game.");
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
                    var prompt=new EnterPasswordWindow(data,session.Token,Grant,Art);
                    if(!Prompt(prompt)){
                        if(!closed)Tell("The server is saved. Enter its password when you’re ready.");
                        return;
                    }
                }else await Grant(null,session.Token);
            }
            if(closed)return;
            Tell("Choose "+data.Name+" and your survivor in the H1Z1 menu. Then click Join Game.");
            returnToMenu=Selected?.Info?.Paired==true;
        }catch(OperationCanceledException){
            if(!closed)Tell(session.IsCancellationRequested?"Cancelled.":"Server saved. Check the host address and TCP 31117.",!session.IsCancellationRequested);
        }catch(AuthenticationException){if(!closed)Tell("Server identity changed. Check the address with the host.",true);}
        catch(Exception e){if(!closed)Tell(e is IOException?e.Message:"Server saved. It appears to be offline. Try Refresh after the host starts.",true);}
        finally{
            waiting=null;busy=false;
            // A user cancellation during a network operation must not
            // swallow the normal close after a successful unlock.
            if(!closed&&returnToMenu)Close();
            else if(!closed){Controls();_=Refresh(true,true);}
        }
    }
}
