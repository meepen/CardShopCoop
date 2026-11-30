# Customer-prefab crouch idle clip

Authored directly on the game's `Male_Combined_HPOptimized` customer skeleton and packaged as
`CrouchIdle` inside `src/CardShopCoop/Assets/customer-crouch.bundle`.

## Clip summary

- Humanoid `AnimationClip` (`CrouchIdle`) at 30 fps, **2.0 s / 60-frame native loop** (`isLooping = true`)
- Grounded athletic staggered crouch (pelvis height ~`0.655 m`, smooth forward torso curve ~`39°`,
  max internal ankle dorsiflexion ≤ `29°`)
- Reverse-foot placement: front-left foot 100% flat on `Z = 0` with natural `9°` toe-out;
  back-right foot anchored on `ball_r` with toes flat on the floor and heel lifted `40°`
- Relaxed dropped clavicles, naturally bent elbows, left hand resting on the front thigh and right
  arm relaxed asymmetrically at the side, with anatomically curled fingers
- Subtle organic breathing in the chest/shoulders, phase-offset micro weight shift, and steady
  forward/shelf-height gaze

## Authoring & rebuilding

`IdleCustomerCrouch.py` uses the shared `../crouch_rig.py` harness. See [../README.md](../README.md)
for the Blender export and Unity `BuildCustomerCrouchBundle.Build` steps.
