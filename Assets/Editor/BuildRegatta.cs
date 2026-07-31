using UnityEditor;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.Build.Reporting;
using UnityEngine;

// Standalone player for the Regatta scenario: lets the demo run without the
// editor (no Bee FD crashes, no serialized-field surprises, warm shaders).
// CLI: Unity -batchmode -quit -projectPath <proj> -executeMethod BuildRegatta.Build
//
// Everything here is #if-guarded per host OS. This file lives in Assets/Editor/,
// so it compiles into Assembly-CSharp-Editor -- and one compile error there stops
// the whole editor, Play mode included. Referencing UnityEditor.OSXStandalone on a
// Linux host is exactly that error (CS0234: the macOS build-support module is not
// installed), so the Regatta scene could not be played at all on Ubuntu.
public static class BuildRegatta
{
#if UNITY_EDITOR_OSX
    [MenuItem("LOTUSim/Build Regatta (macOS)")]
    public static void Build()
    {
        // Native Apple Silicon: the player must not pay the Rosetta tax the
        // gz/xdyn containers already pay.
        UnityEditor.OSXStandalone.UserBuildSettings.architecture =
            UnityEditor.Build.OSArchitecture.ARM64;

        BuildFor(BuildTarget.StandaloneOSX, "Builds/Regatta.app");
    }
#endif

#if UNITY_EDITOR_LINUX
    [MenuItem("LOTUSim/Build Regatta (Linux)")]
    public static void Build()
    {
        BuildFor(BuildTarget.StandaloneLinux64, "Builds/Regatta/Regatta.x86_64");
    }
#endif

#if UNITY_EDITOR_WIN
    [MenuItem("LOTUSim/Build Regatta (Windows)")]
    public static void Build()
    {
        BuildFor(BuildTarget.StandaloneWindows64, "Builds/Regatta/Regatta.exe");
    }
#endif

    static void BuildFor(BuildTarget target, string locationPathName)
    {
        // The boat is not in the scene: it is spawned at runtime by Addressable key, and
        // BuildPlayer does NOT refresh the content catalog. So a player built after an
        // asset change ships the PREVIOUS catalog and loads the old mesh, while the
        // editor -- which resolves through the asset database -- looks perfectly correct.
        // That asymmetry reads as "my change is missing from the build" and sends you
        // looking in the wrong place; it cost exactly that once, on the sail visuals.
        // Addressables builds for the ACTIVE target, so switch before building content.
        if (EditorUserBuildSettings.activeBuildTarget != target)
            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildPipeline.GetBuildTargetGroup(target), target);

        AddressableAssetSettings.BuildPlayerContent(out AddressablesPlayerBuildResult content);
        if (!string.IsNullOrEmpty(content.Error))
        {
            Debug.LogError($"[BuildRegatta] Addressables content build failed: {content.Error}");
            EditorApplication.Exit(1);
        }
        Debug.Log($"[BuildRegatta] Addressables content built for {target}");

        var options = new BuildPlayerOptions
        {
            scenes = new[] { "Assets/Scenes/Regatta/Regatta.unity" },
            locationPathName = locationPathName,
            target = target,
            options = BuildOptions.None,
        };

        BuildReport report = BuildPipeline.BuildPlayer(options);
        BuildSummary summary = report.summary;
        Debug.Log($"[BuildRegatta] {summary.result} — {summary.totalSize / (1024 * 1024)} MB, " +
                  $"{summary.totalErrors} errors, {summary.totalWarnings} warnings, {summary.totalTime}");

        if (summary.result != BuildResult.Succeeded)
            EditorApplication.Exit(1);
    }
}
