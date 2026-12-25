using System.Net.Http;
using System.Windows.Input;
namespace Survival;

// Only the user's Find my IP click can make this optional web request.
// Host startup, LAN discovery and status polling do not call an IP service.
internal static class OutsideAddress {
    internal static string Parse(string response) {
        string ip=response.Trim();
        if(!Invite.PublicAddress(ip))throw new FormatException("Enter your router’s public IPv4. A local, shared or reserved address cannot be used here.");
        return ip;
    }
    internal static async Task<string> Lookup(CancellationToken token){
        using var transport=new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false};
        using var client=new HttpClient(transport){Timeout=TimeSpan.FromSeconds(7),MaxResponseContentBufferSize=128};
        return Parse(await client.GetStringAsync("https://api.ipify.org/",token));
    }
}
internal sealed class NetworkWindow:Shell {
    readonly Button lan,internet,find,apply;
    readonly TextBlock status=Text("",13.5,Muted),summary=Text("",14,Muted);
    readonly TextBox address=new(){MaxLength=32,MinHeight=38};
    readonly CancellationTokenSource lifetime=new();
    readonly FrameworkElement outsidePanel,localPanel;
    readonly bool locked;
    bool outside,query,closed;
    internal string? Result{get;private set;}
    internal string Local{get;private set;}
    internal NetworkWindow(string local,string? current,bool hosting=false,string[]? adapters=null):base(638,716) {
        Local=local;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Title="Network setup    /    Z1 Survival Launcher";
        locked=hosting;
        lan=ButtonOf("LAN or private network",()=>Mode(false));
        internet=ButtonOf("Internet via router",()=>Mode(true));
        lan.IsEnabled=internet.IsEnabled=!locked;
        address.Text=current??"";
        find=ButtonOf("Find my IP",()=>_=Lookup());
        apply=ButtonOf(locked?"Close":"Use this setup",Save,true);
        var choices=Across(lan,internet);
        var caption=Text("Network setup",25,TextColor,true);
        var routerIp=Text(local,15,TextColor,true);
        var displayIp=Text(local,24,Green,true);
        var selection=new ComboBox{MinHeight=35,VerticalContentAlignment=VerticalAlignment.Center,IsEnabled=!locked};
        foreach(string ip in (adapters??[]).Append(local).Distinct())selection.Items.Add(ip);
        selection.SelectedItem=local;
        selection.SelectionChanged+=(_,_)=>{
            if(selection.SelectedItem is not string ip)return;
            Local=ip;displayIp.Text=routerIp.Text=ip;
        };
        var adapterLabel=LabelOf("This PC");adapterLabel.VerticalAlignment=VerticalAlignment.Center;
        var picker=Pair(Gap(adapterLabel,r:10),selection,182);
        if(selection.Items.Count<2)picker.Visibility=Visibility.Collapsed;
        var label=Pair(caption,picker);
        var route=Across(Stack(LabelOf("Protocol"),Gap(Text("TCP only",17,Green,true),3)),
            Stack(LabelOf("External port"),Gap(Text("31117",17,TextColor,true),3)),
            Stack(LabelOf("Host PC on LAN"),Gap(routerIp,5)),
            Stack(LabelOf("Internal port"),Gap(Text("31117",17,TextColor,true),3)));
        var rule=Card(Stack(Text("Router port forwarding",17,TextColor,true),
            Gap(route,11,10),Text("Add this single rule on your router. Keep this PC’s local address reserved. Leave UDP 1115, 1117 and 1125 closed to the Internet.",13,Muted)),14);
        var sharing=Card(Stack(LabelOf("Public IPv4 to share with friends"),Gap(Pair(Gap(address,r:9),find,144),7,7),
            Text("Use the WAN IPv4 from your router. Find my IP contacts ipify only when clicked. Compare the result with your router, especially if you use a VPN.",13,Muted)),14);
        var detail=Text("If blocked, allow TCP 31117 only for this installation’s node.exe on your trusted home network. If the WAN IP is private or shared, ask your ISP for a public IPv4 or use a private VPN. Test from another network.",13.5,Muted);
        outsidePanel=Stack(rule,Gap(sharing,9,10),detail);
        localPanel=Stack(Card(Stack(LabelOf("Local IPv4 to share"),Gap(displayIp,5,5),
            Text("If this PC has several addresses, use the selector above to choose the Wi-Fi, Ethernet or private VPN your friends can reach.",14,Muted)),16),
            Gap(Card(Stack(Text("Join from the same network",17,TextColor,true),
                Gap(Text("1.  Start the host and wait for Online. Click Copy LAN IP.",14,TextColor),10),
                Gap(Text("2.  Your friend chooses Add Server in the H1Z1 main menu and saves this IP under any name.",14,TextColor),10),
                Gap(Text("3.  If needed, they enter the server password. Then they pick that server and a survivor in H1Z1.",14,TextColor),10)),16),10,10),
            Text("Allow TCP 31117 on your private network if needed. For friends on other networks, choose Internet via router to see the port forwarding rule.",13.5,Muted));
        var caution=Text("Open by default. Set a password to limit access. All players can use /admin.",13,Gold,true);
        summary.MinHeight=41;
        status.MinHeight=41;
        var footer=locked?(FrameworkElement)apply:Across(ButtonOf("Cancel",Close),apply);
        SetBody(Gap(Stack(label,Gap(choices,11),Gap(summary,9,8),localPanel,outsidePanel,Gap(caution,10),Gap(status,9,5),footer),16,8,22,22));
        Mode(current!=null);
        PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){e.Handled=true;Close();}};
        Closed+=(_,_)=>{closed=true;lifetime.Cancel();lifetime.Dispose();};
    }
    void Mode(bool enabled){
        outside=enabled;
        Accent(internet,outside);Accent(lan,!outside);
        localPanel.Visibility=outside?Visibility.Collapsed:Visibility.Visible;
        outsidePanel.Visibility=outside?Visibility.Visible:Visibility.Collapsed;
        summary.Text=outside?
            "Only the host sets up forwarding. Friends use your public IP. This launcher never changes router or firewall settings.":
            "LAN mode accepts guests on your local or private network. You can leave router port forwarding off.";
        address.IsEnabled=outside&&!locked;
        find.IsEnabled=outside&&!locked&&!query;
        Note(status,locked?"Stop the host before changing the network or shared IP.":
            outside?"Start the host after applying this setup. Copy public IP shares the address friends enter under Multiplayer → Add Server.":
            "Remove any previous forwarding rule if you no longer need it.");
    }
    async Task Lookup(){
        if(query||locked||!outside)return;
        query=true;find.IsEnabled=false;apply.IsEnabled=false;address.IsReadOnly=true;
        lan.IsEnabled=internet.IsEnabled=false;
        Note(status,"Requesting your IPv4 address from ipify…");
        try{
            var ip=await OutsideAddress.Lookup(lifetime.Token);
            if(closed)return;
            address.Text=ip;
            Note(status,"Check this against the router’s WAN address. A lookup cannot test forwarding.");
        }catch(Exception){
            if(!closed)Note(status,"The lookup did not return a public IPv4. Enter the WAN address from your router manually.",true);
        }finally{
            query=false;
            if(!closed){address.IsReadOnly=false;apply.IsEnabled=lan.IsEnabled=internet.IsEnabled=true;find.IsEnabled=outside;}
        }
    }
    void Save(){
        if(locked){Close();return;}
        if(query)return;
        try{Result=outside?OutsideAddress.Parse(address.Text):null;DialogResult=true;}
        catch(FormatException e){Note(status,e.Message,true);address.Focus();}
    }
}
