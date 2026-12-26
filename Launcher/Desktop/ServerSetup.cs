using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
namespace Survival;

// Setup builds the server and installs a portable Node tree inside the chosen
// installation. No system-wide npm, PATH edits, services or inbound rules.
internal static class ServerSetup {
    const string Commit="c7bf3bbf20c4f8f0577d5aafe36239e9043f77bc";
    const string NodeUrl="https://nodejs.org/dist/v24.24.0/node-v24.24.0-win-x64.zip";
    const string NodeSha="97CDE0E6F2BFC44422CDB37EA507CA06F257B8BD70852EE532D44684E46561FC";
    const string ServerUrl="https://codeload.github.com/QuentinGruber/h1z1-server/zip/"+Commit;
    static readonly Assembly Assembly=typeof(ServerSetup).Assembly;
    static Stream Resource(string key)=>Assembly.GetManifestResourceStream(key)??throw new IOException("Missing installer resource "+key);
    static void CopyResource(string name,string path) {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream=Resource(name);using var output=new FileStream(path,FileMode.CreateNew);
        stream.CopyTo(output);
    }
    internal static void LoadApp(string root){
        foreach(var resource in Assembly.GetManifestResourceNames().Where(k=>k.StartsWith("files/",StringComparison.Ordinal))){
            string local=resource["files/".Length..];
            if(local.Contains("..")||Path.IsPathRooted(local))throw new InvalidDataException();
            CopyResource(resource,Path.Combine(root,local));
        }
        CopyResource("depot.tsv",Path.Combine(root,"Client","depot.tsv"));
        var template=Path.Combine(root,"Server","Config","survival.example.yaml");
        File.Copy(template,Path.Combine(root,"Server","Config","solo.yaml"));
        foreach(var profile in new[]{"Coop","Lab"}){
            var dir=Path.Combine(root,"State",profile,"Server","Config");
            Directory.CreateDirectory(dir);File.Copy(template,Path.Combine(dir,"solo.yaml"));
        }
        File.WriteAllText(Path.Combine(root,"READ ME.txt"),Guide.Text);
    }
    static async Task Download(string url,string file,long max,CancellationToken token) {
        using var http=new HttpClient{Timeout=TimeSpan.FromMinutes(12)};
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Z1-Survival-Setup/1.5");
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(12));
        try {
            using var response=await http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
            response.EnsureSuccessStatusCode();
            if(response.Content.Headers.ContentLength>max)throw new InvalidDataException("Unexpected archive size.");
            using var input=await response.Content.ReadAsStreamAsync(timeout.Token);
            using var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true);
            byte[] chunk=new byte[131072];int n;
            while((n=await input.ReadAsync(chunk,timeout.Token))>0) {
                if(output.Length+n>max)throw new InvalidDataException("Unexpected archive size.");
                await output.WriteAsync(chunk.AsMemory(0,n),timeout.Token);
            }
        }catch(OperationCanceledException) when(!token.IsCancellationRequested){throw new IOException("Download timed out. Check access to "+new Uri(url).Host+".");}
    }
    static void ExpandSource(string zipPath,string runtime,CancellationToken token) {
        using var index=new StreamReader(Resource("upstream.tsv"));
        using var archive=ZipFile.OpenRead(zipPath);
        int count=0;
        while(index.ReadLine() is string line){
            token.ThrowIfCancellationRequested();
            string[] row=line.Split('\t');string rel=row[0];
            if(rel.Contains("..")||Path.IsPathRooted(rel))throw new InvalidDataException("Invalid server metadata.");
            var entry=archive.GetEntry("h1z1-server-"+Commit+"/"+rel);
            if(entry==null||entry.Length!=long.Parse(row[3]))throw new IOException("Server source does not match release 0.50.0. Check "+rel);
            using var input=entry.Open();
            var bytes=new byte[entry.Length];input.ReadExactly(bytes);
            // Reproduce the verified Windows checkout's line endings.
            if(row[2]=="1")bytes=Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(bytes).Replace("\n","\r\n"));
            if(Convert.ToHexString(SHA256.HashData(bytes))!=row[1])throw new IOException("Server verification failed for "+rel);
            string file=Path.Combine(runtime,rel);Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using var output=new FileStream(file,FileMode.CreateNew);output.Write(bytes);count++;
        }
        if(count!=624)throw new InvalidDataException("Incomplete server source list.");
    }
    internal static async Task InstallOnly(string folder,IProgress<(double,string)> progress,CancellationToken stop){
        if(Path.Exists(folder))throw new IOException("Choose a new server folder.");
        var temp=Directory.CreateDirectory(folder+".install-"+Guid.NewGuid().ToString("N")).FullName;
        await Prepare(temp,progress,stop);
        stop.ThrowIfCancellationRequested();
        File.Copy(Files.Exe,Path.Combine(temp,"H1Z1 Launcher.exe"));
        File.WriteAllText(Path.Combine(temp,"Client","server-only.txt"),"H1Z1 standalone host. Choose Launch Game to add your own game files.\r\n");
        Directory.Move(temp,folder);
    }
    internal static async Task Prepare(string root,IProgress<(double,string)> progress,CancellationToken token,string? cached=null){
        var downloads=Path.Combine(root,"Downloads");var deps=Path.Combine(root,"Dependencies");var runtime=Path.Combine(root,"Server","Runtime");
        var archive=Path.Combine(downloads,"server.zip");var node=Path.Combine(downloads,"node.zip");
        Directory.CreateDirectory(downloads);Directory.CreateDirectory(Path.Combine(root,"Logs"));
        LoadApp(root);
        progress.Report((1,"Getting the portable server runtime…"));
        if(cached==null)await Download(NodeUrl,node,45_000_000,token);else File.Copy(Path.Combine(cached,"node-v24.24.0-win-x64.zip"),node);
        if(Depot.Digest(node)!=NodeSha)throw new IOException("The Node.js archive failed verification.");
        ZipFile.ExtractToDirectory(node,deps);
        progress.Report((5,"Getting the pinned survival server source…"));
        if(cached==null)await Download(ServerUrl,archive,110_000_000,token);else File.Copy(Path.Combine(cached,"upstream-c7bf3bbf.zip"),archive);
        progress.Report((10,"Checking all 624 server files…"));
        ExpandSource(archive,runtime,token);
        var nodeDir=Path.Combine(deps,"node-v24.24.0-win-x64");var exe=Path.Combine(nodeDir,"node.exe");
        if(Depot.Digest(exe)!="48D1892809AC34D21AED7B21B3FBF6D6A4273B34A6637215E02F2D8FCEFCB38E")throw new IOException("Unexpected server runtime.");
        var log=Path.Combine(root,"Logs","setup.log");
        async Task Run(string folder,params string[] arguments) {
            token.ThrowIfCancellationRequested();
            var spec=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=folder,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(string arg in arguments)spec.ArgumentList.Add(arg);
            foreach(var k in spec.Environment.Keys.ToArray())
                if(k.StartsWith("NPM_",StringComparison.OrdinalIgnoreCase)||k.StartsWith("NODE_",StringComparison.OrdinalIgnoreCase)||k.Equals("CI"))
                    spec.Environment.Remove(k);
            spec.Environment["PATH"]=nodeDir+";"+Environment.SystemDirectory;
            spec.Environment["npm_config_cache"]=Path.Combine(downloads,"npm-cache");
            spec.Environment["npm_config_userconfig"]=Path.Combine(deps,"empty.npmrc");
            spec.Environment["npm_config_globalconfig"]=Path.Combine(deps,"empty-global.npmrc");
            using var child=Process.Start(spec)??throw new IOException("Unable to start the installation helper.");
            var output=child.StandardOutput.ReadToEndAsync();var error=child.StandardError.ReadToEndAsync();
            // Only our compiler or npm process. Leave other Node processes alone.
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromMinutes(12));
            try{await child.WaitForExitAsync(deadline.Token);}
            catch(OperationCanceledException){
                try{if(!child.HasExited)child.Kill(true);}catch{}
                if(!token.IsCancellationRequested)throw new IOException("Setup helper timed out. See "+log);
                throw;
            }
            await File.AppendAllTextAsync(log,await output+Environment.NewLine+await error+Environment.NewLine);
            if(child.ExitCode!=0)throw new IOException("Server setup failed during "+Path.GetFileName(arguments[0])+". See "+log);
        }
        progress.Report((15,"Installing the server dependencies from the release lockfile…"));
        await Run(runtime,Path.Combine(nodeDir,"node_modules","npm","bin","npm-cli.js"),"ci","--omit=dev","--ignore-scripts","--no-audit","--no-fund","--no-update-notifier","--registry=https://registry.npmjs.org/");
        progress.Report((24,"Building the server for this PC…"));
        var data=Path.Combine(runtime,"node_modules","h1z1-dataschema");
        await Run(data,Path.Combine(data,"node_modules","typescript","bin","tsc"),"-p","tsconfig.json");
        await Run(runtime,Path.Combine(runtime,"node_modules","typescript","bin","tsc"),"-p","tsconfig.json");
        await Run(root,Path.Combine(root,"Launcher","control.cjs"),"preflight");
        progress.Report((30,"Server verified."));
    }
}
internal static class Guide {
    internal const string Text="""
H1Z1 LAUNCHER                                         Windows x64  •  December 2016

GET STARTED
Use Windows 10 or 11, 64-bit. Open Steam and sign in with the account that
owns Just Survive. Run the small setup file, or unzip the larger installer
and run Install H1Z1.exe. Setup checks the signed release automatically.

Click Install H1Z1. Setup finds the December 2016 files or requests them
from Steam. For a new download, open Steam Guard in Steam Mobile, scan the
code and confirm H1Z1 Launcher Setup for this PC. Keep that code private.
The installer never asks for your Steam password. Keep Steam open during setup.

Allow 28 GB free for a new download and the installed copy. The clean
download is kept beside the installation for retries. Use Options to change
the destination or choose your verified original files. If Microsoft asks
to install legacy DirectX, complete its setup. To host without Steam or
retail files, choose Options > Server only. Add your own game later with
Launch Game. Internet access is required for the initial installation.

Steam must grant access to app 295110, depot 295111, manifest
8395659676467739522. This package contains no retail game files.
Microsoft DirectX help
https://www.microsoft.com/en-us/download/details.aspx?id=35

PLAY
Open H1Z1 Launcher and click Launch Game. Pick your world in the
H1Z1 main menu. Hosting is optional. After setup our launcher opens the
verified local game directly. It does not sign in to Steam to play.
The original game can still close while loading or ask Steam to install
another version. Cancel the offer and let the launcher finish saving.
Let the opening logos play or left-click to skip.

• In Single Player, pick a save and choose Play World. To start fresh,
  select Create World and choose a world name, survivor and appearance.
  Loading starts right away. No separate host is needed. The list shows
  the saved survivor, play time and kills. Play time starts on world entry.
  If H1Z1 asks for confirmation, click Join Server on the ready screen.
• Rename changes only the label. Archive hides a save until you select
  Archived and Restore. Backups > Restore as Copy makes a separate world.
• Choose Multiplayer. Select My private server to play on your own host,
  or choose a saved name to join a friend. Click Select Server. Players
  shows the number in the world and the server capacity.
• Check the server name and player count above Main Menu.
  Choose or create a survivor, then use the original join button.
  During a rush of joins, wait for the countdown on the server row to finish.
  The host accepts five new sessions per minute. See Max players below.
  If the client closes, keep the launcher open until it finishes saving.
• Exit through H1Z1 before switching worlds. Solo shuts down after saving.
  A private host stays online until its owner clicks Stop host.
• Click Main Menu on the survivor screen to return to the title. Exclusive
  fullscreen uses borderless mode during play to keep menus visible.
  The prior display mode is restored on exit unless you changed it.

HOST A PRIVATE WORLD
Choose Host Server, then Network setup. If several local IPs appear,
choose the one connected to your router.
For a shared LAN or private VPN, keep LAN mode. No forwarding is needed.

For friends on other networks, only the host needs ONE router rule.
  Protocol        TCP only
  External port   31117
  Internal IP     This PC's local IPv4 shown in Network setup
  Internal port   31117
Never forward UDP 1115, 1117 or 1125. Do not enable DMZ.
Reserve this PC's local IP on your router. Select Internet via router, enter
your router's public IPv4 and click Use this setup. Find my IP is an optional
ipify lookup. A lookup cannot tell whether forwarding works. If the router's
WAN IPv4 is private or shared, ask your ISP for a public IPv4.
Open servers accept connections from anyone who can reach them. For friends
only, use Set password before starting. Stop the host to change the password.
Click Start Hosting. When Online, use Copy public IP and share it privately.
Disable the rule when you finish.

Max players includes one place for you. The default is 8. For you and three
friends enter 4. Enter 0 or clear the box for Unlimited. Larger groups can
experience lag or instability. Apply works while hosting and never kicks
players who are connected. The limit is separate from saved characters.
See HOW TO HOST.txt for firewall, provider and connection checks.

JOIN A FRIEND
In H1Z1 choose Multiplayer > Add Server. Only the host forwards a port.
Enter the host IP with or without :31117. The server name is optional.
On the same LAN use their local IP. Choose Add Server to save the address.
A padlock means a password is required. Enter it on the Multiplayer page
and choose Unlock. Never use your Steam password. For later visits select
the server and choose Enter Password or Select Server.
Choose your survivor or create one, then select Join Game in H1Z1.
To recover a survivor, ask the host to stop hosting and use Manage players >
Copy recovery code. Under Multiplayer > Edit or Add Server, choose Paste
beside the IP and save. Keep that code private.

UPDATES
The launcher checks GitHub before play. Choose Update and restart or Later.
Close H1Z1 and stop hosting before installing. A failed update check does
not block play. Verified updates replace the launcher and server integration.
They keep worlds, settings and the licensed game files. Source checkouts use
the build tools instead. Backups of changed files live under State\Updates.

TEST TOOLS AND SAVES
Every survivor starts in normal survival mode without free cosmetic crates.
Solo players, hosts and promoted guests can type /admin to turn on F8.
Type /admin again to turn it off. Back up before experimenting.

HOST SERVER > MANAGE PLAYERS
Find a current or past player by name, survivor or player number.
Promote grants /admin. Revoke admin also closes their active F8 menu.
Allow everyone to use /admin is off by default. Individual revocations still
apply when it is on. Use default clears an individual admin override.
Kick ends the current visit. Ban disconnects and blocks this login until
you unban it. Their survivor stays saved. A fresh installation can use a
new login. Set a password for trusted friends. Removing a server from your
list keeps your protected player login on this PC for the same host.

F8 > Server settings opens quick controls and 12 sections. Ctrl+F searches
all settings. Review changes, then Apply to world. Every admin can change
this world for everyone. Server settings persist separately in each world.
Undo last apply or All defaults prepares a review before saving. These actions
change rules only. They cannot bring back objects already lost to decay.
Disabling Base decay also pauses repair costs and empty foundation removal.
Under Time & weather, turn dynamic weather off to use a fixed sky for everyone.

For a party use /group invite followed by the survivor name. Parties end when
the host stops. Solo and hosted saves are separate. Open Backups on the
Single Player screen for local saves. The launcher maintenance tools cover
the host and your first solo world.

Use View logs for diagnostics. Preserve World, Backups, State, Server\Config
and Client\Working\UserOptions.ini when moving your installation. Do not
share installed folders, host secrets, game assets or saves. Host credentials
and saved logins are tied to your Windows account on this computer.

Use Graphics in the launcher to review or restore display settings while
H1Z1 is closed. Use the in-game graphics options, exit normally and relaunch.
In December the server adds snow. Try F8 > World > Clear skies at current time,
then Clear afternoon test. Restore live lighting when done. Only your view changes.

See Open source in the ZIP for the server authors, changes and licenses.
Setup keeps this ZIP in %LOCALAPPDATA%\H1Z1 Launcher\Releases.
Earlier versions used %LOCALAPPDATA%\Z1 Survival Launcher\Releases.
Release source and notices are at https://github.com/nzahos/z1-survival-launcher
The installed server retains its source and license under Server\Runtime.
This independent launcher is not affiliated with Daybreak or Valve.
""";
}
