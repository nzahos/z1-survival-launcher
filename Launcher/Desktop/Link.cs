using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
namespace Survival;
internal record Lease(string Id,int Pid,string Mode);
internal record ServerEvent(long At,string Text);
internal record HostState(string Id,int Pid,string State,string Phase,int Players,int Clients,int Npcs,int Vehicles,int Guests,long Updated,bool SaveFailed,bool LocalPresent,
    int InWorld,long Started,long? LastSave,ServerEvent[]? Events,int Errors,int Capacity=8,int WaitSeconds=0,long LastEarlyLogout=0);
internal record MenuRow(string Group,string Id,string Name,string Info,string Verb,int Max,bool Ground) {
    public string Label => Name;
    public string Subtitle => Info;
}
internal record MenuData(string Server, MenuRow[] Rows);
internal record Player(string Slot,string Name,string Id,bool Admin,bool Ready,float[] Pos,bool InWorld=false,bool CanAdmin=false);
internal record Roster(string Server,long At,Player[] Players,int Total=0,int Capacity=1);
internal record SettingRow(int Index,string Key,string Group,string Name,string Help,string Kind,string Unit,string When,
    decimal Step,decimal? Min,decimal? Max,string[]? Choices,string[]? Labels,string Value,string Standard,string? Previous,bool Popular);
internal record SettingsData(string Revision,string Profile,SettingRow[] Rows);
internal record Request(string Server,string Key,string Character,string Id,int Count,bool Ground,string? Player,
    string? Revision=null,Dictionary<string,string>? Changes=null);
internal record Reply(string Key,bool Ok,string Text,SettingsData? Settings=null);
internal interface ITools {
    string Slot {get;}
    Roster? Roster {get;}
    MenuData? Menu {get;}
    Task<Reply> Send(Request request);
}
internal static class Permissions {
    internal static Player? Current(ITools player) => player.Roster?.Players.FirstOrDefault(p=>p.Slot==player.Slot&&p.Admin&&p.Ready);
}
internal sealed class LocalTools(string mode,string slot,string server):ITools {
    readonly string dir=Files.State(mode);
    MenuData? menu;
    public string Slot=>slot;
    internal HostState? Status {
        get{
            var state=Files.Read<HostState>(Path.Combine(dir,"status.json"));
            return state?.Id==server?state:null;
        }
    }
    public Roster? Roster {
        get {
            var value=Files.Read<Roster>(Path.Combine(dir,"players.json"));
            return value?.Server==server&&Files.Now-value.At<2500?value:null;
        }
    }
    public MenuData? Menu {
        get {
            if(Permissions.Current(this)==null)return null;
            menu??=Files.Read<MenuData>(Path.Combine(dir,"menu.json"));
            return menu?.Server==server?menu:null;
        }
    }
    public async Task<Reply> Send(Request req) {
        if(Permissions.Current(this)?.Id!=req.Character)throw new InvalidOperationException("Admin mode ended.");
        Files.Write(Path.Combine(dir,"request-"+slot+".json"),req);
        for(int i=0;i<300;i++){
            await Task.Delay(100);
            var reply=Files.Read<Reply>(Path.Combine(dir,"reply-"+slot+".json"));
            if(reply?.Key==req.Key)return reply;
        }
        throw new TimeoutException("No confirmation yet. Check the world before retrying.");
    }
}
internal record Invitation(string Slot,string Code);
internal record Invites(string Server,string Ip,Invitation[]? Invitations,string Cert,string? PublicIp=null,bool Password=false){
    internal string Share=>PublicIp==null?Ip:Invite.PublicAddress(PublicIp)?PublicIp:
        throw new InvalidDataException("Check the Internet address in Network setup.");
}
internal record FriendInfo(string Slot,string Name,string Access,long Since,bool Revoked);
internal static class FriendGate {
    internal static FileStream Enter(string directory){
        Directory.CreateDirectory(directory);
        string file=Path.Combine(directory,"access-change.lock");
        var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.DeleteOnClose);
        if(File.Exists(Path.Combine(directory,"owner.json"))||File.Exists(Path.Combine(directory,"operation.json"))){
            stream.Dispose();throw new IOException("Stop the server before changing access.");
        }
        return stream;
    }
}
internal record ServerLock(int Version,string Salt,string Hash) {
    internal static ServerLock From(string password){
        if(string.IsNullOrWhiteSpace(password)||password.Length>128||password.Any(char.IsControl))
            throw new FormatException("Use 1 to 128 characters. A password cannot be just spaces.");
        var bytes=new UTF8Encoding(false,true).GetBytes(password);
        try{
            var salt=RandomNumberGenerator.GetBytes(16);
            var hash=Rfc2898DeriveBytes.Pbkdf2(bytes,salt,600000,HashAlgorithmName.SHA256,32);
            return new(1,Convert.ToHexStringLower(salt),Convert.ToHexStringLower(hash));
        }finally{CryptographicOperations.ZeroMemory(bytes);}
    }
    internal bool Valid=>Version==1&&Salt!=null&&Hash!=null&&Regex.IsMatch(Salt,@"\A[a-f0-9]{32}\z")&&Regex.IsMatch(Hash,@"\A[a-f0-9]{64}\z");
}
internal record HostIdentity(string Cert,string Key,string[] Secrets,string? AccessKey=null,ServerLock? Password=null,int JoinVersion=0);
internal record GuestConnection(string Slot,string Session);
internal record KickReceipt(string Id,bool Ok);
internal record JoinBoard(string Server,string[] Active,int Capacity=8,int Requested=8,bool Password=false,
    GuestConnection[]? Connections=null,string? Revision=null,bool AllowEveryone=false,bool PolicyError=false,KickReceipt? Kick=null);
internal record Invite(string Address,string Slot,string Cert,string Secret) {
    public static bool Private(string address){
        if(!IPAddress.TryParse(address,out var ip)||ip.ToString()!=address||ip.AddressFamily!=AddressFamily.InterNetwork)return false;
        var b=ip.GetAddressBytes();
        return address=="127.0.0.1"||b[0]==10||b[0]==192&&b[1]==168||b[0]==172&&b[1]>=16&&b[1]<32||b[0]==100&&b[1]>=64&&b[1]<128;
    }
    // Keep the same special-purpose ranges as the host. Only private
    // adapter addresses can appear in the local listening-address picker.
    internal static bool PublicAddress(string address){
        if(!IPAddress.TryParse(address,out var ip)||ip.ToString()!=address||
            ip.AddressFamily!=AddressFamily.InterNetwork||Private(address))return false;
        var b=ip.GetAddressBytes();
        if(b[0] is 0 or 127 or >=224||b[0]==169&&b[1]==254)return false;
        if(b[0]==192&&((b[1]==0&&b[2] is 0 or 2)||(b[1]==88&&b[2]==99)))return false;
        if(b[0]==198&&(b[1] is 18 or 19||b[1]==51&&b[2]==100))return false;
        return !(b[0]==203&&b[1]==0&&b[2]==113);
    }
    internal static bool Destination(string address)=>Private(address)||PublicAddress(address);
    public static string[] Addresses()=>NetworkInterface.GetAllNetworkInterfaces().Where(a=>a.OperationalStatus==OperationalStatus.Up)
        .SelectMany(a=>a.GetIPProperties().UnicastAddresses).Select(i=>i.Address.ToString()).Where(a=>a!="127.0.0.1"&&Private(a)).Distinct().ToArray();
    public static Invite Parse(string text){
        string[] v=text.Trim().Split('|');
        if(v.Length!=5||v[0]!="Z1"||!Destination(v[1])||!Regex.IsMatch(v[2],@"\A(?:guest[1-7]|friend[a-f0-9]{24})\z")||
           !Regex.IsMatch(v[3],@"^[a-f0-9]{64}$")||!Regex.IsMatch(v[4],@"^[a-f0-9]{48}$"))
            throw new FormatException("Copy the complete private recovery code from your host first.");
        return new(v[1],v[2],v[3],v[4]);
    }
    internal string Code=>string.Join('|',"Z1",Address,Slot,Cert,Secret);
    static string Vault=>Path.Combine(Files.State("coop"),"host.dpapi");
    internal static bool HasPassword=>File.Exists(Vault)&&Load().Password!=null;
    // The caller holds the host file lock. No password or verifier is
    // written to the command line, player list or ordinary settings.
    internal static void ChangePassword(ServerLock? entry){
        if(entry is {Valid:false})throw new InvalidDataException("Check the new password.");
        var exists=File.Exists(Vault);
        var host=exists?Load():Create();
        Store(host with {Password=entry},exists);
    }
    internal static HostIdentity Load(){
        var bytes=ProtectedData.Unprotect(File.ReadAllBytes(Vault),null,DataProtectionScope.CurrentUser);
        try{
            var host=JsonSerializer.Deserialize<HostIdentity>(bytes,Files.Options)??throw new InvalidDataException("Cannot read this PC's host identity.");
            if(host.Password is {Valid:false})throw new InvalidDataException("Cannot read this PC’s server password.");
            return host;
        }finally{CryptographicOperations.ZeroMemory(bytes);}
    }
    static void Store(HostIdentity host,bool replace){
        Directory.CreateDirectory(Path.GetDirectoryName(Vault)!);
        string stage=Vault+"."+Guid.NewGuid().ToString("N");
        File.WriteAllBytes(stage,ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(host,Files.Options),null,DataProtectionScope.CurrentUser));
        File.Move(stage,Vault,replace);
    }
    static string Token()=>Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
    internal static void Rotate(int index) {
        if(File.Exists(Path.Combine(Files.State("coop"),"owner.json")))throw new IOException("Stop the private server first.");
        var host=Load();host.Secrets[index]=Token();Store(host,true);
    }
    internal static string FriendToken(HostIdentity host,FriendInfo row){
        if(host.AccessKey==null)throw new IOException("Start the server once to set up friend recovery.");
        var message=Encoding.ASCII.GetBytes("Z1-friend-v1/"+row.Slot+"/"+row.Access);
        return Convert.ToHexStringLower(HMACSHA256.HashData(Convert.FromHexString(host.AccessKey),message))[..48];
    }
    static HostIdentity Create(){
        using var key=RSA.Create(3072);
        var request=new CertificateRequest("CN=Z1 private session",key,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false,false,0,true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature|X509KeyUsageFlags.KeyEncipherment,true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection{new Oid("1.3.6.1.5.5.7.3.1")},false));
        using var cert=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-10),DateTimeOffset.UtcNow.AddYears(5));
        return new(cert.ExportCertificatePem(),key.ExportPkcs8PrivateKeyPem(),Enumerable.Range(0,7).Select(_=>Token()).ToArray(),Token());
    }
    internal static void IssueCertificate(bool persistent){
        if(!Console.IsOutputRedirected||persistent&&!Files.IsHost)throw new InvalidOperationException();
        var host=persistent&&File.Exists(Vault)?Load():Create();
        if(host.AccessKey==null){
            host=host with {AccessKey=Token()};
            if(persistent)Store(host,true);
        }else if(persistent&&!File.Exists(Vault))Store(host,false);
        // Share the identity with the child host through a private pipe.
        using var output=Console.OpenStandardOutput();
        output.Write(JsonSerializer.SerializeToUtf8Bytes(host with {JoinVersion=2},Files.Options));
    }
}
// Headless transport checks can keep the public-looking endpoint in TLS,
// saved IPs and sign-in while forcing every actual socket to this PC.
// Normal launcher sessions always connect to the chosen IPv4 address.
internal static class GuestEndpoint {
    internal static string? Fixture{get;private set;}
    internal static void UseLoopbackFixture(bool forwarded)=>Fixture=forwarded?"93.184.216.34":"127.0.0.1";
    internal static IPAddress ConnectAddress(string address){
        if(Fixture==null)return IPAddress.Parse(address);
        if(address!=Fixture)throw new InvalidOperationException("Unexpected loopback test target.");
        return IPAddress.Loopback;
    }
}
internal sealed class Link:ITools,IDisposable {
    readonly TcpClient socket=new(AddressFamily.InterNetwork){NoDelay=true};
    readonly CancellationTokenSource lifetime=new();
    readonly SemaphoreSlim writer=new(1);
    readonly UdpClient?[] udp=new UdpClient?[3];
    readonly IPEndPoint?[] endpoint=new IPEndPoint?[3];
    SslStream? stream;
    volatile Roster? roster;
    volatile MenuData? menu;
    volatile Reply? answer;
    volatile bool closed;
    internal string? Error {get;private set;}
    internal string? Removal {get;private set;}
    internal int WaitSeconds {get;private set;}
    public string Slot {get;private set;}="";
    public Roster? Roster => !closed&&Files.Now-roster?.At<2800?roster:null;
    public MenuData? Menu=>Permissions.Current(this)==null?null:menu;
    internal bool Connected=>!closed&&stream?.IsAuthenticated==true;
    public int Port(int channel)=>((IPEndPoint)udp[channel]!.Client.LocalEndPoint!).Port;
    internal async Task Start(Invite invite,bool probe=false,string? alias=null) {
        Slot=invite.Slot;
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var cancel=timeout.Token;
        for(int i=1;i<=2;i++){
            var u=udp[i]=new UdpClient(AddressFamily.InterNetwork){ExclusiveAddressUse=true};
            u.Client.ReceiveBufferSize=1024*1024;
            u.Client.Bind(new IPEndPoint(IPAddress.Loopback,probe?0:i==1?1115:1117));
        }
        await socket.ConnectAsync(GuestEndpoint.ConnectAddress(invite.Address),31117,cancel);
        var pin=Convert.FromHexString(invite.Cert);
        stream=new SslStream(socket.GetStream(),false,(_,cert,_,_)=>cert!=null&&CryptographicOperations.FixedTimeEquals(pin,cert.GetCertHash(HashAlgorithmName.SHA256)));
        await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions {
            TargetHost=invite.Address,EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13
        },cancel);
        await Write(0,JsonSerializer.SerializeToUtf8Bytes(new{op="join",version=1,slot=Slot,secret=invite.Secret,pass=Discovery.Permission(invite),name=alias,compactMenu=true}),cancel);
        var (ch,first)=await Read(cancel);
        using var doc=JsonDocument.Parse(first);
        if(ch==0&&doc.RootElement.GetProperty("op").GetString()=="wait"){
            WaitSeconds=Math.Clamp(doc.RootElement.GetProperty("waitSeconds").GetInt32(),1,61);
            throw new IOException($"The next guest can join in {WaitSeconds}s.");
        }
        if(ch==0&&doc.RootElement.GetProperty("op").GetString()=="banned")throw new IOException("The host has banned this login.");
        if(ch==0&&doc.RootElement.GetProperty("op").GetString()=="password")
            throw new IOException("Enter this server’s password in Multiplayer.");
        if(ch!=0||doc.RootElement.GetProperty("op").GetString()!="ready")
            throw new IOException("Unable to join. Check the server in the game menu and make sure it has room.");
        _=Guard(Incoming);_=Guard(Heartbeat);
        for(int k=1;k<=2;k++){int i=k;_=Guard(()=>Outgoing(i));}
    }
    async Task Guard(Func<Task> run){
        try{await run().ConfigureAwait(false);}
        catch(Exception e){if(!closed){Error="Host connection ended. "+e.Message;Dispose();}}
    }
    async Task Write(byte ch,byte[] data,CancellationToken cancel){
        byte[] frame=new byte[5+data.Length];frame[0]=ch;BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(1),data.Length);data.CopyTo(frame,5);
        await writer.WaitAsync(cancel).ConfigureAwait(false);
        try{await stream!.WriteAsync(frame,cancel).ConfigureAwait(false);}finally{writer.Release();}
    }
    async Task<(byte,byte[])> Read(CancellationToken cancel) {
        var head=new byte[5];await stream!.ReadExactlyAsync(head,cancel).ConfigureAwait(false);
        int n=BinaryPrimitives.ReadInt32BigEndian(head.AsSpan(1));
        if(head[0]>2||n<1||n>(head[0]==0?2_000_000:65507))throw new InvalidDataException("Invalid host response.");
        var bytes=new byte[n];await stream.ReadExactlyAsync(bytes,cancel).ConfigureAwait(false);
        return (head[0],bytes);
    }
    async Task Heartbeat(){
        while(!closed){await Task.Delay(9000,lifetime.Token).ConfigureAwait(false);
          await Write(0,"{\"op\":\"ping\"}"u8.ToArray(),lifetime.Token).ConfigureAwait(false);}
    }
    async Task Outgoing(int ch){
        while(!closed){
            UdpReceiveResult data;
            try{data=await udp[ch]!.ReceiveAsync(lifetime.Token).ConfigureAwait(false);}
            catch(SocketException ex)when(ex.SocketErrorCode is SocketError.ConnectionReset or SocketError.ConnectionRefused){
                // The game releases its login port as it changes zones.
                // A pending reply may receive Windows UDP ICMP 10054.
                // It does not mean the authenticated TLS session ended.
                endpoint[ch]=null;continue;
            }
            if(!data.RemoteEndPoint.Address.Equals(IPAddress.Loopback)||data.Buffer.Length==0||data.Buffer.Length>4096)continue;
            endpoint[ch]=data.RemoteEndPoint;
            await Write((byte)ch,data.Buffer,lifetime.Token).ConfigureAwait(false);
        }
    }
    internal static MenuData UnpackMenu(JsonElement root){
        int n=root.GetProperty("size").GetInt32();
        if(n is <1 or >2_000_000)throw new InvalidDataException("Invalid menu size.");
        var data=root.GetProperty("content").GetBytesFromBase64();
        var output=new byte[n];
        if(!System.IO.Compression.BrotliDecoder.TryDecompress(data,output,out int count)||count!=n)
            throw new InvalidDataException("Incomplete menu.");
        return JsonSerializer.Deserialize<MenuData>(output,Files.Options)??throw new InvalidDataException("Empty menu.");
    }
    async Task Incoming(){
        while(!closed){
            var (ch,bytes)=await Read(lifetime.Token).ConfigureAwait(false);
            if(ch>0){
                if(endpoint[ch] is {} ep)await udp[ch]!.SendAsync(bytes,ep,lifetime.Token).ConfigureAwait(false);
                continue;
            }
            using var msg=JsonDocument.Parse(bytes);
            var root=msg.RootElement;
            switch(root.GetProperty("op").GetString()) {
                case "kicked":Removal="The host removed you from this session. You can rejoin.";throw new IOException(Removal);
                case "banned":Removal="The host has banned this login.";throw new IOException(Removal);
                case "status":
                    var status=root.GetProperty("status").Deserialize<Roster>(Files.Options)!;
                    roster=status with {At=Files.Now};
                    if(Permissions.Current(this)==null)menu=null;
                    break;
                case "menu.br":menu=UnpackMenu(root);break;
                case "menu":menu=root.GetProperty("menu").Deserialize<MenuData>(Files.Options);break;
                case "reply":answer=root.GetProperty("result").Deserialize<Reply>(Files.Options);break;
            }
        }
    }
    public async Task<Reply> Send(Request request){
        if(Permissions.Current(this)?.Id!=request.Character)throw new InvalidOperationException("Admin mode ended.");
        await Write(0,JsonSerializer.SerializeToUtf8Bytes(new{op="action",request},Files.Options),lifetime.Token);
        for(int i=0;i<300;i++){
            await Task.Delay(100,lifetime.Token);
            if(answer?.Key==request.Key)return answer;
        }
        throw new TimeoutException("No confirmation yet. Check the world before retrying.");
    }
    public void Dispose() {
        if(closed)return;closed=true;lifetime.Cancel();
        foreach(var channel in udp)channel?.Dispose();
        stream?.Dispose();socket.Dispose();
    }
}
