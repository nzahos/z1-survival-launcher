using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using QRCoder;
using SteamKit2;
using SteamKit2.Authentication;
using SteamKit2.CDN;
using ContentServer=SteamKit2.CDN.Server;
using Chunk=SteamKit2.DepotManifest.ChunkData;

namespace Survival;

// Only a user-initiated fresh install reaches this path. Steam grants access
// to this one historical release. No access to the desktop client's session,
// saved passwords, clipboard, Steam Console or command line is needed.
internal static class SteamInstall {
    const string Ownership="Steam didn’t grant access to the December 2016 files. Use the account that owns Just Survive, or choose an original game folder.";
    const string Interrupted="Steam disconnected. Select Retry to resume with the files already verified.";
    static readonly TimeSpan RequestLimit=TimeSpan.FromSeconds(55);
    static TaskCompletionSource<T> Signal<T>()=>new(TaskCreationOptions.RunContinuationsAsynchronously);
    static Task<T> Timed<T>(Task<T> task,CancellationToken stop)=>task.WaitAsync(RequestLimit,stop);
    static async Task Approve(SteamClient client,SteamUser user,IProgress<byte[]?> prompt,CancellationToken stop){
        var session=await Timed(client.Authentication.BeginAuthSessionViaQRAsync(new AuthSessionDetails{
            DeviceFriendlyName="H1Z1 Launcher Setup",IsPersistentSession=false
        }),stop);
        void Show(){
            if(stop.IsCancellationRequested)return;
            // Render only challenges supplied by our own Steam session. No
            // challenge, Steam ID, login response or URL is written to disk.
            if(!Uri.TryCreate(session.ChallengeURL,UriKind.Absolute,out var uri)||uri.Scheme!="https"||
               !uri.IsDefaultPort||uri.UserInfo.Length!=0||uri.Host!="s.team"||!uri.AbsolutePath.StartsWith("/q/",StringComparison.Ordinal))
                throw new InvalidDataException("Unexpected Steam approval. Try again.");
            prompt.Report(PngByteQRCodeHelper.GetQRCode(session.ChallengeURL,QRCodeGenerator.ECCLevel.M,8));
        }
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromMinutes(5));
        try{
            session.ChallengeURLChanged=Show;
            Show();
            var approval=await session.PollingWaitForResultAsync(limit.Token).WaitAsync(limit.Token);
            stop.ThrowIfCancellationRequested();
            user.LogOn(new SteamUser.LogOnDetails{
                Username=approval.AccountName,AccessToken=approval.RefreshToken,ShouldRememberPassword=false,
                LoginID=(uint)RandomNumberGenerator.GetInt32(1,int.MaxValue)
            });
        }catch(OperationCanceledException)when(!stop.IsCancellationRequested){
            throw new SetupProblem("Steam approval expired. Choose Retry for a new code.");
        }finally{
            session.ChallengeURLChanged=null;
            prompt.Report(null);
        }
    }

    internal static async Task Acquire(string cache,IProgress<(double,string)> progress,IProgress<byte[]?> prompt,CancellationToken cancel){
        using var session=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var stop=session.Token;
        var client=new SteamClient();
        var pump=new CallbackManager(client);
        var user=client.GetHandler<SteamUser>()!;
        var content=client.GetHandler<SteamContent>()!;
        var apps=client.GetHandler<SteamApps>()!;
        var connected=Signal<bool>();
        var authorized=Signal<SteamUser.LoggedOnCallback>();
        var licenses=Signal<EResult>();
        using var onConnected=pump.Subscribe<SteamClient.ConnectedCallback>(_=>connected.TrySetResult(true));
        using var onLogon=pump.Subscribe<SteamUser.LoggedOnCallback>(result=>authorized.TrySetResult(result));
        using var onLicenses=pump.Subscribe<SteamApps.LicenseListCallback>(list=>licenses.TrySetResult(list.Result));
        using var onDisconnect=pump.Subscribe<SteamClient.DisconnectedCallback>(_=>session.Cancel());
        using var onLogoff=pump.Subscribe<SteamUser.LoggedOffCallback>(_=>session.Cancel());
        async Task Pump(){
            try{while(!stop.IsCancellationRequested)await pump.RunWaitCallbackAsync(stop);}
            catch(Exception){session.Cancel();}
        }
        var reader=Pump();
        try{
            progress.Report((0,"Connecting to Steam for your copy of Just Survive…"));
            client.Connect();
            await Timed(connected.Task,stop);
            await Approve(client,user,prompt,stop);
            progress.Report((0,"Checking your access to Just Survive…"));
            var login=await Timed(authorized.Task,stop);
            if(login.Result!=EResult.OK)throw new SetupProblem("Steam sign-in did not finish. Check Steam Mobile and choose Retry.");
            if(await Timed(licenses.Task,stop)!=EResult.OK)throw new SetupProblem(Ownership);
            var entitlement=await Timed(apps.GetDepotDecryptionKey(Depot.DepotId,Depot.AppId).ToTask(),stop);
            if(entitlement.Result!=EResult.OK||entitlement.DepotID!=Depot.DepotId||entitlement.DepotKey is not {Length:>0})
                throw new SetupProblem(Ownership);
            try{
                var code=await Timed(content.GetManifestRequestCode(Depot.DepotId,Depot.AppId,Depot.ManifestId),stop);
                if(code==0)throw new SetupProblem(Ownership);
                var endpoints=await Timed(content.GetServersForSteamPipe(login.CellID,40),stop);
                var servers=endpoints.Where(s=>(s.Type is "SteamCache" or "CDN")&&s.Protocol==ContentServer.ConnectionProtocol.HTTPS&&
                        !s.UseAsProxy&&!string.IsNullOrEmpty(s.Host)&&(s.AllowedAppIds.Length==0||s.AllowedAppIds.Contains(Depot.AppId)))
                    .OrderBy(s=>s.WeightedLoad).DistinctBy(s=>s.Host).Take(8).ToArray();
                if(servers.Length==0)throw new SetupProblem("Steam has no available download server. Check your connection and retry.");
                using var cdn=new Client(client);
                using var cancelTransfer=stop.Register(cdn.Dispose);
                var pool=new Pool(content,servers);
                var manifest=await pool.Fetch((server,ticket)=>cdn.DownloadManifestAsync(Depot.DepotId,Depot.ManifestId,code,
                    server,entitlement.DepotKey,cdnAuthToken:ticket),stop);
                await DepotTransfer.Receive(cache,manifest,Depot.Rows,(part,buffer,ct)=>pool.Fetch((server,ticket)=>
                    cdn.DownloadDepotChunkAsync(Depot.DepotId,part,server,buffer,entitlement.DepotKey,cdnAuthToken:ticket),ct),
                    progress,stop);
            }finally{CryptographicOperations.ZeroMemory(entitlement.DepotKey);}
        }catch(Exception)when(cancel.IsCancellationRequested){throw new OperationCanceledException(cancel);}
        catch(SetupProblem){throw;}
        catch(Exception)when(stop.IsCancellationRequested){throw new SetupProblem(Interrupted);}
        catch(UnauthorizedAccessException){throw new SetupProblem("Windows could not save these files. Choose a writable folder and retry.");}
        catch(IOException ex)when((ex.HResult&0xffff) is 39 or 112){throw new SetupProblem("The download drive is full. Free up space and retry.");}
        catch(Exception){throw new SetupProblem("The Steam download couldn’t finish. Check your connection and free space, then choose Retry.");}
        finally{
            session.Cancel();
            if(client.IsConnected)user.LogOff();
            client.Disconnect();
            await reader;
        }
    }

    // Ask Steam for a server-specific authorization only when the selected
    // endpoint requires it. Transient failures retry against another endpoint.
    sealed class Pool(SteamContent content,ContentServer[] servers){
        readonly ConcurrentDictionary<string,SteamContent.CDNAuthToken> tickets=new();
        readonly SemaphoreSlim renew=new(1,1);
        int next;
        async Task<string> Authorize(string host,string? previous,CancellationToken stop){
            await renew.WaitAsync(stop);
            try{
                if(tickets.TryGetValue(host,out var better)&&better.Token!=previous&&better.Expiration>DateTime.UtcNow.AddMinutes(1))return better.Token;
                var grant=await Timed(content.GetCDNAuthToken(Depot.AppId,Depot.DepotId,host),stop);
                if(grant.Result!=EResult.OK||string.IsNullOrEmpty(grant.Token))throw new SetupProblem(Ownership);
                tickets[host]=grant;
                return grant.Token;
            }finally{renew.Release();}
        }
        internal async Task<T> Fetch<T>(Func<ContentServer,string?,Task<T>> request,CancellationToken stop){
            var start=(uint)Interlocked.Increment(ref next);
            for(int pass=0;pass<5;pass++){
                stop.ThrowIfCancellationRequested();
                var server=servers[(start+pass)%servers.Length];
                string host=server.Host!;
                string? ticket=tickets.TryGetValue(host,out var known)&&known.Expiration>DateTime.UtcNow?known.Token:null;
                try{
                    try{return await request(server,ticket);}
                    catch(SteamKitWebRequestException ex)when(ex.StatusCode==HttpStatusCode.Forbidden){
                        ticket=await Authorize(host,ticket,stop);
                        return await request(server,ticket);
                    }
                }catch(SteamKitWebRequestException ex)when(ex.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized){
                    throw new SetupProblem(Ownership);
                }catch(Exception ex)when(ex is HttpRequestException or TimeoutException or TaskCanceledException or SteamKitWebRequestException or InvalidDataException or IOException){
                    if(pass==4)break;
                    await Task.Delay(350<<pass,stop);
                }
            }
            throw new SetupProblem("Steam’s download servers stopped responding. Select Retry to resume.");
        }
    }
}

internal sealed class SetupProblem(string message):Exception(message);
