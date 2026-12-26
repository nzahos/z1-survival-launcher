using System.Security.Cryptography;
using System.Buffers.Binary;
namespace Survival;

// Multiplayer preserves the original survivor and Join Game controls.
// The embedded solo library talks only to the local menu process.
internal sealed class NativeSession:ITools,IDisposable {
    readonly Action<string,bool> update;
    readonly Book directory;
    readonly CancellationTokenSource stop=new();
    readonly TaskCompletionSource<int> ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly Dictionary<int,Bookmark> saved=[];
    readonly Dictionary<int,Link> links=[];
    readonly string log;
    readonly object writeLock=new();
    ITools? selected;
    Process? child;
    int connected;
    long handedOff;
    string latestPhase="";
    readonly Dictionary<int,(ServerInfo Info,long At)> recent=[];
    CancellationTokenSource? scan;
    bool closing,worldLoaded,menuVisible;
    internal bool AtMenu=>menuVisible&&!closing&&connected==0&&!worldLoaded;
    string final="";
    int selectionId,worldId,focused;
    string? focusedAddress;
    internal string? Population(){
        if(focused==2)return MultiplayerMenu.ThisHost()?.Info?.Population??"Offline";
        if(focused<100)return null;
        return saved.TryGetValue(focused,out var row)&&row.Address==focusedAddress&&
            recent.TryGetValue(focused,out var known)&&Environment.TickCount64-known.At<=45000?
            known.Info.Population:"Offline";
    }
    TaskCompletionSource<WorldResult>? world;
    Action<string>? report;
    internal bool OpeningServer{get;private set;}
    internal string ServerStage{get;private set;}="";
    internal string? PendingWorld{get;private set;}
    internal string PendingSurvivor{get;private set;}="";
    TaskCompletionSource<bool>? selection;
    public string Slot=>selected?.Slot??"";
    public Roster? Roster=>selected?.Roster;
    public MenuData? Menu=>selected?.Menu;
    public Task<Reply> Send(Request req)=>selected?.Send(req)??Task.FromException<Reply>(new IOException("Enter a world first."));
    public NativeSession(Action<string,bool> display,Book? bookmarks=null){
        update=display;directory=bookmarks??Book.Local;
        Directory.CreateDirectory(Path.Combine(Files.Root,"Logs"));
        log=Path.Combine(Files.Root,"Logs","menu-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Environment.ProcessId+".log");
    }
    void Log(string msg){
        try{lock(writeLock)File.AppendAllText(log,DateTime.UtcNow.ToString("O")+" "+msg+Environment.NewLine);}catch(IOException){}
    }
    void Write(object msg){
        if(child==null||child.HasExited)return;
        child.StandardInput.WriteLine(JsonSerializer.Serialize(msg,Files.Options));
    }
    async Task Read(){
        try{
            while(await child!.StandardOutput.ReadLineAsync() is string line){
                if(!line.StartsWith("Z1UI ")){Log(line);continue;}
                var msg=JsonSerializer.Deserialize<JsonElement>(line[5..]);
                switch(msg.GetProperty("op").GetString()){
                    case "menu":
                        menuVisible=msg.GetProperty("visible").GetBoolean();
                        OpeningServer=!menuVisible&&connected==0&&!closing;
                        if(OpeningServer)ServerStage="Connecting…";
                        break;
                    case "progress":
                        if(world!=null&&msg.GetProperty("request").GetInt32()==worldId)
                            report?.Invoke(msg.GetProperty("text").GetString()??"Loading…");
                        break;
                    case "worlds":
                        if(world!=null&&msg.GetProperty("request").GetInt32()==worldId)
                            world.TrySetResult(msg.Deserialize<WorldResult>(Files.Options)??new(Error:"Missing world data."));
                        break;
                    case "focused":
                        if(msg.GetProperty("request").GetInt32()==selectionId)
                            selection?.TrySetResult(msg.GetProperty("ok").GetBoolean());
                        break;
                    case "ready":ready.TrySetResult(msg.GetProperty("port").GetInt32());break;
                    case "connect":_=Connect(msg.GetProperty("id").GetInt32());break;
                    case "unlink":Unlink(msg.GetProperty("id").GetInt32(),false);_=Refresh(true);break;
                    case "selected":{
                        int id=msg.GetProperty("id").GetInt32();
                        selected=id<100?new LocalTools(id==1?"solo":"coop","host",msg.GetProperty("server").GetString()!):links.GetValueOrDefault(id);
                        break;
                    }
                    case "state":
                        connected=msg.GetProperty("connected").GetInt32();
                        if(connected!=0&&handedOff==0)handedOff=Files.Now;
                        if(connected!=0)OpeningServer=false;
                        string text=msg.GetProperty("text").GetString()!;
                        if(OpeningServer)ServerStage=text;
                        update(text,msg.GetProperty("error").GetBoolean());break;
                    case "closed":final=msg.GetProperty("text").GetString()!;break;
                    case "error":
                        final=msg.GetProperty("text").GetString()!;
                        ready.TrySetException(new IOException(final));update(final,true);break;
                }
            }
            world?.TrySetException(new IOException("Game menu closed."));
            if(!closing){update("Game menu service exited. Check View logs.",true);ready.TrySetException(new IOException("Game menu service stopped."));}
        }catch(Exception e){Log(e.Message);world?.TrySetException(e);if(!closing){ready.TrySetException(e);update(e.Message,true);}}
    }
    void Unlink(int id,bool notify=true){
        if(id<100||id==connected)return;
        if(links.Remove(id,out var link)){
            if(ReferenceEquals(selected,link))selected=null;
            link.Dispose();
        }
        if(notify)Write(new{op="unlink",id});
    }
    async Task Connect(int id) {
        Link? link=null;
        try{
            if(!saved.TryGetValue(id,out var row))throw new IOException("Choose a saved server in the main menu.");
            // A saved offline server can come online later. The first native
            // character request can open it without reopening Multiplayer.
            if(row.Credential==null){
                var current=await Discovery.Query(row,stop.Token);
                if(!current.Fresh)throw new IOException("Check this server in Multiplayer.");
                var granted=await Discovery.Unlock(directory,row,current,null,stop.Token);
                scan?.Cancel();
                row=granted.Row;saved[id]=row;
                recent[id]=(granted.Info,Environment.TickCount64);
            }
            if(row.Access() is not Invite code)throw new IOException("Check your saved login in Multiplayer.");
            link=new Link();await link.Start(code,true,row.Alias);
            if(closing){link.Dispose();return;}
            if(!saved.TryGetValue(id,out var latest)||row.Address!=latest.Address||row.Credential!=latest.Credential||!link.Connected)
                throw new IOException("The selected server changed. Refresh the Multiplayer list.");
            if(links.Remove(id,out var old))old.Dispose();
            links[id]=link;
            Write(new{op="link",id,login=link.Port(1),zone=link.Port(2)});
        }catch(Exception e){link?.Dispose();Log("Guest connection failed. "+e.Message);Write(new{op="link",id,waitSeconds=link?.WaitSeconds??0});}
    }
    Dictionary<int,Bookmark> LoadDirectory(){
        var list=directory.List();
        var data=new Dictionary<int,Bookmark>();
        foreach(var row in list){
            int id=100+BinaryPrimitives.ReadUInt16LittleEndian(SHA256.HashData(Encoding.ASCII.GetBytes(row.Address)))%30000;
            while(data.ContainsKey(id))id++;
            data[id]=row;
        }
        foreach(int id in saved.Keys.ToArray()){
            var old=saved[id];
            if(!data.TryGetValue(id,out var current)||old.Address!=current.Address||
                old.Credential!=current.Credential||old.Pin!=current.Pin){
                if(links.ContainsKey(id))Unlink(id);
                recent.Remove(id);
            }else if(recent.TryGetValue(id,out var known)&&Environment.TickCount64-known.At>45000)recent.Remove(id);
        }
        saved.Clear();foreach(var item in data)saved.Add(item.Key,item.Value);
        return data;
    }
    object[] Rows(Dictionary<int,Bookmark> data)=>data.Select(e=>(object)new{id=e.Key,name=e.Value.Name,
        info=recent.TryGetValue(e.Key,out var result)?result.Info:null}).ToArray();
    internal async Task<WorldResult> Worlds(WorldAction command,Action<string>? progress){
        if(!AtMenu||selection!=null||world!=null||child==null||child.HasExited)throw new IOException("Wait for the game menu to finish loading.");
        bool playing=command.Action=="play";
        var pending=world=new TaskCompletionSource<WorldResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        report=progress;
        try{
            if(playing){
                scan?.Cancel();
                PendingWorld=command.Name??"Single Player";
                PendingSurvivor=command.Character??command.Survivor??"";
                Log("Play World requested.");
            }
            if(command.Action=="list")Log("Single Player selected.");
            Write(new{op="worlds",request=++worldId,command.Action,command.Key,command.Name,command.Survivor,command.Character,command.Head});
            var result=await pending.Task.WaitAsync(TimeSpan.FromSeconds(playing?150:12),stop.Token);
            if(!string.IsNullOrWhiteSpace(result.Error))throw new IOException(result.Error);
            return result;
        }catch(TimeoutException){throw new IOException("The world did not respond. Check View logs before trying again.");}
        finally{world=null;report=null;PendingWorld=null;PendingSurvivor="";}
    }
    internal Task ChooseHost()=>Choose(2);
    internal Task ChooseSaved(Bookmark row,ServerInfo? info)=>Choose(0,row,info);
    async Task Choose(int id,Bookmark? row=null,ServerInfo? info=null){
        if(!AtMenu||selection!=null)throw new IOException("Wait for the survivor screen to finish loading.");
        scan?.Cancel();
        // Local worlds remain playable even if an address book on disk
        // needs repair. Only a remote choice depends on its saved login.
        var data=row==null?saved:LoadDirectory();
        if(row!=null){
            id=data.FirstOrDefault(p=>p.Value==row).Key;
            if(id<100||info is not {Paired:true}||row.Credential==null)
                throw new IOException("Refresh the Multiplayer list and select your server again.");
            recent[id]=(info,Environment.TickCount64);
        }
        var ack=selection=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        try{
            // Send the newly paired entry and the choice together. Never
            // expose a stale server list between adding and selecting it.
            Write(new{op="focus",id,request=++selectionId,rows=Rows(data)});
            if(!await ack.Task.WaitAsync(TimeSpan.FromSeconds(6),stop.Token)||!AtMenu)
                throw new IOException("This server is no longer available. Refresh the list and try again.");
            focused=id;focusedAddress=row?.Address;
            Log(id==2?"Local multiplayer selected.":"Saved server selected.");
        }catch(TimeoutException){throw new IOException("The survivor list did not respond. Please try again.");}
        finally{selection=null;}
    }
    async Task Refresh(bool force=false) {
        if(closing||connected!=0||selection!=null||world!=null)return;
        if(scan!=null&&!force)return;
        var previous=scan;
        using var currentScan=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        scan=currentScan;previous?.Cancel();
        try{
            bool wasEmpty=saved.Count==0;
            var data=LoadDirectory();
            if(data.Count==0&&wasEmpty&&!force)return;
            void Report(bool reload=false) {
                if(closing||connected!=0||currentScan.IsCancellationRequested)return;
                Write(new{op="list",force=reload,rows=Rows(data)});
            }
            Report(force);
            await Discovery.Scan(data,p=>p.Value,(pair,info,_)=>{
                if(info==null)recent.Remove(pair.Key);
                else recent[pair.Key]=(info,Environment.TickCount64);
            },()=>Report(),currentScan.Token);
        }catch(OperationCanceledException){}
        catch(Exception e){Log(e.Message);if(!closing)update(e.Message,true);}
        finally{if(scan==currentScan)scan=null;}
    }
    async Task Watch(){
        long next=Files.Now+10000;
        try{
            while(!closing){
                await Task.Delay(500,stop.Token);
                if(!worldLoaded&&connected is 1 or 2&&selected is LocalTools local){
                    var status=local.Status;
                    if(status!=null&&status.Updated>=handedOff&&status.Phase!=latestPhase){
                        latestPhase=status.Phase;
                        Log("Local host stage "+latestPhase+".");
                    }
                }
                if(!worldLoaded&&connected!=0&&Roster is Roster value&&value.Players.Any(p=>p.Slot==Slot&&p.InWorld)) {
                    worldLoaded=true;Log("World load confirmed.");
                    var player=value.Players.First(p=>p.Slot==Slot);
                    update(connected<100||player.CanAdmin?"Connected. Type /admin in chat to enable F8.":"Connected to the server.",false);
                }
                foreach(var pair in links.ToArray()){
                    var problem=pair.Value.Error;
                    if(problem==null)continue;
                    Log(problem);update(problem,true);
                    if(connected==pair.Key)return;
                    Unlink(pair.Key);
                    _=Refresh(true);
                }
                if(Files.Now>=next){next=Files.Now+10000;_=Refresh();}
            }
        }catch(OperationCanceledException){}
        catch(Exception e){Log(e.Message);if(!closing)update("World status unavailable. "+e.Message,true);}
    }
    public async Task RunMenu(Func<Task<int>> launch){
        var spec=new ProcessStartInfo(Files.Node){CreateNoWindow=true,UseShellExecute=false,WorkingDirectory=Files.Root,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardInputEncoding=new UTF8Encoding(false),
            StandardOutputEncoding=new UTF8Encoding(false),StandardErrorEncoding=new UTF8Encoding(false)};
        spec.ArgumentList.Add(Path.Combine(Files.Root,"Launcher","browser.cjs"));
        child=Process.Start(spec)??throw new IOException("Could not open the local game menu service.");
        child.ErrorDataReceived+=(_,e)=>{if(e.Data!=null)Log(e.Data);};child.BeginErrorReadLine();
        var read=Read();int result=-1;
        try {
            int port=await ready.Task.WaitAsync(TimeSpan.FromSeconds(35));
            if(port!=1125)throw new IOException("Unexpected login address.");
            _=Refresh(true);_=Watch();
            update("Opening H1Z1. Choose Single Player or Multiplayer in the game.",false);
            result=await launch();
            if(connected!=0&&!worldLoaded)Log("Game exited "+(Files.Now-handedOff)+" ms after zone handoff, before world load completed. Exit code "+result+".");
        }finally{
            closing=true;stop.Cancel();
            if(!child.HasExited){Write(new{op="close"});child.StandardInput.Close();}
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(210));
            await read;
            if(child.ExitCode!=0)throw new IOException(final.Length>0?final:"Menu service stopped without confirming shutdown. Check View logs.");
        }
        if(connected==1&&final=="World saved. Backup verified. Server stopped.")Log(final);
        if(selected is Link {Removal:string reason}){update(reason,true);return;}
        if(connected!=0&&!worldLoaded){
            bool early=selected is LocalTools local&&handedOff>0&&local.Status?.LastEarlyLogout>=handedOff;
            Log(early?"The game sent a logout request before world entry.":"No confirmed world entry before exit.");
            throw new IOException(LoadFailure(early,connected==1&&final=="World saved. Backup verified. Server stopped."));
        }
        if(result!=0)throw new IOException("H1Z1 closed with exit code "+result+". Check View logs.");
        update(final.Length>0?final:"Game closed.",false);
    }
    internal static string LoadFailure(bool early,bool backup){
        string message=early?"H1Z1 logged out during loading.":"H1Z1 closed before entering the world.";
        return message+(backup?" Backup verified.":"")+" Cancel any Steam install offer. See View logs.";
    }
    public void Changed()=>_=Refresh(true);
    public void Dispose(){
        closing=true;stop.Cancel();Discovery.ForgetPermissions();foreach(var link in links.Values)link.Dispose();child?.Dispose();stop.Dispose();
    }
}
