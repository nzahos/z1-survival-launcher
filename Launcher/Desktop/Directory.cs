using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
namespace Survival;
internal record Avatar(string Id,string Name,int Model,int Gender);
internal record ServerInfo(string Op,int Version,int Build,int Total,int Capacity,int Available) {
    public bool Direct {get;init;}
    public bool Password {get;init;}
    public bool Fresh {get;init;}
    public bool Paired {get;init;}
    public bool Taken {get;init;}
    public bool Banned {get;init;}
    public int WaitSeconds {get;init;}
    public Avatar? Avatar {get;init;}
    public string Pin{get;init;}="";
    public long Ms{get;init;}
    public string Population=>Total+" / "+(Capacity==0?"∞":Capacity.ToString());
}
internal record Bookmark(string Name,string Address,string? Credential=null,string? Pin=null,long LastPlayed=0,string? Alias=null){
    public Invite? Access() {
        if(Credential==null)return null;
        try{
            var bytes=ProtectedData.Unprotect(Convert.FromBase64String(Credential),null,DataProtectionScope.CurrentUser);
            var key=Invite.Parse(Encoding.UTF8.GetString(bytes));
            return key.Address==Address&&key.Cert==Pin?key:null;
        }catch(Exception e) when(e is FormatException or CryptographicException){return null;}
    }
    public Bookmark Paired(Invite key) {
        if(key.Address!=Address)throw new InvalidDataException("That invite belongs to a different address.");
        return this with {Pin=key.Cert,Credential=Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key.Code),null,DataProtectionScope.CurrentUser))};
    }
}
internal sealed class Book(string path) {
    internal static string PathName=>Path.Combine(Files.State("solo"),"servers.json");
    internal static Book Local=>new(PathName);
    public List<Bookmark> List(){
        if(!File.Exists(path))return [];
        var entries=Files.Read<List<Bookmark>>(path)??throw new IOException("The saved server list cannot be read. A copy is still in State.");
        if(entries.Count>64||entries.Any(e=>e==null||!Invite.Destination(e.Address)||e.Name==null||e.Name.Length is <1 or >40)||entries.DistinctBy(x=>x.Address).Count()!=entries.Count)
            throw new IOException("Check the saved server list. No changes have been made.");
        return entries;
    }
    public static Bookmark New(string name,string address,Bookmark? old=null,Invite? key=null) {
        name=name.Trim();address=address.Trim();
        if(address.EndsWith(":31117",StringComparison.Ordinal))address=address[..^6];
        if(!Invite.Destination(address))throw new FormatException("Enter the host’s public or local IPv4 address. Only TCP 31117 is supported.");
        if(name.Length==0)name=address;
        if(name.Length is <1 or >40||name.Any(char.IsControl))throw new FormatException("Choose a server name of 1 to 40 characters.");
        var row=new Bookmark(name,address);
        if(old!=null){
            row=old with {Name=name==old.Address?address:name,Address=address};
            if(old.Address!=address&&old.Access() is Invite saved)row=row.Paired(saved with {Address=address});
        }
        return key==null?row:row.Paired(key);
    }
    void Change(Action<List<Bookmark>> apply){
        using var gate=new Mutex(false,@"Local\Z1-Survival-AddressBook");
        bool held=false;
        try{
            try{held=gate.WaitOne(1600);}catch(AbandonedMutexException){held=true;}
            if(!held)throw new IOException("Server list is busy. Try again.");
            var list=List();apply(list);Files.Write(path,list);
        }finally{if(held)gate.ReleaseMutex();}
    }
    public void Save(Bookmark row,Bookmark? old=null) =>Change(list=>{
        if(!Invite.Destination(row.Address)||row.Name.Length is <1 or >40)throw new FormatException("Invalid bookmark.");
        int i=old==null?-1:list.IndexOf(old);
        if(old!=null&&i<0)throw new IOException("The list changed. Refresh and try again.");
        if(list.Any(v=>v.Address==row.Address&&v!=old))throw new IOException("This IP is already saved. Select its row and choose Edit.");
        if(i<0&&list.Count>=64)throw new IOException("Up to 64 private servers can be saved.");
        if(i<0)list.Add(row);else list[i]=row;
    });
    // Removing a bookmark forgets its listing, not the player's identity.
    // Use the same Windows-protected login only on an explicit join to
    // the same verified host certificate. Never send it on a public scan.
    string Login(string pin){
        if(!Regex.IsMatch(pin,@"\A[a-f0-9]{64}\z"))throw new InvalidDataException("Invalid server identity.");
        return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!,"PlayerLogins",pin+".json");
    }
    void Keep(Bookmark row){
        if(row.Access() is Invite key)Files.Write(Login(key.Cert),row.Credential!);
    }
    public void Remove(Bookmark row)=>Change(list=>{
        if(!list.Remove(row))throw new IOException("The list changed. Refresh it first.");
        Keep(row);
    });
    internal Bookmark Recall(Bookmark row,string pin){
        if(row.Credential!=null||row.Pin!=null)return row;
        var file=Login(pin);
        var current=List().FirstOrDefault(v=>v.Pin==pin&&v.Credential!=null);
        var stored=current?.Credential;
        if(stored==null&&!File.Exists(file))return row;
        try{
            stored??=Files.Read<string>(file)??throw new FormatException();
            var raw=ProtectedData.Unprotect(Convert.FromBase64String(stored),null,DataProtectionScope.CurrentUser);
            var identity=Invite.Parse(Encoding.UTF8.GetString(raw));
            if(identity.Cert!=pin)throw new FormatException();
            return row.Paired(identity with {Address=row.Address});
        }catch(Exception e)when(e is CryptographicException or FormatException){
            throw new IOException("Your login could not be read. Use a recovery code from the host.");
        }
    }
}
internal static class Discovery {
    static async Task Send(SslStream stream,object msg,CancellationToken cancel) {
        byte[] payload=JsonSerializer.SerializeToUtf8Bytes(msg,Files.Options),packet=new byte[payload.Length+5];
        BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(1),payload.Length);
        payload.CopyTo(packet,5);await stream.WriteAsync(packet,cancel);
    }
    static async Task<JsonElement> Read(SslStream stream,CancellationToken cancel){
        byte[] head=new byte[5];await stream.ReadExactlyAsync(head,cancel);
        int n=BinaryPrimitives.ReadInt32BigEndian(head.AsSpan(1));
        if(head[0]!=0||n<2||n>2048)throw new InvalidDataException("Unexpected server reply.");
        var bytes=new byte[n];await stream.ReadExactlyAsync(bytes,cancel);
        return JsonSerializer.Deserialize<JsonElement>(bytes);
    }
    static async Task<T> With<T>(string ip,string? pin,CancellationToken cancel,Func<SslStream,string,Task<T>> run) {
        if(!Invite.Destination(ip))throw new FormatException("A local or public IPv4 address is required.");
        using var socket=new TcpClient(AddressFamily.InterNetwork){NoDelay=true};
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(3000);
        string observed="";
        // The public status request sends no credential or identity.
        // Access uses that TLS fingerprint. Returning clients always
        // require their remembered certificate before sending a secret.
        using var tls=new SslStream(await Connect(),false,(_,cert,_,_)=>{
            if(cert==null)return false;
            observed=cert.GetCertHashString(HashAlgorithmName.SHA256).ToLowerInvariant();
            return pin==null||pin==observed;
        });
        async Task<Stream> Connect(){
            await socket.ConnectAsync(GuestEndpoint.ConnectAddress(ip),31117,deadline.Token);
            return socket.GetStream();
        }
        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions{TargetHost=ip,EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13},deadline.Token);
        return await run(tls,observed);
    }
    internal static async Task<ServerInfo> Query(Bookmark row,CancellationToken token=default){
        var clock=Stopwatch.StartNew();
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(3700);
        return await With(row.Address,row.Pin,deadline.Token,async (tls,observed)=>{
            var key=row.Access();
            if(key!=null&&key.Cert==observed)await Send(tls,new{op="info",version=1,slot=key.Slot,secret=key.Secret,pass=Permission(key)},deadline.Token);
            else await Send(tls,new{op="info",version=1},deadline.Token);
            var info=(await Read(tls,deadline.Token)).Deserialize<ServerInfo>(Files.Options);
            if(info is not {Op:"info",Version:1,Build:1537083,Capacity:>=0,Total:>=0,Available:>=0,WaitSeconds:>=0 and <=61}||
                info.Capacity>0&&(info.Total>info.Capacity||info.Available>=info.Capacity))
                throw new InvalidDataException("Incompatible host or server build.");
            return info with {Pin=observed,Ms=clock.ElapsedMilliseconds,Paired=key!=null&&info.Paired&&!info.Banned,
                Fresh=info.Direct&&row.Credential==null&&!info.Password&&!info.Banned};
        });
    }
    // Start with the most recently edited or visited server, but keep the
    // display order and identity of every bookmark. Deliver completed replies
    // in small batches even if the remaining addresses never answer.
    internal static async Task Scan<T>(IEnumerable<T> source,Func<T,Bookmark> row,Action<T,ServerInfo?,Exception?> apply,
        Action publish,CancellationToken cancel,Func<Bookmark,CancellationToken,Task<ServerInfo>>? probe=null){
        probe??=Query;
        var queue=new Queue<T>(source.OrderByDescending(item=>row(item).LastPlayed));
        async Task<(T Item,ServerInfo? Info,Exception? Failure)> Lookup(T item){
            try{return (item,await probe(row(item),cancel),null);}
            catch(Exception failure){return (item,null,failure);}
        }
        var active=new List<Task<(T Item,ServerInfo? Info,Exception? Failure)>>();
        Task? flush=null;
        while(queue.Count>0||active.Count>0){
            cancel.ThrowIfCancellationRequested();
            while(active.Count<8&&queue.TryDequeue(out var item))active.Add(Lookup(item));
            var next=Task.WhenAny(active);
            if(flush!=null&&(flush.IsCompleted||await Task.WhenAny(flush,next)==flush)){
                cancel.ThrowIfCancellationRequested();
                publish();flush=null;
            }
            var done=await next;
            active.Remove(done);
            var reply=await done;
            cancel.ThrowIfCancellationRequested();
            apply(reply.Item,reply.Info,reply.Failure);
            flush??=Task.Delay(100,cancel);
        }
        cancel.ThrowIfCancellationRequested();
        if(flush!=null)publish();
    }
    // The bookmark protects the survivor between games. An unlock is
    // valid only in this game session and never goes in the address book.
    static readonly System.Collections.Concurrent.ConcurrentDictionary<Invite,string> passes=new();
    internal static string? Permission(Invite key)=>passes.TryGetValue(key,out var pass)?pass:null;
    internal static void ForgetPermissions()=>passes.Clear();
    internal static async Task<Invite> Access(Bookmark row,ServerInfo info,string? password,CancellationToken token){
        if(info.Banned)throw new IOException("The host has banned this login.");
        if(!info.Direct)throw new IOException("This host needs the current launcher. Ask the host to update.");
        if(info.Available==0)throw new IOException("The server is full. Try again when someone leaves.");
        if(info.Password&&string.IsNullOrWhiteSpace(password))throw new PasswordRequired("Enter the server password.");
        if(!info.Password&&password!=null)throw new IOException("The server’s access settings changed. Refresh the list.");
        if(!Regex.IsMatch(info.Pin,@"\A[a-f0-9]{64}\z")||row.Pin!=null&&row.Pin!=info.Pin)
            throw new AuthenticationException("Changed server identity.");
        var prior=row.Access();
        if(row.Credential!=null&&prior==null)throw new IOException("This PC cannot read your saved access. Ask the host for a recovery code.");
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(9000);
        return await With(row.Address,info.Pin,deadline.Token,async (tls,pin)=>{
            if(prior==null)await Send(tls,new{op="access",version=1,address=row.Address,password},deadline.Token);
            else await Send(tls,new{op="access",version=1,address=row.Address,password,slot=prior.Slot,secret=prior.Secret},deadline.Token);
            var reply=await Read(tls,deadline.Token);
            switch(reply.GetProperty("op").GetString()){
                case "access":break;
                case "banned":throw new IOException("The host has banned this login.");
                case "full":throw new IOException("Server full. Try again when someone leaves.");
                case "busy":throw new IOException("Too many attempts. Try again in a minute.");
                case "taken":throw new IOException("This survivor is already connected.");
                case "password":throw new PasswordRequired(password==null?"A password is now required. Refresh the list.":"Incorrect password. Try again.");
                case "address":throw new IOException("Ask the host to check their network setup and public IP.");
                case "identity":throw new IOException("Your saved login has changed. Ask the host for a recovery code.");
                default:throw new IOException("This server could not be opened. Check the launcher version.");
            }
            var key=Invite.Parse(reply.GetProperty("code").GetString()!);
            if(key.Address!=row.Address||key.Cert!=pin||prior!=null&&prior!=key)
                throw new AuthenticationException("Server or survivor changed. Check the saved address.");
            if(info.Password){
                if(!reply.TryGetProperty("pass",out var field)||field.GetString() is not string grant||
                    !Regex.IsMatch(grant,@"\A[a-f0-9]{48}\z"))throw new IOException("No unlock received. Refresh the list.");
                passes[key]=grant;
            }else passes.TryRemove(key,out _);
            return key;
        });
    }
    internal static async Task<(Bookmark Row,ServerInfo Info)> Unlock(Book book,Bookmark row,ServerInfo info,string? password,CancellationToken token){
        var key=await Access(book.Recall(row,info.Pin),info,password,token);
        token.ThrowIfCancellationRequested();
        var linked=row.Credential==null?row.Paired(key) with {LastPlayed=Files.Now}:row;
        var verified=await Query(linked,token);
        if(verified.Banned)throw new IOException("The host has banned this login.");
        if(!verified.Paired)throw new IOException("The host could not confirm your login. Try again.");
        token.ThrowIfCancellationRequested();
        if(linked!=row)book.Save(linked,row);
        return (linked,verified);
    }
}
internal sealed class PasswordRequired(string message):IOException(message);
