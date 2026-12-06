# StressTest

蔚蓝（Celeste / Everest）压力测试 mod。往当前房间里塞一堆带自定义组件的实体，让它们每帧真的做计算，用来测：

- 存档/读档 mod（SRT、muffinHacks）在重负载下的存档、读档耗时
- 读档 screenwipe 到底有多快、看不看得清
- 帧率 / 内存随实体数量的变化

不是空转烧 CPU：每个实体是正常的 `Monocle.Entity`，挂若干自定义 `Monocle.Component`，每帧在 `Update` 里跑真实工作量，还带一个 `float[]` 数据块（让 DeepCloner 的深拷贝有东西可拷，更接近真实重图）。

## 安装

需要 Everest 1.4+（.NET 8）。把 `StressTest` 文件夹整个放进 `Mods/`，结构：

```
Mods/StressTest/everest.yaml
Mods/StressTest/bin/StressTest.dll
```

## 用法

进任意一张图之后：

| 按键 | 作用 |
| --- | --- |
| `F7` | 生成 / 清除压力实体 |
| `F8` | 数量翻倍（100 → 200 → … → 3200 → 100），已生成的话会立刻按新数量重生成 |
| `F9` | 按当前设置重新生成，并往日志打一行 `report[...]` |

设置菜单 `Mod Options → StressTest`：

| 项 | 默认 | 说明 |
| --- | --- | --- |
| EntityCount | 400 | 生成多少个实体 |
| PartsPerEntity | 3 | 每个实体挂几个计算组件 |
| WorkPerPart | 30 | 每个组件每帧跑多少次 sin 迭代（越大越吃 CPU） |
| PayloadFloats | 256 | 每个实体带多少个 float 的数据块（越大深拷贝越重） |
| DrawMarkers | 开 | 每个实体画一个 4px 方块（关掉可排除渲染开销） |
| ShowHud | 开 | 左上角 HUD |
| AutoSpawnOnLevelBegin | 关 | 每进一张图自动生成（测读档 wipe 时建议开） |

HUD（左上角）实时显示：实体数 / 组件数、上次生成耗时、每帧组件 `Update` 总耗时中位数（每秒刷新，括号里是平滑均值）、整层 `Level.Update` 耗时、引擎帧时间、托管堆。

日志里每秒一条：

```
[StressTest] stats: stress update median=5.78ms avg=5.67ms | level.update median=6.11ms | frame=6.14ms | heap=334MB
```

生成时一条：

```
[StressTest] spawned 2000 entities (6000 work components, work=30, payload=256 floats) in 2.39ms - Celeste/1-ForsakenCity / 1
```

## 自动跑分（可选，给脚本用）

设环境变量后启动游戏，mod 会自己从主菜单进图、生成、采样、写 JSON、退出（需要 `STRESS_AUTO=1` 才自动进图）：

| 变量 | 默认 | 说明 |
| --- | --- | --- |
| `STRESS` | - | `1` 开启自动模式 |
| `STRESS_AUTO` | - | `1` 自动从主菜单开图 |
| `STRESS_COUNT` / `STRESS_PARTS` / `STRESS_WORK` / `STRESS_PAYLOAD` | 400/3/30/256 | 同上 |
| `STRESS_AREA` | 1 | 进哪张图（area id） |
| `STRESS_SID` | - | 也可以用 SID 指定地图（优先于 area） |
| `STRESS_WARMUP` | 120 | 进图后先等多少帧再采样 |
| `STRESS_FRAMES` | 600 | 采样多少帧 |
| `STRESS_OUT` | 系统临时目录/stress-test.jsonl | 结果 JSONL 路径 |
| `STRESS_EXIT` | - | `1` 写完结果直接退游戏 |
| `STRESS_MARKERS` / `STRESS_HUD` | 1 | 关掉渲染开销 |

## 注意事项

- 实体**不带任何 Tag**（没有 `Tag.Global`），不会进存档、不影响 TAS 的语义；它们只存在于当前 `Level` 实例里，换房/重进图自然消失（`AutoSpawnOnLevelBegin` 开着会重新生成）。
- 实体只有基础字段：`float[]`、`Vector2`、`float`。没有委托、没有事件、没有引擎缓存引用，所以 SRT / muffinHacks 的 Force.DeepCloner 能正常克隆。
- 数量上限 20000、组件上限 64、work 上限 2000，别手滑写个几百万把机器拖死。
- 每帧跑 `work × parts × count` 次 `Math.Sin`，`WorkPerPart=30, PartsPerEntity=3, EntityCount=2000` 大约是 5~6ms/帧（本机 MBP，M4 Pro）。

## 本机实测（macOS，Everest 1.6722，Forsaken City 1）

| 配置 | 实体 | 组件 | 生成耗时 | update 中位数/帧 | Level.Update 中位数 | 帧时间 | 托管堆 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 基线（不生成） | 53（原生） | 0 | - | 0 | 0.20ms | 0.31ms | 189MB |
| 800 | 854 | 2400 | 1.44ms | 2.98ms | 3.32ms | 3.66ms | 196MB |
| 2000 | 2054 | 6000 | 2.39ms | 5.78ms | 6.11ms | 6.14ms | 330MB |

（`work=30`、`parts=3`、`payload=256`；不同 CPU、不同图差别很大，这只是本机数字，给你当参考。托管堆是 `GC.GetTotalMemory(false)` 读数，没强制回收，含游戏本身波动。）

## 编译

```bash
cd src
dotnet build -c Release -p:CelesteRoot=/path/to/Celeste.app/Contents/Resources
```

`CelesteRoot` 需要有 `Celeste.dll`、`FNA.dll`、`MMHOOK_Celeste.dll`。产物 `bin/Release/net8.0/StressTest.dll` 拷到 `Mods/StressTest/bin/` 即可。
