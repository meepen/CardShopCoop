using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

/// <summary>
/// Reproduces the remote-avatar crouch on the game's exact customer prefab, controller and Avatar.
///
/// <para>Export the installed game with AssetRipper, copy this file to
/// <c>Assets/Editor/</c> in that exported project, and run
/// <c>CardShopCoop &gt; Test Exact Customer Crouch</c>. It loads
/// <c>Assets/GameObject/CustomerPrefab.prefab</c>,
/// <c>Assets/AnimatorController/Human_AnimCtrl.controller</c> and
/// <c>Assets/Avatar/Male_Combined_HPAvatar.asset</c> and builds the same two-layer Playables graph
/// as <c>PresenceCrouchAnimations.CreateGraph</c>, using the embedded
/// <c>src/CardShopCoop/Assets/coopcrouch.bundle</c>.</para>
///
/// <para>The assertion that matters: Unity's <c>Body</c> mask does not include the humanoid hip
/// bone. Masking only <c>Body</c> + legs leaves the hips at standing height and merely hunches the
/// chest. <c>Root</c> is the hip bone, so the runtime mask must be <c>Root</c> + <c>Body</c> + both
/// legs. On the exact 1.06 prefab this script observed hips z=0.983 standing, z=0.983 with
/// Body+legs, and z=0.489 with Root+Body+legs, matching the crouch take's own hip pose.</para>
/// </summary>
public static class ExactCustomerCrouchTest
{
    private const string PrefabPath = "Assets/GameObject/CustomerPrefab.prefab";
    private const string ControllerPath = "Assets/AnimatorController/Human_AnimCtrl.controller";
    private const string AvatarPath = "Assets/Avatar/Male_Combined_HPAvatar.asset";
    private const string BundlePath = "src/CardShopCoop/Assets/coopcrouch.bundle";

    private static AnimationClip _crouch;

    [MenuItem("CardShopCoop/Test Exact Customer Crouch")]
    public static void Run()
    {
        try
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath);
            var avatar = AssetDatabase.LoadAssetAtPath<Avatar>(AvatarPath);
            if (prefab == null || controller == null || avatar == null)
            {
                throw new Exception("Missing exact game asset. Expected " + PrefabPath + ", "
                    + ControllerPath + " and " + AvatarPath + " in the AssetRipper export.");
            }

            var bundlePath = Environment.GetEnvironmentVariable("CARDSHOP_REPO");
            bundlePath = string.IsNullOrEmpty(bundlePath)
                ? BundlePath
                : System.IO.Path.Combine(bundlePath, BundlePath);
            var bundle = AssetBundle.LoadFromFile(bundlePath);
            if (bundle == null)
            {
                throw new Exception("Could not load " + bundlePath + ".");
            }

            _crouch = bundle.LoadAllAssets<AnimationClip>()
                .FirstOrDefault(c => c.name.EndsWith("Crouch_Idle_Loop", StringComparison.Ordinal));
            if (_crouch == null)
            {
                throw new Exception("The crouch bundle has no Crouch_Idle_Loop take.");
            }

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var prefabRoot = UnityEngine.Object.Instantiate(prefab);
            prefabRoot.name = "ExactCustomer";
            prefabRoot.SetActive(true);

            var standing = Measure("Standing", 0f, MaskKind.None, zeroBaseLayers: false,
                prefabRoot, controller, avatar);
            var bodyLegs = Measure("BodyLegs", 1f, MaskKind.BodyLegs, zeroBaseLayers: false,
                prefabRoot, controller, avatar);
            var rootBodyLegs = Measure("RootBodyLegs", 1f, MaskKind.RootBodyLegs,
                zeroBaseLayers: false, prefabRoot, controller, avatar);
            var crouchOnly = Measure("CrouchBaseOnly", 1f, MaskKind.None, zeroBaseLayers: true,
                prefabRoot, controller, avatar);

            Debug.Log("EXACT CROUCH SUMMARY standingHipsZ=" + standing.HipsZ.ToString("F5")
                + " bodyLegsHipsZ=" + bodyLegs.HipsZ.ToString("F5")
                + " rootBodyLegsHipsZ=" + rootBodyLegs.HipsZ.ToString("F5")
                + " crouchOnlyHipsZ=" + crouchOnly.HipsZ.ToString("F5"));

            // Root is the hip bone. Without it the avatar only hunches its chest at standing
            // height, which is exactly the reported in-game symptom.
            if (bodyLegs.HipsZ > 0.9f && rootBodyLegs.HipsZ < 0.6f)
            {
                Debug.Log("EXACT CROUCH PASS: Root+Body+legs lowers the hips to the crouch pose.");
            }
            else
            {
                throw new Exception("Crouch mask regression: Body+legs hips="
                    + bodyLegs.HipsZ.ToString("F5") + ", Root+Body+legs hips="
                    + rootBodyLegs.HipsZ.ToString("F5") + ".");
            }

            bundle.Unload(true);
            EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            Debug.LogError(error);
            EditorApplication.Exit(1);
        }
    }

    private enum MaskKind
    {
        None,
        BodyLegs,
        RootBodyLegs,
    }

    private struct Measurement
    {
        public float HipsZ;
    }

    private static Measurement Measure(string label, float crouchWeight, MaskKind maskKind,
        bool zeroBaseLayers, GameObject prefab, RuntimeAnimatorController controller, Avatar avatar)
    {
        var clone = UnityEngine.Object.Instantiate(prefab);
        clone.name = "ExactCustomer_" + label;
        clone.SetActive(true);

        var animator = clone.GetComponentsInChildren<Animator>(true)
            .FirstOrDefault(a => a.runtimeAnimatorController != null
                && a.runtimeAnimatorController.name == "Human_AnimCtrl")
            ?? clone.GetComponentsInChildren<Animator>(true).First(a => a.isHuman);
        animator.avatar = avatar;
        animator.runtimeAnimatorController = controller;
        animator.Rebind();

        var graph = PlayableGraph.Create("ExactCrouch_" + label);
        var output = AnimationPlayableOutput.Create(graph, "ExactCrouch", animator);
        var mixer = AnimationLayerMixerPlayable.Create(graph, 2);
        var baseController = AnimatorControllerPlayable.Create(graph, controller);
        graph.Connect(baseController, 0, mixer, 0);
        mixer.SetInputWeight(0, 1f);
        mixer.SetLayerAdditive(1, false);

        var crouch = AnimationClipPlayable.Create(graph, _crouch);
        graph.Connect(crouch, 0, mixer, 1);
        mixer.SetInputWeight(1, crouchWeight);

        AvatarMask mask = null;
        if (maskKind != MaskKind.None)
        {
            mask = new AvatarMask();
            for (var i = 0; i < (int)AvatarMaskBodyPart.LastBodyPart; i++)
            {
                mask.SetHumanoidBodyPartActive((AvatarMaskBodyPart)i, false);
            }

            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Body, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftLeg, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightLeg, true);
            if (maskKind == MaskKind.RootBodyLegs)
            {
                mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Root, true);
            }

            mixer.SetLayerMaskFromAvatarMask(1u, mask);
        }

        animator.runtimeAnimatorController = null;
        output.SetSourcePlayable(mixer);
        graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
        graph.Play();
        baseController.Play("Base Layer.Idle", 0, 1f);
        if (zeroBaseLayers)
        {
            for (var layer = 0; layer < baseController.GetLayerCount(); layer++)
            {
                baseController.SetLayerWeight(layer, 0f);
            }
        }

        graph.Evaluate(0.5f);
        animator.Update(0.5f);

        var hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        var lowerLeg = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
        var chest = animator.GetBoneTransform(HumanBodyBones.Chest);
        var result = new Measurement { HipsZ = hips != null ? hips.localPosition.z : float.NaN };

        Debug.Log("EXACT CROUCH " + label + " weight=" + crouchWeight.ToString("F1")
            + " mask=" + maskKind + " baseZero=" + zeroBaseLayers
            + " hipsPos=" + (hips != null ? hips.localPosition.ToString("F5") : "null")
            + " lowerLeg=" + (lowerLeg != null ? lowerLeg.localRotation.ToString("F5") : "null")
            + " chest=" + (chest != null ? chest.localRotation.ToString("F5") : "null"));

        graph.Destroy();
        if (mask != null)
        {
            UnityEngine.Object.DestroyImmediate(mask);
        }
        UnityEngine.Object.DestroyImmediate(clone);
        return result;
    }
}
