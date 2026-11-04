using UnityEngine;

namespace CardShopCoop.Modules.Presence
{
    /// <summary>
    /// Damps the crouch clip's torso lean on the actual networked-player skeleton.
    ///
    /// <para>The crouch clips are full humanoid takes. Baking a reduced lean into the FBX broke
    /// Unity's humanoid retargeting to the customer avatar, so the clips stay untouched and this
    /// component runs in <c>LateUpdate</c> after the Animator. It blends the customer's spine,
    /// chest and neck back toward their captured standing local rotations, leaving only
    /// <see cref="UpperBodyLean"/> of the crouch lean. Hips and legs are untouched.</para>
    ///
    /// <para>Execution order is negative so this runs before the game's <c>CC.CopyPose</c>
    /// (LateUpdate, order 0), which copies the body bone locals onto the hair/apparel skeletons.</para>
    /// </summary>
    [DefaultExecutionOrder(-50)]
    internal sealed class PresenceCrouchUpperBody : MonoBehaviour
    {
        private const float UpperBodyLean = 0.05f;

        private PresenceCrouchAnimations.CrouchVisual _visual;
        private Transform _spine;
        private Transform _chest;
        private Transform _neck;
        private Quaternion _standingSpine;
        private Quaternion _standingChest;
        private Quaternion _standingNeck;
        private bool _captured;

        internal void Configure(Animator animator, PresenceCrouchAnimations.CrouchVisual visual)
        {
            if (animator == null || visual == null)
            {
                throw new System.InvalidOperationException(
                    "crouch upper body: missing Animator or crouch visual.");
            }

            _visual = visual;
            _spine = animator.GetBoneTransform(HumanBodyBones.Spine);
            _chest = animator.GetBoneTransform(HumanBodyBones.Chest);
            _neck = animator.GetBoneTransform(HumanBodyBones.Neck);
            if (_spine == null || _chest == null || _neck == null)
            {
                throw new System.InvalidOperationException(
                    "crouch upper body: avatar is missing spine/chest/neck bones.");
            }
        }

        private void LateUpdate()
        {
            if (_visual == null)
            {
                return;
            }

            if (!_captured)
            {
                // The crouch layer starts at weight 0, so the first LateUpdate after spawn is
                // the standing base pose. Capture it once and keep it as the reference.
                _standingSpine = _spine.localRotation;
                _standingChest = _chest.localRotation;
                _standingNeck = _neck.localRotation;
                _captured = true;
            }

            var weight = _visual.Weight;
            if (weight <= 0.0001f)
            {
                return;
            }

            var crouch = UpperBodyLean * weight;
            _spine.localRotation = Quaternion.Slerp(
                _standingSpine, _spine.localRotation, crouch);
            _chest.localRotation = Quaternion.Slerp(
                _standingChest, _chest.localRotation, crouch);
            _neck.localRotation = Quaternion.Slerp(
                _standingNeck, _neck.localRotation, crouch);
        }
    }
}
