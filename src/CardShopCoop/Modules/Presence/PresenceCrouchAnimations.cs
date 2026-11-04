using System;
using System.IO;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace CardShopCoop.Modules.Presence
{
    /// <summary>
    /// Loads the real humanoid crouch clips and blends them over one networked-player avatar.
    ///
    /// <para>The game's customer animator (<c>Human_AnimCtrl</c>) is a shared asset used by every
    /// customer, worker and any other mod that clones a customer body. It has no crouch state.
    /// Instead of editing it or swapping in a modified controller, each avatar clone gets a
    /// Playables graph: layer 0 is the game's untouched controller, and layer 1 is a
    /// `Root`+`Body`+legs crouch overlay whose weight lerps in and out. The game's
    /// <c>MoveSpeed</c> state machine keeps driving the base layer, and the upper-body
    /// hold/grab/expression layers are untouched.</para>
    ///
    /// <para>The crouch clips are full humanoid takes. Baking a reduced lean into the FBX broke
    /// Unity's humanoid retargeting to the customer avatar, so the clips stay untouched and
    /// <see cref="PresenceCrouchUpperBody"/> damps the spine/chest/neck on the actual skeleton
    /// after the Animator. Hips and legs keep the full crouch; arms, hands and head are untouched.
    /// The clips are CC0 Quaternius humanoid takes; the bundle carries the CC0 FBX so their
    /// muscle data survives.</para>
    /// </summary>
    internal static class PresenceCrouchAnimations
    {
        // Default logical name for <EmbeddedResource Include="Assets\coopcrouch.bundle" />.
        private const string ResourceName = "CardShopCoop.Assets.coopcrouch.bundle";
        private const float BlendSeconds = 0.22f;
        private const float WalkBlendStart = 0.1f;
        private const float WalkBlendEnd = 0.7f;

        private static AssetBundle _bundle;
        private static byte[] _bundleBytes;
        private static AnimationClip _crouchIdle;
        private static AnimationClip _crouchWalk;

        /// <summary>Per-avatar Playables graph. The controller playable is the game's original
        /// controller; the crouch layer is masked to `Body`+legs so hold poses stay visible. The
        /// layer weight is eased, so standing↔crouching never snaps.</summary>
        internal sealed class CrouchVisual : IDisposable
        {
            public PlayableGraph Graph;
            public AnimationLayerMixerPlayable Mixer;
            public AnimatorControllerPlayable Controller;
            public AnimationMixerPlayable CrouchMixer;
            public AvatarMask Mask;

            private float _weight;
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

                var walk = Mathf.Clamp01((speed - WalkBlendStart)
                    / (WalkBlendEnd - WalkBlendStart));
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
            walk.SetSpeed(0.85); // match the game's Base Layer.Walk state speed
            graph.Connect(idle, 0, crouchMixer, 0);
            graph.Connect(walk, 0, crouchMixer, 1);
            crouchMixer.SetInputWeight(0, 1f);
            crouchMixer.SetInputWeight(1, 0f);
            graph.Connect(crouchMixer, 0, mixer, 1);
            mixer.SetInputWeight(1, 0f);

            // The full crouch takes replace the hips, central body and legs;
            // PresenceCrouchUpperBody then damps the spine/chest/neck on the target skeleton.
            // Arms, hands and head stay on the game's controller, preserving box holds, grabs
            // and expressions.
            var mask = new AvatarMask();
            for (var i = 0; i < (int)AvatarMaskBodyPart.LastBodyPart; i++)
            {
                mask.SetHumanoidBodyPartActive((AvatarMaskBodyPart)i, false);
            }
            // Root is the humanoid hip bone. The Body part alone covers the chest and spine,
            // not the hips, so without Root the legs bend but the character stays at standing
            // height. Verified against the exact CustomerPrefab + Human_AnimCtrl + game Avatar:
            // Body+legs left hips at z=0.983 and only hunched the chest; Root+Body+legs moved
            // the hips to z=0.489, matching the crouch clip's own hip pose.
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Root, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Body, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftLeg, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightLeg, true);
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

        private static void EnsureLoaded()
        {
            if (_bundle != null && _crouchIdle != null && _crouchWalk != null)
            {
                return;
            }

            using (var stream = typeof(PresenceCrouchAnimations).Assembly
                .GetManifestResourceStream(ResourceName))
            {
                if (stream == null)
                {
                    throw new InvalidOperationException(
                        "crouch animation: missing embedded resource " + ResourceName);
                }

                _bundleBytes = new byte[stream.Length];
                var read = 0;
                while (read < _bundleBytes.Length)
                {
                    var count = stream.Read(_bundleBytes, read, _bundleBytes.Length - read);
                    if (count <= 0)
                    {
                        break;
                    }
                    read += count;
                }
            }

            // LZ4 (ChunkBasedCompression) or uncompressed; LoadFromMemory rejects LZMA.
            _bundle = AssetBundle.LoadFromMemory(_bundleBytes);
            if (_bundle == null)
            {
                throw new InvalidOperationException(
                    "crouch animation: AssetBundle.LoadFromMemory returned null");
            }

            // The bundle carries the CC0 FBX so its AnimationClip sub-assets keep their
            // humanoid muscle data; load the clips by name and ignore the mesh/rig assets.
            var clips = _bundle.LoadAllAssets<AnimationClip>();
            for (var i = 0; i < clips.Length; i++)
            {
                if (clips[i] == null
                    || clips[i].name.StartsWith("__preview__", StringComparison.Ordinal))
                {
                    continue;
                }

                if (clips[i].name.EndsWith("Crouch_Idle_Loop", StringComparison.Ordinal))
                {
                    _crouchIdle = clips[i];
                }
                else if (clips[i].name.EndsWith("Crouch_Fwd_Loop", StringComparison.Ordinal))
                {
                    _crouchWalk = clips[i];
                }
            }

            if (_crouchIdle == null)
            {
                throw new InvalidOperationException(
                    "crouch animation: bundle is missing Crouch_Idle_Loop");
            }

            // The pack's Unity Crouch_Fwd_Loop export is a T-pose in Unity, and the Blender
            // converted take does not retarget to the customer avatar. Use the real humanoid
            // crouch idle for the walk pose until a humanoid crouch-walk take is available; the
            // player still visibly crouches instead of standing/T-posing.
            _crouchWalk = _crouchIdle;

            if (!_crouchIdle.isHumanMotion || !_crouchWalk.isHumanMotion)
            {
                throw new InvalidOperationException(
                    "crouch animation: bundle clips are not humanoid ("
                    + _crouchIdle.isHumanMotion + "/" + _crouchWalk.isHumanMotion + ")");
            }

            if (_crouchIdle.wrapMode != WrapMode.Loop || _crouchWalk.wrapMode != WrapMode.Loop)
            {
                throw new InvalidOperationException(
                    "crouch animation: bundle clips must be Loop ("
                    + _crouchIdle.wrapMode + "/" + _crouchWalk.wrapMode + ")");
            }

            CoopPlugin.Log.LogInfo("crouch animation bundle loaded: idle="
                + _crouchIdle.length.ToString("F2") + "s walk="
                + _crouchWalk.length.ToString("F2") + "s humanoid=True/True loop=True/True");
        }
    }
}
