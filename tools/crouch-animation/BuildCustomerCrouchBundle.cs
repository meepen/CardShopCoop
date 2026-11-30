using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Builds a single clip-only AssetBundle (<c>customer-crouch.bundle</c>) containing the two
/// humanoid customer crouch clips (<c>CrouchIdle</c> and <c>CrouchWalk</c>) with no meshes or
/// avatars attached. Copy this script to <c>Assets/Editor/</c> in a Unity 6000.0.66f2 project,
/// with the Blender-exported FBX files at <c>Assets/CustomerCrouch/CustomerCrouch.fbx</c> and
/// <c>Assets/CustomerCrouchWalk/CustomerCrouchWalk.fbx</c>.
/// </summary>
public static class BuildCustomerCrouchBundle
{
    private const string IdleFbxPath = "Assets/CustomerCrouch/CustomerCrouch.fbx";
    private const string WalkFbxPath = "Assets/CustomerCrouchWalk/CustomerCrouchWalk.fbx";
    private const string ClipDir = "Assets/CustomerCrouchClips";
    private const string IdleClipAsset = ClipDir + "/CrouchIdle.anim";
    private const string WalkClipAsset = ClipDir + "/CrouchWalk.anim";
    private const string OutDir = "BuildCustomer";
    private const string BundleName = "customer-crouch.bundle";
    private const string RepoRelativeTarget = @"src\CardShopCoop\Assets\customer-crouch.bundle";

    [MenuItem("CardShopCoop/Build Customer Crouch Bundle")]
    public static void Build()
    {
        try
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            var idleClip = ImportAndExtractClip(IdleFbxPath, IdleClipAsset, "CrouchIdle");
            var walkClip = ImportAndExtractClip(WalkFbxPath, WalkClipAsset, "CrouchWalk");
            Debug.Log("EXTRACTED CLIPS idle=" + idleClip.length.ToString("F3")
                + "s (human=" + idleClip.isHumanMotion + ", looping=" + idleClip.isLooping
                + ") walk=" + walkClip.length.ToString("F3")
                + "s (human=" + walkClip.isHumanMotion + ", looping=" + walkClip.isLooping + ")");

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            Directory.CreateDirectory(OutDir);
            var build = new AssetBundleBuild
            {
                assetBundleName = BundleName,
                assetNames = new[] { IdleClipAsset, WalkClipAsset },
            };
            var manifest = BuildPipeline.BuildAssetBundles(
                OutDir,
                new[] { build },
                BuildAssetBundleOptions.ChunkBasedCompression
                    | BuildAssetBundleOptions.ForceRebuildAssetBundle,
                BuildTarget.StandaloneWindows64);
            if (manifest == null)
            {
                throw new Exception("BuildAssetBundles returned null");
            }

            var built = Path.Combine(OutDir, BundleName);
            if (!File.Exists(built))
            {
                throw new Exception("Bundle was not produced: " + built);
            }

            var repo = Environment.GetEnvironmentVariable("CARDSHOP_REPO");
            if (!string.IsNullOrEmpty(repo))
            {
                var target = Path.Combine(repo, RepoRelativeTarget);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(built, target, true);
                Debug.Log("CUSTOMER CROUCH BUNDLE " + built + " ("
                    + new FileInfo(built).Length + " bytes) -> " + target);
            }
            else
            {
                Debug.Log("CUSTOMER CROUCH BUNDLE " + built + " ("
                    + new FileInfo(built).Length + " bytes); set CARDSHOP_REPO "
                    + "to copy it into src\\CardShopCoop\\Assets.");
            }

            AssetDatabase.SaveAssets();
            EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            Debug.LogError(error);
            EditorApplication.Exit(1);
        }
    }

    private static AnimationClip ImportAndExtractClip(
        string fbxPath, string targetAssetPath, string clipName)
    {
        AssetDatabase.ImportAsset(fbxPath, ImportAssetOptions.ForceSynchronousImport);
        var importer = (ModelImporter)AssetImporter.GetAtPath(fbxPath);
        if (importer == null)
        {
            throw new Exception("No ModelImporter for " + fbxPath);
        }

        importer.animationType = ModelImporterAnimationType.Human;
        importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        importer.importAnimation = true;
        importer.importBlendShapes = false;
        importer.importCameras = false;
        importer.importLights = false;
        importer.importVisibility = false;
        importer.SaveAndReimport();

        var clipDefs = importer.defaultClipAnimations;
        if (clipDefs != null && clipDefs.Length > 0)
        {
            for (var i = 0; i < clipDefs.Length; i++)
            {
                clipDefs[i].loopTime = true;
                clipDefs[i].loopPose = false;
            }
            importer.clipAnimations = clipDefs;
            importer.SaveAndReimport();
        }

        var take = AssetDatabase.LoadAllAssetsAtPath(fbxPath)
            .OfType<AnimationClip>()
            .Where(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal))
            .SingleOrDefault();
        if (take == null)
        {
            throw new Exception("Expected one AnimationClip in " + fbxPath);
        }
        if (!take.isHumanMotion || !take.isLooping)
        {
            throw new Exception("Clip in " + fbxPath + " must be human + looping");
        }

        Directory.CreateDirectory(ClipDir);
        if (AssetDatabase.LoadAssetAtPath<AnimationClip>(targetAssetPath) != null)
        {
            AssetDatabase.DeleteAsset(targetAssetPath);
        }

        var copy = UnityEngine.Object.Instantiate(take);
        copy.name = clipName;
        copy.wrapMode = WrapMode.Loop;
        AssetDatabase.CreateAsset(copy, targetAssetPath);
        EditorUtility.SetDirty(copy);
        return copy;
    }
}
