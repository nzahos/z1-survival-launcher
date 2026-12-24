// Shared by the small Windows bootstrapper and the self-contained WPF launcher.
// No GitHub account, API token or update URL from a game host is used here.
using System;
using System.IO;
using System.IO.Compression;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Z1Delivery {
    internal sealed class Release {
        internal const string Site="https://github.com/nzahos/z1-survival-launcher/releases/";
        internal const string Feed="Z1-Release.txt";
        internal const string Archive="H1Z1-Setup-Windows-x64.zip";
        internal const string App="Install H1Z1.exe";
        internal readonly Version Number;
        internal readonly long ArchiveSize,AppSize;
        internal readonly string ArchiveHash,AppHash;
        private readonly byte[] raw;
        internal string Label {get{return Number.ToString(3);}}
        internal string DownloadUrl {get{return Site+"download/v"+Label+"/"+Archive;}}
        private Release(byte[] bytes,string[] lines){
            raw=(byte[])bytes.Clone();
            if(!Regex.IsMatch(lines[1],@"\A(?:0|[1-9][0-9]{0,3})(?:\.(?:0|[1-9][0-9]{0,3})){2}\z"))
                throw new InvalidDataException("Unexpected release number.");
            Number=new Version(lines[1]+".0");
            ArchiveSize=Size(lines[2]);AppSize=Size(lines[4]);
            ArchiveHash=Digest(lines[3]);AppHash=Digest(lines[5]);
        }
        static long Size(string s){
            long value;
            if(!long.TryParse(s,NumberStyles.None,CultureInfo.InvariantCulture,out value)||value<1000000||value>350000000)
                throw new InvalidDataException("Invalid release size.");
            return value;
        }
        static string Digest(string s){
            if(!Regex.IsMatch(s,@"\A[a-f0-9]{64}\z"))throw new InvalidDataException("Invalid release digest.");
            return s;
        }
        internal static Release Read(byte[] bytes){return Parse(bytes,"Z1-SURVIVAL-1");}
        internal static Release Fixture(byte[] bytes){return Parse(bytes,"Z1-SURVIVAL-TEST-1");}
        static Release Parse(byte[] bytes,string prefix){
            if(bytes.Length>4096||bytes.Length<530)throw new InvalidDataException("Unexpected release record.");
            foreach(byte b in bytes)if((b<32&&b!=10)||b>126)throw new InvalidDataException("Invalid release encoding.");
            string[] lines=Encoding.ASCII.GetString(bytes).Split('\n');
            if(lines.Length!=8||lines[0]!=prefix||lines[7]!=""||lines[6].Length!=512)
                throw new InvalidDataException("Unrecognized release format.");
            byte[] message=Encoding.ASCII.GetBytes(string.Join("\n",lines,0,6)+"\n");
            byte[] signature=Convert.FromBase64String(lines[6]);
            using(var rsa=RSA.Create()){
                rsa.ImportParameters(new RSAParameters{Modulus=Convert.FromBase64String(ReleaseKey.Modulus),Exponent=new byte[]{1,0,1}});
                if(!rsa.VerifyData(message,signature,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))
                    throw new InvalidDataException("This release has an invalid signature. No files were installed.");
            }
            return new Release(bytes,lines);
        }
        internal static string Hash(Stream f){
            using(var hash=SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(f)).Replace("-","").ToLowerInvariant();
        }
        static void Verify(Stream f,long size,string expected){
            if(f.Length!=size||Hash(f)!=expected)throw new InvalidDataException("Download failed verification. Please retry.");
            f.Position=0;
        }
        internal void VerifyApp(string file){
            using(var f=File.OpenRead(file))Verify(f,AppSize,AppHash);
        }
        internal static bool Allowed(Uri url){
            if(!url.IsAbsoluteUri||url.Scheme!=Uri.UriSchemeHttps||url.Port!=443||
                url.UserInfo.Length>0||url.Fragment.Length>0)return false;
            switch(url.IdnHost.ToLowerInvariant()){
                case "github.com":
                    return url.AbsolutePath.StartsWith("/nzahos/z1-survival-launcher/releases/",StringComparison.Ordinal);
                case "release-assets.githubusercontent.com":
                case "objects.githubusercontent.com":
                case "github-releases.githubusercontent.com":
                    return true;
            }
            return false;
        }
        static HttpClient Client(){
            var http=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false}){
                Timeout=Timeout.InfiniteTimeSpan
            };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Z1-Survival-Setup/1.5");
            http.DefaultRequestHeaders.CacheControl=new System.Net.Http.Headers.CacheControlHeaderValue{NoCache=true};
            return http;
        }
        static async Task<HttpResponseMessage> Open(HttpClient http,string address,CancellationToken token){
            var uri=new Uri(address);
            for(int pass=0;pass<6;pass++){
                if(!Allowed(uri))throw new InvalidDataException("Unexpected update server.");
                var r=await http.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);
                if(r.StatusCode==HttpStatusCode.OK)return r;
                using(r){
                    int status=(int)r.StatusCode;
                    if((status!=301&&status!=302&&status!=303&&status!=307&&status!=308)||r.Headers.Location==null)
                        throw new IOException("Release unavailable. GitHub returned HTTP "+status+".");
                    uri=new Uri(uri,r.Headers.Location);
                }
            }
            throw new IOException("Too many GitHub redirects.");
        }
        static async Task Copy(HttpResponseMessage response,Stream output,long limit,Action<long,long> progress,CancellationToken token){
            var size=response.Content.Headers.ContentLength;
            if(size.HasValue&&size.Value>limit)throw new InvalidDataException("Download larger than expected.");
            var buffer=new byte[81920];long count=0,next=0;
            using(var body=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
            using(token.Register(delegate{try{body.Dispose();}catch(IOException){}})){
                for(;;){
                    token.ThrowIfCancellationRequested();
                    int got=await body.ReadAsync(buffer,0,buffer.Length,token).ConfigureAwait(false);
                    if(got==0)break;
                    count+=got;
                    if(count>limit)throw new InvalidDataException("Release exceeded the stated length.");
                    await output.WriteAsync(buffer,0,got,token).ConfigureAwait(false);
                    if(count>=next||count==limit){progress(count,limit);next=count+262144;}
                }
            }
            token.ThrowIfCancellationRequested();
        }
        internal static async Task<Release> Latest(CancellationToken token){
            using(var http=Client())
            using(var response=await Open(http,Site+"latest/download/"+Feed,token).ConfigureAwait(false))
            using(var stream=new MemoryStream()){
                await Copy(response,stream,4096,delegate{},token).ConfigureAwait(false);
                return Read(stream.ToArray());
            }
        }

        internal static string NewFolder(string parent) {
            string folder=Path.Combine(parent,"download-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
        }
        internal static string Cache {
            get {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Z1 Survival Launcher","Releases");
            }
        }
        internal string Extract(string zip,string directory){
            string file=Path.Combine(directory,App);
            using(var input=File.OpenRead(zip)){
                Verify(input,ArchiveSize,ArchiveHash);
                using(var z=new ZipArchive(input,ZipArchiveMode.Read,true)){
                    var entry=z.GetEntry(App);
                    if(entry==null||entry.Length!=AppSize)throw new InvalidDataException("Unexpected release contents.");
                    // Never unpack a path supplied by the archive. Keep the complete ZIP,
                    // including notices and corresponding source, alongside the installer.
                    using(var source=entry.Open())
                    using(var target=new FileStream(file,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None)){
                        var buffer=new byte[81920];long length=0;
                        for(;;){
                            int n=source.Read(buffer,0,buffer.Length);
                            if(n==0)break;
                            length+=n;if(length>AppSize)throw new InvalidDataException("Unexpected installer length.");
                            target.Write(buffer,0,n);
                        }
                        target.Position=0;Verify(target,AppSize,AppHash);
                    }
                }
            }
            using(var manifest=new FileStream(Path.Combine(directory,Feed),FileMode.CreateNew))
                manifest.Write(raw,0,raw.Length);
            return file;
        }
        internal async Task<string> Fetch(string parent,Action<long,long> progress,CancellationToken token){
            string folder=NewFolder(parent),zip=Path.Combine(folder,Archive);
            using(var http=Client())
            using(var response=await Open(http,DownloadUrl,token).ConfigureAwait(false))
            using(var output=new FileStream(zip,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true)){
                await Copy(response,output,ArchiveSize,progress,token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            return Extract(zip,folder);
        }
        internal static async Task<string> VerifyLatest(string parent){
            using(var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(10))){
                var release=await Latest(timeout.Token).ConfigureAwait(false);
                string path=await release.Fetch(parent,delegate{},timeout.Token).ConfigureAwait(false);
                release.VerifyApp(path);
                return release.Label+" "+release.ArchiveHash+" "+release.AppHash;
            }
        }
    }
}
