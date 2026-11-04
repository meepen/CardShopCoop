using System;
using System.IO;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace CardShopCoop.Modules.Presence
{
    /// <summary>
    /// Loads the customer-prefab crouch clips and blends them over one networked-player avatar.
    ///
    /// <para>The game's customer animator (<c>Human_AnimCtrl</c>) is a shared asset used by every
    /// customer, worker and any other mod that clones a customer body. It has no crouch state.
    /// Instead of editing it or swapping in a modified controller, each avatar clone gets a
    /// Playables graph: layer 0 is the game's untouched controller, and layer 1 is a
    /// `Root`+`Body`+arms+legs crouch overlay whose weight lerps in and out.</para>
    ///
    /// <para>The two clips are authored on the customer prefab's own skeleton and proportions:
    /// a 2.0 s crouch idle and a 1.333 s crouch walk. They contain the body sway, arm swing,
    /// ankle roll and foot lift directly; there is no runtime torso dampener. Foot and toe bones
    /// are added to the mask explicitly so the base controller cannot pin the feet.</para>
    /// </summary>
    internal static class PresenceCrouchAnimations
    {
        private const string IdleResourceName =
            "CardShopCoop.Assets.customer-crouch-idle.bundle";
        private const string WalkResourceName =
            "CardShopCoop.Assets.customer-crouch-walk.bundle";
        private const float BlendSeconds = 0.22f;
        private const float WalkBlendSeconds = 0.18f;
        private const float WalkBlendStart = 0.1f;
        private const float WalkBlendEnd = 0.7f;

        private static AssetBundle _idleBundle;
        private static AssetBundle _walkBundle;
        private static AnimationClip _crouchIdle;
        private static AnimationClip _crouchWalk;

        /// <summary>Per-avatar Playables graph. The controller playable is the game's original
        /// controller; the crouch layer is masked to the hips, body, arms, head, fingers and legs.
        /// The layer weight is eased, so standing↔crouching never snaps.</summary>
        internal sealed class CrouchVisual : IDisposable
        {
            public PlayableGraph Graph;
            public AnimationLayerMixerPlayable Mixer;
            public AnimatorControllerPlayable Controller;
            public AnimationMixerPlayable CrouchMixer;
            public AvatarMask Mask;

            private float _weight;
            private float _walkWeight;
            private bool _target;

            public float Weight => _weight;

            public void SetCrouching(bool crouching)
            {
                _target = crouching;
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

            public void Tick(float deltaTime, float speed)
            {
                var target = _target ? 1f : 0f;
                _weight = Mathf.MoveTowards(_weight, target, deltaTime / BlendSeconds);
                Mixer.SetInputWeight(1, Mathf.SmoothStep(0f, 1f, _weight));

                var walkTarget = Mathf.Clamp01((speed - WalkBlendStart)
                    / (WalkBlendEnd - WalkBlendStart));
                _walkWeight = Mathf.MoveTowards(_walkWeight, walkTarget,
                    deltaTime / WalkBlendSeconds);
                var walk = Mathf.SmoothStep(0f, 1f, _walkWeight);
                CrouchMixer.SetInputWeight(0, 1f - walk);
                CrouchMixer.SetInputWeight(1, walk);
            }

            public void Dispose()
            {
                if (Graph.IsValid())
                {
                    Graph.Destroy();
                }

                if (Mask != null)
                {
                    UnityEngine.Object.Destroy(Mask);
                }

                Mask = null;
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

            var graph = PlayableGraph.Create("CoopCrouch_" + who);
            var output = AnimationPlayableOutput.Create(graph, "CoopCrouch", animator);
            var mixer = AnimationLayerMixerPlayable.Create(graph, 2);
            var controller = AnimatorControllerPlayable.Create(graph, original);
            graph.Connect(controller, 0, mixer, 0);
            mixer.SetInputWeight(0, 1f);
            mixer.SetLayerAdditive(1, false);

            var crouchMixer = AnimationMixerPlayable.Create(graph, 2);
            var idle = AnimationClipPlayable.Create(graph, _crouchIdle);
            var walk = AnimationClipPlayable.Create(graph, _crouchWalk);
            idle.SetSpeed(1.0);
            walk.SetSpeed(1.0);
            graph.Connect(idle, 0, crouchMixer, 0);
            graph.Connect(walk, 0, crouchMixer, 1);
            crouchMixer.SetInputWeight(0, 1f);
            crouchMixer.SetInputWeight(1, 0f);
            graph.Connect(crouchMixer, 0, mixer, 1);
            mixer.SetInputWeight(1, 0f);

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
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftArm, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightArm, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftFingers, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightFingers, true);
            // The humanoid leg mask does not always carry the foot/toe transforms on every
            // avatar; add them explicitly so the authored ankle roll is not pinned by the base
            // controller.
            for (var part = HumanBodyBones.LeftFoot; part <= HumanBodyBones.LeftToes; part++)
            {
                AddBone(mask, animator, part);
            }
            for (var part = HumanBodyBones.RightFoot; part <= HumanBodyBones.RightToes; part++)
            {
                AddBone(mask, animator, part);
            }
            mixer.SetLayerMaskFromAvatarMask(1u, mask);

            // The graph is the sole pose source. Leaving the Animator's own controller assigned
            // would let it evaluate a second, independent state machine over the graph.
            animator.runtimeAnimatorController = null;

            output.SetSourcePlayable(mixer);
            graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
            graph.Play();

            return new CrouchVisual
            {
                Graph = graph,
                Mixer = mixer,
                Controller = controller,
                CrouchMixer = crouchMixer,
                Mask = mask,
            };
        }

        private static void AddBone(AvatarMask mask, Animator animator, HumanBodyBones part)
        {
            var bone = animator.GetBoneTransform(part);
            if (bone != null)
            {
                mask.AddTransformPath(bone, true);
            }
        }

        private static void EnsureLoaded()
        {
            if (_crouchIdle != null && _crouchWalk != null)
            {
                return;
            }

            _crouchIdle = LoadClip(IdleResourceName, "idle");
            _crouchWalk = LoadClip(WalkResourceName, "walk");

            CoopPlugin.Log.LogInfo("crouch animation bundles loaded: idle="
                + _crouchIdle.length.ToString("F2") + "s walk="
                + _crouchWalk.length.ToString("F2") + "s humanoid=True/True loop=True/True");
        }

        private static AnimationClip LoadClip(string resourceName, string label)
        {
            byte[] bytes;
            using (var stream = typeof(PresenceCrouchAnimations).Assembly
                .GetManifestResourceStream(resourceName))
            {
                if (stream == null)
                {
                    throw new InvalidOperationException(
                        "crouch animation: missing embedded resource " + resourceName);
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
                    "crouch animation: AssetBundle.LoadFromMemory returned null for " + label);
            }
            if (label == "idle")
            {
                _idleBundle = bundle;
            }
            else
            {
                _walkBundle = bundle;
            }

            var clips = bundle.LoadAllAssets<AnimationClip>();
            for (var i = 0; i < clips.Length; i++)
            {
                var clip = clips[i];
                if (clip == null
                    || clip.name.StartsWith("__preview__", StringComparison.Ordinal))
                {
                    continue;
                }


                if (!clip.isHumanMotion)
                {
                    throw new InvalidOperationException(
                        "crouch animation: " + label + " clip is not humanoid");
                }
                if (clip.wrapMode != WrapMode.Loop)
                {
                    throw new InvalidOperationException(
                        "crouch animation: " + label + " clip must be Loop");
                }
                return clip;
            }

            throw new InvalidOperationException(
                "crouch animation: " + label + " bundle has no AnimationClip");
        }
    }
}
