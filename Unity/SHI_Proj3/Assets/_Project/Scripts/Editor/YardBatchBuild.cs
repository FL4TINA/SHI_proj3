using System;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>일괄 실험용 Windows 빌드 (창 없이): Unity.exe -batchmode -quit -buildTarget StandaloneWindows64 -executeMethod YardBatchBuild.Build -yardOut 폴더</summary>
public static class YardBatchBuild
{
    public static void Build()
    {
        string outDir = "Builds/YardBatch";
        var a = Environment.GetCommandLineArgs();
        for (int i = 0; i + 1 < a.Length; i++) if (a[i] == "-yardOut") outDir = a[i + 1];
        var r = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { "Assets/_Project/Scenes/ShipyardSite.unity" },
            locationPathName = outDir + "/Yard.exe", target = BuildTarget.StandaloneWindows64, options = BuildOptions.None,
        });
        Debug.Log($"[YardBatchBuild] {r.summary.result} errors {r.summary.totalErrors} → {outDir}");
        if (r.summary.result != BuildResult.Succeeded) EditorApplication.Exit(1);
    }

    /// <summary>웹 빌드 (창 없이): Unity.exe -batchmode -quit -activeBuildProfile "Assets/Settings/Build Profiles/Web1.asset" -executeMethod YardBatchBuild.BuildWeb -yardOut 폴더. 활성 대상이 웹이 아니면 멈춤 (PC 대상으로 빌드하면 3D가 안 보임: 2026-12-22)</summary>
    public static void BuildWeb()
    {
        string outDir = "Builds/Web/Shipyard";
        var a = Environment.GetCommandLineArgs();
        for (int i = 0; i + 1 < a.Length; i++) if (a[i] == "-yardOut") outDir = a[i + 1];
        Debug.Log($"[YardBatchBuild] active target {EditorUserBuildSettings.activeBuildTarget}");
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.WebGL) { EditorApplication.Exit(2); return; }
        var profile = AssetDatabase.LoadAssetAtPath<UnityEditor.Build.Profile.BuildProfile>("Assets/Settings/Build Profiles/Web1.asset");
        bool own = profile.overrideGlobalScenes; var scenes = profile.scenes;
        BuildReport r;
        try
        {
            profile.overrideGlobalScenes = true;
            profile.scenes = new[] { new EditorBuildSettingsScene("Assets/_Project/Scenes/ShipyardSite.unity", true) };
            r = BuildPipeline.BuildPlayer(new BuildPlayerWithProfileOptions { buildProfile = profile, locationPathName = outDir, options = BuildOptions.None });
        }
        finally { profile.overrideGlobalScenes = own; profile.scenes = scenes; }
        Debug.Log($"[YardBatchBuild] {r.summary.result} errors {r.summary.totalErrors} → {outDir}");
        if (r.summary.result != BuildResult.Succeeded) EditorApplication.Exit(1);
    }
}
