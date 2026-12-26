global using System.IO;
global using System.Diagnostics;
global using System.Text;
global using System.Text.Json;
global using System.Windows;
global using System.Windows.Controls;
global using System.Windows.Media;
global using System.Windows.Threading;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Survival;

internal sealed record SavedWorld(string Key,string Name,string Survivor,int Head,long Last,long Created,bool Archived,string? Problem=null,
    long Minutes=0,long Zombies=0,long Wildlife=0,bool Respawning=false) {
    DateTime? Played=>Last is >0 and <253402214400000?DateTimeOffset.FromUnixTimeMilliseconds(Last).LocalDateTime:null;
    public string Day=>Played is not DateTime d?"":d.Date==DateTime.Today?"Today":d.Date==DateTime.Today.AddDays(-1)?"Yesterday":d.ToString("MMM d, yyyy");
    public string Time=>Played?.ToShortTimeString()??"";
    public string Duration=>Minutes<60?Minutes+" min":(Minutes/60)+" hr "+(Minutes%60)+" min";
    public string Description=>Problem??(Survivor.Length==0?"New world   /   Create a survivor":
        Survivor+"    /    "+(Respawning?"Ready to respawn":Duration));
    public string Spoken=>string.Join(", ",Name,Description,Day,Time);
    public string Color=>Problem==null?"#D7D2CE":"#FF8B80";
}
internal sealed record WorldAction(string Action,string? Key=null,string? Name=null,string? Survivor=null,string? Character=null,int Head=0);
internal sealed record WorldResult(SavedWorld[]? Rows=null,string? Key=null,string? Error=null,bool Entered=false,bool Manual=false,string[]? Backups=null);
internal delegate Task<WorldResult> WorldService(WorldAction action,Action<string>? progress);

internal static class Files {
    internal static string Exe => Environment.ProcessPath!;
    internal static string Root => Path.GetDirectoryName(Exe)!;
    internal static bool IsHost => File.Exists(Path.Combine(Root,"Launcher","control.cjs"));
    internal static string GuestPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"H1Z1","December 2016");
    internal static string Base(string mode) => mode switch {
        "solo" => Root, "lab" => Path.Combine(Root,"State","Lab"), "coop" => Path.Combine(Root,"State","Coop"),
        "guest" => Root, _=>throw new ArgumentException("Unknown world.")
    };
    internal static string Work => Path.Combine(Root,"Client","Working");
    internal static string State(string mode) => Path.Combine(Base(mode),"State");
    internal static string Node => Path.Combine(Root,"Dependencies","node-v24.24.0-win-x64","node.exe");
    internal static string Controller => Path.Combine(Root,"Launcher","control.cjs");
    internal static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    internal static T? Read<T>(string file) where T:class {
        try {
            using var f=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            return JsonSerializer.Deserialize<T>(f,Options);
        } catch(Exception e) when (e is IOException or JsonException or UnauthorizedAccessException){return null;}
    }
    internal static void Write(string file, object value) {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllBytes(tmp,JsonSerializer.SerializeToUtf8Bytes(value,Options));
        // A short sharing violation must not wipe out the previous
        // bookmark, host setting or admin request. Never truncate it.
        for(int attempt=0;;attempt++){
            try{File.Move(tmp,file,true);return;}
            catch(IOException e)when(attempt<6&&(e.HResult&65535) is 32 or 33){
                Thread.Sleep(1<<attempt);
            }
            catch{
                try{File.Delete(tmp);}catch{}
                throw;
            }
        }
    }
    internal static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    internal static string? SteamDir => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath",null)?.ToString()?.Replace('/','\\');
    internal static void Open(string file,string? argument=null) {
        var info=new ProcessStartInfo(file){UseShellExecute=true};
        if(argument!=null)info.ArgumentList.Add(argument);
        Process.Start(info)?.Dispose();
    }
    internal static bool Running(string name){
        var processes=Process.GetProcessesByName(name);
        try{return processes.Any(p=>!p.HasExited);}
        finally{foreach(var p in processes)p.Dispose();}
    }
    internal static bool SteamRunning(){
        using var here=Process.GetCurrentProcess();
        var steam=Process.GetProcessesByName("steam");
        try{
            foreach(var app in steam){
                try{if(!app.HasExited&&app.SessionId==here.SessionId)return true;}
                catch(InvalidOperationException){}
                catch(System.ComponentModel.Win32Exception){}
            }
        }finally{foreach(var app in steam)app.Dispose();}
        return false;
    }
    internal static string? MissingDirectX()=>new[]{"d3dcompiler_43.dll","XAudio2_7.dll","xinput1_3.dll"}
        .FirstOrDefault(f=>!File.Exists(Path.Combine(Environment.SystemDirectory,f)));
    internal static void CheckWindows(){
        if(!Environment.Is64BitOperatingSystem||!OperatingSystem.IsWindowsVersionAtLeast(10))
            throw new Exception("A 64-bit Windows 10 or 11 PC is required.");
        foreach(string f in new[]{"d3d11.dll","XINPUT9_1_0.dll"})
            if(!File.Exists(Path.Combine(Environment.SystemDirectory,f)))throw new IOException("Windows graphics component missing ("+f+"). Check Windows Update and your graphics driver.");
    }
    internal static void CheckDependencies(){
        CheckWindows();
        if(MissingDirectX() is string dll)throw new IOException("Missing "+dll+". See READ ME.txt for Microsoft's legacy DirectX runtime. Retry after installation.");
    }
}

// The historical Play Solo link was an argument to this same executable.
// Only retire a link with our original name, target, flags and metadata,
// after re-opening and verifying the replacement. Never scan the desktop.
internal static class LauncherShortcut {
    internal const string Name="H1Z1 Launcher.lnk";
    internal const string PreviousName="Z1 Survival Launcher.lnk";
    internal const string OldName="H1Z1 Classic - Play Solo.lnk";
    internal const string PreviousDescription="H1Z1  •  Z1 Survival  •  December 2016";
    internal const string Description="H1Z1 Launcher  •  Just Survive  •  December 2016";
    static string Desktop=>Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    // Explorer can retain the old art when a single-file update replaces the
    // EXE in place. Give each distinct badge its own stable shell cache key.
    static (string Name,byte[] Bytes) Badge(){
        var assembly=typeof(LauncherShortcut).Assembly;
        var resources=new System.Resources.ResourceManager(assembly.GetName().Name+".g",assembly);
        using var stream=resources.GetStream("launcher.ico",System.Globalization.CultureInfo.InvariantCulture)
            ??throw new IOException("The launcher icon is unavailable.");
        using var buffer=new MemoryStream();
        stream.CopyTo(buffer);
        var bytes=buffer.ToArray();
        return ("H1Z1-"+Convert.ToHexString(SHA256.HashData(bytes))[..16]+".ico",bytes);
    }
    static string Folder(string root,string name){
        string path=root;
        foreach(string part in new[]{"State",name}){
            path=Path.Combine(path,part);
            if(Directory.CreateDirectory(path).Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("A launcher data folder is linked. The shortcuts were preserved.");
        }
        return path;
    }
    static bool Ordinary(string file)=>File.Exists(file)&&!File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint);
    static bool WriteBadge(string file,byte[] bytes){
        bool Matches()=>Ordinary(file)&&new FileInfo(file).Length==bytes.Length&&File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes);
        if(Matches())return false;
        string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var write=new FileStream(temp,FileMode.CreateNew,FileAccess.Write))write.Write(bytes);
            if(Ordinary(file))File.Replace(temp,file,temp+".bak");
            else File.Move(temp,file);
        }catch(IOException)when(Matches()){} // Another setup finished writing the same badge.
        finally{if(File.Exists(temp))File.Delete(temp);}
        if(!Matches())throw new IOException("Could not verify the desktop icon.");
        return true;
    }

    // Notify only the affected paths. Neither a system-wide cache reset nor an
    // Explorer restart is needed. Tests inject a recorder on a private folder.
    const int Created=0x2,Deleted=0x4,UpdatedFolder=0x1000,UpdatedItem=0x2000;
    const uint PathW=0x5,Flush=0x1000;
    [System.Runtime.InteropServices.DllImport("shell32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,ExactSpelling=true)]
    static extern void SHChangeNotify(int change,uint flags,string item,IntPtr unused);
    static void Notify(int change,string path)=>SHChangeNotify(change,PathW|Flush,path,IntPtr.Zero);

    internal static void Install(string executable)=>Ensure(executable,Desktop,true,Notify);
    internal static string? Migrate(){
        try{Ensure(Files.Exe,Desktop,false,Notify);return null;}
        catch(Exception){return "Could not update the desktop shortcut. Open H1Z1 Launcher.exe in the installation folder.";}
    }
    internal static void Ensure(string executable,string desktop,bool install,Action<int,string>? notify=null){
        if(!Path.IsPathFullyQualified(desktop)||!Directory.Exists(desktop)||!Path.IsPathFullyQualified(executable)||!File.Exists(executable))
            throw new IOException("The launcher or desktop folder is unavailable.");
        string solo=Path.Combine(desktop,OldName),former=Path.Combine(desktop,PreviousName),file=Path.Combine(desktop,Name);
        if(!install&&!Ordinary(solo)&&!Ordinary(former)&&!Ordinary(file))return;
        string target=Path.GetFullPath(executable),root=Path.GetDirectoryName(target)!;
        string icons=Path.Combine(root,"State","LauncherIcons");
        var shellType=Type.GetTypeFromProgID("WScript.Shell")??throw new IOException("Desktop shortcuts are unavailable on this PC.");
        dynamic shell=Activator.CreateInstance(shellType)!;
        static bool Same(string? value,string expected)=>string.Equals(value,expected,StringComparison.OrdinalIgnoreCase);
        bool IsBadge(string location){
            if(!location.EndsWith(",0",StringComparison.Ordinal))return false;
            var path=location[..^2];
            return Same(Path.GetDirectoryName(path),icons)&&Regex.IsMatch(Path.GetFileName(path),@"\AH1Z1-[0-9A-F]{16}\.ico\z");
        }
        string? ManagedIcon(string path){
            if(!Ordinary(path))return null;
            dynamic link=shell.CreateShortcut(path);
            if(!Same((string)link.TargetPath,target)||(string)link.Arguments!=(path==solo?"--play":"")||
               !string.IsNullOrEmpty((string)link.Hotkey)||(int)link.WindowStyle!=1||
               (string)link.Description!=(path==file?Description:PreviousDescription)||!Same((string)link.WorkingDirectory,root))return null;
            string icon=link.IconLocation;
            return Same(icon,target+",0")||(path==file&&IsBadge(icon))?icon:null;
        }
        bool old=ManagedIcon(solo)!=null,renamed=ManagedIcon(former)!=null;
        string? current=ManagedIcon(file);
        if(!install&&!old&&!renamed&&current==null)return; // Deliberately removed or customized.
        bool create=!Path.Exists(file);
        if(!create&&current==null)
            throw new IOException("A different shortcut uses that name. Open H1Z1 Launcher.exe from your installation folder.");

        var badge=Badge();
        string icon=Path.Combine(Folder(root,"LauncherIcons"),badge.Name);
        bool restored=WriteBadge(icon,badge.Bytes);
        bool change=!Same(current,icon+",0");
        if(change){
            if(create?Path.Exists(file):!Same(ManagedIcon(file),current!))
                throw new IOException("The shortcut changed during setup. Please try again.");
            dynamic link=shell.CreateShortcut(file);
            if(create){
                link.TargetPath=target;link.Arguments="";link.WorkingDirectory=root;link.Description=Description;
            }else{
                File.Copy(file,Path.Combine(Folder(root,"RetiredShortcuts"),"H1Z1-Launcher-"+Guid.NewGuid().ToString("N")+".lnk.bak"));
            }
            link.IconLocation=icon+",0";link.Save();
        }
        if(!change&&!old&&!renamed&&!restored)return;
        bool Ready()=>Same(ManagedIcon(file),icon+",0");
        if(!Ready())throw new IOException("Could not verify the H1Z1 Launcher shortcut.");
        void Retire(string path,string prefix){
            if(ManagedIcon(path)!=null&&Ready())
                File.Move(path,Path.Combine(Folder(root,"RetiredShortcuts"),prefix+Guid.NewGuid().ToString("N")+".lnk.bak"));
        }
        if(renamed)Retire(former,"Z1-Survival-Launcher-");
        if(old)Retire(solo,"Play-Solo-");

        // 1.5.4 could have archived the old file while Explorer still showed
        // its stale entry. Repair that view even if neither old file remains.
        bool repair=!create&&change;
        if((renamed||repair)&&!Path.Exists(former))notify?.Invoke(Deleted,former);
        if((old||repair)&&!Path.Exists(solo))notify?.Invoke(Deleted,solo);
        if(restored)notify?.Invoke(UpdatedItem,icon);
        notify?.Invoke(create?Created:UpdatedItem,file);
        notify?.Invoke(UpdatedFolder,desktop);
    }
}

// One dashboard per installation in this Windows session. The second click
// only asks the first window to come forward. Server jobs and the installer
// use separate service modes and never enter this gate.
internal sealed class LauncherInstance:IDisposable {
    readonly EventWaitHandle request;
    RegisteredWaitHandle? watch;
    LauncherInstance(EventWaitHandle signal)=>request=signal;
    internal static LauncherInstance? Acquire(string executable){
        var bytes=Encoding.UTF8.GetBytes(Path.GetFullPath(executable).ToUpperInvariant());
        var name=@"Local\Z1-Survival-"+Convert.ToHexString(SHA256.HashData(bytes));
        var signal=new EventWaitHandle(false,EventResetMode.AutoReset,name,out bool first);
        if(first)return new LauncherInstance(signal);
        using(signal)signal.Set();
        return null;
    }
    internal void Listen(Action restore){
        watch=ThreadPool.RegisterWaitForSingleObject(request,(_,_)=>restore(),null,Timeout.Infinite,false);
    }
    public void Dispose(){watch?.Unregister(null);request.Dispose();}
}
internal static class Depot {
    internal const uint AppId=295110,DepotId=295111;
    internal const ulong ManifestId=8395659676467739522;
    internal const long Size=12_589_862_340;
    const string ConfigHash="F7D811B9059CC5DA35A5D5096F8725F98F0DAC2FBFF6179DC78424174E2CF6C3";
    internal record Row(string Name,long Length,string Digest);
    internal static readonly List<Row> Rows=Index();
    static List<Row> Index(){
        using var sr=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("depot.tsv")!);
        var rows=new List<Row>();
        while(sr.ReadLine() is string line) {
            var parts=line.Split('\t');
            rows.Add(new(parts[0].Replace('/','\\'),long.Parse(parts[1]),parts[2].ToUpperInvariant()));
        }
        if(rows.Count!=3476||rows.Where(r=>r.Length>=0).Sum(r=>r.Length)!=Size)throw new InvalidDataException("Invalid December file list.");
        return rows;
    }
    internal static bool Present(string path){
        try { return Rows.All(r=>r.Length<0?Directory.Exists(Path.Combine(path,r.Name)):new FileInfo(Path.Combine(path,r.Name)).Length==r.Length);}
        catch{return false;}
    }
    internal static string Digest(string file){
        using var stream=File.OpenRead(file);return Convert.ToHexString(SHA256.HashData(stream));
    }
    static void CheckRow(string path,Row row,bool configured){
        string file=Path.Combine(path,row.Name);
        if((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)throw new IOException("Unexpected file link. Choose the unmodified Steam depot.");
        if(row.Length<0) {
            if(!Directory.Exists(file))throw new IOException("Missing folder "+row.Name);
            return;
        }
        if(configured&&row.Name=="ClientConfig.ini"){
            if(Digest(file)!=ConfigHash)throw new IOException("The local connection settings have changed. Run setup to repair.");
            return;
        }
        if(new FileInfo(file).Length!=row.Length)throw new IOException("Wrong game version or incomplete download. Check "+row.Name);
    }
    internal static void CheckClient(string path,bool full=false){
        foreach(var r in Rows){
            CheckRow(path,r,true);
            if(r.Length<0||r.Name=="ClientConfig.ini")continue;
            if((full||r.Name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||r.Name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase))
                &&Digest(Path.Combine(path,r.Name))!=r.Digest)throw new IOException("Verify the original game file "+r.Name);
        }
        if(File.ReadAllText(Path.Combine(path,"steam_appid.txt"))!="295110")throw new IOException("Expected Just Survive Steam app 295110.");
    }
    internal static bool OriginalMatches(string path,CancellationToken stop){
        try{
            foreach(var row in Rows){
                stop.ThrowIfCancellationRequested();
                CheckRow(path,row,false);
                if(row.Length>=0&&Digest(Path.Combine(path,row.Name))!=row.Digest)return false;
            }
            return true;
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){return false;}
    }
    internal static long MissingBytes(string cache,CancellationToken stop){
        long missing=0;
        foreach(var row in Rows){
            stop.ThrowIfCancellationRequested();
            string file=Path.Combine(cache,row.Name);
            if(Path.Exists(file)&&File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Select a different, unlinked download folder.");
            if(row.Length>=0&&(!File.Exists(file)||new FileInfo(file).Length!=row.Length||Digest(file)!=row.Digest))
                missing+=row.Length;
        }
        return missing;
    }
    static void CopyClient(string source,string work,IProgress<(double,string)> progress,CancellationToken cancel){
        var buffer=new byte[1024*1024];
        long written=0,last=0;
        foreach(var row in Rows){
            cancel.ThrowIfCancellationRequested();
            string from=Path.Combine(source,row.Name),to=Path.Combine(work,row.Name);
            if(row.Length<0){Directory.CreateDirectory(to);continue;}
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            using var input=new FileStream(from,FileMode.Open,FileAccess.Read,FileShare.Read,131072,FileOptions.SequentialScan);
            using var output=new FileStream(to,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,FileOptions.SequentialScan);
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            int count;
            while((count=input.Read(buffer))>0) {
                cancel.ThrowIfCancellationRequested();
                output.Write(buffer,0,count);hash.AppendData(buffer,0,count);written+=count;
                if(Files.Now-last>140){
                    last=Files.Now;progress.Report((30+64.0*written/Size,"Copying and checking   "+(written/1e9).ToString("0.0")+" / 12.6 GB"));
                }
            }
            if(Convert.ToHexString(hash.GetHashAndReset())!=row.Digest)throw new IOException("File verification failed. Recheck the source file "+row.Name);
        }
        var cfg=Path.Combine(work,"ClientConfig.ini");
        var text=Regex.Replace(File.ReadAllText(cfg),@"(?m)^Server=[^\r\n]*","Server=127.0.0.1:1115");
        File.WriteAllText(cfg,"sessionid=0\r\n"+text,new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(work,"steam_appid.txt"),"295110",Encoding.ASCII);
        File.WriteAllText(Path.Combine(work,"UserOptions.ini"),"[Display]\r\nMode=Windowed\r\nWindowedWidth=1600\r\nWindowedHeight=900\r\nFullscreenMode=Fullscreen\r\n",Encoding.ASCII);
        CheckClient(work);
    }
    internal static void AddToServer(string source,string folder,IProgress<(double,string)> progress,CancellationToken cancel){
        string parent=Path.Combine(folder,"Client"),work=Path.Combine(parent,"Working");
        if(Directory.Exists(work)||!File.Exists(Path.Combine(parent,"server-only.txt"))||
           File.GetAttributes(parent).HasFlag(FileAttributes.ReparsePoint))throw new IOException("Check the current installation first.");
        foreach(var row in Rows)CheckRow(source,row,false);
        string temp=Directory.CreateDirectory(Path.Combine(parent,"install-"+Guid.NewGuid().ToString("N"))).FullName;
        CopyClient(source,temp,progress,cancel);
        cancel.ThrowIfCancellationRequested();
        Directory.Move(temp,work);
        progress.Report((100,"Game files verified. Your hosted world is ready."));
    }
    internal static void Install(string source,string destination,IProgress<(double value,string text)> progress,CancellationToken cancel){
        source=Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
        destination=Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        if(File.Exists(destination)||Directory.Exists(destination))throw new IOException("That install folder already exists. Select a new empty location or open the existing launcher.");
        if(!Directory.Exists(source)||File.GetAttributes(source).HasFlag(FileAttributes.ReparsePoint))throw new DirectoryNotFoundException("Select the original Steam depot folder first.");
        if(destination.StartsWith(source+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Keep your installation outside the Steam depot.");
        if(new DriveInfo(Path.GetPathRoot(destination)!).AvailableFreeSpace<15_000_000_000)throw new IOException("At least 15 GB of free space is required for the working copy and server.");
        var scratch=destination+".install-"+Guid.NewGuid().ToString("N");
        string work=Path.Combine(scratch,"Client","Working");
        progress.Report((0,"Checking the historical depot…"));
        foreach(var row in Rows)CheckRow(source,row,false);
        Directory.CreateDirectory(work);
        try {
            ServerSetup.Prepare(scratch,progress,cancel).GetAwaiter().GetResult();
            CopyClient(source,work,progress,cancel);
            File.Copy(Files.Exe,Path.Combine(scratch,"H1Z1 Launcher.exe"));
            Directory.CreateDirectory(Path.Combine(scratch,"Logs"));
            Directory.CreateDirectory(Path.Combine(scratch,"State"));
            progress.Report((96,"Verifying the installed launcher…"));
            File.WriteAllText(Path.Combine(scratch,"version.txt"),"H1Z1\r\nApp 295110 / Depot 295111 / Manifest 8395659676467739522\r\nBuild 1537083 / 22 December 2016\r\n");
            cancel.ThrowIfCancellationRequested();
            Directory.Move(scratch,destination);
            progress.Report((100,"Installation verified."));
        } catch {
            // Only a unique, never-published staging directory is ours.
            // Preserve it on failure and never remove an existing installation.
            if(Directory.Exists(scratch))progress.Report((0,"Incomplete copy kept at "+scratch));
            throw;
        }
    }
}
