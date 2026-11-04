using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Builds the customer-prefab crouch walk AssetBundle. The source FBX is the one exported by
/// CrouchWalk.py from the exact game customer skeleton. This script is meant to live in
/// <c>Assets/Editor/</c> of a Unity 6000.0.66f2 project, with the generated FBX copied to
/// <c>Assets/CustomerCrouchWalk/CustomerCrouchWalk.fbx</c>.
/// </summary>
public static class BuildCustomerCrouchWalkBundle
{
    private const string FbxPath = "Assets/CustomerCrouchWalk/CustomerCrouchWalk.fbx";
    private const string OutDir = "BuildCustomer";
    private const string BundleName = "customer-crouch-walk.bundle";
    private const string RepoRelativeTarget =
        @"src\CardShopCoop\Assets\customer-crouch-walk.bundle";

    [MenuItem("CardShopCoop/Build Customer Crouch Walk Bundle")]
    public static void Build()
    {
        try
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            AssetDatabase.ImportAsset(FbxPath, ImportAssetOptions.ForceSynchronousImport);
            var importer = (ModelImporter)AssetImporter.GetAtPath(FbxPath);
            if (importer == null)
            {
                throw new Exception("No ModelImporter for " + FbxPath);
            }

            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.importAnimation = true;
            importer.importBlendShapes = false;
            importer.importCameras = false;
            importer.importLights = false;
            importer.importVisibility = false;
            importer.SaveAndReimport();

            var clips = AssetDatabase.LoadAllAssetsAtPath(FbxPath)
                .OfType<AnimationClip>()
                .Where(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal))
                .ToList();
            foreach (var clip in clips)
            {
                Debug.Log("CUSTOMER IDLE CLIP '" + clip.name + "' human="
                    + clip.isHumanMotion + " length=" + clip.length.ToString("F3")
                    + " wrap=" + clip.wrapMode);
            }

            var take = clips.SingleOrDefault();
            if (take == null)
            {
                throw new Exception("Expected one customer crouch idle take in " + FbxPath);
            }
            take.wrapMode = WrapMode.Loop;
            EditorUtility.SetDirty(take);

            Directory.CreateDirectory(OutDir);
            var build = new AssetBundleBuild
            {
                assetBundleName = BundleName,
                assetNames = new[] { FbxPath },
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
                Debug.Log("CUSTOMER IDLE BUNDLE " + built + " ("
                    + new FileInfo(built).Length + " bytes) -> " + target);
            }
            else
            {
                Debug.Log("CUSTOMER IDLE BUNDLE " + built + " ("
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
}


