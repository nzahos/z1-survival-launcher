using System.Reflection;
using System.Security.Cryptography;
namespace Survival;

// Service modes do not create application windows, launch the game, touch
// Steam, use the clipboard, write desktop shortcuts or need network access.
internal static class ComponentChecks {
    static void Require(bool condition,string message){
        if(!condition)throw new InvalidOperationException(message);
    }
    static void Refuses<T>(Action action) where T:Exception {
        try{action();}catch(T){return;}
        throw new InvalidOperationException("Expected rejection of an invalid request.");
    }
    internal static void Package(){
        var assembly=Assembly.GetExecutingAssembly();
        string[] keys=assembly.GetManifestResourceNames();
        string[] modules=["browser","catalog","checks","control","debug","effects","field","groups","host",
            "inventory","lighting","loot","peer","players","private","rules","server","settings","solo","survival","ground","senses","terrain","discovery","crafting","medicine","harvest","stations","pickup","combat","hazards","upkeep","ignition","vitals","delivery","network","motion","persistence","definitions","friends","moderation","tuning","world","worlds"];
        string[] extras=["files/HOW TO HOST.txt","files/Launcher/height.wasm","files/Tests/meeting.cjs","files/Tests/slots.cjs","files/Tests/observe.cjs",
            "files/Tools/verify-client.cjs","files/Server/Config/survival.example.yaml"];
        var expected=modules.Select(name=>"files/Launcher/"+name+".cjs").Concat(extras).ToHashSet(StringComparer.Ordinal);
        var actual=keys.Where(k=>k.StartsWith("files/",StringComparison.Ordinal)).ToArray();
        Require(expected.Count==actual.Length&&expected.SetEquals(actual),"Unreviewed or missing installer payload");
        Require(keys.Contains("depot.tsv")&&keys.Contains("upstream.tsv"),"Missing file catalog");
        using var input=assembly.GetManifestResourceStream("depot.tsv")!;
        Require(Convert.ToHexString(SHA256.HashData(input))=="C0DDECC9670325FFE4F677B09081C90E1F8A2EB0357172467E00330FCC1820C4","Incorrect depot index.");
        using var upstream=assembly.GetManifestResourceStream("upstream.tsv")!;
        Require(Convert.ToHexString(SHA256.HashData(upstream))=="4E7EB83025EC56EEA86243F47904B09B2486DC61857F5FA960BB3A0CF7893183","Incorrect server index.");
        Require(Depot.Rows.Count==3476&&Depot.Rows.Count(r=>r.Length>=0)==3331,"Incomplete depot index.");
        Require(Depot.Rows.All(r=>!Path.IsPathRooted(r.Name)&&!r.Name.Split('\\').Contains("..")),"Invalid game path.");
        using var guide=new StreamReader(assembly.GetManifestResourceStream("files/HOW TO HOST.txt")!);
        var instructions=guide.ReadToEnd();
        Require(instructions.Contains("TCP 31117")&&instructions.Contains("Copy public IP")&&instructions.Contains("Multiplayer → Add Server")&&instructions.Contains("Single Player")&&
            instructions.Contains("Leave UDP 1115, 1117 and 1125 closed")&&instructions.Contains("/admin"),"Hosting instructions incomplete");
        Require(Guide.Text.Contains(Depot.ManifestId.ToString())&&Guide.Text.Contains("Steam Mobile")&&!Guide.Text.Contains("download_depot")&&
            Guide.Text.Contains("Multiplayer > Add Server")&&Guide.Text.Contains("Single Player")&&Guide.Text.Contains("Play World")&&Guide.Text.Contains("Restore as Copy")&&Guide.Text.Contains("F8"),"Guide missing.");
    }
    sealed class TestTools:ITools {
        public string Slot=>"guest1";
        public Roster? Roster {get;set;}
        public MenuData? Menu=>null;
        public Task<Reply> Send(Request req)=>throw new InvalidOperationException();
    }
    // No sockets. Fill an address book with slow replies and one recent host.
    static async Task CheckBrowser(){
        using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var entries=Enumerable.Range(1,64).Select(i=>Book.New("Test "+i,"10.0.0."+i) with {LastPlayed=i==64?1:0}).ToArray();
        var gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var order=new List<string>();
        int active=0,max=0,done=0,updates=0;
        async Task<ServerInfo> Lookup(Bookmark row,CancellationToken token){
            order.Add(row.Name);max=Math.Max(max,Interlocked.Increment(ref active));
            try{
                if(row!=entries[^1])await gate.Task.WaitAsync(token);
                if(row==entries[0])throw new IOException("Offline");
                return new ServerInfo("info",1,1537083,19,0,1){Paired=true};
            }finally{Interlocked.Decrement(ref active);}
        }
        var work=Discovery.Scan(entries,b=>b,(row,info,failure)=>{
            if(done++==0)Require(row==entries[^1],"Recent address delayed by offline entries");
            Require(row==entries[0]?failure is IOException&&info==null:info is {Paired:true,Total:19,Capacity:0},"Saved server result");
        },()=>{updates++;first.TrySetResult();},cancel.Token,Lookup);
        await first.Task.WaitAsync(cancel.Token);
        Require(done==1&&!work.IsCompleted&&order[0]==entries[^1].Name&&max==8,"Server refresh blocked behind offline addresses");
        gate.TrySetResult();
        await work;
        Require(done==64&&updates>=2&&max==8&&active==0,"Browser concurrency");
        int late=0;
        using var stop=new CancellationTokenSource();
        var paused=new TaskCompletionSource<ServerInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stale=Discovery.Scan(entries,b=>b,(_,_,_)=>late++,()=>late++,stop.Token,(_,token)=>paused.Task.WaitAsync(token));
        stop.Cancel();
        try{await stale;throw new IOException("Old scan kept running");}catch(OperationCanceledException){}
        Require(late==0,"Stale browser replies published");
    }
    internal static void Run(){
        CheckBrowser().GetAwaiter().GetResult();
        Package();
        var dir=Path.Combine(Files.Root,"State","AppTests","components-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        SetupChecks.Run(dir).GetAwaiter().GetResult();
        var setup=Path.Combine(dir,"resources");
        ServerSetup.LoadApp(setup);
        foreach(var src in Directory.GetFiles(Path.Combine(Files.Root,"Launcher"),"*.cjs"))
            Require(Depot.Digest(src)==Depot.Digest(Path.Combine(setup,"Launcher",Path.GetFileName(src))),"Packaged server file out of date "+Path.GetFileName(src));
        Require(Depot.Digest(Path.Combine(Files.Root,"Launcher","height.wasm"))==Depot.Digest(Path.Combine(setup,"Launcher","height.wasm")),"Terrain reader out of date");
        const string template="survival.example.yaml";
        Require(Depot.Digest(Path.Combine(Files.Root,"Server","Config",template))==Depot.Digest(Path.Combine(setup,"Server","Config",template)),"World template out of date");
        Require(NativeSession.LoadFailure(true,true).Contains("logged out")&&NativeSession.LoadFailure(true,true).Contains("Backup verified.")&&
            !NativeSession.LoadFailure(false,false).Contains("verified")&&!NativeSession.LoadFailure(false,false).Contains("logged out"),
            "Interrupted loads must distinguish a confirmed logout and backup from a transport loss.");
        var originalApp=Environment.GetEnvironmentVariable("SteamAppId");
        var originalGame=Environment.GetEnvironmentVariable("SteamGameId");
        foreach(bool menu in new[]{true,false}){
            var launch=GameSession.LaunchSettings(menu);
            Require(!launch.UseShellExecute&&launch.WorkingDirectory==Files.Work&&launch.FileName==Path.Combine(Files.Work,"H1Z1.exe"),"Launch folder");
            Require((launch.Environment.TryGetValue("SteamAppId",out var appId)?appId:null)==originalApp&&
                (launch.Environment.TryGetValue("SteamGameId",out var gameId)?gameId:null)==originalGame,"Launcher changed the client's platform context");
            Require(launch.Arguments=="sessionid={\"sessionId\":\"0\",\"gameVersion\":2} server=127.0.0.1:"+(menu?"1125":"1115"),"Command line");
        }
        Require(Environment.GetEnvironmentVariable("SteamAppId")==originalApp&&Environment.GetEnvironmentVariable("SteamGameId")==originalGame,"Parent context changed");
        var report=new Progress<(double,string)>();
        Refuses<IOException>(()=>Depot.Install(setup,dir,report,CancellationToken.None));
        Refuses<IOException>(()=>Depot.Install(setup,Path.Combine(setup,"inside"),report,CancellationToken.None));
        Refuses<DirectoryNotFoundException>(()=>Depot.Install(Path.Combine(dir,"missing"),Path.Combine(dir,"new"),report,CancellationToken.None));
        Require(!Directory.Exists(Path.Combine(dir,"new")),"Unexpected staging");
        string fake=Path.Combine(dir,"sample.ini"),history=Path.Combine(dir,"snapshots");
        const string other="[Other]\r\nAO=untouched\r\nOtherOption=F\u00fcll\r\n";
        const string initial="\u00ef\u00bb\u00bf[Display]\r\nMode=Windowed\r\nHDPixelPlus=1.100000\r\n[Rendering]\r\nShadowQuality=4\r\nAO=1\r\nInteriorLighting=1\r\nLightingQuality=1\r\n";
        File.WriteAllText(fake,initial+other,Encoding.Latin1);
        var settings=new GraphicsStore(fake,history);var before=settings.Capture("Test only");
        Require(before.Values.Count==6&&!before.Values.Any(t=>t.Value.Contains("untouched")),"Graphics fields");
        File.WriteAllText(fake,initial.Replace("Quality=4","Quality=0").Replace("AO=1","AO=0")+other,Encoding.Latin1);
        var after=settings.Capture("Changed");
        Require(GraphicsStore.Diff(before,after).Contains("ShadowQuality")&&GraphicsStore.Diff(before,after).Contains("AO"),"Quality diff");
        Require(GraphicsStore.LightingCheck(after.Values).Contains("Ambient occlusion"),"Disabled ambient occlusion");
        Require(GraphicsStore.LightingCheck(before.Values).StartsWith("Launch"),"Unknown switches");
        var quality=new Dictionary<string,string>(before.Values){{"Rendering.FogShadowsEnable","1"}};
        Require(GraphicsStore.LightingCheck(quality).Contains("are on"),"Saved lighting switches");
        quality["Rendering.FogShadowsEnable"]="0";quality["Rendering.InteriorLighting"]="0";
        var notice=GraphicsStore.LightingCheck(quality);
        Require(notice.Contains("Fog shadows")&&notice.Contains("Interior lighting")&&!notice.Contains("Ambient occlusion"),"Disabled lighting");
        settings.Restore(before);
        var expectedBytes=Encoding.Latin1.GetBytes(initial+other);
        Require(File.ReadAllBytes(fake).SequenceEqual(expectedBytes)&&settings.History().Count()==4,"Selective restore");
        Refuses<InvalidDataException>(()=>settings.Restore(before with {Values=new(){{"Other.AO","1"}}}));
        Refuses<InvalidDataException>(()=>settings.Restore(before with {Values=new(){{"Rendering.AO","1\n"}}}));
        Require(File.ReadAllBytes(fake).SequenceEqual(expectedBytes),"Unexpected settings modification");
        foreach(var (text,limit) in new[]{("",0),("0",0),("1",1),("12",12),(" 1000000 ",1000000),("2147483647",int.MaxValue)})
            Require(HostOptions.TryRead(text,out var number)&&number==limit,"Player limit "+text);
        foreach(var bad in new[]{"-1","7.1","1e3","20 players","2147483648","+9"})
            Require(!HostOptions.TryRead(bad,out _),"Invalid limit "+bad);
        var sampleFriend=new FriendInfo("friend"+new string('3',24),"Robin",new string('0',32),0,false);
        var sampleHost=new HostIdentity("","",[],string.Concat(Enumerable.Repeat("01",24)));
        var restored=Invite.FriendToken(sampleHost,sampleFriend);
        Require(restored=="9380247d87c7a7613f3ee10f916f48b93819009a94a2d553","Friend recovery differs from the server");
        Require(Invite.FriendToken(sampleHost,sampleFriend with {Access=new string('1',32)})!=restored,"Recovery failed to rotate access");
        var recovery=new Invite("127.0.0.1",sampleFriend.Slot,new string('a',64),restored);
        Require(Invite.Parse(recovery.Code)==recovery,"Friend recovery invite round trip");
        Require(new MenuFrame(-1920,56,1920,1080).Actions()==new MenuFrame(-1368,942,248,96),"Secondary-screen menu position");
        Require(new MenuFrame(16,16,1280,720).Actions()==new MenuFrame(384,607,165,64),"Scaled game menu position");
        Refuses<FormatException>(()=>ServerLock.From("   "));
        Refuses<FormatException>(()=>ServerLock.From(new string('x',129)));
        var checkValue=Convert.ToHexString(RandomNumberGenerator.GetBytes(8))+" 路";
        var gate=ServerLock.From(checkValue);
        Require(gate.Valid&&gate!=ServerLock.From(checkValue)&&!JsonSerializer.Serialize(gate).Contains(checkValue),"Password storage");
        Require(!new ServerLock(1,"broken","").Valid,"Missing password verifier");
        Refuses<FormatException>(()=>Invite.Parse((recovery with {Slot="host"}).Code));
        using(var change=FriendGate.Enter(dir))Refuses<IOException>(()=>FriendGate.Enter(dir));
        Require(!File.Exists(Path.Combine(dir,"access-change.lock")),"Friend editor did not release access");
        var book=new Book(Path.Combine(dir,"check-book.json"));
        var testKey=new Invite("127.0.0.1","guest1",new string('a',64),Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant());
        var plain=Book.New("  "," 127.0.0.1:31117 ");
        Require(plain.Name=="127.0.0.1"&&plain.Address==plain.Name,"Single IP input");
        Require(Book.New(plain.Name,"10.0.0.1",plain).Name=="10.0.0.1","Default name follows address edits");
        var row=Book.New("The long road","127.0.0.1:31117",key:testKey);
        book.Save(row);
        Require(book.List().Single().Access()==testKey,"Saved login did not round-trip.");
        Require(!File.ReadAllText(Path.Combine(dir,"check-book.json")).Contains(testKey.Secret),"Visible invite");
        Refuses<IOException>(()=>book.Save(Book.New("Duplicate",row.Address)));
        // Parsing and encryption only. Do not contact a network service.
        const string publicExample="93.184.216.34";
        Require(OutsideAddress.Parse(" "+publicExample+"\n")==publicExample&&!Invite.Private(publicExample),"Public IPv4");
        foreach(string invalid in new[]{"0.0.0.0","10.30.0.1","127.0.0.1","100.127.255.255","172.31.5.6","192.168.0.2",
            "169.254.11.11","192.0.2.2","198.18.1.2","203.0.113.10","239.1.2.3","1.1.01.1","1.1.1","[::1]","1.2.3.4:31117","https://example.com"})
            Refuses<FormatException>(()=>OutsideAddress.Parse(invalid));
        Refuses<FormatException>(()=>Book.New("Reserved address","203.0.113.10"));
        var localHost=new Invites("test","192.168.1.4",null,testKey.Cert);
        Require(localHost.Share==localHost.Ip&&(localHost with {PublicIp=publicExample}).Share==publicExample,"Copy IP target");
        Refuses<InvalidDataException>(()=>{_= (localHost with {PublicIp="10.0.0.1"}).Share;});
        var outside=Book.New("Friends",publicExample+":31117",row);
        book.Save(outside,row);
        var paired=book.List().Single();
        Require(paired.Address==publicExample&&paired.Access()==(testKey with {Address=publicExample}),"Updated IP lost certificate or seat");
        Require(!File.ReadAllText(Path.Combine(dir,"check-book.json")).Contains(testKey.Secret),"Visible Internet invite");
        Require((paired with {Address="10.1.2.3"}).Access()==null,"Credential used without editing IP");
        book.Remove(paired);
        Require(book.List().Count==0,"Removing an Internet host");
        var fresh=Book.New("Renamed host","10.0.0.21");
        var savedAgain=book.Recall(fresh,testKey.Cert);
        Require(savedAgain.Access()==(testKey with {Address=fresh.Address}),"Lost player identity after removing a server");
        Require(book.Recall(fresh,new string('c',64))==fresh,"Reused player identity on a different host");
        Require(!File.ReadAllText(Path.Combine(dir,"PlayerLogins",testKey.Cert+".json")).Contains(testKey.Secret),"Player history exposed access");
        Refuses<InvalidDataException>(()=>book.Recall(fresh,"../wrong"));
        Refuses<FormatException>(()=>Book.New("Wrong port","10.0.0.1:1115"));
        Refuses<FormatException>(()=>Book.New(new string('x',41),"10.1.2.3"));
        Require((row with {Pin=new string('b',64)}).Access()==null,"Mismatched pin accepted");
        var sampleMenu=new MenuData("check",[new MenuRow("Group","item","Item","Detail","spawn",1,false)]);
        var uncompressed=JsonSerializer.SerializeToUtf8Bytes(sampleMenu,Files.Options);
        var packed=new byte[System.IO.Compression.BrotliEncoder.GetMaxCompressedLength(uncompressed.Length)];
        Require(System.IO.Compression.BrotliEncoder.TryCompress(uncompressed,packed,out int length),"Catalog fixture");
        JsonElement Catalog(int n)=>JsonSerializer.SerializeToElement(new{size=n,content=packed[..length]});
        Require(Link.UnpackMenu(Catalog(uncompressed.Length)).Rows.Single()==sampleMenu.Rows.Single(),"Compressed catalog");
        foreach(int invalid in new[]{0,uncompressed.Length-1,uncompressed.Length+1,2_000_001})
            Refuses<InvalidDataException>(()=>Link.UnpackMenu(Catalog(invalid)));
        var auth=new TestTools();
        var self=new Player("guest1","Birch","a",false,true,[0,0,0]);
        var leader=new Player("host","Test","b",true,true,[0,0,0]);
        void Check(Player entry,bool canOpen){
            auth.Roster=new("test",Files.Now,[entry,leader]);
            Require((Permissions.Current(auth)!=null)==canOpen,"Admin gate");
        }
        Check(self,false);Check(self with {Admin=true,Ready=false},false);Check(self with {Admin=true},true);Check(self,false);
        Files.Write(Path.Combine(dir,"checks.json"),new {passed=true,profiles=2,graphics=true,directJoin=true,serverPassword=true,forwarding=true,permissions=true,resources=true,steamLaunched=false,gameLaunched=false});
    }
}
