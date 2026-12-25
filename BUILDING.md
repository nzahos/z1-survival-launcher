# Building the Windows release

Players can use the [small setup program](https://github.com/nzahos/z1-survival-launcher/releases/latest/download/Z1-Setup.exe). These instructions are for developers rebuilding the launcher, server integration and terrain reader.

## Build inputs

Use 64-bit Windows, PowerShell 7, Git, the .NET 10 Windows SDK (release build uses 10.0.301) and the Windows .NET Framework 4.x libraries. The SDK compiler targets the installed Framework for the small downloader. The pinned NuGet restore uses the lockfile and the Windows desktop runtime. Put these three folders under `Dependencies` or point `-Toolchain` at another directory containing all three.

| Directory | Source |
| --- | --- |
| `node-v24.24.0-win-x64` | Extract [Node.js 24.24.0 for Windows x64](https://nodejs.org/dist/v24.24.0/). |
| `zig-x86_64-windows-0.14.1` | Extract the [Zig 0.14.1 Windows x64 compiler](https://ziglang.org/download/). |
| `lzham_alpha` | Clone [LZHAM](https://github.com/richgel999/lzham_alpha) and check out `4f4544d9a490e088ae6fd63692c46d51bec0a392`. Keep its Git directory and source files intact. |

Run these commands in the source root.

```powershell
.\Tools\rebuild.ps1
```

The script verifies the two file lists under `Metadata`, compiles the Windows icons from `Launcher\Brand\Mark.jpg`, compiles the tiny downloader and builds the local height reader. It runs the JavaScript syntax checks, publishes the self-contained desktop application and tests the embedded package without opening the game. The two tab-separated indexes contain relative paths, lengths, checksums and line ending flags. They contain no game content or personal paths. Preserve their exact bytes. The launcher embeds the supplied app mark and a separate illustrated background in `Launcher\Brand`. The game window uses the plain icon. A red play badge identifies the launcher and setup program. No Steam asset extraction is needed to build either application.

The output under `State\Build` includes `Z1-Setup.exe` and `Published\H1Z1 Launcher.exe`. Run the same SDK on the same Windows build for a reproducibility check. Compare the two executable file hashes using `Get-FileHash`. The downloader uses deterministic compilation and the launcher omits development checkout metadata. The first program downloads the project's latest signed release. For your own local build, run the second program from the output folder. It opens setup when there is no installed server beside it. Keep custom installs separate from live saves. Files in a developer checkout cannot be replaced by the launcher updater.

## First installation

The small setup program fetches the signed installer and opens it. The full `H1Z1 Launcher.exe` also serves as setup when run outside an installation. A new download uses [SteamKit2 3.5.0](https://github.com/SteamRE/SteamKit/tree/49387aec55c24104946af7a7b160148358e538b4) and QRCoder through the pinned NuGet dependencies. A one-time, nonpersistent Steam Mobile session requests the owning account’s licensed files. Setup verifies all 3,331 files against the embedded catalog. It never types into Steam, reads saved login credentials or embeds a game build in the release.

Review `SteamInstall.cs` for the Steam connection, `DepotTransfer.cs` for download and retry behavior, and `SetupFlow.cs` for install choices. The application uses unmodified SteamKit2. The [library notices](Notices/Setup) and lockfile accompany the build. To relink a local modification, build the library from its source, replace its package reference in `Launcher/Desktop/Desktop.csproj` with your local project reference, regenerate the lock file with `dotnet restore Launcher/Desktop/Desktop.csproj -r win-x64 --force-evaluate` and run the rebuild script. Keep your rebuilt executable separate from the public update feed.

## Server

Setup retrieves [the checked server revision](https://github.com/QuentinGruber/h1z1-server/tree/c7bf3bbf20c4f8f0577d5aafe36239e9043f77bc) and portable Node.js. It verifies 624 files, reproduces the expected line endings, installs the locked production dependencies with package scripts disabled and compiles the server in the installation. Exact commands are in `Launcher/Desktop/ServerSetup.cs` and the [notices](Notices/Read%20me.txt). The server retains the upstream source. The readable modules under `Launcher` apply the local changes at runtime. Keep the server code, build and third-party notices together.

## Updates

The launcher and downloader share `Launcher/Delivery/Feed.cs`. The public verification key checks the signed version, archive length, installer length and both SHA-256 digests. Only the fixed installer filename is unpacked from a verified release. Program-only updates back up changed files, write a pending record and replace the launcher last. A failed update rolls back. The next start checks for interrupted updates. A build that requires different game data or a new server runtime needs a separate installation.

Third-party licenses and credit are under `Notices`. Retail files, world data, host access records, publisher keys and address books must stay outside any source or release archive.
