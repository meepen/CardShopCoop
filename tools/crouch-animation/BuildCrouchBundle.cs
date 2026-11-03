using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Imports the CC0 Quaternius crouch takes as humanoid clips and builds the AssetBundle that
/// CardShopCoop loads at runtime. Run from the Unity editor menu or in batch mode:
///   Unity.exe -batchmode -quit -projectPath &lt;project&gt; -executeMethod BuildCrouchBundle.Build
///
/// The bundle contains QuaterniusCrouch.fbx itself (CC0), not the game's model or controller.
/// Including the FBX preserves the humanoid muscle data on its AnimationClip sub-assets, which a
/// copied .anim asset loses; the runtime loads the clips and leaves the mesh unused.
/// </summary>
public static class BuildCrouchBundle
{
    private const string FbxPath = "Assets/QuaterniusCrouch/QuaterniusCrouch.fbx";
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

            var clips = AssetDatabase.LoadAllAssetsAtPath(FbxPath)
                .OfType<AnimationClip>()
                .ToList();
            foreach (var clip in clips)
            {
                Debug.Log($"QCLIP '{clip.name}' type={clip.GetType().Name} "
                    + $"human={clip.isHumanMotion} length={clip.length:F3}");
            }

            var idle = clips.FirstOrDefault(c => c.name == "CoopCrouchIdle");
            var walk = clips.FirstOrDefault(c => c.name == "CoopCrouchWalk");
            if (idle == null || walk == null)
            {
                throw new Exception("Renamed crouch clips were not found on " + FbxPath);
            }

            if (!idle.isHumanMotion || !walk.isHumanMotion)
            {
                throw new Exception("Quaternius crouch clips are not humanoid");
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

        var clipAnimations = importer.defaultClipAnimations;
        var renamed = 0;
        foreach (var clip in clipAnimations)
        {
            if (clip.name == "Crouch_Idle_Loop")
            {
                clip.name = "CoopCrouchIdle";
                renamed |= 1;
            }
            else if (clip.name == "Crouch_Fwd_Loop")
            {
                clip.name = "CoopCrouchWalk";
                renamed |= 2;
            }

            if (clip.name == "CoopCrouchIdle" || clip.name == "CoopCrouchWalk")
            {
                clip.loopTime = true;
                clip.loopPose = true;
                clip.keepOriginalOrientation = true;
                clip.keepOriginalPositionY = true;
                clip.keepOriginalPositionXZ = true;
                clip.heightFromFeet = false;
            }
        }

        if (renamed != 3)
        {
            throw new Exception("Expected Crouch_Idle_Loop and Crouch_Fwd_Loop in " + FbxPath
                + " but found: " + string.Join(", ", clipAnimations.Select(c => c.name)));
        }

        importer.clipAnimations = clipAnimations;
        importer.SaveAndReimport();

        // The Playables crouch layer drives the clips directly (not through an Animator state),
        // so the clip's own wrap mode must loop. loopTime alone leaves m_WrapMode at Default.
        foreach (var clip in AssetDatabase.LoadAllAssetsAtPath(FbxPath).OfType<AnimationClip>())
        {
            if (clip.name == "CoopCrouchIdle" || clip.name == "CoopCrouchWalk")
            {
                clip.wrapMode = WrapMode.Loop;
                EditorUtility.SetDirty(clip);
            }
        }

        AssetDatabase.SaveAssets();
    }
}
