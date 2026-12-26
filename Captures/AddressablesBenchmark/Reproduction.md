# 如何复测敌人共享资源

[返回实验报告](AddressablesBenchmarkReport.md)

## 在编辑器中检查正式方案

打开 `Window → Asset Management → Addressables → Groups`。选中 `Enemies` 可看到三个敌人按条目分包，选中 `EnemyShared` 可看到 12 个资源合包。使用 `Build → New Build → Default Build Script`，然后从 `Window → Asset Management → Addressables → Addressables Report` 查看依赖和重复项。也可直接读取本目录的两份 Build Layout JSON。

手动测试本地 AB 包时，Groups 的 `Play Mode Script` 可选 `Use Existing Build`。使用 `Use Asset Database` 时，编辑器直接读取工程资源，无法验证打出的包。

## 在工程副本复测

下面两段 C# 仅用于独立的实验工程。A 组构建会在副本里移除 `EnemyShared` 分组配置，B 组再按清单创建。两个命令都不改变原始材质或模型。不要把测试脚本加入用于交付的工程。

1. 复制当前工程的 `Assets`、`Packages`、`ProjectSettings` 到独立目录。保持 Windows x64、场景顺序和三波配置不变。关闭副本编辑器。
2. 把本目录的 [shared.txt](shared.txt) 复制到副本根目录，在同一层创建空的 `RATest.marker` 作为运行保护。将下面两个代码块保存到副本中指定路径。
3. 在副本根目录的 PowerShell 中执行构建。将 Unity 路径改为本机 2022.3.62f3c1 的安装路径。每次等到日志出现 `ABTEST BUILD PASS` 和进程正常退出再开始下一次。测试器手动构建 Addressables 后关闭重复构建，正式工程随 Player 一起构建。

```powershell
$unity = 'D:\Unity\2022.3.62f3c1\Editor\Unity.exe'
foreach ($mode in @('A','B')) {
    $arguments = "-batchmode -nographics -quit -projectPath `"$PWD`" -buildTarget Win64 -logFile `"$PWD\build-$mode.log`" -executeMethod AddressablesABBuild.Player$mode"
    $process = Start-Process -FilePath $unity -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw "Build failed $mode" }
}
```

4. 在同一副本根目录执行以下命令。每个进程退出后检查 `status.txt` 和日志。使用新的结果目录避免覆盖先前的实验。

```powershell
foreach ($name in @('A1','B1','B2','A2','A3','B3','A_combat','B_combat')) {
    $mode = $name.Substring(0,1)
    $folder = Join-Path $PWD "Result\$name"
    if (Test-Path -LiteralPath $folder) { throw "Trial exists $folder" }
    New-Item -ItemType Directory -Path $folder | Out-Null
    $build = Join-Path $PWD "Result\$mode\Build"
    $arguments = "-screen-fullscreen 0 -screen-width 1920 -screen-height 1080 -force-d3d11 -noaudio -logFile `"$folder\player.log`" -abProbe `"$folder`""
    if ($name.EndsWith('_combat')) { $arguments += ' -abCombat' }
    $process = Start-Process -FilePath "$build\RobotArena.exe" -ArgumentList $arguments -WorkingDirectory $build -WindowStyle Hidden -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw "Trial failed $name" }
    Get-Content -LiteralPath "$folder\status.txt"
}
```

5. 对 `Result/A` 和 `Result/B` 的 `Build/RobotArena_Data/StreamingAssets/aa` 递归求和。分别计算全部文件和仅后缀为 `.bundle` 的文件。用 `layout.json` 的 `DuplicatedAssets` 统计重复文件，以其下的 `DuplicatedObjects` 数量统计重复子对象。不要把同一个 FBX 中不同的网格一律计作重复。
6. 每轮分别取 `menu.csv` 和 `battle.csv` 中相同字段的中位数，差值为该轮内存增量。对三轮数值再取中位数。只用数字后缀的 6 轮做内存统计，另外两轮看三波生成和回收日志。资源包哈希会随工程路径、设置和 Unity 版本改变。

## Assets/Editor/AddressablesABBuild.cs

```csharp
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.AddressableAssets.Build.Layout;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;

public static class AddressablesABBuild
{
    public static void InspectA() => Build("A",false);
    public static void PlayerA() => Build("A",true);
    public static void PlayerB() => Build("B",true);
    public static void InspectB() => Build("B",false);

    static void Build(string mode,bool buildPlayer)
    {
        if(!Application.isBatchMode || !File.Exists("RATest.marker")) throw new Exception("Isolated project required");
        string dest="Result/"+mode;
        Directory.CreateDirectory(dest);
        var s=AddressableAssetSettingsDefaultObject.Settings;
        var enemies=s.FindGroup("Enemies");
        if(enemies.entries.Count!=3 || enemies.GetSchema<BundledAssetGroupSchema>().BundleMode!=BundledAssetGroupSchema.BundlePackingMode.PackSeparately) throw new Exception("Enemies group mismatch");
        var shared = s.FindGroup("EnemyShared");
        if(mode=="B")
        {
            if(shared==null) shared=s.CreateGroup("EnemyShared",false,false,true,enemies.Schemas);
            var schema=shared.GetSchema<BundledAssetGroupSchema>();
            schema.BundleMode=BundledAssetGroupSchema.BundlePackingMode.PackTogether;
            EditorUtility.SetDirty(schema);
            foreach(string path in File.ReadAllLines("shared.txt").Where(p=>!string.IsNullOrWhiteSpace(p)))
            {
                var guid=AssetDatabase.AssetPathToGUID(path.Trim());
                if(string.IsNullOrEmpty(guid)) throw new Exception(path);
                s.CreateOrMoveEntry(guid,shared).SetAddress(path.Trim());
            }
        }
        else if(shared!=null) s.RemoveGroup(shared);
        s.BuildAddressablesWithPlayerBuild=AddressableAssetSettings.PlayerBuildOption.DoNotBuildWithPlayer;
        EditorUtility.SetDirty(s);
        AssetDatabase.SaveAssets();
        ProjectConfigData.GenerateBuildLayout=true;
        ProjectConfigData.BuildLayoutReportFileFormat=ProjectConfigData.ReportFileFormat.JSON;
        AddressableAssetSettings.CleanPlayerContent(s.ActivePlayerDataBuilder);
        AddressableAssetSettings.BuildPlayerContent(out AddressablesPlayerBuildResult result);
        if(!string.IsNullOrEmpty(result.Error)) throw new Exception(result.Error);
        var latest=Directory.GetFiles(Addressables.BuildReportPath, "buildlayout*.json").OrderByDescending(p=>File.GetLastWriteTimeUtc(p)).First();
        File.Copy(latest,dest+"/layout.json",true);
        var layout=BuildLayout.Open(latest,true,true);
        var rows=new List<string>{"group\tbundle\tkind\tguid\tasset\tserializedBytes\tstreamedBytes"};
        foreach(var g in layout.Groups)
        foreach(var b in g.Bundles)
        foreach(var f in b.Files)
        {
            foreach(var a in f.Assets) rows.Add($"{g.Name}\t{b.Name}\texplicit\t{a.Guid}\t{a.AssetPath}\t{a.SerializedSize}\t{a.StreamedSize}");
            foreach(var a in f.OtherAssets) rows.Add($"{g.Name}\t{b.Name}\timplicit\t{a.AssetGuid}\t{a.AssetPath}\t{a.SerializedSize}\t{a.StreamedSize}");
        }
        File.WriteAllLines(dest+"/layout.tsv",rows);
        Debug.Log("ABTEST layout ready "+mode+" "+rows.Count);
        if(!buildPlayer) return;
        var r=BuildPipeline.BuildPlayer(new BuildPlayerOptions{
            scenes=new[]{"Assets/Scenes/MainMenu.unity","Assets/Scenes/Battle.unity"},
            target=BuildTarget.StandaloneWindows64,
            options=BuildOptions.Development | BuildOptions.DetailedBuildReport | BuildOptions.CleanBuildCache,
            locationPathName=dest+"/Build/RobotArena.exe"
        });
        if(r.summary.result != BuildResult.Succeeded) throw new Exception("Windows Build failed");
        var sources = new HashSet<string>(rows.Skip(1).Select(row=>row.Split('\t')[4]));
        var packed = new List<string>{"asset\tpackedBytes"};
        foreach(var a in r.packedAssets.SelectMany(p=>p.contents).Where(p=>sources.Contains(p.sourceAssetPath)).GroupBy(p=>p.sourceAssetPath))
            packed.Add(a.Key+"\t"+a.Sum(p=>(long)p.packedSize));
        File.WriteAllLines(dest+"/in-player.tsv",packed);
        Debug.Log("ABTEST BUILD PASS "+mode);
    }
}
```

## Assets/AddressablesABProbe.cs

```csharp
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

public class AddressablesABProbe : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Begin()
    {
        string[] args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args,"-abProbe");
        if(i<0) return;
        var obj = new GameObject("AB Runtime Measurements");
        DontDestroyOnLoad(obj);
        var probe = obj.AddComponent<AddressablesABProbe>();
        probe.folder = args[i+1];
        probe.testCombat = args.Contains("-abCombat");
    }

    string folder;
    bool testCombat;
    bool done;
    float startedAt;
    const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
    const int N = 61;
    readonly long[] used = new long[N];
    readonly long[] reserved = new long[N];
    readonly long[] heap = new long[N];
    readonly long[] texture = new long[N];
    readonly long[] gfx = new long[N];
    void Update()
    {
        if (!done && Time.realtimeSinceStartup - startedAt > 95) Stop("TIMEOUT");
    }

    void Stop(string msg)
    {
        if(done) return;
        done=true;
        File.WriteAllText(Path.Combine(folder,"status.txt"),msg);
        Debug.Log("ABPROBE "+msg);
        Application.Quit(msg.StartsWith("PASS")?0:2);
    }

    IEnumerator Measure(string name)
    {
        yield return Resources.UnloadUnusedAssets();
        GC.Collect();
        for(int i=0;i<60;i++) yield return null;
        for(int i=0;i<N;i++)
        {
            yield return null;
            used[i]=Profiler.GetTotalAllocatedMemoryLong();
            reserved[i]=Profiler.GetTotalReservedMemoryLong();
            heap[i]=Profiler.GetMonoUsedSizeLong();
            texture[i]=(long)Texture.currentTextureMemory;
            gfx[i]=Profiler.GetAllocatedMemoryForGraphicsDriver();
        }
        var rows=new List<string>{"sample,allocated,reserved,mono,texture,graphics"};
        for(int i=0;i<N;i++) rows.Add($"{i},{used[i]},{reserved[i]},{heap[i]},{texture[i]},{gfx[i]}");
        File.WriteAllLines(Path.Combine(folder,name+".csv"),rows);
        Debug.Log("ABPROBE sampled "+name);
    }

    void ObjectsOf<T>(List<string> rows) where T:UnityEngine.Object
    {
        foreach(var obj in Resources.FindObjectsOfTypeAll<T>())
            rows.Add(typeof(T).Name+"\t"+obj.name.Replace("\t"," ").Replace("\n"," ")+"\t"+obj.GetInstanceID()+"\t"+Profiler.GetRuntimeMemorySizeLong(obj));
    }

    IEnumerator Start()
    {
        startedAt=Time.realtimeSinceStartup;
        Application.runInBackground=true;
        QualitySettings.vSyncCount=0;
        Application.targetFrameRate=60;
        Directory.CreateDirectory(folder);
        string environment = $"{Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType} {SystemInfo.graphicsDeviceName} {SystemInfo.processorType} {Application.unityVersion} {Application.isEditor}";
        File.WriteAllText(Path.Combine(folder,"environment.txt"),environment);
        Debug.Log("ABPROBE "+environment);
        if(Screen.width!=1920 || Screen.height!=1080) {Stop("Resolution mismatch");yield break;}
        yield return Measure("menu");
        var baseline = AssetBundle.GetAllLoadedAssetBundles().Select(b=>b.name).ToArray();
        FindObjectOfType<MainMenu>().StartGame();
        while(SceneManager.GetActiveScene().name!="Battle"||Time.timeScale!=0) yield return null;
        var m=FindObjectOfType<BattleManager>();
        var field=typeof(BattleManager).GetField("enemyHandles",Flags);
        var h=(Dictionary<string,AsyncOperationHandle<GameObject>>)field.GetValue(m);
        var pool=FindObjectsOfType<Enemy>(true);
        string counts=string.Join(" ",pool.GroupBy(o=>o.name).OrderBy(g=>g.Key).Select(g=>g.Key+"="+g.Count()));
        Debug.Log("ABPROBE pool "+counts+" handles="+h.Count);
        if(h.Count!=3||h.Values.Any(v=>!v.IsValid()||v.Status!=AsyncOperationStatus.Succeeded)||pool.Length!=7||pool.Any(e=>e.gameObject.activeInHierarchy)||
           pool.Count(e=>e.name.StartsWith("Enemy_robot"))!=4||pool.Count(e=>e.name.StartsWith("Enemy_sniper"))!=2||pool.Count(e=>e.name.StartsWith("Enemy_MechanicalGolem_01"))!=1)
        {Stop("Wrong prewarm "+counts);yield break;}
        foreach(var e in pool)
        foreach(var renderer in e.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            var mat=renderer.sharedMaterial;
            if(mat==null||mat.shader==null||!mat.shader.isSupported||mat.shader.name.Contains("Error")) {Stop("Shader error "+e.name);yield break;}
        }
        yield return Measure("battle");
        var bundleNames = AssetBundle.GetAllLoadedAssetBundles().Select(b=>b.name).Except(baseline).ToArray();
        File.WriteAllLines(Path.Combine(folder,"bundles.txt"),bundleNames);
        if(bundleNames.Length<3){Stop("missing bundles");yield break;}
        var objects=new List<string>{"type\tname\tid\tbytes"};
        ObjectsOf<Texture2D>(objects);
        ObjectsOf<Material>(objects);
        ObjectsOf<Mesh>(objects);
        ObjectsOf<AudioClip>(objects);
        ObjectsOf<Shader>(objects);
        ObjectsOf<Font>(objects);
        File.WriteAllLines(Path.Combine(folder,"objects.tsv"),objects);
        pool=null;
        if(testCombat)
        {
            int[] sizes={3,6,5};
            for(int w=0;w<sizes.Length;w++)
            {
                while(Time.timeScale>0) yield return null;
                yield return null;
                var panel=FindObjectOfType<UpgradePanel>(true);
                var choose=typeof(UpgradePanel).GetMethod("Choose",Flags);
                choose.Invoke(panel,new object[]{0});
                choose.Invoke(panel,new object[]{1});
                while(m.CurrentWave!=w+1 || m.AliveCount!=sizes[w]) yield return null;
                yield return null;
                yield return null;
                var enemies=FindObjectsOfType<Enemy>().Where(x=>x.GetComponent<Health>().currentHealth>0).ToArray();
                Debug.Log("ABPROBE wave "+(w+1)+" "+string.Join(" ",enemies.Select(x=>x.name)));
                if(enemies.Length!=sizes[w]) { Stop("bad wave");yield break; }
                foreach(var e in enemies) e.GetComponent<Health>().TakeDamage(new DamageInfo(999999f,Vector3.right));
                while(m.AliveCount>0) yield return null;
            }
            while(!m.IsVictory) yield return null;
            Debug.Log("ABPROBE victory");
        }
        SceneManager.LoadScene("MainMenu");
        while(SceneManager.GetActiveScene().name!="MainMenu") yield return null;
        for(int i=0;i<20;i++) yield return null;
        yield return Resources.UnloadUnusedAssets();
        for(int i=0;i<15;i++) yield return null;
        var remaining=AssetBundle.GetAllLoadedAssetBundles().Select(b=>b.name).Intersect(bundleNames).ToArray();
        File.WriteAllLines(Path.Combine(folder,"remaining.txt"),remaining);
        if(remaining.Length!=0||h.Count!=0) {Stop("Release failed "+h.Count+" "+string.Join(" ",remaining));yield break;}
        Stop("PASS "+counts+"; combat="+testCombat+"; enemy bundles after unload=0");
    }
}
```
