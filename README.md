# H1Z1 Launcher

Play a persistent solo world or host a private game with friends using your own December 2016 Just Survive Steam files. Choose your world in the H1Z1 game window. Multiplayer keeps the original survivor controls.

**[Download H1Z1 Launcher for Windows x64](https://github.com/nzahos/z1-survival-launcher/releases/latest/download/Z1-Setup.exe)**  ·  [All download options and checksums](https://github.com/nzahos/z1-survival-launcher/releases/latest)  ·  [Host and join guide](HOSTING.md)

## Get started

1. Open **Steam** and sign in with the account that owns Just Survive.
2. Run **Z1-Setup.exe** and click **Install H1Z1**. If setup says **Waiting for Steam**, open Steam and wait a moment. The button enables automatically.
3. If you see an approval code, open **Steam Guard** in Steam Mobile, scan the code and confirm **H1Z1 Launcher Setup** for this PC. Setup downloads and verifies the December 2016 files, builds the server and opens the launcher.
4. Choose **Launch Game**. Let the opening logos play or left-click to skip. Pick **Single Player** or **Multiplayer** in H1Z1.

**Known issue with the December client** — Some sessions end during loading. The original game can also ask Steam to install a different version. Cancel that offer and allow the launcher to finish saving. Launch Game starts the verified local executable directly. The launcher uses Steam sign-in only for installation. A local or hosted server can start successfully even when the original client fails to enter it.

On a new PC allow 28 GB free and an internet connection. Use 64-bit Windows 10 or 11. The installer handles the downloads. You don’t need a GitHub account or a Steam Console command. Complete Microsoft’s DirectX prompts if they appear.

**Already have the original files?** Setup checks the standard Steam library download locations first. Use **Options → Browse** for an original folder elsewhere. Verified files skip the phone approval. A fresh Steam download needs Steam Mobile and access to app 295110, depot 295111, manifest 8395659676467739522. Only approve a request you just started. Keep the code private. The installer never asks for a Steam password or reads the desktop client’s login tokens.

**Hosting on a separate PC?** Under **Options**, turn on **Server only**. This installs the launcher and server without Steam or game files. It uses navigation surfaces for NPCs. Choose **Launch Game** to add your game files later and enable the detailed terrain checks.

## Play together

| What you want | What to do |
| --- | --- |
| Host for friends elsewhere | Choose **Host Server → Network setup → Internet via router**. Forward **TCP 31117** to the displayed local IP, choose **Use this setup**, then **Start Hosting**. Send **Copy public IP** privately. [Router instructions](HOSTING.md) |
| Host on one network | Choose **Host Server** and leave **Same network** selected. Choose **Start Hosting** and **Copy LAN IP**. |
| Join a friend | Click **Multiplayer → Add Server** in H1Z1. Enter the host’s IPv4 with or without `:31117` and choose **Add Server**. Manage saved names under **Multiplayer**. The name is optional. Open servers let you in directly. |
| Require a password | With your server stopped, choose **Host Server → Set password**. Set it before you start hosting. **Change password** also offers **Remove password**. |
| Join a protected server | Look for the padlock or **[PW]**. Enter the server password below the list and choose **Unlock**. On later visits open **Multiplayer → Enter Password**. Never use your Steam password. |
| Continue solo | In H1Z1 choose **Single Player**, select your saved world and click **Play World**. The list shows the survivor, time played, and kills. The loading page shows the current step. If H1Z1 asks for a final confirmation, use **Join Server** on the ready screen. |
| Start another world | Choose **Single Player → Create World**. Enter a world name and survivor name, choose an appearance and select **Create & Play**. Each save keeps its own progress, settings and backups. |
| Manage solo saves | **Rename** changes the display name. **Archive** hides the world until you choose **Archived → Restore**. Use **Backups → Restore as Copy** to open a previous save as a separate world. |
| Enter a multiplayer world | Choose a name in **Multiplayer** and click **Select Server**. The host uses **My private server**. Check the name and player count above **Main Menu**. Choose or create a survivor and use the original join button. |
| Set a limit | Type a total under **Max players**, including the host, and click **Apply**. Clear the box or enter 0 for Unlimited. Eight is the default. Larger groups can experience lag. |
| Manage a running server | Choose **Manage Server** to see the player count and log. Ask everyone to exit the game before you stop or restart the server. |
| Manage players | Open **Host Server → Manage players**. Find current or past players, promote or revoke an admin, kick someone for this session or ban a login. Filter by **Banned** to unban it. |
| Recover a survivor | With the server stopped, the host uses **Manage players → Copy recovery code**. Only send this to the survivor’s owner. They use **Multiplayer → Edit**, click **Paste** beside the IP and choose **Save**. |

**Hosts start open to anyone who can reach them. Set a password before hosting to play privately.** Everyone starts as a regular survivor without free cosmetic crates. Only the host and promoted players can type `/admin` to enable F8 by default. The **Allow everyone to use /admin** switch lets other players use it too, except those you explicitly revoked. Admins can spawn items and change world settings. Type `/admin` again to turn it off. A ban applies to a saved login. Re-adding a server keeps the same login on this installation, but a new installation can have a new login. Back up before experimenting. Never post private access codes, addresses or your installation folder.

## Setup and updates

- Setup uses the Windows .NET Framework for the small downloader and bundles the desktop runtime with the main application. It retrieves portable Node.js, a pinned server revision and its package dependencies automatically. It does not add a system service or change your firewall. If required, it checks and opens [Microsoft’s DirectX installer](https://www.microsoft.com/en-us/download/details.aspx?id=35). You may need to approve it in Windows.
- The clean Steam download stays beside the installation. A retry checks completed files and resumes with what’s missing. Use **Options → Change** to choose a different install drive. To update an existing installation, open the installed launcher.
- Use the **H1Z1 Launcher** desktop shortcut. Look for the red play badge. The game window uses the plain **H1Z1** icon. After an update, the launcher archives matching **Z1 Survival Launcher** and **Play Solo** shortcuts under `State\RetiredShortcuts` and leaves custom links in place. Open it once after an update to refresh the desktop icon. Keep the `State\LauncherIcons` folder with the installation.
- The launcher checks this GitHub project for a newer release before play. Choose **Update and restart** or **Later**. Stop your worlds and close H1Z1 before updating. If the update check cannot reach GitHub, you can still use the installed version. The updater preserves saves, settings, bookmarks and Steam files.
- The project signs the release record. The Windows executables do not carry an Authenticode certificate. Compare the original setup file with the checksum on the [release page](https://github.com/nzahos/z1-survival-launcher/releases/latest). The ZIP is an alternative to the small download. It still needs the setup connections described above.
- A failed join before the first player release leaves an existing survivor’s saved row untouched. Play time starts on entry. On old saves with a damaged survival timer, the current life starts counting from the next successful entry. Total play time and kill counts are preserved.
- The title screen appears automatically. Existing single-player saves appear as **My World** with the saved survivor’s name. Use **Main Menu** to change your choice. The saved-world list, multiplayer browser, passwords and admin controls run inside the H1Z1 window. Multiplayer uses the original survivor and join controls.
- Exit through the game and keep the launcher open until it confirms the save. If H1Z1 closes during loading, let the launcher finish saving before trying again. Cancel any offer to install a different Steam build.
- Exclusive fullscreen uses borderless mode for the play session. The launcher restores the previous mode on normal exit if you left it unchanged. Windowed and borderless settings are kept.
- On one PC, 16 simulated players shared an 8 Mbps upload with added delay, entered the world, saved and rejoined after restart. These tests do not establish an upper limit or measure connections between homes. Results on a particular router, ISP or older graphics driver can differ.

## Source and credits

This independent community project uses [h1z1-server 0.50.0](https://github.com/QuentinGruber/h1z1-server/tree/c7bf3bbf20c4f8f0577d5aafe36239e9043f77bc) by Quentin Gruber and the H1Emu community. Its server modifications are supplied under [GPL version 3](Notices/Server-GPL-3.0.txt). See the [build guide](BUILDING.md) and [third-party notices](Notices/Read%20me.txt). The original game, platform and their trademarks belong to their respective owners. This project is unaffiliated with Daybreak and Valve.
