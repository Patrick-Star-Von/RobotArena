using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.AI;

public class BattleManager : MonoBehaviour
{
    [Serializable]
    public class EnemyGroup
    {
        public Enemy prefab;
        [Min(1)] public int count = 1;
    }

    [Serializable]
    public class Wave
    {
        public List<EnemyGroup> enemyGroups = new();
    }

    [Header("波次配置")]
    [Tooltip("列表长度就是总波数，每一波可以添加多组敌人。")]
    [SerializeField] List<Wave> waves = new();
    [SerializeField, Min(0f)] float waveInterval = 3f;
    [Tooltip("同一帧最多生成的敌人数量，达到上限后下一帧继续刷新。")]
    [SerializeField, Min(1)] int maxSpawnsPerFrame = 4;
    [SerializeField] WaveUpgrades waveUpgrades;

    [Header("敌人刷新点")]
    [SerializeField] Transform[] spawnPoints;

    public int CurrentWave { get; private set; }
    public int TotalWaves => waves.Count;
    public int AliveCount => alive.Count;
    public bool IsVictory { get; private set; }
    public bool IsDefeat { get; private set; }
    public event Action<int> OnWaveStarted;
    public event Action OnVictory;

    readonly List<Health> alive = new();
    readonly HashSet<Enemy> pendingRecycle = new();
    readonly List<Vector3> positions = new();
    static readonly ProfilerMarker SpawnMarker = new(ProfilerCategory.Scripts, "BattleManager.SpawnEnemy");
    Health player;
    int nextPoint;

    IEnumerator Start()
    {
        var character = PlayerManager.Instance.Player;
        player = character.GetComponent<Health>();
        if (!ValidateSetup()) yield break;
        if (PoolManager.Instance == null)
        {
            Debug.LogError("战斗场景需要 PoolManager。", this);
            yield break;
        }
        PrewarmEnemies();
        player.OnDeath += LoseBattle;

        for (int i = 0; i < waves.Count; i++)
        {
            if (i > 0) yield return new WaitForSeconds(waveInterval);
            if (waveUpgrades != null)
                yield return waveUpgrades.ChooseAndApply(character, i + 1);

            CurrentWave = i + 1;
            OnWaveStarted?.Invoke(CurrentWave);
            Debug.Log($"第 {CurrentWave}/{TotalWaves} 波开始", this);

            int spawnFrame = -1;
            int spawnedThisFrame = 0;
            int frameLimit = Mathf.Max(1, maxSpawnsPerFrame);
            foreach (var group in waves[i].enemyGroups)
            {
                for (int n = 0; n < group.count; n++)
                {
                    Vector3 position;
                    while (true)
                    {
                        if (spawnFrame != Time.frameCount)
                        {
                            spawnFrame = Time.frameCount;
                            spawnedThisFrame = 0;
                        }

                        if (Time.timeScale <= 0f || spawnedThisFrame >= frameLimit)
                        {
                            yield return null;
                            continue;
                        }

                        if (TryGetSpawnPosition(out position)) break;
                        yield return new WaitForSeconds(0.2f);
                    }

                    using (SpawnMarker.Auto()) Spawn(group.prefab, position);
                    spawnedThisFrame++;
                }
            }

            // 这一波全部刷出后才开始判断清场，避免生成中途杀光敌人而跳波。
            while (AliveCount > 0) yield return null;
        }

        // 最后一波的敌人全部播放完死亡表现并回池后，才开启胜利结算。
        while (pendingRecycle.Count > 0) yield return null;
        IsVictory = true;
        player.OnDeath -= LoseBattle;
        // 清理最后一击的武器判定，避免结算时点击按钮也触发攻击。
        character.EnterMoveState();
        character.enabled = false;
        OnVictory?.Invoke();
        Debug.Log("全部波次已清空，战斗胜利。", this);
    }

    bool ValidateSetup()
    {
        foreach (var point in spawnPoints)
        {
            if (point != null && NavMesh.SamplePosition(point.position, out var hit, 1f, NavMesh.AllAreas))
                positions.Add(hit.position);
        }

        if (positions.Count == 0 || TotalWaves == 0)
        {
            Debug.LogError("请配置至少一波敌人和一个位于 NavMesh 上的敌人刷新点。", this);
            return false;
        }

        for (int i = 0; i < TotalWaves; i++)
        {
            var groups = waves[i].enemyGroups;
            if (groups.Count == 0 || groups.Exists(g => g.prefab == null || g.count < 1 ||
                !g.prefab.gameObject.activeSelf || !g.prefab.GetComponent<Health>()))
            {
                Debug.LogError($"第 {i + 1} 波配置无效。请指定已启用且带 Health 的敌人预制体，数量至少为 1。", this);
                return false;
            }
        }
        return true;
    }

    void PrewarmEnemies()
    {
        // 按预制体统计单波最大的需求量，同一波的同类分组需要相加。
        var peakCounts = new Dictionary<Enemy, int>();
        foreach (var wave in waves)
        {
            var waveCounts = new Dictionary<Enemy, int>();
            foreach (var group in wave.enemyGroups)
            {
                waveCounts.TryGetValue(group.prefab, out int count);
                waveCounts[group.prefab] = count + group.count;
            }

            foreach (var entry in waveCounts)
            {
                peakCounts.TryGetValue(entry.Key, out int peak);
                peakCounts[entry.Key] = Mathf.Max(peak, entry.Value);
            }
        }

        foreach (var entry in peakCounts)
            PoolManager.Instance.Prewarm(entry.Key.gameObject, entry.Value);
    }

    bool TryGetSpawnPosition(out Vector3 position)
    {
        // 轮换刷新点。全部被占用时等待空位，不把新敌人叠在其他角色身上。
        for (int i = 0; i < positions.Count; i++)
        {
            position = positions[nextPoint];
            nextPoint = (nextPoint + 1) % positions.Count;
            if ((player.Position - position).sqrMagnitude < 1f) continue;
            bool occupied = false;
            foreach (var enemy in alive)
            {
                if ((enemy.Position - position).sqrMagnitude >= 1f) continue;
                occupied = true;
                break;
            }
            if (!occupied) return true;
        }

        position = default;
        return false;
    }

    void Spawn(Enemy prefab, Vector3 position)
    {
        Vector3 direction = player.Position - position;
        direction.y = 0f;
        var instance = PoolManager.Instance.Get(prefab.gameObject, position, Quaternion.LookRotation(direction));
        var enemy = instance.GetComponent<Enemy>();
        enemy.OnSpawnFromPool();
        var health = enemy.GetComponent<Health>();
        alive.Add(health);
        health.OnDeath += RemoveEnemy;
        enemy.EnterCombat();

        // 死亡时立即从存活名单移除，表现播放结束后才回池。
        void RemoveEnemy()
        {
            health.OnDeath -= RemoveEnemy;
            alive.Remove(health);
            pendingRecycle.Add(enemy);
            enemy.RecycleAfterDeath(() => pendingRecycle.Remove(enemy));
        }
    }

    void LoseBattle()
    {
        IsDefeat = true;
        StopAllCoroutines();
        Debug.Log("玩家阵亡，停止刷新。", this);
    }

    void OnDestroy()
    {
        if (player != null) player.OnDeath -= LoseBattle;
    }
}
