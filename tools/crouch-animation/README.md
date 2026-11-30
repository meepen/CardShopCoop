# Remote-player crouch animations

Networked player avatars clone the game's customer prefab, whose shared `Human_AnimCtrl` has no
crouch state. Instead of editing shared game assets,
`src/CardShopCoop/Modules/Presence/PresenceCrouchAnimations.cs` attaches a per-avatar Playables
graph:

- **Layer 0**: the game's untouched `Human_AnimCtrl` (`MoveSpeed`, `IsHoldingBox`, `GrabItem`).
- **Layer 1**: a crouch overlay (`CrouchIdle` ↔ `CrouchWalk`, driven directly by smoothed
  `AnimSpeed`) eased over `0.2 s` for standing↔crouching.
- **Dual mask**: empty-handed crouching drives the full body including relaxed crouch arms;
  carrying a box swaps layer 1 to an arms-free mask so layer 0's `IsHoldingBox` pose keeps holding
  the box cleanly.

## Committed asset

`src/CardShopCoop/Assets/customer-crouch.bundle` (~38 KB, LZ4 clip-only AssetBundle):

- `CrouchIdle`: 2.0 s / 60-frame humanoid loop (`isLooping = true`), 30 fps — see [customer-idle/README.md](customer-idle/README.md)
- `CrouchWalk`: 1.2 s / 36-frame humanoid loop (`isLooping = true`), 30 fps — see [customer-walk/README.md](customer-walk/README.md)

The bundle contains **only** the two `AnimationClip` assets (no meshes, materials, or avatars). It
is embedded in `CardShopCoop.csproj` as `CardShopCoop.Assets.customer-crouch.bundle` and loaded
once by `PresenceCrouchAnimations` (which calls `bundle.Unload(false)` immediately after loading
both clips). Both clips retarget cleanly to `Male_Combined_HPAvatar` and `Female_Combined_HPAvatar`.

## Layout

- `crouch_rig.py` — shared Blender 4.5 rig/IK/hand/finger/FBX export helper
- `customer-idle/IdleCustomerCrouch.py` — authors `CustomerCrouchIdle.fbx`
- `customer-walk/CrouchWalk.py` — authors `CustomerCrouchWalk.fbx`
- `BuildCustomerCrouchBundle.cs` — Unity 6000.0.66f2 Editor script that imports both FBX files as
  Humanoid with `loopTime = true`, extracts standalone `.anim` clips, and builds
  `src/CardShopCoop/Assets/customer-crouch.bundle`

## Rebuilding from source

1. Export `CustomerCrouchIdle.fbx` and `CustomerCrouchWalk.fbx` with Blender 4.5 (set
   `CARDSHOP_CUSTOMER_FBX` to `Male_Combined_HPOptimized.fbx`):

   ```powershell
   $env:CARDSHOP_CUSTOMER_FBX = "<path to Male_Combined_HPOptimized.fbx>"
   & "C:\Program Files\Blender Foundation\Blender 4.5\blender.exe" `
     --background --python tools\crouch-animation\customer-idle\IdleCustomerCrouch.py
   & "C:\Program Files\Blender Foundation\Blender 4.5\blender.exe" `
     --background --python tools\crouch-animation\customer-walk\CrouchWalk.py
   ```

2. In a Unity **6000.0.66f2** project, copy:
   - `%TEMP%\CustomerCrouchIdle.fbx` → `Assets/CustomerCrouch/CustomerCrouch.fbx`
   - `%TEMP%\CustomerCrouchWalk.fbx` → `Assets/CustomerCrouchWalk/CustomerCrouchWalk.fbx`
   - `tools\crouch-animation\BuildCustomerCrouchBundle.cs` → `Assets/Editor/BuildCustomerCrouchBundle.cs`

3. Run **CardShopCoop > Build Customer Crouch Bundle**, or in batch mode:

   ```powershell
   $env:CARDSHOP_REPO = (Resolve-Path .).Path
   & "C:\Program Files\Unity\6000.0.66f2\Editor\Unity.exe" `
     -batchmode -nographics `
     -projectPath "<your Unity project>" `
     -executeMethod BuildCustomerCrouchBundle.Build `
     -logFile "$env:TEMP\customer-crouch-build.log" -quit
   ```
