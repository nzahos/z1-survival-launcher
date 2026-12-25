using System.Text.RegularExpressions;
namespace Survival;

// Host-only settings, outside the world snapshots and the in-game F8 schema.
// Roles authorize the /admin command. They never activate it on login.
internal enum RuleChange { Promote, Revoke, Reset, Ban, Unban }
internal record PlayerRules(int Version,string Revision,bool AllowEveryone,string[] Admins,string[] Denied,string[] Banned) {
    internal static PlayerRules Initial=>new(1,new string('0',32),false,[],[],[]);
    internal static bool Guest(string? slot)=>slot!=null&&Regex.IsMatch(slot,@"\A(?:guest[1-7]|friend[a-f0-9]{24})\z");
    internal static string FileName(string directory)=>Path.Combine(directory,"moderation.json");
    static PlayerRules Verify(PlayerRules? data){
        if(data==null||data.Version!=1||data.Revision==null||!Regex.IsMatch(data.Revision,@"\A[a-f0-9]{32}\z")||
           data.Admins==null||data.Denied==null||data.Banned==null)throw new IOException("Cannot read player permissions. Hosting is paused.");
        var ids=new HashSet<string>();
        foreach(var slot in data.Admins.Concat(data.Denied).Concat(data.Banned))
            if(!Guest(slot)||!ids.Add(slot))throw new IOException("Conflicting player permissions. Check the saved rules.");
        return data;
    }
    internal static PlayerRules Load(string directory){
        var path=FileName(directory);
        return File.Exists(path)?Verify(Files.Read<PlayerRules>(path)):Initial;
    }
    internal bool Allowed(string id)=>id=="host"||Guest(id)&&!Banned.Contains(id)&&!Denied.Contains(id)&&(AllowEveryone||Admins.Contains(id));
    internal PlayerRules WithPlayer(string id,RuleChange change){
        if(!Guest(id))throw new IOException("The host keeps admin access.");
        if(Banned.Contains(id)!=(change==RuleChange.Unban))throw new IOException("This player's ban status changed. Check the list.");
        var admins=Admins.ToHashSet();var denied=Denied.ToHashSet();var banned=Banned.ToHashSet();
        admins.Remove(id);denied.Remove(id);banned.Remove(id);
        switch(change){
            case RuleChange.Promote:admins.Add(id);break;
            case RuleChange.Revoke:denied.Add(id);break;
            case RuleChange.Ban:banned.Add(id);break;
            case RuleChange.Reset:case RuleChange.Unban:break;
            default:throw new ArgumentOutOfRangeException(nameof(change));
        }
        return this with {Admins=admins.Order().ToArray(),Denied=denied.Order().ToArray(),Banned=banned.Order().ToArray()};
    }
    internal PlayerRules Save(string directory){
        Directory.CreateDirectory(directory);
        using var gate=new FileStream(Path.Combine(directory,"players-edit.lock"),FileMode.OpenOrCreate,FileAccess.Write,FileShare.None,
            4096,FileOptions.DeleteOnClose);
        if(Load(directory).Revision!=Revision)throw new IOException("The permissions changed. Review the current settings and try again.");
        var next=Verify(this with {Revision=Guid.NewGuid().ToString("N")});
        Files.Write(FileName(directory),next);
        if(Load(directory).Revision!=next.Revision)throw new IOException("Could not verify player permissions.");
        return next;
    }
    internal static string Kick(string directory,string server,string slot,string session){
        var owner=Files.Read<Lease>(Path.Combine(directory,"owner.json"));
        var board=Files.Read<JoinBoard>(Path.Combine(directory,"pending.json"));
        if(!Guest(slot)||owner?.Id!=server||board?.Server!=server||!Regex.IsMatch(session,@"\A[a-f0-9]{32}\z")||
           board.Connections?.Any(c=>c.Slot==slot&&c.Session==session)!=true)
            throw new IOException("That connection has ended. Select a connected player.");
        var id=Guid.NewGuid().ToString("N");
        Files.Write(Path.Combine(directory,"kick.json"),new{server,id,slot,session,at=Files.Now});
        return id;
    }
}
internal record PlayerVisit(string Slot,string Name,long First,long Last);
internal record HostPerson(string Slot,string Name,string? Survivor,long First,long Last,bool LoginRevoked,
    string? Session=null,bool InWorld=false,bool Active=false) {
    internal bool Host=>Slot=="host";
    internal bool Connected=>Session!=null||InWorld;
    internal bool Legacy=>Slot.StartsWith("guest",StringComparison.Ordinal);
    internal string Identifier=>Host?"Host":Legacy?"#"+Slot[^1]:Slot.Length>=6?"#"+Slot[^6..].ToUpperInvariant():"";
    internal string State(PlayerRules policy)=>policy.Banned.Contains(Slot)?"Banned":LoginRevoked?"Login revoked":
        InWorld?"In game":Connected?"Connected":"Offline";
    internal string Role(PlayerRules rules)=>Host?"Host":rules.Banned.Contains(Slot)?"Banned":LoginRevoked?"Login revoked":
        Active?"Admin active":rules.Admins.Contains(Slot)?"Admin":rules.Denied.Contains(Slot)?"Admin revoked":rules.AllowEveryone?"Can use /admin":"Player";
    internal static HostPerson[] Merge(IReadOnlyList<FriendInfo> people,IReadOnlyList<SavedSurvivor> seats,
        IReadOnlyList<PlayerVisit> history,JoinBoard? board,Roster? roster,PlayerRules rules){
        var players=new Dictionary<string,HostPerson>();
        HostPerson Find(string id){
            if(!PlayerRules.Guest(id)&&id!="host")throw new IOException("Unexpected player record.");
            return players.GetValueOrDefault(id)??new(id,"Player",null,0,0,false);
        }
        foreach(var slot in rules.Admins.Concat(rules.Denied).Concat(rules.Banned))players[slot]=Find(slot);
        foreach(var row in people)
            players[row.Slot]=Find(row.Slot) with {Name=string.IsNullOrWhiteSpace(row.Name)?"Player":row.Name,First=row.Since,LoginRevoked=row.Revoked};
        foreach(var row in history){
            var p=Find(row.Slot);
            players[row.Slot]=p with {Name=string.IsNullOrWhiteSpace(row.Name)?p.Name:row.Name,
                First=p.First>0?Math.Min(p.First,row.First):row.First,Last=row.Last};
        }
        foreach(var row in seats){
            var p=Find(row.Slot);
            players[row.Slot]=p with {Survivor=row.Name};
        }
        foreach(var c in board?.Connections??[])
            players[c.Slot]=Find(c.Slot) with {Session=c.Session};
        if(roster!=null&&roster.Server==board?.Server){
            foreach(var row in roster.Players){
                var p=Find(row.Slot);
                if(!p.Host&&p.Session==null)continue;
                players[row.Slot]=p with {Survivor=row.Name,InWorld=row.InWorld,Active=row.Admin};
            }
        }
        return players.Values.Select(p=>p with {Name=p.Host?"You":p.Name=="Player"&&!string.IsNullOrWhiteSpace(p.Survivor)?p.Survivor:p.Name})
            .OrderByDescending(v=>v.Connected).ThenByDescending(v=>v.InWorld).ThenBy(v=>v.Host)
            .ThenByDescending(v=>Math.Max(v.Last,v.First)).ThenBy(v=>v.Name,StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(v=>v.Slot,StringComparer.Ordinal).ToArray();
    }
}
