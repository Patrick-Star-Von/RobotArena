using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class EnemyPoolBenchmarkBuild
{
    const string ScenePath = "Assets/Scenes/EnemyPoolBenchmark.unity";
    const string OutputPath = "Captures/EnemyPoolBenchmark/Build/EnemyPoolBenchmark.exe";

    // 在独立工程副本中运行，避免触发已有场景的保存提示。
    public static void Build()
    {
        if (!Application.isBatchMode)
            throw new System.InvalidOperationException("Run this benchmark build in Unity batch mode.");
        var healthScript = AssetDatabase.LoadAssetAtPath<MonoScript>("Assets/Code/UI/HealthBar.cs");
        Debug.Log("HealthBar import class: " + healthScript?.GetClass()?.FullName);
        if (healthScript == null || healthScript.GetClass() != typeof(HealthBar))
            throw new System.InvalidOperationException("HealthBar MonoScript class binding is stale in the cloned Library.");
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var camera = new GameObject("Benchmark Camera").AddComponent<Camera>();
        camera.tag = "MainCamera";
        camera.transform.position = new Vector3(0f, 23f, -12f);
        camera.transform.rotation = Quaternion.Euler(65f, 0f, 0f);
        camera.orthographic = true;
        camera.orthographicSize = 12f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.08f, 0.10f, 0.14f);

        var light = new GameObject("Directional Light").AddComponent<Light>();
        light.type = LightType.Directional;
        light.transform.rotation = Quaternion.Euler(45f, -30f, 0f);

        var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.name = "Benchmark Floor";
        floor.transform.SetPositionAndRotation(new Vector3(0f, -0.1f, 0f), Quaternion.identity);
        floor.transform.localScale = new Vector3(40f, 0.2f, 40f);

        var targetPrefab = Load("Player");
        var target = (GameObject)PrefabUtility.InstantiatePrefab(targetPrefab, scene);
        target.name = "Passive Player Target";
        target.transform.position = new Vector3(100f, 0f, 100f);
        // 敌人的真实 Start/OnSpawn 需要 PlayerManager 和 CharacterController。
        // 将玩家远离测试区域并关闭其脚本、动画、相机及 UI，保持目标引用有效。
        foreach (var component in target.GetComponentsInChildren<Behaviour>(true))
            if (component != null) component.enabled = false;

        var managers = new GameObject("Benchmark Managers");
        managers.AddComponent<PlayerManager>();
        managers.AddComponent<PoolManager>();
        var benchmark = new GameObject("EnemyPoolBenchmark").AddComponent<EnemyPoolBenchmark>();
        benchmark.robotPrefab = Load("Enemy_robot");
        benchmark.leanRobotPrefab = CreateLeanRobot();

        if (!EditorSceneManager.SaveScene(scene, ScenePath))
            throw new System.InvalidOperationException("Failed to save enemy benchmark scene.");
        Directory.CreateDirectory(Path.GetDirectoryName(OutputPath));
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { ScenePath },
            locationPathName = OutputPath,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.Development
        });
        if (report.summary.result != BuildResult.Succeeded)
            throw new System.InvalidOperationException("EnemyPoolBenchmark build failed: " + report.summary.result);
        Debug.Log("EnemyPoolBenchmark build complete: " + report.summary.totalSize + " bytes");
    }

    static GameObject Load(string name)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/" + name + ".prefab");
        if (prefab == null) throw new System.InvalidOperationException("Prefab missing: " + name);
        return prefab;
    }

    static GameObject CreateLeanRobot()
    {
        string source = "Assets/Prefabs/Enemy_robot.prefab";
        string output = "Assets/Prefabs/BenchmarkLeanRobot.prefab";
        var root = PrefabUtility.LoadPrefabContents(source);
        try
        {
            Transform bar = null;
            foreach (var node in root.GetComponentsInChildren<Transform>(true))
                if (node.name == "EnemyHealthBar") { bar = node; break; }
            if (bar == null) throw new System.InvalidOperationException("EnemyHealthBar hierarchy is missing.");
            var frame = bar.Find("Frame");
            var track = frame.Find("Track");
            var highlight = track.Find("Fill/Highlight");
            if (highlight == null) throw new System.InvalidOperationException("Expected the original decorative health bar hierarchy.");
            Object.DestroyImmediate(highlight.gameObject);
            track.SetParent(bar, true);
            Object.DestroyImmediate(frame.gameObject);
            var emptyCombat = root.GetComponent<EnemyCombat>();
            if (emptyCombat != null) Object.DestroyImmediate(emptyCombat);
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, output);
            if (prefab == null) throw new System.InvalidOperationException("Could not save benchmark-only lean prefab.");
            return prefab;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }
}
