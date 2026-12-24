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
// Reconnecting a player who lost a bookmark is an explicit owner action.
// Matching an alias never restores another player's inventory.
internal sealed class FriendsWindow:Shell {
    readonly ListBox names=new(){Height=225};
    readonly TextBlock note=Text("",13,Muted);
    readonly Button revoke,restore;
    readonly string directory=Files.State("coop");
    string FileName=>Path.Combine(directory,"friends.json");
    readonly List<FriendInfo> people;
    readonly string? address;
    readonly bool locked;
    sealed record Person(string Id,string Name,bool Blocked,bool Legacy);
    Person? Selected=>(names.SelectedItem as ListBoxItem)?.Tag as Person;
    internal FriendsWindow(string? ip,bool hosting,bool preview=false):base(559,548){
        Title="Z1 Survival   /   Saved players";WindowStartupLocation=WindowStartupLocation.CenterOwner;
        locked=hosting;address=ip;
        var avatars=preview?new List<SavedSurvivor>{new("friend"+new string('1',24),"Maple")}:
            Files.Read<List<SavedSurvivor>>(Path.Combine(directory,"seats.json"))??[];
        people=preview?[new("friend"+new string('1',24),"Robin","",1500000000000,false),new("friend"+new string('2',24),"Willow","",1500000000000,false)]:
            File.Exists(FileName)?Files.Read<List<FriendInfo>>(FileName)??throw new IOException("Could not read the friend list."):[];
        foreach(var f in people.OrderByDescending(f=>f.Since)){
            if(!Regex.IsMatch(f.Slot,@"\Afriend[a-f0-9]{24}\z"))throw new IOException("Invalid friend record.");
            var survivor=avatars.Find(c=>c.Slot==f.Slot)?.Name;
            string who=string.IsNullOrWhiteSpace(f.Name)?survivor??"Player":f.Name;
            var when=DateTimeOffset.FromUnixTimeMilliseconds(f.Since).ToLocalTime().ToString("MMM d, yyyy   HH:mm");
            Add(new(f.Slot,who,f.Revoked,false),when+"    /    "+(survivor==null?"No survivor yet":"Survivor   "+survivor));
        }
        foreach(var c in avatars.Where(c=>Regex.IsMatch(c.Slot,@"\Aguest[1-7]\z")))Add(new(c.Slot,c.Name,false,true),"From an earlier version");
        revoke=ButtonOf("Revoke access",()=>Change(false));
        restore=ButtonOf("Copy recovery code",()=>Change(true));
        names.SelectionChanged+=(_,_)=>Check();
        note.MinHeight=56;note.MaxHeight=74;note.TextTrimming=TextTrimming.CharacterEllipsis;
        var intro=Text("Saved players keep their own survivors. If they lose a login, send a recovery code privately. A server password still applies.",14,Muted);
        var empty=Text("No players have joined yet",16,Muted,true);
        empty.HorizontalAlignment=HorizontalAlignment.Center;empty.VerticalAlignment=VerticalAlignment.Center;
        var body=new Grid();body.Children.Add(names);if(names.Items.Count==0)body.Children.Add(empty);
        SetBody(Gap(Stack(Text("Saved players",24,TextColor,true),Gap(intro,7,14),body,
            Gap(Across(revoke,restore),10,10),note,Gap(ButtonOf("Done",Close),7)),16,8,22,22));
        if(names.Items.Count>0)names.SelectedIndex=0;
        Check();
    }
    void Add(Person who,string detail){
        var name=Text(who.Name,15,TextColor,true);name.TextTrimming=TextTrimming.CharacterEllipsis;name.MaxHeight=22;
        var row=Pair(name,Text(who.Blocked?"Login revoked":"Saved",12.5,who.Blocked?Gold:Green,true));
        names.Items.Add(new ListBoxItem{Tag=who,Content=Stack(row,Gap(Text(detail,12,Muted),3)),HorizontalContentAlignment=HorizontalAlignment.Stretch});
    }
    void Check(){
        var person=Selected;
        revoke.IsEnabled=!locked&&person!=null&&!person.Blocked;
        restore.IsEnabled=!locked&&address!=null&&person!=null;
        Note(note,locked?"Stop the server before revoking access or making a recovery code. Saved characters stay in the world.":
            person==null?"Players appear here after their first connection. You can set a server password before starting the host.":
            "Revoking protects this survivor. A player can still start over if the server is open or they know the password.");
    }
    void Change(bool recovery){
        var chosen=Selected;
        if(chosen==null||locked)return;
        try{
            string action=recovery?"Replace access and copy a private code for ":"Revoke access for ";
            if(MessageBox.Show(this,action+chosen.Name+"?\n\nTheir old login will stop working. Their survivor stays saved."+
                (recovery?" Only send the code to its original owner.":""),"Confirm access change",MessageBoxButton.YesNo,MessageBoxImage.Question,
                MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            using var gate=FriendGate.Enter(directory);
            var host=Invite.Load();
            using var certificate=X509Certificate2.CreateFromPem(host.Cert);
            string pin=certificate.GetCertHashString(HashAlgorithmName.SHA256).ToLowerInvariant();
            string token="";
            if(chosen.Legacy){
                int index=int.Parse(chosen.Id[5..])-1;
                Invite.Rotate(index);
                token=Invite.Load().Secrets[index];
            }else{
                var latest=Files.Read<List<FriendInfo>>(FileName)??throw new IOException("Reopen Friends to refresh the list.");
                if(!latest.SequenceEqual(people))throw new IOException("The list changed. Close and reopen Friends.");
                int i=people.FindIndex(v=>v.Slot==chosen.Id);
                var item=people[i] with {Access=Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)),Revoked=!recovery};
                if(recovery)token=Invite.FriendToken(host,item);
                latest[i]=item;
                Files.Write(FileName,latest);
            }
            revoke.IsEnabled=restore.IsEnabled=false;names.IsEnabled=false;
            if(recovery){
                Clipboard.SetText(new Invite(address!,chosen.Id,pin,token).Code);
                Note(note,"Private code copied. Ask them to open F7, edit the server, click Paste recovery code and save.");
            }else Note(note,"Login revoked. Set a new server password to limit new joins.");
        }catch(Exception e){Note(note,e.Message,true);}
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
        Title="Server password   /   Z1 Survival Launcher";
        WindowStartupLocation=WindowStartupLocation.CenterOwner;ShowInTaskbar=false;
        save=ButtonOf(current?"Change password":"Set password",()=>_=Change(false),true);save.IsDefault=true;
        cancel=ButtonOf("Cancel",Close);
        var label=Text(current?"Change server password":"Set a server password",23,TextColor,true);
        var help=Text("Players enter it at the H1Z1 main menu. Share it privately. Anyone who joins can use /admin.",14,Muted);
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
        if(clearing&&MessageBox.Show(this,"Anyone who can reach this server will be able to join and use /admin. Open it to everyone?",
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
