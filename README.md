# RobotArena

**[实机录像 · 1 分 05 秒](https://raw.githubusercontent.com/Patrick-Star-Von/RobotArena/main/Captures/RobotArena-Gameplay.mp4)**　·　[下载 1080p 原片](https://github.com/Patrick-Star-Von/RobotArena/releases/download/v1.1.0/RobotArena-Gameplay-1080p.mp4)　·　[Windows x64 试玩版 v1.1.0](https://github.com/Patrick-Star-Von/RobotArena/releases/download/v1.1.0/RobotArena-Windows-x64.zip)

[![第三波实战片段 · 斧击、狙击预警与机械傀儡](Captures/RobotArena-Combat.webp)](https://raw.githubusercontent.com/Patrick-Star-Von/RobotArena/main/Captures/RobotArena-Gameplay.mp4)

<sub>点击动图打开完整录像。00:07 第一波近战　·　00:26 利用掩体周旋　·　00:41 选择强化　·　00:47 机械傀儡与狙击兵夹击</sub>

下载 ZIP 后完整解压，双击 `RobotArena.exe` 即可开始游戏，无需安装 Unity。

基于 Unity URP 的 Windows 第三人称 Roguelite 动作游戏客户端实习作品。玩家在科幻竞技场中与多种敌人交战，每波开始前从随机强化中选择两项，清空全部波次后获胜。

![RobotArena 实际战斗画面](Captures/RobotArena-Gameplay.png)

## 主要功能

- **角色与战斗**　CharacterController 移动、玩家逻辑状态机、攻击动画事件、连招、受击硬直、击退、霸体、四向受击动画及武器切换。
- **敌人 AI**　NavMesh 寻路、视野与奔跑感知、机器人与机械傀儡的近战攻击、狙击兵瞄准与可躲避弹道、死亡溶解。
- **Roguelite 强化**　开局及每波前随机三选二，数值强化通过 PlayerStats 生效，半血增伤及击杀回血通过可重建的命中结算链处理。
- **战斗流程**　Wave 配置、生成点、安全的分帧刷怪、对象池复用、胜负判定及重新开始。
- **客户端系统**　Unity Input System 改键及保存、UGUI 与暂停菜单、Audio Mixer 音量设置、Cinemachine 震动、武器拖尾和伤害数字。

## 运行方式

- Unity **2022.3.62f3c1**，URP 14.0.12，Windows x64。
- 在 Unity Hub 中添加仓库根目录并打开，等待 Package Manager 和资源导入完成。
- 打开 `Assets/Scenes/MainMenu.unity` 进入 Play Mode。项目已配置 MainMenu 和 Battle 两个正式构建场景。
- 打包 Windows x64 时，先在 `Window > Asset Management > Addressables > Groups` 中执行 `Build > New Build > Default Build Script`，再通过 `File > Build Settings` 构建。发布时保留 `RobotArena_Data/StreamingAssets/aa` 下的本地资源。
- 默认操作为 WASD 移动、Shift 奔跑、鼠标转动镜头、左键攻击、Esc 暂停。可在游戏设置中改键。

## 代码导航

| 模块 | 主要入口 |
| --- | --- |
| 玩家状态机 | [Player](Assets/Code/Player/Player.cs)、[PlayerAttackState](Assets/Code/Player/PlayerAttackState.cs) |
| 战斗与伤害 | [PlayerCombat](Assets/Code/Player/PlayerCombat.cs)、[Weapon](Assets/Code/Combat/Weapon.cs)、[Health](Assets/Code/Combat/Health.cs) |
| 强化与命中结算 | [WaveUpgrades](Assets/Code/Mgrs/WaveUpgrades.cs)、[PlayerStats](Assets/Code/Player/PlayerStats.cs)、[IHitResolver](Assets/Code/Combat/IHitResolver.cs) |
| 敌人 AI | [Enemy](Assets/Code/Enemy/Enemy.cs)、[EnemySniper](Assets/Code/Enemy/EnemySniper.cs) |
| 对象池与战斗波次 | [PoolManager](Assets/Code/Mgrs/PoolManager.cs)、[BattleManager](Assets/Code/Mgrs/BattleManager.cs) |
| 输入与界面 | [InputManager](Assets/Code/Player/InputManager.cs)、[UI](Assets/Code/UI) |

## 性能优化与对照实验

使用真实预制体、Windows Development Build 与 Unity Profiler 进行对象池压力测试。表中为各组多轮实测的中位数。

| 测试对象 | 优化前 | 优化后 | 耗时降幅 |
| --- | ---: | ---: | ---: |
| 单发子弹生成与发射 | 57.83 μs | 18.73 μs | 67.6% |
| 同帧生成 20 只机器人 | 11.80 ms | 8.76 ms | 25.8% |
| 同帧生成 20 只机械傀儡 | 10.95 ms | 9.23 ms | 15.7% |
| 同帧生成 20 只狙击兵 | 17.18 ms | 10.05 ms | 41.5% |
| 20 只机器人分帧生成（1920×1080） | 9.17 ms | 2.79 ms | 单帧峰值 69.6% |

池化后，三类敌人的初始化 GC Alloc 分别降低 76.2%、93.1%、79.4%。子弹压力测试中 30 秒 GC Alloc 由 840,000 B 降至 0 B。后续细分计时定位到 SetActive 与 Animator 重置的开销，并验证了分帧、回调、组件缓存、层级、SetParent 与首次激活预热六种策略。

分帧生成已接入正式 BattleManager。默认每帧最多生成 4 只敌人，正式场景两轮完整流程验证通过，第二波实际为 4+2，第三波为 4+1。以上数据来自独立压力测试或正式场景验证，测试条件与限制详见报告。

| 性能专题 | 阅读报告 |
| --- | --- |
| 子弹对象池 | [PoolBenchmarkReport](Captures/PoolBenchmark/PoolBenchmarkReport.md) |
| 三种敌人对象池 | [EnemyPoolBenchmarkReport](Captures/EnemyPoolBenchmark/EnemyPoolBenchmarkReport.md) |
| 机器人生成耗时分解 | [RobotSpawnBreakdownReport](Captures/EnemyPoolBreakdown/RobotSpawnBreakdownReport.md) |
| Animator.Rebind 对照 | [RebindComparisonReport](Captures/RebindComparison/RebindComparisonReport.md) |
| 六项激活优化 | [ActivationOptimizationReport](Captures/ActivationOptimization/ActivationOptimizationReport.md) |
| 正式战斗验证 | [BattleSpawnValidation](Captures/BattleSpawnValidation/Report.md) |

![子弹实验](Captures/PoolBenchmark/pool-comparison.png)

![敌人实验](Captures/EnemyPoolBenchmark/enemy-pool-comparison.png)

### Addressables 资源管理与异步预热

开局只加载第一波需要的机器人。当前波全部刷出后，[BattleManager](Assets/Code/Mgrs/BattleManager.cs) 提前加载下一波的敌人，[PoolManager](Assets/Code/Mgrs/PoolManager.cs) 用 `Object.InstantiateAsync` 批量创建缺少的实例。

- **资源分包**　用 Build Layout 检查跨包重复依赖，将三种敌人共用的 12 项资源提取到 `EnemyShared`，三个预制体各自独立打包。
- **加载与释放**　波次通过 `AssetReferenceGameObject` 引用敌人预制体。按 GUID 复用加载句柄，直到退出战斗再统一释放。
- **对象池容量**　提前准备时计入已借出的实例，下一波选卡前再检查空闲数量。如果上一波敌人还在溶解，就异步补齐缺口，避免在刷怪时集中创建。

#### 共享资源分包对比

两组都使用 Addressables，只改变资源分组。体积统计覆盖全部本地 AssetBundle，内存取开局选卡时的中位数。

| 指标 | 独立分包 | 提取共享依赖 | 降幅 |
| --- | ---: | ---: | ---: |
| 跨包重复资源文件 | 13 | 0 | 100% |
| 本地 AssetBundle 总体积 | 7.04 MiB | 5.89 MiB | 16.3% |
| 开局纹理内存 | 19.27 MiB | 16.48 MiB | 14.5% |

#### 异步实例化对比

预制体已加载，每轮从空池开始，创建 20 只机器人并入池。使用 Windows x64 Development Build，1920 × 1080，目标 60 FPS。共 128 轮正式实验，累计创建 2,560 个实例。

| 实例化方式 | 总预热耗时中位数 | 单帧主线程预热峰值中位数 |
| --- | ---: | ---: |
| 同帧同步创建 20 只 | 5.85 ms | 5.85 ms |
| 每帧同步创建 1 只 | 317.33 ms | 0.91 ms |
| 异步批量创建 20 只 | 18.79 ms | 2.24 ms |

与同帧同步创建相比，异步批量创建的单帧主线程预热峰值降低 **61.7%**。与每帧创建 1 只相比，预热等待时间缩短 **94.1%**。因此项目在上一波战斗期间异步准备下一波，给实例化留出时间。

本机 Unity 的默认整合预算为 2 ms，与显式设置 2 ms 的实验组配置相同，表中合并这两组的 64 轮样本。上述耗时仅覆盖预热阶段，完整进场还包括场景加载、资源读取和界面初始化。

#### 性能报告与原始数据

- [共享依赖提取与重复资源分析](Captures/AddressablesBenchmark/AddressablesBenchmarkReport.md)
- [直接引用、独立分包与共享分包压力测试](Captures/AddressablesStress/Report.md)
- [按波次加载与每帧预热 1 只的对照实验](Captures/WavePreload/Report.md)
- [四种实例化方案对照实验](Captures/InstantiateBenchmark/Report.md) · [汇总 CSV](Captures/InstantiateBenchmark/summary.csv) · [逐帧 CSV](Captures/InstantiateBenchmark/frames.csv)

### 原始数据及复现

`Captures/` 中保留实验报告、CSV、图表、测试环境及 Profiler 原始采样。为控制仓库体积，原始 `.raw` 按原相对路径无损压缩为 `.raw.gz`，解压后可在 Unity Profiler 中加载。例如在安装 Python 的终端中执行以下命令。

```powershell
python -m gzip -d Captures/BattleSpawnValidation/wave1-spawn.raw.gz
```

`Assets/Code/Benchmarks/`、`Assets/Editor/` 保存基础测试脚本和 Windows 打包入口。`Captures/ActivationOptimization/TestSources/` 保存临时测试副本中的优化代码。各报告列出了具体测试条件、原始数据位置及复现方式。重复的测试程序、运行日志及 Unity 导入缓存仅保留于本机，仓库中的打包脚本可用于重建测试程序。

## 素材和仓库范围

工程含第三方 Unity Asset Store 素材及插件，保留其原有授权与权利归属。本仓库为私有开发及个人作品集存档，第三方素材的使用与分发须遵循各自授权条款。
