using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static class BuildCrouchBundle
{
    private const string FbxPath =
        "Assets/QuaterniusOriginal/AnimationLibrary_Unity_Standard.fbx";
    private const string OutDir = "Build";
    private const string BundleName = "coopcrouch.bundle";

    private static string RepoBundlePath
    {
        get
        {
            var repo = Environment.GetEnvironmentVariable("CARDSHOP_REPO");
            if (string.IsNullOrEmpty(repo))
            {
                repo = @"C:\Users\meep\Desktop\CardShopCoop";
            }

            return Path.Combine(repo, @"src\CardShopCoop\Assets\coopcrouch.bundle");
        }
    }

    [MenuItem("CardShopCoop/Build Crouch Bundle")]
    public static void Build()
    {
        try
        {
            ConfigureImporter();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            // Deliberately match the FBX's real take names. CoopCrouchIdle/CoopCrouchWalk
            // only existed as the old renamed clips; renaming through clipAnimations replaced
            // the take data with Unity's default standing pose.
            var clips = AssetDatabase.LoadAllAssetsAtPath(FbxPath)
                .OfType<AnimationClip>()
                .Where(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal))
                .ToList();
            foreach (var clip in clips)
            {
                Debug.Log($"QCLIP '{clip.name}' type={clip.GetType().Name} "
                    + $"human={clip.isHumanMotion} length={clip.length:F3} "
                    + $"wrap={clip.wrapMode}");
            }

            var idle = clips.FirstOrDefault(c => c.name.EndsWith(
                "Crouch_Idle_Loop", StringComparison.Ordinal));
            var walk = clips.FirstOrDefault(c => c.name.EndsWith(
                "Crouch_Fwd_Loop", StringComparison.Ordinal));
            if (idle == null || walk == null)
            {
                throw new Exception("Expected Crouch_Idle_Loop/Crouch_Fwd_Loop in " + FbxPath);
            }

            if (!idle.isHumanMotion || !walk.isHumanMotion
                || idle.wrapMode != WrapMode.Loop || walk.wrapMode != WrapMode.Loop)
            {
                throw new Exception("Quaternius crouch clips are not humanoid/looping");
            }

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

            Directory.CreateDirectory(Path.GetDirectoryName(RepoBundlePath));
            File.Copy(built, RepoBundlePath, true);
            Debug.Log($"Quaternius crouch bundle built: {built} "
                + $"({new FileInfo(built).Length} bytes) -> {RepoBundlePath}");
            AssetDatabase.SaveAssets();
            EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            Debug.LogError(error);
            EditorApplication.Exit(1);
        }
    }

    private static void ConfigureImporter()
    {
        // Clear the importer's persisted clip overrides from earlier builds. Those overrides
        // still reference the old renamed clips and otherwise keep replacing the real takes.
        var metaPath = FbxPath + ".meta";
        if (File.Exists(metaPath))
        {
            File.Delete(metaPath);
        }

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

        // Do NOT assign importer.clipAnimations. That replaces the FBX's real takes with
        // Unity's default clip definitions, which imports the crouch as a standing pose.
        importer.SaveAndReimport();

        foreach (var clip in AssetDatabase.LoadAllAssetsAtPath(FbxPath)
            .OfType<AnimationClip>())
        {
            if (clip.name.StartsWith("__preview__", StringComparison.Ordinal))
            {
                continue;
            }

            if (clip.name.EndsWith("Crouch_Idle_Loop", StringComparison.Ordinal)
                || clip.name.EndsWith("Crouch_Fwd_Loop", StringComparison.Ordinal))
            {
                clip.wrapMode = WrapMode.Loop;
                EditorUtility.SetDirty(clip);
            }
        }

        AssetDatabase.SaveAssets();
    }
}

