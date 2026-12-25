# H1Z1 Launcher

Play a persistent solo world or host a private game with friends using your own December 2016 Just Survive Steam files. You choose your server and survivor in H1Z1’s original menu.

**[Download H1Z1 Launcher for Windows x64](https://github.com/nzahos/z1-survival-launcher/releases/latest/download/Z1-Setup.exe)**  ·  [All download options and checksums](https://github.com/nzahos/z1-survival-launcher/releases/latest)  ·  [Host and join guide](HOSTING.md)

## Get started

1. Sign in to Steam with the account that owns Just Survive. You need 64-bit Windows 10 or 11 and about 28 GB free with a fresh depot download.
2. Run **Z1-Setup.exe** and choose **Download and continue**. Setup checks the project signature and downloads the full Windows installer. You don’t need a GitHub account.
3. Already have the original December 22 depot? Point setup at that folder. Otherwise choose **Copy command & open Steam**, paste in the Steam Console and press Enter. Wait for Steam to confirm the depot download is complete. If Steam offers to install the current store version, cancel that offer.
4. Pick a new install folder outside Steam and click **Install H1Z1**. Setup builds the server automatically and verifies the separate working copy. Keep Steam signed in when playing.
5. Open **H1Z1 Launcher**. Choose **Launch Game** to play or **Host Server** to set up a world for friends. Choose **Single Player** or **Multiplayer** on the H1Z1 title screen. Your solo progress stays on this PC, even when a friend’s server is offline.

The game is retired. Steam must still grant the owning account access to app 295110, depot 295111, manifest 8395659676467739522. No retail files, account access or Steam inventory are provided. The launcher does not install the current game branch.

## Play together

| What you want | What to do |
| --- | --- |
| Host for friends elsewhere | Choose **Host Server → Network setup → Internet via router**. Forward **TCP 31117** to the displayed local IP, choose **Use this setup**, then **Start Hosting**. Send **Copy public IP** privately. [Router instructions](HOSTING.md) |
| Host on one network | Choose **Host Server** and leave **Same network** selected. Choose **Start Hosting** and **Copy LAN IP**. |
| Join a friend | Click **Multiplayer → Add Server** in H1Z1. Enter the host’s IPv4 with or without `:31117` and choose **Add Server**. Manage saved names under **Multiplayer**. The name is optional. Open servers let you in directly. |
| Require a password | With your server stopped, choose **Host Server → Set password**. Set it before you start hosting. **Change password** also offers **Remove password**. |
| Join a protected server | Look for the padlock or **[PW]**. Enter the server password below the list and choose **Unlock**. On later visits open **Multiplayer → Enter Password**. Never use your Steam password. |
| Enter the world | Click **Single Player**, or choose a name in **Multiplayer** and click **Select Server**. The host uses **My private server**. Select or create a survivor in H1Z1 and click **Join Game**. |
| Set a limit | Type a total under **Max players**, including the host, and click **Apply**. Clear the box or enter 0 for Unlimited. Eight is the default. Larger groups can experience lag. |
| Manage a running server | Choose **Manage Server** to see the player count and log. Ask everyone to exit the game before you stop or restart the server. |
| Manage players | Open **Host Server → Manage players**. Find current or past players, promote or revoke an admin, kick someone for this session or ban a login. Filter by **Banned** to unban it. |
| Recover a survivor | With the server stopped, the host uses **Manage players → Copy recovery code**. Only send this to the survivor’s owner. They use **Multiplayer → Edit**, click **Paste** beside the IP and choose **Save**. |

**Hosts start open to anyone who can reach them. Set a password before hosting to play privately.** Everyone starts as a regular survivor without free cosmetic crates. Only the host and promoted players can type `/admin` to enable F8 by default. The **Allow everyone to use /admin** switch lets other players use it too, except those you explicitly revoked. Admins can spawn items and change world settings. Type `/admin` again to turn it off. A ban applies to a saved login. Re-adding a server keeps the same login on this installation, but a new installation can have a new login. Back up before experimenting. Never post private access codes, addresses or your installation folder.

## Setup and updates

- Setup uses the Windows .NET Framework for the small downloader and bundles the desktop runtime with the main application. It retrieves portable Node.js, a pinned server revision and its package dependencies automatically. It does not add a system service or change your firewall. Older DirectX components may require [Microsoft’s DirectX installer](https://www.microsoft.com/en-us/download/details.aspx?id=35).
- Use the **H1Z1 Launcher** desktop shortcut. Look for the red play badge. The game window uses the plain **H1Z1** icon. After an update, the launcher archives matching **Z1 Survival Launcher** and **Play Solo** shortcuts under `State\RetiredShortcuts` and leaves custom links in place.
- The launcher checks this GitHub project for a newer release before play. Choose **Update and restart** or **Later**. Stop your worlds and close H1Z1 before updating. If the update check cannot reach GitHub, you can still use the installed version. The updater preserves saves, settings, bookmarks and Steam files.
- The project signs the release record. The Windows executables do not carry an Authenticode certificate. Compare the original setup file with the checksum on the [release page](https://github.com/nzahos/z1-survival-launcher/releases/latest). The ZIP is an alternative to the small download. It still needs the setup connections described above.
- The title screen appears automatically. Use **Main Menu** on the survivor screen to change your choice. Multiplayer, saved addresses, passwords and admin controls run inside the game window. They use Windows child controls. The original client handles the selected server, survivor and **Join Game**.
- Exclusive fullscreen uses borderless mode for the play session. The launcher restores the previous mode on normal exit if you left it unchanged. Windowed and borderless settings are kept.
- On one PC, 16 simulated players shared an 8 Mbps upload with added delay, entered the world, saved and rejoined after restart. These tests do not establish an upper limit or measure connections between homes. Results on a particular router, ISP or older graphics driver can differ.

## Source and credits

This independent community project uses [h1z1-server 0.50.0](https://github.com/QuentinGruber/h1z1-server/tree/c7bf3bbf20c4f8f0577d5aafe36239e9043f77bc) by Quentin Gruber and the H1Emu community. Its server modifications are supplied under [GPL version 3](Notices/Server-GPL-3.0.txt). See the [build guide](BUILDING.md) and [third-party notices](Notices/Read%20me.txt). The original game, platform and their trademarks belong to their respective owners. This project is unaffiliated with Daybreak and Valve.
