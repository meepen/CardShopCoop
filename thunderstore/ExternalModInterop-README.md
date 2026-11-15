# CardShopCoopCommunity ExternalModInterop

Optional bundle of external-mod integrations for
[CardShopCoopCommunity](https://thunderstore.io/c/tcg-card-shop-simulator/p/CardShopCoop/CardShopCoopCommunity/).
It currently ships **RTCGO Custom TV** playback sync and **Purchase Overhaul** order/licence
co-op sync.

- Requires **CardShopCoopCommunity** — declared as a dependency, so the mod manager installs it for you.
- **Both players must install it** for the shared feature (for example TV state or Purchase Overhaul
  orders) to sync. Without it, co-op works exactly as normal and that feature stays local.
- Install it on **both PCs or neither**. The bundled DLLs are loaded BepInEx plugins, so a one-sided
  install counts as a different mod set and the join handshake refuses the connection.
- Built against the public CardShopCoop API. Each integration is inert unless its target mod is installed.

## Install

Use your mod manager, or extract `BepInEx/plugins/` from this package into the game folder. Both
`CardShopCoop.CustomTv.dll` and `CardShopCoop.PurchaseOverhaul.dll` belong in
`BepInEx/plugins/`.

Source and issues: https://github.com/meepen/CardShopCoop
