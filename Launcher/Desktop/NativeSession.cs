using System.Security.Cryptography;
using System.Buffers.Binary;
namespace Survival;

internal record ServerEvent(long At,string Text);
internal record HostState(string Id,int Pid,string State,string Phase,int Players,int Clients,int Npcs,int Vehicles,int Guests,long Updated,bool SaveFailed,bool LocalPresent,
    int InWorld,long Started,long? LastSave,ServerEvent[]? Events,int Errors,int Capacity=8);

// The retail game owns its menu and server selection. This object only
// maintains the saved address book, authenticated private link and hotkeys.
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
                    case "menu":menuVisible=msg.GetProperty("visible").GetBoolean();break;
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
                        update(msg.GetProperty("text").GetString()!,msg.GetProperty("error").GetBoolean());break;
                    case "closed":final=msg.GetProperty("text").GetString()!;break;
                    case "error":
                        final=msg.GetProperty("text").GetString()!;
                        ready.TrySetException(new IOException(final));update(final,true);break;
                }
            }
            if(!closing){update("Game menu service exited. Check View logs.",true);ready.TrySetException(new IOException("Game menu service stopped."));}
        }catch(Exception e){Log(e.Message);if(!closing){ready.TrySetException(e);update(e.Message,true);}}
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
            // character request can open it without an extra F7 visit.
            if(row.Credential==null){
                var current=await Discovery.Query(row,stop.Token);
                if(!current.Fresh)throw new IOException("Check this server in Saved Servers (F7).");
                var granted=await Discovery.Unlock(directory,row,current,null,stop.Token);
                scan?.Cancel();
                row=granted.Row;saved[id]=row;
                recent[id]=(granted.Info,Environment.TickCount64);
            }
            if(row.Access() is not Invite code)throw new IOException("Check your saved login in Saved Servers (F7).");
            link=new Link();await link.Start(code,true,row.Alias);
            if(closing){link.Dispose();return;}
            if(!saved.TryGetValue(id,out var latest)||row.Address!=latest.Address||row.Credential!=latest.Credential||!link.Connected)
                throw new IOException("The selected server changed. Refresh the list with F7.");
            if(links.Remove(id,out var old))old.Dispose();
            links[id]=link;
            Write(new{op="link",id,login=link.Port(1),zone=link.Port(2)});
        }catch(Exception e){link?.Dispose();Log("Guest connection failed. "+e.Message);Write(new{op="link",id,waitSeconds=link?.WaitSeconds??0});}
    }
    async Task Refresh(bool force=false) {
        if(closing||connected!=0)return;
        if(scan!=null&&!force)return;
        var previous=scan;
        using var currentScan=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        scan=currentScan;previous?.Cancel();
        try{
            var list=directory.List();
            var data=new Dictionary<int,Bookmark>();
            foreach(var row in list){
                int id=100+BinaryPrimitives.ReadUInt16LittleEndian(SHA256.HashData(Encoding.ASCII.GetBytes(row.Address)))%30000;
                while(data.ContainsKey(id))id++;
                data[id]=row;
            }
            if(data.Count==0&&saved.Count==0&&!force)return;
            foreach(int id in saved.Keys.ToArray()){
                var old=saved[id];
                if(!data.TryGetValue(id,out var current)||old.Address!=current.Address||
                    old.Credential!=current.Credential||old.Pin!=current.Pin){
                    if(links.ContainsKey(id))Unlink(id);
                    recent.Remove(id);
                }else if(recent.TryGetValue(id,out var known)&&Environment.TickCount64-known.At>45000)recent.Remove(id);
            }
            saved.Clear();foreach(var item in data)saved.Add(item.Key,item.Value);
            void Report(bool reload=false) {
                if(closing||connected!=0||currentScan.IsCancellationRequested)return;
                Write(new{op="list",force=reload,rows=data.Select(e=>new{id=e.Key,name=e.Value.Name,
                    info=recent.TryGetValue(e.Key,out var result)?result.Info:null}).ToArray()});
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
                if(!worldLoaded&&connected is 1 or 2&&selected is LocalTools){
                    var folder=Files.State(connected==1?"solo":"coop");
                    var status=Files.Read<HostState>(Path.Combine(folder,"status.json"));
                    if(status!=null&&status.Updated>=handedOff&&status.Phase!=latestPhase){
                        latestPhase=status.Phase;
                        Log("Local host stage "+latestPhase+".");
                    }
                }
                if(!worldLoaded&&connected!=0&&Roster is Roster value&&value.Players.Any(p=>p.Slot==Slot&&(p.InWorld||p.Ready))) {
                    worldLoaded=true;Log("World load confirmed.");
                    update("Connected. Type /admin in chat to enable F8.",false);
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
            update("Opening H1Z1. Select Single player or a server in the original game menu.",false);
            result=await launch();
            if(connected!=0&&!worldLoaded)Log("Game exited "+(Files.Now-handedOff)+" ms after zone handoff, before world load completed. Exit code "+result+".");
        }finally{
            closing=true;stop.Cancel();
            if(!child.HasExited){Write(new{op="close"});child.StandardInput.Close();}
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(210));
            await read;
            if(child.ExitCode!=0)throw new IOException(final.Length>0?final:"Menu service stopped without confirming shutdown. Check View logs.");
        }
        if(connected!=0&&!worldLoaded)throw new IOException("H1Z1 closed during Join Game (exit "+result+"). "+final+" Cancel any Steam install offer. See View logs.");
        if(result!=0)throw new IOException("H1Z1 closed with exit code "+result+". Check View logs.");
        update(final.Length>0?final:"Game closed.",false);
    }
    public void Changed()=>_=Refresh(true);
    public void Dispose(){
        closing=true;stop.Cancel();Discovery.ForgetPermissions();foreach(var link in links.Values)link.Dispose();child?.Dispose();stop.Dispose();
    }
}
