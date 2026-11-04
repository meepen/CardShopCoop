# Customer-prefab crouch idle clip

This is the **static-pose-turned-idle** clip authored directly on the game's customer skeleton.
It is not a Quaternius retarget and it does not use the old runtime pose/dampener path.

## Committed asset

`src/CardShopCoop/Assets/customer-crouch-idle.bundle`

- one humanoid `AnimationClip` (`Scene`) at 30 fps
- **2.0 s loop** (`WrapMode.Loop`)
- clip authored for the customer prefab's own skeleton/Avatar
- feet planted; heels raised; hands hang at the sides with palms toward the thighs
- hips shift/bob, arms sway, head turns/nods; **no chest breathing**
- the model's right hand (viewer-left) vertical motion is intentionally reduced

The bundle also contains the exported FBX/model because Unity bundles the source asset, but the
game should load only the `AnimationClip`. The model mesh in the bundle is not the thing to render;
the customer prefab already provides its own mesh and skeleton.

The asset is deliberately **not embedded or wired into the mod yet**. `CardShopCoop.csproj` still
embeds only `Assets/coopcrouch.bundle` (the earlier Quaternius fallback). When this clip is wired in,
add it as a second `EmbeddedResource` under `src/CardShopCoop/Assets/` and load it from the presence
module.

## Authoring source

`IdleCustomerCrouch.py` (Blender 4.5) imports the exact game customer model
`Male_Combined_HPOptimized.fbx`, builds the crouch pose and 60-frame idle loop with two-bone aim/IK,
and exports a single humanoid take. It preserves the game model's own bone lengths and attachment
points rather than retargeting a third-party rig.

Set the `src` path at the top of the script to the local AssetRipper export of the installed game's
`Male_Combined_HPOptimized.fbx`, then run:

```powershell
& "C:\Program Files\Blender Foundation\Blender 4.5\blender.exe" `
  --background --python tools\crouch-animation\customer-idle\IdleCustomerCrouch.py
```

It writes `%TEMP%\CustomerCrouchIdle.fbx` and a `.blend` file.

## Rebuilding the bundle

1. Use Unity **6000.0.66f2**.
2. Copy `%TEMP%\CustomerCrouchIdle.fbx` to
   `Assets/CustomerCrouch/CustomerCrouch.fbx` in a Unity project.
3. Copy `BuildCustomerCrouchBundle.cs` to `Assets/Editor/`.
4. Run **CardShopCoop > Build Customer Crouch Idle Bundle**, or batch mode:

   ```powershell
   $env:CARDSHOP_REPO = (Resolve-Path .).Path
   & "C:\Program Files\Unity\6000.0.66f2\Editor\Unity.exe" `
     -batchmode -nographics `
     -projectPath "<your Unity project>" `
     -executeMethod BuildCustomerCrouchBundle.Build `
     -logFile "$env:TEMP\customer-crouch-idle-build.log" -quit
   ```

The script configures the FBX as Human, keeps the real take, sets it to `Loop`, builds the bundle
with LZ4 compression and copies it to `src/CardShopCoop/Assets/customer-crouch-idle.bundle`.

## Future loader shape

Load the embedded bytes with `AssetBundle.LoadFromMemory`, call
`LoadAllAssets<AnimationClip>()`, and select the single non-preview clip. Validate
`clip.isHumanMotion` and `clip.wrapMode == Loop`; this clip is baked so there is no fallback standing
pose. The customer prefab's own `Animator`/Avatar supplies the proportions.
