# Customer-prefab crouch walk clip

Authored directly on the game's `Male_Combined_HPOptimized` customer skeleton and packaged as
`CrouchWalk` inside `src/CardShopCoop/Assets/customer-crouch.bundle`.

## Clip summary

- Humanoid `AnimationClip` (`CrouchWalk`) at 30 fps, **1.20 s / 36-frame native loop** (`isLooping = true`)
- Relaxed shop-floor crouch walk at pelvis height `0.665 m` (`±0.016 m` gentle gait bob), matching
  the idle silhouette, forward torso lean, and hand height for seamless idle↔walk blending
- Casual `0.42 m` stride (`ball Y = -0.28` front contact to `+0.14` back push-off) with a `58%`
  double-support stance phase and constant ground velocity
- Anatomically-constrained reverse-foot solver with `ball_l`/`ball_r` toe-hinge articulation
  keeping internal ankle dorsiflexion ≤ `29°` across every stance and swing frame: soft contact,
  flat mid-stance rolling naturally into ball-pivoted heel lift with toes flat on `Z = 0`, and
  shin-relative swing ankle hang with automatic toe-tip floor clearance
- World-space pelvic lateral weight shift over the stance foot, gentle pelvic yaw, subtle spine
  counter-rotation, stabilized head gaze, and low-hanging relaxed arms with soft balance sway

## Authoring & rebuilding

`CrouchWalk.py` uses the shared `../crouch_rig.py` harness. See [../README.md](../README.md)
for the Blender export and Unity `BuildCustomerCrouchBundle.Build` steps.
