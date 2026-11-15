![CardShopCoopCommunity](https://raw.githubusercontent.com/meepen/CardShopCoop/main/gallery/logo.png)

# CardShopCoopCommunity

[![Discord](https://img.shields.io/badge/Discord-join%20the%20shop-2ec484)](https://discord.gg/eNswvvTYbQ)

**True co-op multiplayer for TCG Card Shop Simulator.** -- Run your shop with other players!

CardShopCoopCommunity lets another player join your shop and play in the same world. The host
owns the save and the shop; the guest loads the host's world into a hidden reserved slot, so their
own save slots are never touched. Join through Steam, or directly over IP / LAN.

**Mod aware** -- Both players need the same mods and content packs. The join handshake compares
the exact plugin list and custom content, and tells you exactly what differs.

**Mod expandable** -- Other mods can add their own synced features through the public
`CardShopCoop.Api`. The optional ExternalModInterop download adds RTCGO Custom TV and Purchase
Overhaul sync.

**Xbox / Game Pass compatible** -- One download runs on both the Steam and Xbox / Game Pass
builds. Cross-play is enabled by default over direct IP / LAN (the Game Pass build has no Steam
networking), but the stores are on different game versions, so a cross-build join can still be
refused when their content differs.

## Features

- **Steam or direct IP** -- Steam friends-list invites, or list your lobby publicly and share its
  numeric lobby id; or host over IP / LAN with an optional password and automatic router port
  forwarding (UPnP / NAT-PMP / PCP).
- **One shared shop** -- Both players can man registers, trade with customers, stock shelves and
  warehouse racks, use the binder / album, grade cards, buy and place furniture, decorate, expand
  the shop, hire and manage staff, buy stock and licences, pay bills, and play the card tables.
- **Live shared world** -- Customers and workers, boxes, cards, furniture and decorations, prices
  and the market, wallet / XP / fame, the clock and shop lights, tournaments, and the end-of-day
  report all stay in sync.
- **Your character is visible** -- The other player sees your real appearance, name tag, held
  items / cards / boxes, crouch, and pack-opening activity. Change your look in the co-op window's
  **Character** tab.
- **Day rollover together** -- The end-of-day report is shared; every player readies up, and the
  host rolls the day once everyone is ready or 30 seconds after the first player readies. Your
  personal pause menu does not pause the shared shop.
- **Join without touching your saves** -- While you are a guest, the host's world lives in a
  hidden reserved slot. Your own save slots are never written, and only the host's save advances.
- **Mod aware** -- Both players must have the same BepInEx plugins and content packs. The
  handshake compares the exact plugin set and custom-content names, names whatever differs, and
  carries the host's mod-written save data with the world. It does not download missing mods.
- **Mod expandable** -- The public API lets mods add synced messages, replicated values and
  host-validated actions. The optional ExternalModInterop bundle adds RTCGO Custom TV playback
  sync and Purchase Overhaul order / licence sync; both players need it for those features.
- **Steam <-> Xbox / Game Pass** -- Cross-play is on by default over direct IP / LAN. Furniture
  that exists on only one build is mapped to a close equivalent or skipped; both players still
  need the same mod set and CardShopCoop version.

## Install

Both players:

1. Install [BepInEx 5.4.23.5 x64](https://github.com/BepInEx/BepInEx/releases)
   (Thunderstore `BepInExPack 5.4.2305`) into the game folder -- most modded installs already
   have it.
2. Install **CardShopCoopCommunity** with your mod manager, or by hand. The core needs all three
   files together in `BepInEx/plugins/CardShopCoop/`:
   - `CardShopCoop.dll`
   - `CardShopCoop.Api.dll` (required)
   - `CardShopCoop.Steam.dll` (Steam hosting / invites; IP / LAN still works without it, but the
     join handshake expects both PCs to load the same plugins)

   The Thunderstore and Nexus zips already use that layout. In the GitHub release zip, move the
   `CardShopCoop` folder into `BepInEx/plugins/`.
3. Both players must run the **same CardShopCoopCommunity version** and the **same mod set** --
   the exact BepInEx plugin list and versions, including content packs. The join handshake names
   whatever differs. If you install the optional ExternalModInterop bundle, install it on **both**
   PCs or neither.

## Playing together

**The host loads into their shop. The guest stays at the Title screen.** Joining replaces the
local world with the host's, so the game only allows it from the main menu.

**Host**

1. Load your save fully into your shop.
2. Open the pause menu and click **Host Co-op**.
3. Pick a transport:
   - **Steam**: click **Host via Steam**, then **Invite friend (Steam overlay)**, or **Copy lobby
     id** and send it to your friend. Turn on **List in public browser** if you want the lobby
     listed; Steam lobbies do not use a password.
   - **IP / LAN**: click **Host via IP / LAN**. Set a password if you want one. **Auto Port
     Forward (UPnP)** is on by default.

**Guest**

1. Stay on the **Title screen** and click **Join Co-op**.
2. Pick the same transport:
   - **Steam**: accept the Steam invite, or paste the host's **Steam lobby id** and click **Join
     via Steam** (or **Connect**).
   - **IP / LAN**: type the host's address -- for example `192.168.1.50`, or
     `192.168.1.50:27886` if the host uses a different port -- and the password, then click
     **Join via IP / LAN**.

If a Steam invite arrives while you are already inside a shop, return to the Title screen (Back to
menu) and ask your friend to invite you again.

**Over the internet (including Game Pass)**

The Game Pass build has no Steam networking at all, so it is IP-only. Leave **Auto Port Forward
(UPnP)** on, or forward UDP **27886** (or the port the host panel reports) on the host's router.
The host can press **Copy public address** and send that to the guest. A free virtual-LAN app such
as Radmin VPN or Hamachi also works -- join the same network and use the virtual address as a LAN
address.

**Steam <-> Game Pass**

The same download runs on both stores. Cross-play is enabled by default in **Advanced Options -> Crossplay
(Steam <-> Xbox Game Pass)**, but the stores are on different game versions right now and their
content can differ, so a cross-build join can still be refused by the content checks. The Game
Pass side can only join over IP / LAN.

## Troubleshooting

See [docs/COOP-CHECKLIST.md](https://github.com/meepen/CardShopCoop/blob/main/docs/COOP-CHECKLIST.md)
for the fixes to the most common join errors. If you need to report a bug, open **Advanced Options
-> Copy Diagnostics**: one paste carries the report, `LogOutput.log` and `Player.log`.

## License

MIT -- see [LICENSE](https://github.com/meepen/CardShopCoop/blob/main/LICENSE).

## Mod Source

This mod is open source. Feel free to contribute at our [GitHub](https://github.com/meepen/CardShopCoop).
Mod authors can start with
[docs/third-party-integration.md](https://github.com/meepen/CardShopCoop/blob/main/docs/third-party-integration.md).

### Original Mod

This mod is based off of [CardShopCoop](https://github.com/DeliriumPulse/CardShopCoop).

## Special Thanks

A huge thank you to our alpha testers **communicated_**, **universetaken**, **lalegge97_**,
**lmonstro**, and **christianbutnot** for spending their time testing 2.0.0 before release
and helping us catch the rough edges early. Your reports and patience made this update far
better.
