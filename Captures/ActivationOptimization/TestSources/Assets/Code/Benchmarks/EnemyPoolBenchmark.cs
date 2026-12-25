using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Profiling;
using Debug = UnityEngine.Debug;
using Stopwatch = System.Diagnostics.Stopwatch;

public static class ActivationBenchmarkOptions
{
    public static bool OptimizeCallbacks;
}

// 本脚本仅存在于临时工程副本中。两种方案在同一个 Windows Player 内交替运行。
public class EnemyPoolBenchmark : MonoBehaviour
{
    public GameObject robotPrefab;
    public GameObject leanRobotPrefab;
    public GameObject golemPrefab;
    public GameObject sniperPrefab;

    const int Count = 20;
    const int Fps = 60;
    static readonly ProfilerMarker SpawnMarker = new(ProfilerCategory.Scripts, "ActivationBench.SpawnSlice");
    static readonly ProfilerMarker LookupMarker = new(ProfilerCategory.Scripts, "ActivationBench.ComponentLookup");
    readonly Enemy[] enemies = new Enemy[Count];
    readonly Health[] healths = new Health[Count];
    readonly Vector3[] positions = new Vector3[Count];
    readonly Dictionary<GameObject, (Enemy enemy, Health health)> componentCache = new();
    readonly List<WaveResult> results = new();
    string output;
    int recycled;
    Action onRecycled;
    NavMeshData navigationData;
    NavMeshDataInstance navigationInstance;

    class WaveResult
    {
        public string method, variant, raw;
        public int trial, width, spawnFrames, activeCalls, parentCalls, releaseActiveCalls, releaseParentCalls;
        public int recycledCount, activeAfter;
        public double spawnTotal, spawnPeak, activateTotal, activatePeak, parentTotal, componentTotal;
        public double releaseActive, releaseParent, peakWall, peakMainThread, prewarmMs, hotPrepMs;
        public long gcTotal, gcPeak;
    }

    IEnumerator Start()
    {
        output = Argument("--benchmark-output=");
        if (string.IsNullOrEmpty(output) || robotPrefab == null || leanRobotPrefab == null ||
            PoolManager.Instance == null || PlayerManager.Instance == null || PlayerManager.Instance.Player == null)
        {
            Fail("Missing benchmark configuration.");
            yield break;
        }
        Directory.CreateDirectory(output);
        Directory.CreateDirectory(Path.Combine(output, "Profiles"));
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = Fps;
        Application.runInBackground = true;
        Time.captureFramerate = Fps;
        Time.timeScale = 1f;
        AudioListener.pause = true;
        Application.SetStackTraceLogType(LogType.Log, StackTraceLogType.None);
        onRecycled = () => recycled++;
        if (!BuildNavigation()) { Fail("NavMesh initialization failed."); yield break; }
        yield return null;
        if (Screen.width != 1920 || Screen.height != 1080)
        {
            Fail($"Expected 1920x1080; got {Screen.width}x{Screen.height}.");
            yield break;
        }

        File.WriteAllText(Path.Combine(output, "environment.txt"),
            $"unity={Application.unityVersion}\ncpu={SystemInfo.processorType}\ngpu={SystemInfo.graphicsDeviceName}\napi={SystemInfo.graphicsDeviceType}\nresolution={Screen.width}x{Screen.height}\nfps={Fps}\ncount={Count}\n" +
            $"robot_transforms={robotPrefab.GetComponentsInChildren<Transform>(true).Length}\nrobot_components={robotPrefab.GetComponentsInChildren<Component>(true).Length}\n" +
            $"lean_transforms={leanRobotPrefab.GetComponentsInChildren<Transform>(true).Length}\nlean_components={leanRobotPrefab.GetComponentsInChildren<Component>(true).Length}\n");

        yield return WarmPool(robotPrefab);
        if (!FullyDrained()) { Fail("Robot warmup incomplete."); yield break; }
        yield return WarmPool(leanRobotPrefab);
        if (!FullyDrained()) { Fail("Lean robot warmup incomplete."); yield break; }

        string[] methods = { "spread", "callbacks", "cache", "lean", "parent", "prewarm" };
        foreach (var method in methods)
        {
            for (int trial = 1; trial <= 3; trial++)
            {
                bool firstOptimized = trial == 2;
                yield return RunWave(method, trial, firstOptimized);
                if (results.Count == 0 || results[^1].recycledCount != Count) yield break;
                yield return RunWave(method, trial, !firstOptimized);
                if (results.Count == 0 || results[^1].recycledCount != Count) yield break;
            }
        }
        WriteResults();
        Debug.Log("ActivationBenchmark completed: " + results.Count + " waves");
        Application.Quit(results.Count == 36 ? 0 : 2);
    }

    IEnumerator WarmPool(GameObject prefab)
    {
        ActivationBenchmarkOptions.OptimizeCallbacks = false;
        PoolManager.Instance.Prewarm(prefab, Count);
        recycled = 0;
        SpawnChunk(prefab, 0, Count, false, true);
        if (!ValidateAlive()) { Fail("Warmup activation failed."); yield break; }
        for (int i = 0; i < Fps / 2; i++) yield return null;
        if (!KillBatch()) { Fail("Warmup death failed."); yield break; }
        yield return WaitForRecycle();
    }

    IEnumerator RunWave(string method, int trial, bool optimized)
    {
        var pool = PoolManager.Instance;
        GameObject prefab = optimized && method == "lean" ? leanRobotPrefab : robotPrefab;
        int width = optimized && method == "spread" ? 4 : Count;
        bool cached = optimized && method == "cache";
        ActivationBenchmarkOptions.OptimizeCallbacks = optimized && method == "callbacks";
        pool.ConfigureBenchmarkParent(prefab, optimized && method == "parent");
        var row = new WaveResult { method = method, trial = trial, variant = optimized ? "B" : "A", width = width };
        row.raw = method + "_T" + trial + "_" + row.variant + ".raw";

        if (method == "prewarm")
        {
            // 独立清掉这一批实例，但保留场景已经加载的模型和动画资源。
            pool.ClearBenchmarkPool(prefab);
            componentCache.Clear();
            yield return null;
            yield return null;
            long startPrewarm = Stopwatch.GetTimestamp();
            pool.Prewarm(prefab, Count);
            row.prewarmMs = Elapsed(startPrewarm);
            if (optimized)
            {
                long start = Stopwatch.GetTimestamp();
                SpawnChunk(prefab, 0, Count, false, false);
                row.hotPrepMs = Elapsed(start);
                // 确保首次 Start 和 OnEnable 都已执行。
                yield return null;
                yield return null;
                start = Stopwatch.GetTimestamp();
                foreach (var enemy in enemies)
                    if (!pool.Release(enemy.gameObject)) { Fail("Hot prewarm release failed."); yield break; }
                row.hotPrepMs += Elapsed(start);
                yield return null;
            }
        }

        recycled = 0;
        UnityEngine.Random.InitState(1729);
        Profiler.maxUsedMemory = 64 * 1024 * 1024;
        Profiler.logFile = Path.Combine(output, "Profiles", row.raw);
        Profiler.enableBinaryLog = true;
        Profiler.enabled = true;
        using (var gc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 1))
        using (var main = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 1))
        {
            for (int i = 0; i < 5; i++) yield return null;
            for (int from = 0; from < Count; from += width)
            {
                long frameStart = Stopwatch.GetTimestamp();
                pool.BeginBenchmarkSample(prefab);
                long spawnStart = Stopwatch.GetTimestamp();
                long lookupTicks = SpawnChunk(prefab, from, width, cached, false);
                double spawnMs = Elapsed(spawnStart);
                pool.EndBenchmarkSample();
                double activeMs = Milliseconds(pool.MeasuredActiveTicks);
                row.spawnTotal += spawnMs;
                row.spawnPeak = Math.Max(row.spawnPeak, spawnMs);
                row.activateTotal += activeMs;
                row.activatePeak = Math.Max(row.activatePeak, activeMs);
                row.parentTotal += Milliseconds(pool.MeasuredParentTicks);
                row.componentTotal += Milliseconds(lookupTicks);
                row.activeCalls += pool.MeasuredActiveCalls;
                row.parentCalls += pool.MeasuredParentCalls;
                row.spawnFrames++;
                yield return null;
                row.peakWall = Math.Max(row.peakWall, Elapsed(frameStart));
                SampleCounters(row, gc, main);
            }

            // 两个额外帧包含首轮 Start、动画和界面初始化产生的分配。
            for (int i = 0; i < 2; i++)
            {
                yield return null;
                SampleCounters(row, gc, main);
            }
            if (!ValidateAlive()) { Fail("Measured activation failed: " + row.raw); yield break; }
            for (int i = 2; i < Fps / 2; i++) yield return null;
            pool.BeginBenchmarkSample(prefab);
            if (!KillBatch()) { Fail("Measured death failed: " + row.raw); yield break; }
            yield return WaitForRecycle();
            pool.EndBenchmarkSample();
            row.releaseActive = Milliseconds(pool.MeasuredActiveTicks);
            row.releaseParent = Milliseconds(pool.MeasuredParentTicks);
            row.releaseActiveCalls = pool.MeasuredActiveCalls;
            row.releaseParentCalls = pool.MeasuredParentCalls;
        }
        Profiler.enabled = false;
        Profiler.enableBinaryLog = false;
        Profiler.logFile = "";

        row.recycledCount = recycled;
        row.activeAfter = FindObjectsOfType<Enemy>().Length;
        if (!FullyDrained() || row.activeCalls != Count || row.releaseActiveCalls != Count)
        {
            Fail("Invalid activation/recycling counts: " + row.raw);
            yield break;
        }
        results.Add(row);
        WriteResults();
        Debug.Log($"ActivationBench {method}/{trial}/{row.variant}: {row.spawnTotal:F3} ms, activation {row.activateTotal:F3} ms, GC {row.gcTotal} B");
        yield return null;
        yield return null;
    }

    long SpawnChunk(GameObject prefab, int from, int width, bool useCache, bool populateCache)
    {
        long lookupTicks = 0;
        using (SpawnMarker.Auto())
        {
            for (int i = from; i < from + width; i++)
            {
                var instance = PoolManager.Instance.Get(prefab, positions[i], Quaternion.identity);
                long start = Stopwatch.GetTimestamp();
                using (LookupMarker.Auto())
                {
                    if (useCache)
                    {
                        var entry = componentCache[instance];
                        enemies[i] = entry.enemy;
                        healths[i] = entry.health;
                    }
                    else
                    {
                        enemies[i] = instance.GetComponent<Enemy>();
                        healths[i] = instance.GetComponent<Health>();
                    }
                }
                lookupTicks += Stopwatch.GetTimestamp() - start;
                if (populateCache) componentCache[instance] = (enemies[i], healths[i]);
                enemies[i].OnSpawnFromPool();
            }
        }
        return lookupTicks;
    }

    static void SampleCounters(WaveResult row, ProfilerRecorder gc, ProfilerRecorder main)
    {
        if (!gc.Valid || gc.Count == 0) throw new InvalidOperationException("GC counter unavailable.");
        long allocated = gc.LastValue;
        row.gcTotal += allocated;
        row.gcPeak = Math.Max(row.gcPeak, allocated);
        if (main.Valid && main.Count > 0) row.peakMainThread = Math.Max(row.peakMainThread, main.LastValue / 1e6);
    }

    bool ValidateAlive()
    {
        for (int i = 0; i < Count; i++)
        {
            var enemy = enemies[i];
            if (enemy == null || !enemy.gameObject.activeInHierarchy || !enemy.GetComponent<NavMeshAgent>().isOnNavMesh ||
                healths[i].currentHealth != healths[i].MaxHealth) return false;
            var bar = enemy.GetComponentInChildren<HealthBar>(true);
            if (bar == null || !bar.GetComponent<Canvas>().enabled) return false;
            foreach (var rect in bar.GetComponentsInChildren<RectTransform>(true))
                if (rect.name == "Fill" && Mathf.Abs(rect.anchorMax.x - 1f) > 0.001f) return false;
        }
        return true;
    }

    bool KillBatch()
    {
        for (int i = 0; i < Count; i++)
        {
            if (!healths[i].TakeDamage(new DamageInfo(healths[i].MaxHealth, Vector3.forward))) return false;
            if (enemies[i].GetComponentInChildren<HealthBar>(true).GetComponent<Canvas>().enabled) return false;
            enemies[i].RecycleAfterDeath(onRecycled);
        }
        return true;
    }

    IEnumerator WaitForRecycle()
    {
        for (int f = 0; recycled < Count && f < 12 * Fps; f++) yield return null;
        yield return null;
        yield return null;
    }

    bool FullyDrained() => recycled == Count && FindObjectsOfType<Enemy>().Length == 0;

    bool BuildNavigation()
    {
        var source = new NavMeshBuildSource
        {
            shape = NavMeshBuildSourceShape.Box,
            transform = Matrix4x4.TRS(new Vector3(0f, -0.1f, 0f), Quaternion.identity, Vector3.one),
            size = new Vector3(40f, 0.2f, 40f), area = 0
        };
        var settings = NavMesh.GetSettingsByID(robotPrefab.GetComponent<NavMeshAgent>().agentTypeID);
        navigationData = NavMeshBuilder.BuildNavMeshData(settings, new List<NavMeshBuildSource> { source },
            new Bounds(Vector3.zero, new Vector3(44f, 8f, 44f)), Vector3.zero, Quaternion.identity);
        if (navigationData == null) return false;
        navigationInstance = NavMesh.AddNavMeshData(navigationData);
        if (!navigationInstance.valid) return false;
        for (int i = 0; i < Count; i++)
        {
            var candidate = new Vector3((i % 5 - 2) * 3.3f, 0f, (i / 5 - 1.5f) * 3.3f);
            if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 1f, NavMesh.AllAreas)) return false;
            positions[i] = hit.position;
        }
        return true;
    }

    void WriteResults()
    {
        using var writer = new StreamWriter(Path.Combine(output, "waves.csv"));
        writer.WriteLine("method,trial,variant,batch_width,spawn_frames,total_spawn_ms,peak_spawn_ms,total_activate_ms,peak_activate_ms,parent_ms,component_ms,activate_calls,parent_calls,deactivate_ms,release_parent_ms,deactivate_calls,release_parent_calls,gc_total_bytes,gc_peak_bytes,peak_wall_ms,peak_main_thread_ms,prewarm_ms,hot_prepare_ms,recycled,active_after,raw_file");
        foreach (var r in results)
            writer.WriteLine(string.Join(",", r.method, r.trial, r.variant, r.width, r.spawnFrames, Format(r.spawnTotal), Format(r.spawnPeak),
                Format(r.activateTotal), Format(r.activatePeak), Format(r.parentTotal), Format(r.componentTotal), r.activeCalls, r.parentCalls,
                Format(r.releaseActive), Format(r.releaseParent), r.releaseActiveCalls, r.releaseParentCalls, r.gcTotal, r.gcPeak,
                Format(r.peakWall), Format(r.peakMainThread), Format(r.prewarmMs), Format(r.hotPrepMs), r.recycledCount, r.activeAfter, r.raw));
    }

    void OnDestroy()
    {
        if (navigationInstance.valid) navigationInstance.Remove();
        if (navigationData != null) Destroy(navigationData);
    }

    static void Fail(string message)
    {
        Debug.LogError("ActivationBenchmark: " + message);
        Profiler.enabled = false;
        Application.Quit(2);
    }

    static double Milliseconds(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
    static double Elapsed(long start) => Milliseconds(Stopwatch.GetTimestamp() - start);
    static string Format(double value) => value.ToString("F6", CultureInfo.InvariantCulture);
    static string Argument(string prefix)
    {
        foreach (string argument in Environment.GetCommandLineArgs())
            if (argument.StartsWith(prefix, StringComparison.Ordinal)) return argument.Substring(prefix.Length);
        return null;
    }
}
