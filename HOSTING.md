# Play with friends on different networks

**Only the host forwards a port. Use TCP 31117 on both sides.** Guests save the host’s public IPv4 under **Multiplayer → Add Server** in H1Z1. Solo, same-LAN and private VPN games need no router rule.

| Router field | What to enter |
| --- | --- |
| Name | H1Z1 |
| Protocol | TCP only |
| External / WAN / service port | 31117 |
| Internal / LAN / device IP | The host PC's local IPv4 shown in Network setup |
| Internal / destination port | 31117 |
| Port range, if asked | Start 31117, end 31117 |

**Leave UDP 1115, 1117 and 1125 closed.** Also leave UDP 12115 and 12117 closed. They are local solo ports used while hosting. The launcher carries guest traffic over the single encrypted TCP connection.

## Host

1. Open **H1Z1 Launcher** and choose **Host Server → Network setup → Internet via router**. The rule shows this PC's local address. If several addresses are listed, use the one connected to the router.
2. In the router's **Port forwarding** or **Virtual servers** page, enter the rule above. Reserve the PC's current local IP under DHCP so the rule keeps pointing at it. Router labels vary. [Example router instructions](https://www.tp-link.com/us/support/faq/1379/)
3. Enter the router's public WAN IPv4 in Network setup. **Find my IP** optionally asks an external service for your current public address. It runs only when clicked. Compare the answer to the router's WAN IP, especially on a VPN. It cannot test the port. [ipify](https://www.ipify.org/)
4. Click **Use this setup**. **Open to anyone** is the default. To require a password, click **Set password**, enter the same new phrase twice and save. Use a unique phrase and share it privately. Choose **Max players**.
5. Click **Start Hosting**. When the launcher says **Online**, use **Copy public IP**. Send that number privately to your friends. Online means the server is ready on this PC. Only an outside connection can confirm the router path.
6. To play on your own host, click **Launch Game** and choose **Multiplayer → My private server → Select Server**. Select a survivor and click **Join Game**. You can also leave the server running without launching the game.

**An open server lets anyone who can reach it join.** For a private game, set a password before hosting. Stop the host to change or remove the password. This preserves saved characters. A protected server still publishes its lock status and player count.

## Admin access and moderation

Open **Host Server → Manage players**. Look up a current or past player by name, survivor or player number. The list includes visitors still choosing a character. Check their survivor and number before you act, especially if two names match.

- **Promote** lets the player type `/admin` to enable F8, including world settings. Type it again to return to survival. Everyone starts in normal survival mode with no free cosmetic crates. The local host always has access.
- **Revoke admin** closes active tools and blocks `/admin`, even if **Allow everyone to use /admin** is on. That switch starts off. **Use default** clears an individual override. These controls work while hosting.
- **Kick** ends just the selected visit. The player can reconnect.
- **Ban** disconnects the login and blocks future visits. Filter by **Banned** and use **Unban** to allow that login back under the default admin rule. Banning keeps the survivor and inventory. A new installation can have a different login. Use a private password to control admission.
- Removing the server from Multiplayer keeps the Windows-protected login on that installation. Joining the same host again uses that login. A recovery code can replace a lost login.

## Guest

1. Choose **Launch Game**. On the H1Z1 title screen choose **Multiplayer → Add Server**. From the survivor screen you can also click **Add Server** directly.
2. Paste the IP with or without `:31117`. Use the public IP from outside the home or the host’s local IP on the same LAN. Give the server a name if you like. Click **Add Server**.
3. A padlock means this server requires a password. Enter the host’s password below the list and choose **Unlock**. Never enter a Steam password here. Open servers need no approval.
4. Confirm the server name and player count above **Main Menu**. Choose or create a survivor and use the original join button. Click **Main Menu** to choose another world.
5. On a later visit, select a saved name under **Multiplayer** and choose **Select Server**, **Connect** or **Enter Password**. Protected servers require the password again after a game or host restart. This PC keeps a protected survivor login. It never saves the password. If the IP changes, edit the same entry. If the server identity changes, check with the host before entering a password.

If H1Z1 closes while loading, wait for the launcher to finish saving. The original game may ask Steam to install another version. Cancel that offer. A verified backup confirms the save, and the player count confirms who entered.

**Players** counts survivors in the world. A player who is loading can hold a place before the count changes. In **Single Player**, choose a local save and click **Play World**, or use **Create World** to start a new survivor. These worlds save separately and work while you host or while friends are offline.

The game uses borderless mode during an exclusive fullscreen session so the menu and admin controls can appear inside its window. The launcher restores the prior mode on normal exit if you left it unchanged.

## Player limit

Enter the total in **Max players**. One place is reserved for the host. For example, 4 lets you play with 3 friends. Enter 0 or clear the box for Unlimited. Use **Apply** to change a running host. It keeps survivors when a limit changes and never disconnects players to make room. If you choose a number below the current group size, the server pauses new joins until there is room. Everyone already playing can stay.

Eight is the default. Larger groups are more likely to see lag or instability, especially with limited upload speed. Unlimited removes the configured cap. It cannot remove the hardware or network limits. New logins are paced, so a group joining at once may see a countdown.

## Returning on a new PC

The host stops the server and opens **Manage players**. Confirm the correct survivor, choose **Copy recovery code**, and send it only to that person. It replaces their previous access. The player opens **Multiplayer**, selects **Edit** or **Add Server**, and clicks **Paste** beside the IP address. Choose **Save** for an existing entry or **Add Server** to create one. Recovering a survivor this way keeps the character and inventory. A recovery code restores only that survivor. Enter the current server password if prompted.

## If a friend sees Offline

- Check that the host says **Internet** and **Online**. A fresh launcher defaults to LAN when no host is running. Recheck the router target against the selected local IP and both TCP port numbers.
- Test from another network. Some routers cannot route their public address back from the same LAN. Ask the guest to use **Multiplayer → Refresh**.
- If Windows blocks the connection on a trusted home network, allow inbound TCP local port 31117 only for `Dependencies\node-v24.24.0-win-x64\node.exe` inside this installation on the Private profile. Use a custom inbound rule and limit remote IPs to friends when practical. Keep the firewall on. [Microsoft's firewall guide](https://learn.microsoft.com/en-us/windows/security/operating-system-security/network-security/windows-firewall/configure)
- A router WAN address beginning with `10.`, `192.168.`, `172.16.` through `172.31.`, or `100.64.` through `100.127.` indicates an upstream private or shared network. If two of your own routers are involved, the upstream router must also pass TCP 31117 to the downstream router. With carrier-grade NAT, ask the ISP for a reachable public IPv4 or use an existing private VPN in LAN mode. [Carrier NAT checks](https://www.tp-link.com/us/blog/3007/what-is-cgnat-how-to-fix-site-to-site-vpn-behind-it/) [Shared address range](https://www.rfc-editor.org/rfc/rfc6598.html)
- For an existing private network, select that adapter and share **Copy LAN IP**. Direct Internet hosting requires IPv4. This release does not accept IPv6 addresses or domain names.

## When finished

Have everyone exit H1Z1 normally. If you are on the launcher's home screen, open **Manage Server**. Wait for the guest links to disconnect, click **Stop host** and wait for saving to finish. Closing the dashboard alone can leave the server running. Disable the router rule when no longer needed. The launcher never changes router or firewall settings. To revoke a saved login, stop the host and use **Manage players → Revoke login**. The survivor stays saved. To prevent a new login, set a new password and share it only with the people who should have it.
