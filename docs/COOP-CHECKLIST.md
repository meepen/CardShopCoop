# Card Shop Co-op — Read This First

Everything you need to get two people into one shop, and the fixes for the
things that go wrong most often.

---

## Install

**What you need (BOTH players):**

- BepInEx **5.4.23.5 x64**. The Nexus BepInEx pack
  (https://www.nexusmods.com/tcgcardshopsimulator/mods/8) includes it plus
  ConfigurationManager; the Thunderstore `BepInExPack 5.4.2305` is the same BepInEx
  without the settings window.
- CardShopCoopCommunity — always the latest release; both players must run the
  **same version**.
- The **exact same mods and versions** on both PCs. This is the #1 cause of
  "it won't connect."

**Where your game folder is:**

- **Steam:** right-click the game → Manage → Browse local files
- **Game Pass:** `C:\XboxGames\TCG Card Shop Simulator\Content`

It's the folder that has **Card Shop Simulator.exe** in it.

**Installing BepInEx (do this first):**

1. Open the BepInEx zip and drag its **contents** into that game folder — NOT
   the zip's own folder, and NOT into `Card Shop Simulator_Data`.
2. When it's right, you'll see **winhttp.dll** and a **BepInEx** folder sitting
   right next to the exe.
3. Launch the game once. BepInEx worked if `BepInEx\LogOutput.log` now exists.
   (The **F1** settings window only appears if the separate ConfigurationManager
   plugin is installed — the Nexus pack includes it, the official BepInEx zip and
   the Thunderstore BepInExPack do not.)

**Installing the co-op mod:**

4. Install **CardShopCoopCommunity** with your mod manager, or extract the release
   zip into the game folder. The three core files must stay together in
   `BepInEx\plugins\CardShopCoop\`:

   - `CardShopCoop.dll`
   - `CardShopCoop.Api.dll` — **required**; the mod does not load without it
   - `CardShopCoop.Steam.dll` — adds Steam hosting and invites (IP / LAN still
     works without it, but both PCs must load the same plugins)

   The Thunderstore and Nexus zips already use this layout. The GitHub release
   zip contains a `CardShopCoop` folder — move that folder into
   `BepInEx\plugins\`.

5. Launch. The **Title screen** has a **Join Co-op** button, and the pause menu
   of a loaded shop has a **Host Co-op** button.

> It is **three DLLs**, not one. If you drag files in by hand, keep all three in
> the same folder. A mod manager that understands the normal BepInEx layout is
> fine.

**Optional ExternalModInterop (Custom TV / Purchase Overhaul sync):**

Install it on **both** PCs or **neither**. The companion DLLs are loaded plugins,
so a one-sided install counts as a different mod set and the join is refused.

---

## Playing together

**The host loads into their shop. The guest stays at the Title screen.** Joining
replaces the guest's local world with the host's, so the game only allows it from
the main menu.

**Host**

1. Load your save fully into your shop.
2. Open the pause menu and click **Host Co-op**.
3. Pick a transport:
   - **Steam:** click **Host via Steam**, then **Invite friend (Steam overlay)**,
     or **Copy lobby id** and send it to your friend. Turn on **List in public
     browser** if you want the lobby listed. Steam lobbies have no password.
   - **IP / LAN:** click **Host via IP / LAN**. Set a **Password** if you want
     one. **Auto Port Forward (UPnP)** is on by default.

While hosting, the **Hosting** tab shows each transport's copy/invite controls and
its own stop button; the **Players** tab lists who is connected and lets the host
kick a player.

**Guest**

1. Stay on the **Title screen** and click **Join Co-op**.
2. Pick the same transport:
   - **Steam:** accept the Steam invite, or paste the host's **Steam lobby id**
     and click **Join via Steam** (or **Connect**).
   - **IP / LAN:** type the host's address — like `192.168.1.50`, or
     `192.168.1.50:27886` if the host uses a different port — and the same
     **Password**, then click **Join via IP / LAN**.

If a Steam invite arrives while you are already inside a shop, go **Back to
menu** and ask your friend to invite you again. The invite cannot replace a
loaded world.

**Over the internet (no Steam — this is the Game Pass route)**

The Game Pass version of the game has no Steam Networking Sockets support at all,
so it's IP-only.

- Leave **Auto Port Forward (UPnP)** on (the default) and the mod asks your router
  to open the port (UPnP, then NAT-PMP, then PCP). If your router refuses, forward
  UDP **27886** (or whatever port the host panel reports) on it yourself. Either
  way, press **Copy public address** on the host panel and send that to the
  friend, who pastes it into **Host address**. The button only enables once a
  public address has actually been found; if your connection is behind
  carrier-grade NAT or a second router, the panel says so instead.
- **Easier:** use a free virtual-LAN app — **Radmin VPN**
  (https://www.radmin-vpn.com) or Hamachi. Both players join the same virtual
  network and then type each other's virtual address exactly as on a LAN.

**Steam ↔ Game Pass?**

The same download runs on both stores. Cross-play is controlled by **Advanced Options →
Crossplay (Steam <-> Xbox Game Pass)** and is **enabled by default**. A game-build
mismatch alone no longer refuses the join.

It is still limited by the content check: the stores are on different game
versions right now (the Game Pass build trails Steam), and custom content is
validated by name. If the builds' content differs beyond the small furniture
mapping the mod already handles, the join is refused and the message says what
differs. Both players still need the same mod set and CardShopCoop version. The
Game Pass side can only join over IP / LAN.

---

## Before you ask

**"I don't see Join Co-op / Host Co-op"**

**Join Co-op** is on the Title screen. **Host Co-op** is in the pause menu, and
only after your own shop has fully loaded. If neither appears, the mod is not
loaded: check `BepInEx\LogOutput.log` for a `CardShopCoopCommunity ... loaded`
line, and make sure `CardShopCoop.Api.dll` sits next to `CardShopCoop.dll`. The
F1 settings window is a BepInEx ConfigurationManager feature, not a co-op test.

**"Join from the main menu (Title screen)."**

You are inside a shop. Go **Back to menu** and click **Join Co-op** there.

**"Join from the main menu to accept this invite..."**

Same thing for a Steam invite: return to the Title screen, then ask your friend
to send the invite again.

**"Your mod set differs from the host's"**

Someone has a mod the other doesn't, or a different version of one. The message
lists `only on host`, `only on client`, and `different version` entries. Make both
PCs identical — including `CardShopCoop.Steam.dll` and the optional
ExternalModInterop package (both PCs or neither).

**"Your custom content does not match the host's"**

Someone has a custom card/item pack the other doesn't. Both PCs need the same
packs installed (identical names; the numeric IDs underneath may differ). The mod
does not download missing content — install the same packs and rejoin.

**"Your custom cards differ from the host's"**

The CardForge / CreateCards card list differs. Both PCs need the same custom card
package (identical files and IDs). Share the exact package, install it on both
sides, then fully restart the game before rejoining.

**"Your GAME build doesn't match the host's"**

This only appears when crossplay is turned off. Open **Advanced Options** and set
**Crossplay (Steam <-> Xbox Game Pass)** to **ENABLED**. If the join still fails,
the problem is the custom-content check above, not the game version.

**"Version mismatch" / "wire protocol mismatch"**

Both players must run the exact same CardShopCoopCommunity release. Update both
PCs together.

**"Wrong password"**

IP / LAN only. Both players must type the same **Password**. Steam does not use a
password.

**"Host snapshot failed"**

Load fully into your shop before hosting, then try again.

**Friends can't join over the internet**

Your router probably refused to open the port (the host panel says so). Forward
UDP **27886** (or whatever port the host set) on the host's router to the host's
PC, then have the host press **Copy public address** and send that to the friend.
If your router won't forward the port, use Radmin VPN / Hamachi instead.

**Cards or items look wrong / missing**

Update both PCs to the latest version first. Then make sure the mod sets and
content packs are identical. On a Steam ↔ Game Pass session, furniture that only
exists on one build is mapped to a close equivalent or skipped, by design.

---

## Reporting a bug

Bugs get fixed fast when the report is good.

**1. Logs from BOTH PCs.** This is the big one — most bugs are only visible by
comparing the two sides. Do this on each PC:

- Open the co-op window's **Advanced Options** tab and press **Copy Diagnostics**.
- Paste once in Discord. That one paste carries the report
  (`CardShopCoop_Diagnostics_<number>.md`), `BepInEx\LogOutput.log`, and Unity's
  `Player.log` together.

The log files are attached exactly as they are on disk, so they can contain player
names and addresses. Send them where you would send the logs themselves.

If you are picking files by hand instead, `BepInEx\CardShopCoopCommunity_<number>.log`
is the important one (the number is the game's process id) and is **not** included
in Copy Diagnostics. `BepInEx\LogOutput.log` is also helpful if the mod isn't
loading at all.

Grab the newest files from right after the problem happened, and say which PC is
the host's.

**2. Tell me:**

- What happened, and what you expected instead
- Who was hosting
- Mod version (both players) + your mod list
- Steam or Game Pass

**Attach the log files** — don't paste them as walls of text.

> The logs say a lot on their own now: which save system your game uses, whether
> your card databases match, what got synced, what got refused and why. Half the
> time the answer is in the first few lines.
