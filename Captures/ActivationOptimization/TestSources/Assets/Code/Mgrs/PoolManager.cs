using System;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

public class PoolManager : SingletonMono<PoolManager>
{
    // 预制体 -> 空闲实例。不同预制体即使同名，也各用一个栈。
    readonly Dictionary<GameObject, Stack<GameObject>> pools = new();
    // 只记录已借出的实例，归还时用它找到原来的池。
    readonly Dictionary<GameObject, GameObject> rentedFrom = new();
    Transform storage;
    Transform stableStorage;
    readonly HashSet<GameObject> stablePrefabs = new();
    static readonly ProfilerMarker ActivateMarker = new(ProfilerCategory.Scripts, "ActivationBench.SetActive");
    static readonly ProfilerMarker ParentMarker = new(ProfilerCategory.Scripts, "ActivationBench.SetParent");

    GameObject measuredPrefab;
    public long MeasuredActiveTicks { get; private set; }
    public long MeasuredParentTicks { get; private set; }
    public int MeasuredActiveCalls { get; private set; }
    public int MeasuredParentCalls { get; private set; }

    protected override void Awake()
    {
        base.Awake();
        if (Instance != this) return;

        // 在未激活的父节点下创建，避免预热时提前触发 OnEnable。
        storage = new GameObject("PoolStorage").transform;
        storage.gameObject.SetActive(false);
        storage.SetParent(transform, false);
        stableStorage = new GameObject("ActivePoolStorage").transform;
        stableStorage.SetParent(transform, false);
    }

    Stack<GameObject> GetPool(GameObject prefab)
    {
        if (prefab == null) throw new ArgumentNullException(nameof(prefab));
        if (!pools.TryGetValue(prefab, out var pool))
        {
            pool = new Stack<GameObject>();
            pools.Add(prefab, pool);
        }
        return pool;
    }

    GameObject CreateInstance(GameObject prefab)
    {
        var instance = Instantiate(prefab, storage);
        instance.SetActive(false);
        if (stablePrefabs.Contains(prefab)) instance.transform.SetParent(stableStorage, false);
        return instance;
    }

    // 补足到指定的空闲数量，重复调用不会反复创建同一批对象。
    public void Prewarm(GameObject prefab, int count)
    {
        var pool = GetPool(prefab);
        while (pool.Count < count)
            pool.Push(CreateInstance(prefab));
    }

    public GameObject Get(GameObject prefab)
    {
        return Get(prefab, Vector3.zero, Quaternion.identity);
    }

    public GameObject Get(GameObject prefab, Vector3 position, Quaternion rotation, Transform parent = null)
    {
        var pool = GetPool(prefab);
        GameObject instance = null;
        while (pool.Count > 0 && instance == null)
            instance = pool.Pop();

        if (instance == null)
            instance = CreateInstance(prefab);

        // OnEnable 可能立刻读取位置或归还实例，因此激活放在最后。
        bool stable = parent == null && stablePrefabs.Contains(prefab);
        SetMeasuredParent(instance, stable ? stableStorage : parent, stable, prefab);
        instance.transform.SetPositionAndRotation(position, rotation);
        instance.transform.localScale = prefab.transform.localScale;
        rentedFrom.Add(instance, prefab);
        SetMeasuredActive(instance, true, prefab);
        return instance;
    }

    public bool Release(GameObject instance)
    {
        if (instance == null || !rentedFrom.TryGetValue(instance, out var prefab))
            return false;

        // 先移除借出记录，防止 OnDisable 里再次归还。
        rentedFrom.Remove(instance);
        SetMeasuredActive(instance, false, prefab);
        bool stable = stablePrefabs.Contains(prefab);
        SetMeasuredParent(instance, stable ? stableStorage : storage, stable, prefab);
        pools[prefab].Push(instance);
        return true;
    }

    // 仅用于隔离实验：在没有借出对象时切换该预制体的默认父节点。
    public void ConfigureBenchmarkParent(GameObject prefab, bool stable)
    {
        foreach (var rented in rentedFrom.Values)
            if (rented == prefab) throw new InvalidOperationException("Pool is not empty of rented instances.");
        if (stablePrefabs.Contains(prefab) == stable) return;
        if (stable) stablePrefabs.Add(prefab);
        else stablePrefabs.Remove(prefab);
        foreach (var instance in GetPool(prefab))
            instance.transform.SetParent(stable ? stableStorage : storage, false);
    }

    public void ClearBenchmarkPool(GameObject prefab)
    {
        foreach (var rented in rentedFrom.Values)
            if (rented == prefab) throw new InvalidOperationException("Cannot clear a borrowed pool.");
        if (pools.TryGetValue(prefab, out var pool))
            while (pool.Count > 0) Destroy(pool.Pop());
        pools.Remove(prefab);
        stablePrefabs.Remove(prefab);
    }

    public void BeginBenchmarkSample(GameObject prefab)
    {
        measuredPrefab = prefab;
        MeasuredActiveTicks = 0;
        MeasuredParentTicks = 0;
        MeasuredActiveCalls = 0;
        MeasuredParentCalls = 0;
    }

    public void EndBenchmarkSample() => measuredPrefab = null;

    void SetMeasuredActive(GameObject instance, bool active, GameObject prefab)
    {
        if (measuredPrefab != prefab)
        {
            instance.SetActive(active);
            return;
        }
        long start = Stopwatch.GetTimestamp();
        using (ActivateMarker.Auto()) instance.SetActive(active);
        MeasuredActiveTicks += Stopwatch.GetTimestamp() - start;
        MeasuredActiveCalls++;
    }

    void SetMeasuredParent(GameObject instance, Transform parent, bool skipIfSame, GameObject prefab)
    {
        if (skipIfSame && instance.transform.parent == parent) return;
        if (measuredPrefab != prefab)
        {
            instance.transform.SetParent(parent, false);
            return;
        }
        long start = Stopwatch.GetTimestamp();
        using (ParentMarker.Auto()) instance.transform.SetParent(parent, false);
        MeasuredParentTicks += Stopwatch.GetTimestamp() - start;
        MeasuredParentCalls++;
    }
}
