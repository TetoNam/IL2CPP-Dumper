using System;
using Fixture;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>Batchmode entry point: Unity.exe -batchmode -quit -executeMethod FixtureBuilder.Build -fixtureOut &lt;dir&gt;</summary>
public static class FixtureBuilder
{
    private const string ScenePath = "Assets/Fixture/Main.unity";

    public static void Build()
    {
        var outDir = GetArg("-fixtureOut");
        if (string.IsNullOrEmpty(outDir))
        {
            Debug.LogError("FixtureBuilder: missing -fixtureOut <dir>");
            EditorApplication.Exit(1);
            return;
        }

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        new GameObject("FixtureEntry").AddComponent<FixtureEntry>();
        EditorSceneManager.SaveScene(scene, ScenePath);

        var target = NamedBuildTarget.Standalone;
        PlayerSettings.SetScriptingBackend(target, ScriptingImplementation.IL2CPP);
        PlayerSettings.SetManagedStrippingLevel(target, ManagedStrippingLevel.Minimal);
        PlayerSettings.productName = "Fixture";

        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { ScenePath },
            locationPathName = System.IO.Path.Combine(outDir, "Fixture.exe"),
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None,
        });
        var ok = report.summary.result == BuildResult.Succeeded;
        Debug.Log($"FixtureBuilder: {report.summary.result}, errors={report.summary.totalErrors}");
        EditorApplication.Exit(ok ? 0 : 1);
    }

    private static string GetArg(string name)
    {
        var args = Environment.GetCommandLineArgs();
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == name)
            {
                return args[i + 1];
            }
        }
        return null;
    }
}
