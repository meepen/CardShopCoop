using System;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace CardShopCoop.Modules.Presence
{
    /// <summary>
    /// Loads the customer-prefab crouch clips and blends them over one networked-player avatar,
    /// and also drives reverse standing walk when moving backward.
    ///
    /// <para>The game's customer animator (<c>Human_AnimCtrl</c>) is a shared asset used by every
    /// customer, worker and any other mod that clones a customer body. It has no crouch state and
    /// only plays its standing walk forward. Instead of editing it, each avatar clone gets a
    /// Playables graph:</para>
    /// <list type="bullet">
    /// <item>Layer 0: the game's untouched controller (<c>Idle</c>, forward <c>Walk</c>,
    /// <c>IsHoldingBox</c>, <c>GrabItem</c>, expressions).</item>
    /// <item>Layer 1: the game's own <c>HumanWalk</c> clip played in reverse (<c>-0.85x</c>) when
    /// standing and walking backward.</item>
    /// <item>Layer 2: the crouch overlay (<c>CrouchIdle</c> ↔ <c>CrouchWalk</c>, reversing
    /// <c>CrouchWalk</c> when moving backward).</item>
    /// </list>
    ///
    /// <para>Both crouch clips (<c>CrouchIdle</c>, 2.0 s, and <c>CrouchWalk</c>, 1.2 s) are
    /// authored on the customer prefab's skeleton, baked with native Mechanim looping, and packaged
    /// in one clip-only AssetBundle. Empty-handed layers drive the full body; holding a box swaps
    /// them to an arms-free mask so layer 0's <c>IsHoldingBox</c> arm pose stays intact.</para>
    /// </summary>
    internal static class PresenceCrouchAnimations
    {
        private const string BundleResourceName =
            "CardShopCoop.Assets.customer-crouch.bundle";
        private const string IdleClipName = "CrouchIdle";
        private const string WalkClipName = "CrouchWalk";
        private const string StandingWalkClipName = "HumanWalk";
        private const double StandingWalkSpeed = 0.85;
        private const float BlendSeconds = 0.2f;

        private static readonly HumanBodyBones[] FootBones =
        {
            HumanBodyBones.LeftFoot,
            HumanBodyBones.LeftToes,
            HumanBodyBones.RightFoot,
            HumanBodyBones.RightToes,
        };

        private static AnimationClip _crouchIdle;
        private static AnimationClip _crouchWalk;

        /// <summary>Per-avatar Playables graph. Layer 0 is the game's original controller, layer 1
        /// reverses <c>HumanWalk</c> when backing up standing, and layer 2 blends the crouch clips.
        /// Both overlay layers swap between a full-body mask (empty-handed) and an arms-free mask
        /// (holding a box) so box holds stay intact.</summary>
        internal sealed class CrouchVisual : IDisposable
        {
            public PlayableGraph Graph;
            public AnimationLayerMixerPlayable Mixer;
            public AnimatorControllerPlayable Controller;
            public AnimationMixerPlayable CrouchMixer;
            public AnimationClipPlayable WalkPlayable;
            public AvatarMask FullBodyMask;
            public AvatarMask LowerBodyMask;
            public uint CrouchLayerIndex;
            public bool HasReverseStandingWalk;

            private float _crouchWeight;
            private float _reverseWalkWeight;
            private double _walkDirection = 1.0;
            private bool _target;
            private bool _holdingBox;

            public void SetCrouching(bool crouching)
            {
                _target = crouching;
            }

            public void SetHoldingBox(bool holdingBox)
            {
                if (_holdingBox == holdingBox)
                {
                    return;
                }

                _holdingBox = holdingBox;
                if (Graph.IsValid())
                {
                    var mask = holdingBox ? LowerBodyMask : FullBodyMask;
                    if (HasReverseStandingWalk)
                    {
                        Mixer.SetLayerMaskFromAvatarMask(1u, mask);
                    }
                    Mixer.SetLayerMaskFromAvatarMask(CrouchLayerIndex, mask);
                }
            }

            public void SetFloat(int hash, float value)
            {
                Controller.SetFloat(hash, value);
            }

            public void SetBool(int hash, bool value)
            {
                Controller.SetBool(hash, value);
            }

            public void SetTrigger(string name)
            {
                Controller.SetTrigger(name);
            }

            public void Tick(float deltaTime, float speed, bool movingBackward)
            {
                var crouchTarget = _target ? 1f : 0f;
                _crouchWeight = Mathf.MoveTowards(_crouchWeight, crouchTarget, deltaTime / BlendSeconds);
                Mixer.SetInputWeight((int)CrouchLayerIndex, Mathf.SmoothStep(0f, 1f, _crouchWeight));

                var walk = Mathf.Clamp01(speed);
                CrouchMixer.SetInputWeight(0, 1f - walk);
                CrouchMixer.SetInputWeight(1, walk);

                var dir = movingBackward ? -1.0 : 1.0;
                if (dir != _walkDirection)
                {
                    WalkPlayable.SetSpeed(dir);
                    _walkDirection = dir;
                }

                if (HasReverseStandingWalk)
                {
                    var reverseTarget = (!_target && movingBackward) ? walk : 0f;
                    _reverseWalkWeight = Mathf.MoveTowards(
                        _reverseWalkWeight, reverseTarget, deltaTime / BlendSeconds);
                    Mixer.SetInputWeight(1, Mathf.SmoothStep(0f, 1f, _reverseWalkWeight));
                }
            }

            public void Dispose()
            {
                if (Graph.IsValid())
                {
                    Graph.Destroy();
                }

                if (FullBodyMask != null)
                {
                    UnityEngine.Object.Destroy(FullBodyMask);
                    FullBodyMask = null;
                }

                if (LowerBodyMask != null)
                {
                    UnityEngine.Object.Destroy(LowerBodyMask);
                    LowerBodyMask = null;
                }
            }
        }

        /// <summary>Builds the blend graph. This is a required asset path: a missing bundle,
        /// missing clip, missing controller, or a graph that cannot be created throws rather than
        /// silently leaving the avatar on its normal animation.</summary>
        internal static CrouchVisual CreateGraph(Animator animator, string who)
        {
            if (animator == null)
            {
                throw new InvalidOperationException(
                    "crouch animation: cannot attach to a null Animator.");
            }

            var original = animator.runtimeAnimatorController;
            if (original == null)
            {
                throw new InvalidOperationException(
                    "crouch animation: avatar has no runtime AnimatorController.");
            }

            EnsureLoaded();

            var standingWalkClip = FindStandingWalkClip(original);
            var hasReverseWalk = standingWalkClip != null;
            var crouchLayerIndex = hasReverseWalk ? 2 : 1;

            var graph = PlayableGraph.Create("CoopCrouch_" + who);
            var output = AnimationPlayableOutput.Create(graph, "CoopCrouch", animator);
            var mixer = AnimationLayerMixerPlayable.Create(graph, crouchLayerIndex + 1);
            var controller = AnimatorControllerPlayable.Create(graph, original);
            graph.Connect(controller, 0, mixer, 0);
            mixer.SetInputWeight(0, 1f);

            var fullBodyMask = BuildMask(animator, includeArms: true);
            var lowerBodyMask = BuildMask(animator, includeArms: false);

            if (hasReverseWalk)
            {
                var reverseWalk = AnimationClipPlayable.Create(graph, standingWalkClip);
                reverseWalk.SetSpeed(-StandingWalkSpeed);
                reverseWalk.Play();
                graph.Connect(reverseWalk, 0, mixer, 1);
                mixer.SetLayerAdditive(1, false);
                mixer.SetLayerMaskFromAvatarMask(1u, fullBodyMask);
                mixer.SetInputWeight(1, 0f);
            }

            var crouchMixer = AnimationMixerPlayable.Create(graph, 2);
            var idle = AnimationClipPlayable.Create(graph, _crouchIdle);
            var walk = AnimationClipPlayable.Create(graph, _crouchWalk);
            idle.SetApplyFootIK(false);
            walk.SetApplyFootIK(false);
            idle.SetSpeed(1.0);
            walk.SetSpeed(1.0);
            // New clip playables start paused. Play them explicitly; graph.Play() alone only
            // starts the graph, and a paused clip would hold its first frame forever.
            idle.Play();
            walk.Play();
            graph.Connect(idle, 0, crouchMixer, 0);
            graph.Connect(walk, 0, crouchMixer, 1);
            // The base controller and every mixer also need their own play state; starting only
            // the graph leaves paused child playables at time zero.
            controller.Play("Base Layer.Idle", 0, 0f);
            crouchMixer.Play();
            mixer.Play();
            crouchMixer.SetInputWeight(0, 1f);
            crouchMixer.SetInputWeight(1, 0f);
            graph.Connect(crouchMixer, 0, mixer, crouchLayerIndex);
            mixer.SetLayerAdditive((uint)crouchLayerIndex, false);
            mixer.SetLayerMaskFromAvatarMask((uint)crouchLayerIndex, fullBodyMask);
            mixer.SetInputWeight(crouchLayerIndex, 0f);

            // The graph is the sole pose source. Leaving the Animator's own controller assigned
            // would let it evaluate a second, independent state machine over the graph.
            animator.runtimeAnimatorController = null;
            animator.speed = 1f;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            output.SetSourcePlayable(mixer);
            graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
            graph.Play();

            return new CrouchVisual
            {
                Graph = graph,
                Mixer = mixer,
                Controller = controller,
                CrouchMixer = crouchMixer,
                WalkPlayable = walk,
                FullBodyMask = fullBodyMask,
                LowerBodyMask = lowerBodyMask,
                CrouchLayerIndex = (uint)crouchLayerIndex,
                HasReverseStandingWalk = hasReverseWalk,
            };
        }

        private static AnimationClip FindStandingWalkClip(RuntimeAnimatorController controller)
        {
            var clips = controller.animationClips;
            if (clips == null)
            {
                return null;
            }

            for (var i = 0; i < clips.Length; i++)
            {
                var clip = clips[i];
                if (clip != null
                    && string.Equals(clip.name, StandingWalkClipName, StringComparison.Ordinal)
                    && clip.isLooping)
                {
                    return clip;
                }
            }

            return null;
        }

        private static AvatarMask BuildMask(Animator animator, bool includeArms)
        {
            var mask = new AvatarMask();
            for (var i = 0; i < (int)AvatarMaskBodyPart.LastBodyPart; i++)
            {
                mask.SetHumanoidBodyPartActive((AvatarMaskBodyPart)i, false);
            }

            // Root is the humanoid hip bone. The Body part alone covers the chest and spine,
            // not the hips, so without Root the legs bend but the character stays at standing
            // height.
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Root, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Body, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Head, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftLeg, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightLeg, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftFootIK, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightFootIK, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftArm, includeArms);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightArm, includeArms);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftFingers, includeArms);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightFingers, includeArms);

            // Only add the four explicit foot/toe bones (non-recursively) so the authored ankle
            // roll is never pinned by the base controller and upper-body bones are never pulled in.
            for (var i = 0; i < FootBones.Length; i++)
            {
                var bone = animator.GetBoneTransform(FootBones[i]);
                if (bone != null)
                {
                    mask.AddTransformPath(bone, false);
                }
            }

            return mask;
        }

        private static void EnsureLoaded()
        {
            if (_crouchIdle != null && _crouchWalk != null)
            {
                return;
            }

            byte[] bytes;
            using (var stream = typeof(PresenceCrouchAnimations).Assembly
                .GetManifestResourceStream(BundleResourceName))
            {
                if (stream == null)
                {
                    throw new InvalidOperationException(
                        "crouch animation: missing embedded resource " + BundleResourceName);
                }

                bytes = new byte[stream.Length];
                var read = 0;
                while (read < bytes.Length)
                {
                    var count = stream.Read(bytes, read, bytes.Length - read);
                    if (count <= 0)
                    {
                        break;
                    }
                    read += count;
                }
            }

            // LZ4 (ChunkBasedCompression) or uncompressed; LoadFromMemory rejects LZMA.
            var bundle = AssetBundle.LoadFromMemory(bytes);
            if (bundle == null)
            {
                throw new InvalidOperationException(
                    "crouch animation: AssetBundle.LoadFromMemory returned null.");
            }

            try
            {
                var idle = LoadAndValidateClip(bundle, IdleClipName);
                var walk = LoadAndValidateClip(bundle, WalkClipName);
                _crouchIdle = idle;
                _crouchWalk = walk;
            }
            finally
            {
                // Keep the loaded AnimationClips alive while freeing the bundle container memory.
                bundle.Unload(false);
            }

            CoopPlugin.Log.LogInfo("crouch animation bundle loaded: idle="
                + _crouchIdle.length.ToString("F2") + "s walk="
                + _crouchWalk.length.ToString("F2") + "s humanoid=True/True looping=True/True");
        }

        private static AnimationClip LoadAndValidateClip(AssetBundle bundle, string clipName)
        {
            var clip = bundle.LoadAsset<AnimationClip>(clipName);
            if (clip == null)
            {
                throw new InvalidOperationException(
                    "crouch animation: bundle is missing AnimationClip '" + clipName + "'");
            }
            if (!clip.isHumanMotion)
            {
                throw new InvalidOperationException(
                    "crouch animation: clip '" + clipName + "' is not humanoid");
            }
            if (!clip.isLooping)
            {
                throw new InvalidOperationException(
                    "crouch animation: clip '" + clipName + "' must have loopTime enabled");
            }
            return clip;
        }
    }
}
