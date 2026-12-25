using System.Net.Http;
using System.Text.RegularExpressions;

namespace Survival;

internal sealed record InstallChoice(string Destination,string? Original=null,bool ServerOnly=false,bool AddGame=false);

// Installation has a single commit point. The owner picks a location once.
// Both the setup UI and the offline installation check use this path.
internal static class SetupFlow {
    internal const long InstallSpace=15_000_000_000,HostSpace=2_000_000_000;
    internal static string Cache(string destination)=>destination+".steam-"+Depot.ManifestId;
    internal static string HostMarker(string folder)=>Path.Combine(folder,"Client","server-only.txt");
    internal static bool HostOnly(string root)=>File.Exists(HostMarker(root))&&!Directory.Exists(Path.Combine(root,"Client","Working"));

    static bool Local(string? path){
        try{return path is {Length:>=3}&&char.IsAsciiLetter(path[0])&&path[1]==':'&&Path.IsPathFullyQualified(path)&&
                   new DriveInfo(path[..3]).DriveType is DriveType.Fixed or DriveType.Removable;}
        catch{return false;}
    }
    static IEnumerable<string> Libraries(string steam){
        if(!Local(steam))yield break;
        yield return steam;
        string[] lines=[];
        try{
            var config=new FileInfo(Path.Combine(steam,"steamapps","libraryfolders.vdf"));
            if(config.Exists&&config.Length<=2_000_000&&!config.Attributes.HasFlag(FileAttributes.ReparsePoint))
                lines=File.ReadAllLines(config.FullName);
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){}
        foreach(var line in lines){
            var m=Regex.Match(line,"^\\s*\"path\"\\s+\"([^\"]+)\"\\s*$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            if(!m.Success)continue;
            var path=m.Groups[1].Value.Replace(@"\\",@"\");
            if(Local(path))yield return path;
        }
    }
    internal static IEnumerable<string> Sources(string root,string? steam){
        yield return Path.Combine(root,"Client","Original");
        yield return Path.Combine(root,"depot_295111");
        foreach(string folder in Libraries(steam??"").Distinct(StringComparer.OrdinalIgnoreCase))
            yield return Path.Combine(folder,"steamapps","content","app_295110","depot_295111");
    }
    static bool IsCandidate(string path){
        try{
            return Local(path)&&Directory.Exists(path)&&!File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)&&
                   File.Exists(Path.Combine(path,"H1Z1.exe"))&&Depot.Present(path);
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){return false;}
    }
    internal static string? Find(string? chosen,IEnumerable<string> candidates,CancellationToken stop){
        if(!string.IsNullOrEmpty(chosen))candidates=[chosen,Path.Combine(chosen,"Client","Original"),Path.Combine(chosen,"depot_295111")];
        foreach(var p in candidates){
            stop.ThrowIfCancellationRequested();
            if(!IsCandidate(p))continue;
            if(Depot.OriginalMatches(p,stop))return p;
        }
        if(!string.IsNullOrEmpty(chosen))throw new SetupProblem("That folder doesn’t contain the complete December 2016 game. Choose the original folder or use Automatic.");
        return null;
    }
    internal static string Validate(InstallChoice choice){
        if(!Local(choice.Destination))throw new SetupProblem("Choose a folder on a local drive.");
        string folder=Path.TrimEndingDirectorySeparator(Path.GetFullPath(choice.Destination));
        if(Path.GetDirectoryName(folder)==null||folder.Length>165)
            throw new SetupProblem("Choose a shorter installation folder on a local drive.");
        if(choice.AddGame){
            if(choice.ServerOnly||!HostOnly(folder)||!File.Exists(Path.Combine(folder,"Launcher","control.cjs")))
                throw new SetupProblem("This server already has game files or its installation changed. Open the installed launcher.");
        }else if(Path.Exists(folder)){
            if(File.Exists(Path.Combine(folder,"H1Z1 Launcher.exe")))
                throw new SetupProblem("H1Z1 is already installed here. Open H1Z1 Launcher to play or update. Use Options to choose another folder.");
            throw new SetupProblem("This folder already exists. Use Options to choose another folder. Existing files are safe.");
        }
        return folder;
    }

    static FileStream ReserveCache(string cache){
        const string marker=".h1z1-original";
        bool create=!Path.Exists(cache);
        DepotTransfer.PlainFolder(cache);
        var path=Path.Combine(cache,marker);
        if(!create&&(!File.Exists(path)||File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)))
            throw new SetupProblem("Another folder occupies the download location. Choose another install folder.");
        var id=Encoding.ASCII.GetBytes(Depot.ManifestId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        FileStream hold;
        try{hold=new FileStream(path,create?FileMode.CreateNew:FileMode.Open,FileAccess.ReadWrite,FileShare.None);}
        catch(IOException){throw new SetupProblem("Setup is already using this download folder. Close the other installer first.");}
        try{
            if(create){hold.Write(id);hold.Flush(true);}
            else{
                var bytes=new byte[id.Length];
                if(hold.Length!=bytes.Length||hold.Read(bytes)!=bytes.Length||!bytes.AsSpan().SequenceEqual(id))
                    throw new SetupProblem("This download folder belongs to another version. Choose another installation folder.");
            }
            return hold;
        }catch{hold.Dispose();throw;}
    }

    sealed class Scale(IProgress<(double,string)> progress,double start,double end):IProgress<(double,string)>{
        public void Report((double,string) step)=>progress.Report((start+Math.Clamp(step.Item1,0,100)*(end-start)/100,step.Item2));
    }
    internal delegate Task Acquire(string cache,IProgress<(double,string)> progress,IProgress<byte[]?> prompt,CancellationToken token);
    internal static async Task Install(InstallChoice choice,IProgress<(double,string)> progress,IProgress<byte[]?> prompt,
                                       CancellationToken stop,Acquire? download,Func<CancellationToken,Task>? directX){
        stop.ThrowIfCancellationRequested();
        string folder=Validate(choice);
        var drive=new DriveInfo(Path.GetPathRoot(folder)!);
        long available=drive.AvailableFreeSpace;
        if(available<(choice.ServerOnly?HostSpace:InstallSpace))
            throw new SetupProblem(choice.ServerOnly?"Free 2 GB for the server.":"Free at least 15 GB for the game and server.");
        if(choice.ServerOnly){
            await ServerSetup.InstallOnly(folder,new Scale(progress,0,100d/0.30),stop);
            return;
        }
        Files.CheckWindows();
        if(Files.MissingDirectX()!=null&&directX!=null){
            progress.Report((0,"Complete Microsoft’s DirectX setup if prompted. We’ll continue automatically."));
            await directX(stop);
        }
        Files.CheckDependencies();
        progress.Report((0,"Looking for the December 2016 files on this PC…"));
        string cache=Cache(folder);
        string? depot=Find(choice.Original,Sources(Files.Root,Files.SteamDir).Append(cache),stop);
        FileStream? hold=null;
        try{
            if(depot==null){
                if(download==null)throw new SetupProblem("No verified local game files. Offline installation test stopped.");
                hold=ReserveCache(cache);
                long needed=InstallSpace+Depot.MissingBytes(cache,stop);
                if(drive.AvailableFreeSpace<needed)
                    throw new SetupProblem($"Free {Math.Ceiling(needed/1e9)} GB on {drive.Name} for the download and installation, or change folders in Options.");
                await download(cache,new Scale(progress,0,72),prompt,stop);
                depot=cache;
            }
            stop.ThrowIfCancellationRequested();
            var phase=new Scale(progress,hold==null?0:72,100);
            if(choice.AddGame)Depot.AddToServer(depot,folder,phase,stop);
            else Depot.Install(depot,folder,phase,stop);
        }finally{hold?.Dispose();}
    }

    const string MicrosoftUrl="https://download.microsoft.com/download/1/7/1/1718ccc4-6315-4d8e-9543-8e28a4e18c4c/dxwebsetup.exe";
    internal const string DirectXDigest="2CF71D098C608C56E07F4655855A886C3102553F648DF88458DF616B26FD612F";
    internal static async Task DirectX(CancellationToken stop){
        if(Files.MissingDirectX()==null)return;
        try{
            var temp=Directory.CreateTempSubdirectory("H1Z1-DirectX-");
            string exe=Path.Combine(temp.FullName,"dxwebsetup.exe");
            using var http=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){
                Timeout=TimeSpan.FromSeconds(90),MaxResponseContentBufferSize=400000
            };
            byte[] bytes=await http.GetByteArrayAsync(MicrosoftUrl,stop);
            if(bytes.Length!=295320||Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))!=DirectXDigest)
                throw new InvalidDataException();
            await using(var file=new FileStream(exe,FileMode.CreateNew,FileAccess.Write))await file.WriteAsync(bytes,stop);
            using var protect=File.OpenRead(exe);
            if(Depot.Digest(exe)!=DirectXDigest)throw new InvalidDataException();
            stop.ThrowIfCancellationRequested();
            using var process=Process.Start(new ProcessStartInfo(exe){WorkingDirectory=temp.FullName,UseShellExecute=true})
                              ??throw new IOException();
            await process.WaitForExitAsync(stop);
            if(Files.MissingDirectX()!=null)throw new InvalidOperationException();
        }catch(Exception)when(stop.IsCancellationRequested){throw new OperationCanceledException(stop);}
        catch(Exception){throw new SetupProblem("DirectX setup didn’t finish. Choose Retry and complete Microsoft’s prompts.");}
    }
}
