# Customer-prefab crouch walk â€” checkpoint

This is the checkpoint before adding the next body-sway / hand-motion pass.

## Committed asset

`src/CardShopCoop/Assets/customer-crouch-walk.bundle`

- one humanoid `AnimationClip` at 30 fps
- **40 frames / 1.333 s loop**
- authored directly on the game customer skeleton (`Male_Combined_HPOptimized`)
- walking hips raised to `0.58` so the pose is not the deep idle squat
- shortened stride, knees tracked forward, butt up
- foot roll:
  - landing/early stance: heel down, sole flat
  - late stance: heel begins to rise
  - toe-off: heel up
  - swing: smooth lift and dorsiflexion so the toes clear
- per-frame ground offset is baked into the clip so the lowest foot stays on
  the floor through the gait
- the runtime foot mask includes `LeftFootIK` / `RightFootIK` and explicit foot/toe
  transform paths; without those the standing controller keeps the feet planted

The bundle includes the exported FBX/model because Unity bundles the source asset; the
game should load only the `AnimationClip`. The walk is still **not embedded or wired
into the mod**; `CardShopCoop.csproj` still embeds only the idle fallback bundle.

## Checkpoint

Git tag: `crouch-walk-checkpoint-1`

Use this tag to return to the walk before the body-sway/hand pass.

## Authoring source

`CrouchWalk.py` (Blender 4.5) imports the exact game customer model, builds the
40-frame gait with two-bone leg/arm aim, samples the per-frame minimum mesh height for
floor contact, and exports one humanoid take. It also contains the foot-contact pitch
curve and the smooth swing envelope.

Set the `src` path at the top of the script to the local AssetRipper export of
`Male_Combined_HPOptimized.fbx`, then run it with Blender. It writes
`%TEMP%\CustomerCrouchWalk.fbx`.

## Rebuilding the bundle

1. Unity **6000.0.66f2**.
2. Copy `%TEMP%\CustomerCrouchWalk.fbx` to
   `Assets/CustomerCrouchWalk/CustomerCrouchWalk.fbx`.
3. Copy `BuildCustomerCrouchWalkBundle.cs` to `Assets/Editor/`.
4. Set `CARDSHOP_REPO` and run
   **CardShopCoop > Build Customer Crouch Walk Bundle**:

   ```powershell
   $env:CARDSHOP_REPO = (Resolve-Path .).Path
   & "C:\Program Files\Unity\6000.0.66f2\Editor\Unity.exe" `
     -batchmode -nographics `
     -projectPath "<your Unity project>" `
     -executeMethod BuildCustomerCrouchWalkBundle.Build `
     -logFile "$env:TEMP\customer-crouch-walk-build.log" -quit
   ```

## Body sway / hand pass

The committed bundle now adds pelvis yaw/roll, a small counter-rotation through the spine,
head follow, a lighter arm swing and wrist follow-through. The no-chest-breathing rule stays:
this is the customer's normal motion, not a breathing layer. `crouch-walk-checkpoint-1`
remains the pre-sway checkpoint.

