# Remote-player crouch animation

The networked-player body is a clone of the game's customer prefab, whose Animator is the shared
`Human_AnimCtrl`. That controller has no crouch state. The mod does **not** edit it or the customer
prefab. Instead, `Modules/Presence/PresenceCrouchAnimations.cs` builds a Playables graph per
`CoopAvatar_*`:

- layer 0 is the game's untouched controller and its normal `MoveSpeed`/hold/grab state machines;
- layer 1 is a `Body`+legs crouch overlay with the full `Crouch_Idle_Loop`/`Crouch_Fwd_Loop`
  takes;
- `PresenceCrouchUpperBody` runs after the Animator and blends the customer's spine/chest/neck
  back toward their captured standing rotations, leaving only 5% of the crouch lean. Hips and legs
  keep the full crouch; arms, hands and head are untouched;
- the layer weight is eased in/out over 0.22 s, so standing↔crouching is a real cross-fade rather
  than an instant controller swap.

The upper-body hold/grab/expression layers are not in the crouch mask, so box holds and other
upper-body poses keep working while crouched. Baking the 5% lean into the FBX was tried and
reverted: Unity's humanoid retargeting to the customer avatar broke and imported the take as a
standing pose.

There is no fallback: if the bundle, either clip, a clip's loop setting, or the avatar's controller
is missing, the avatar spawn fails loudly with a clear log error instead of silently playing the
normal animation.

## Source animation

- Pack: Quaternius Universal Animation Library
- URL: https://quaternius.com/packs/universalanimationlibrary.html
- License: CC0 1.0 Universal
- Takes used: `Crouch_Idle_Loop` and `Crouch_Fwd_Loop`
- Rig: normal-proportioned universal humanoid (not the KayKit chibi rig)

The original pack's FBX exports (`Unity/` and `Unreal Engine/`) lose the `Crouch_Fwd_Loop` body
animation on import and show a T-pose. `QuaterniusCrouch.fbx` in this folder was converted from the
pack's `Godot/AnimationLibrary_Godot_Standard.glb` through Blender 4.5 with only the two crouch
actions in NLA tracks; that preserves the humanoid animation on import.

## Rebuilding the bundle

1. Install Unity **6000.0.66f2** (the version both live game builds use).
2. Create a new 3D project.
3. Copy `QuaterniusCrouch.fbx` to `Assets/QuaterniusCrouch/`.
4. Copy `BuildCrouchBundle.cs` to `Assets/Editor/`.
5. Close/reopen the editor so the script compiles.
6. Run it from **CardShopCoop > Build Crouch Bundle**, or in batch mode:

   ```powershell
   $env:CARDSHOP_REPO = (Resolve-Path .).Path
   & "C:\Program Files\Unity\6000.0.66f2\Editor\Unity.exe" `
     -batchmode -quit -nographics `
     -projectPath "<your Unity project>" `
     -executeMethod BuildCrouchBundle.Build `
     -logFile "$env:TEMP\crouch-build.log"
   ```

The script configures the FBX as Humanoid, preserves the two real takes, sets their wrap mode to
Loop, builds `coopcrouch.bundle` for StandaloneWindows64 with LZ4 compression, and copies it to
`src/CardShopCoop/Assets/coopcrouch.bundle`. It deliberately does **not** assign
`importer.clipAnimations` or rename the clips: doing that replaced the FBX takes with Unity's
default standing pose. The plugin embeds the bundle as
`CardShopCoop.Assets.coopcrouch.bundle` and finds the takes by their `Crouch_Idle_Loop` /
`Crouch_Fwd_Loop` suffix.

## Runtime notes

- The clips are humanoid and retarget to both `Male_Combined_HPAvatar` and
  `Female_Combined_HPAvatar`.
- `PresenceStateMessage` carries a `Crouching` flag on the existing 15 Hz state stream. This is a
  patch-level message change; both peers must run the same build.
