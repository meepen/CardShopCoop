using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace CardShopCoop.Modules.Presence
{
    /// <summary>
    /// Loads the real humanoid crouch clips and grafts them onto one networked-player avatar.
    ///
    /// <para>The game's customer animator (<c>Human_AnimCtrl</c>) is a shared asset used by every
    /// customer, worker and any other mod that clones a customer body. It has no crouch state.
    /// Instead of editing it (or shipping a modified copy that would have to track every game
    /// update), each avatar clone gets its own <see cref="AnimatorOverrideController"/> that maps
    /// only the base layer's <c>Idle</c> and <c>Walk</c> clips to real crouch clips. The
    /// controller's existing <c>MoveSpeed</c> transitions then choose crouch-idle vs crouch-walk
    /// automatically, and every upper-body hold/grab/expression layer is left intact.</para>
    ///
    /// <para>The clips are CC0 KayKit humanoid takes, packed into a small AssetBundle built with
    /// the game's Unity version (6000.0.66f2). The bundle carries the CC0 KayKit FBX (its own
    /// mannequin mesh/rig) because that is what preserves the clips' humanoid muscle data; no
    /// game model, rig, texture or controller asset is redistributed.</para>
    /// </summary>
    internal static class PresenceCrouchAnimations
    {
        // Default logical name for <EmbeddedResource Include="Assets\coopcrouch.bundle" />.
        private const string ResourceName = "CardShopCoop.Assets.coopcrouch.bundle";

        private static AssetBundle _bundle;
        private static byte[] _bundleBytes;
        private static AnimationClip _crouchIdle;
        private static AnimationClip _crouchWalk;

        /// <summary>Builds the per-avatar override. This is a required asset path: a missing
        /// bundle, missing clip, or a controller that no longer exposes the two base-layer clips
        /// throws rather than silently leaving the avatar on its normal animation.</summary>
        internal static AnimatorOverrideController CreateOverride(Animator animator, string who)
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

            var crouch = new AnimatorOverrideController(original)
            {
                name = "CoopCrouch_" + who,
                hideFlags = HideFlags.DontSave,
            };

            var pairs = new List<KeyValuePair<AnimationClip, AnimationClip>>();
            crouch.GetOverrides(pairs);

            var mapped = 0;
            for (var i = 0; i < pairs.Count; i++)
            {
                var clip = pairs[i].Key;
                if (clip == null)
                {
                    continue;
                }

                if (clip.name == "Unreal Take")
                {
                    pairs[i] = new KeyValuePair<AnimationClip, AnimationClip>(clip, _crouchIdle);
                    mapped |= 1;
                }
                else if (clip.name == "HumanWalk")
                {
                    pairs[i] = new KeyValuePair<AnimationClip, AnimationClip>(clip, _crouchWalk);
                    mapped |= 2;
                }
            }

            if (mapped != 3)
            {
                UnityEngine.Object.Destroy(crouch);
                throw new InvalidOperationException(
                    "crouch animation: the avatar controller does not expose the expected "
                    + "Base Layer Idle ('Unreal Take') and Walk ('HumanWalk') clips.");
            }

            crouch.ApplyOverrides(pairs);
            return crouch;
        }

        /// <summary>Switches one avatar between the game's controller and its crouch override.
        /// Safe to call every frame; it only assigns when the target actually changes.</summary>
        internal static void Apply(Animator animator, RuntimeAnimatorController original,
            AnimatorOverrideController crouch, bool crouching, float moveSpeed, bool holdingBox)
        {
            if (animator == null || original == null)
            {
                return;
            }

            if (crouching && crouch == null)
            {
                throw new InvalidOperationException(
                    "crouch animation: avatar is crouching but has no override controller.");
            }

            var target = crouching ? (RuntimeAnimatorController)crouch : original;
            if (animator.runtimeAnimatorController == target)
            {
                return;
            }

            animator.runtimeAnimatorController = target;

            // A controller swap resets the state machine to its default state. Push the current
            // locomotion/hold values immediately so the first evaluation already reflects the
            // player's stance instead of briefly snapping to idle.
            animator.SetFloat("MoveSpeed", moveSpeed);
            animator.SetBool("IsHoldingBox", holdingBox);
        }

        internal static void Release(AnimatorOverrideController crouch)
        {
            if (crouch != null)
            {
                UnityEngine.Object.Destroy(crouch);
            }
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
                if (clips[i] == null)
                {
                    continue;
                }

                if (clips[i].name == "CoopCrouchIdle")
                {
                    _crouchIdle = clips[i];
                }
                else if (clips[i].name == "CoopCrouchWalk")
                {
                    _crouchWalk = clips[i];
                }
            }

            if (_crouchIdle == null || _crouchWalk == null)
            {
                throw new InvalidOperationException(
                    "crouch animation: bundle is missing CoopCrouchIdle/CoopCrouchWalk");
            }

            if (!_crouchIdle.isHumanMotion || !_crouchWalk.isHumanMotion)
            {
                throw new InvalidOperationException(
                    "crouch animation: bundle clips are not humanoid ("
                    + _crouchIdle.isHumanMotion + "/" + _crouchWalk.isHumanMotion + ")");
            }

            CoopPlugin.Log.LogInfo("crouch animation bundle loaded: idle="
                + _crouchIdle.length.ToString("F2") + "s walk="
                + _crouchWalk.length.ToString("F2") + "s humanoid=True/True");
        }
    }
}
