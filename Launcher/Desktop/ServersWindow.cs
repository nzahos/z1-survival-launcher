using System.Security.Authentication;
using System.ComponentModel;
using System.Windows.Input;
namespace Survival;
// Opened only from the game-owned Servers panel. The password is never
// attached to a Bookmark, command line, event log or launch request.
internal sealed class EnterPasswordWindow:Shell {
    readonly PasswordBox input=HostPasswordWindow.Input();
    readonly TextBlock status=Text("",13.5,Muted);
    readonly Button unlock;
    readonly CancellationTokenSource stop;
    readonly Func<string,CancellationToken,Task> verify;
    bool busy,closed;
    internal EnterPasswordWindow(Bookmark server,CancellationToken parent,Func<string,CancellationToken,Task> callback):base(488,342){
        AsMenu();
        verify=callback;
        stop=CancellationTokenSource.CreateLinkedTokenSource(parent);
        var name=Text(server.Name,17,TextColor,true);
        name.TextTrimming=TextTrimming.CharacterEllipsis;name.TextWrapping=TextWrapping.NoWrap;
        var host=Text(server.Address+"   ·   TCP 31117",13,Muted);
        unlock=ButtonOf("Unlock server",()=>_=Submit(),true);unlock.IsDefault=true;
        var cancel=ButtonOf("Cancel",Close);cancel.IsCancel=true;
        status.MinHeight=43;status.MaxHeight=55;status.TextTrimming=TextTrimming.CharacterEllipsis;
        Note(status,"Use the password from the host. Never enter your Steam password.");
        var label=LabelOf("Server password");
        System.Windows.Automation.AutomationProperties.SetName(input,"Server password");
        SetBody(Gap(Stack(Text("Password required",23,TextColor,true),Gap(name,10,1),host,Gap(label,15,5),input,
            Gap(status,10,6),Across(cancel,unlock)),17,8,24,24));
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
internal sealed class EditServerWindow:Shell {
    readonly TextBox name=new(){MaxLength=40},address=new(){MaxLength=32};
    readonly PasswordBox invite=new(){MaxLength=240,Background=Ink,Foreground=TextColor,CaretBrush=TextColor,BorderBrush=Line,Padding=new(9,6,9,6),VerticalContentAlignment=VerticalAlignment.Center};
    readonly TextBlock status=Text("Use the IP with or without :31117. After saving, choose the server and your survivor in H1Z1.",13,Muted);
    internal Bookmark? Result;
    readonly Bookmark? old;
    internal EditServerWindow(Bookmark? edit=null):base(536,401){
        old=edit;AsMenu();
        if(edit!=null){name.Text=edit.Name;address.Text=edit.Address;}
        var paste=ButtonOf("Paste recovery code",()=>{
            try{
                var key=Invite.Parse(Clipboard.GetText());invite.Password=key.Code;address.Text=key.Address;
                if(name.Text.Trim().Length==0)name.Text="Z1 · "+key.Address;
                Note(status,"Recovery code ready. Save to connect with your original survivor.");
            }catch(Exception e){Note(status,e.Message,true);}
        });
        status.MinHeight=52;
        var ok=ButtonOf("Save server",Save,true);ok.IsDefault=true;
        paste.ToolTip="Only needed if your host gave you a code to restore a saved survivor.";
        SetBody(Gap(Stack(Text(edit==null?"Add a server":"Edit server",24,TextColor,true),
          Gap(LabelOf("Host IP address"),13,5),address,
          Gap(LabelOf("Server name   /   Optional"),11,5),name,
          Gap(status,12,8),Across(ButtonOf("Cancel",Close),ok),Gap(paste,8)),18,8,24,24));
        Loaded+=(_,_)=>{address.Focus();address.SelectAll();};
        PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){e.Handled=true;Close();}};
    }
    void Save(){
        try{
            Invite? key=invite.Password.Length==0?null:Invite.Parse(invite.Password);
            var row=Book.New(name.Text,string.IsNullOrWhiteSpace(address.Text)?key?.Address??"":address.Text,old,key);
            row=row with {LastPlayed=Files.Now};
            Book.Local.Save(row,old);Result=row;DialogResult=true;
        }catch(Exception e){Note(status,e.Message,true);}
    }
}
internal sealed class ServersWindow:Shell {
    internal sealed class Row(Bookmark data):INotifyPropertyChanged {
        public Bookmark Data{get;}=data;
        public string Name=>Data.Name;
        public string Detail=>Data.Address+(Info==null?"":Info.Password?Info.Paired?"    ·    Password entered":"    ·    Password required":"    ·    Open");
        public Visibility Lock=>Info?.Password==true?Visibility.Visible:Visibility.Collapsed;
        public Brush DetailColor=>Info?.Password==true&&!Info.Paired?Gold:Muted;
        public string Status {get;private set;}="Checking…";
        public string Count=>Info?.Population??"—";
        public string Latency=>Info==null?"—":Info.Ms+" ms";
        public Brush Color{get;private set;}=Muted;
        public ServerInfo? Info{get;private set;}
        public event PropertyChangedEventHandler? PropertyChanged;
        public void Show(ServerInfo? info,string? reason=null) {
            Info=info;Status=info!=null?info.Available==0?"●  Full":info.Taken?"●  In use":info.WaitSeconds>0?$"●  Wait {info.WaitSeconds}s":"●  Online":reason??"○  Offline";
            Color=info!=null?info.Available==0||info.Taken||info.WaitSeconds>0?Gold:Green:reason==null?Muted:Error;
            PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(null));
        }
    }
    readonly ListBox list=new(){Height=294};
    readonly TextBlock message=Text("",13.5,Muted),summary=Text("",13,Muted),empty=Text("No saved servers yet",16,Muted,true);
    readonly Button add,edit,remove,copy,connect,refresh,cancel;
    readonly DispatcherTimer timer;
    readonly CancellationTokenSource lifetime=new();

    CancellationTokenSource? waiting;
    CancellationTokenSource? scan;
    bool busy,closed;
    Row? Selected=>list.SelectedItem as Row;
    public ServersWindow():base(810,618) {
        AsMenu();
        add=ButtonOf("Add server",()=>Edit(null));
        edit=ButtonOf("Edit",()=>Edit(Selected?.Data));
        remove=ButtonOf("Remove",Remove);
        copy=ButtonOf("Copy IP",Copy);
        connect=ButtonOf("RETURN TO H1Z1",()=>_=OpenSelected(),true);
        cancel=ButtonOf("F7   ·   Return",()=>{if(busy)waiting?.Cancel();else Close();});
        refresh=ButtonOf("Refresh",()=>_=Refresh(true));
        list.ItemTemplate=(DataTemplate)FindResource("ServerRow");
        list.SelectionChanged+=(_,_)=>Controls();
        list.MouseDoubleClick+=(_,e)=>{if(connect.IsEnabled&&e.OriginalSource is DependencyObject source&&ItemsControl.ContainerFromElement(list,source)!=null)_=OpenSelected();};
        list.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter&&connect.IsEnabled){e.Handled=true;_=OpenSelected();}};
        var bar=Pair(Stack(Text("Saved servers",24,TextColor,true),Gap(summary,3)),Pair(Gap(refresh,r:8),add));
        var header=Pair(LabelOf("Name   /   Address"),Pair(LabelOf("Status"),Pair(LabelOf("Players"),LabelOf("Reply"),86),204),347);
        empty.VerticalAlignment=VerticalAlignment.Center;empty.HorizontalAlignment=HorizontalAlignment.Center;
        empty.IsHitTestVisible=false;
        var box=new Grid();box.Children.Add(list);box.Children.Add(empty);
        var manage=Across(edit,copy,remove);
        cancel.Width=182;
        var footer=Pair(Gap(cancel,r:9),connect,0,true);
        message.MinHeight=44;message.MaxHeight=58;message.TextTrimming=TextTrimming.CharacterEllipsis;
        SetBody(Gap(Stack(bar,Gap(header,13,6,16,34),box,Gap(manage,9),Gap(message,12,5),footer),15,8,24,24));
        PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape||e.Key==Key.F7){e.Handled=true;if(busy)waiting?.Cancel();else Close();}
        };
        Closing+=(_,e)=>{
            if(busy){e.Cancel=true;waiting?.Cancel();}
        };
        timer=Clock(12000,()=>{if(IsVisible&&WindowState!=WindowState.Minimized&&!busy)_=Refresh(true);});
        Closed+=(_,_)=>{closed=true;lifetime.Cancel();timer.Stop();};
        Loaded+=async (_,_)=>{Load();await Refresh();};
        Note(message,"Add a server by IP. Choose a locked server to enter its password. Pick your survivor and join from the H1Z1 menu.");
        Controls();
    }
    internal void Dismiss(){
        foreach(Window child in OwnedWindows.Cast<Window>().ToArray())child.Close();
        lifetime.Cancel();waiting?.Cancel();busy=false;
        Close();
    }
    void Controls(){
        bool chosen=Selected!=null;
        edit.IsEnabled=copy.IsEnabled=remove.IsEnabled=chosen&&!busy;
        list.IsEnabled=add.IsEnabled=!busy;
        refresh.IsEnabled=!busy&&scan==null;
        var paired=Selected?.Info?.Paired==true;
        connect.Content=busy?"CONNECTING…":!chosen||paired?"F7   ·   RETURN TO H1Z1":
            Selected!.Info==null?"CHECK SERVER":Selected.Info.Password?"ENTER PASSWORD":"CONNECT";
        connect.IsEnabled=!busy;
        cancel.Visibility=(!chosen||paired)&&!busy?Visibility.Collapsed:Visibility.Visible;
        cancel.Content=busy?"Cancel":"F7   ·   Return";
        empty.Visibility=list.Items.Count==0?Visibility.Visible:Visibility.Collapsed;Summary();
    }
    void Summary(){
        var rows=list.Items.Cast<Row>();
        summary.Text=rows.Count(x=>x.Info!=null)+" online    /    "+list.Items.Count+" saved";
    }
    void Load(string? select=null){
        try{
            var prior=list.Items.Cast<Row>().ToDictionary(x=>x.Data);
            var entries=Book.Local.List();
            if(entries.SequenceEqual(list.Items.Cast<Row>().Select(r=>r.Data))&&Selected?.Data.Address==select)return;
            list.Items.Clear();
            foreach(var e in entries)list.Items.Add(prior.GetValueOrDefault(e)??new Row(e));
            list.SelectedItem=list.Items.Cast<Row>().FirstOrDefault(r=>r.Data.Address==select)??list.Items.Cast<Row>().FirstOrDefault();
            if(Selected!=null)list.ScrollIntoView(Selected);
        }catch(Exception e){Note(message,e.Message,true);}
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
        finally{if(scan==batch){scan=null;if(!closed)Controls();}}
    }
    void Edit(Bookmark? row){
        var edit=new EditServerWindow(row){Owner=this};
        if(edit.ShowDialog()==true&&edit.Result!=null){
            Load(edit.Result.Address);
            _=OpenSelected(true);
        }
    }
    void Copy(){
        try{
            if(Selected==null)return;
            Clipboard.SetText(Selected.Data.Address);Note(message,"Copied "+Selected.Data.Address+". No private access code was copied.");
        }catch(Exception e){Note(message,e.Message,true);}
    }
    void Remove(){
        try{
            if(Selected is not Row row||MessageBox.Show(this,"Remove "+row.Name+" from this list? You will need a private recovery code from your friend to return to the same survivor. The world stays on the host.","H1Z1",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
            Book.Local.Remove(row.Data);Load();Note(message,"Removed the local bookmark.");
        }catch(Exception e){Note(message,e.Message,true);}
    }
    internal void Example(){
        int i=0;
        foreach(var (name,online,n) in new[]{("Pleasant Valley",true,3),("Ranchito • Survival with friends on weekends",false,0),("Pine Ridge",true,0),("The Old Mill",true,8),("Cranberry",true,5)}){
            var r=new Row(new(name,"192.168.1."+(++i+20),i%2==1?"demo":null));
            int limit=i==1?12:i==3?0:i==5?32:8;
            r.Show(online?new ServerInfo("info",1,1537083,n,limit,n==8?0:4){Ms=3+i*13,Direct=true,Password=i is 1 or 4 or 5,Paired=i==5||i==3}:null);list.Items.Add(r);
        }
        list.SelectedIndex=0;Controls();
        Note(message,"Select a locked server to enter its password. Choose your survivor in H1Z1, then click Join Game.");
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
            Note(message,"Checking "+row.Name+"…");
            var info=await Discovery.Query(data,session.Token);
            session.Token.ThrowIfCancellationRequested();
            row.Show(info);
            if(info.Taken)throw new IOException("Your survivor is already in the game.");
            if(info.Available==0)throw new IOException("Server full. Try again when someone leaves.");
            if(!info.Paired){
                async Task Grant(string? value,CancellationToken ct){
                    var unlocked=await Discovery.Unlock(Book.Local,data,info,value,ct);
                    ct.ThrowIfCancellationRequested();
                    Load(unlocked.Row.Address);Selected?.Show(unlocked.Info);
                }
                if(info.Password){
                    Note(message,"This server requires a password.");
                    var prompt=new EnterPasswordWindow(data,session.Token,Grant){Owner=this};
                    if(prompt.ShowDialog()!=true){
                        if(!closed)Note(message,"The server is saved. Enter its password when you’re ready.");
                        return;
                    }
                }else await Grant(null,session.Token);
            }
            if(closed)return;
            Note(message,"Choose "+data.Name+" and your survivor in the H1Z1 menu. Then click Join Game.");
            message.Foreground=Green;
            returnToMenu=Selected?.Info?.Paired==true;
        }catch(OperationCanceledException){
            if(!closed)Note(message,session.IsCancellationRequested?"Cancelled.":"Server saved. Check the host address and TCP 31117.",!session.IsCancellationRequested);
        }catch(AuthenticationException){if(!closed)Note(message,"Server identity changed. Check the address with the host.",true);}
        catch(Exception e){if(!closed)Note(message,e is IOException?e.Message:"Server saved. It appears to be offline. Try Refresh after the host starts.",true);}
        finally{
            waiting=null;busy=false;
            // A user cancellation during a network operation must not
            // swallow the normal close after a successful unlock.
            if(!closed&&returnToMenu)Close();
            else if(!closed){Controls();_=Refresh(true,true);}
        }
    }
}
