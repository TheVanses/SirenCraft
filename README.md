<h1 align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/logo-dark.svg">
    <img src="assets/logo-light.svg" alt="SirenCraft" width="760">
  </picture>
</h1>

最终幻想14 的生产求解器。每按一下技能，它看着当前的球色和剩余资源重新算下一步，普通、收藏品、练级和高难配方用的是同一套东西。

仓库里有求解器本体、国服 Dalamud 插件、不装卫月也能用的单机版、一个能离线跑的模拟器，还有训练和评测用的全部代码。

## 成绩

用 [craft-solver-bench](https://github.com/icexiv/craft-solver-bench) 来打，每题 1000 局，只拿自己的几个版本比：

| | 全部 45 题 | 高难 11 题 | 超难宇宙任务 |
|---|---|---|---|
| **SirenCraft1231**（现在的版本） | **98.3%** | **95.8%** | **16334** |
| SirenCraft1230（2026-12-30） | 98.3% | 95.8% | 15765 |
| SirenCraft1229（2026-12-29） | 97.5% | 95.6% | 15535 |

前两列是做到最高档的比例，配方从 2.0 到 7.55。最后一列是 3 个超难任务的平均分，装备禁断、吃食药、不是专家，限定技能按最优分法算。都是模拟，不是实机。

1231 只是暂定的标记，不是新模型：网络和 1230 是同一份，只改了几个核心参数，加了缓存。高难每步从 0.7 毫秒降到 0.3 毫秒，45 题的打法不变。代价是超难任务里单件满品质变少，拿品质换了时间；装备最好的那档几乎没多拿分。

![每道题](results/每道题.png)

每道题的分数、装备跟不上时的表现、16 种配装的任务分、速度和代价，都在 **[详细成绩](results/详细成绩.md)** 里。

## 它是怎么算的

**求解：** 用一个小网络凭“棋感”挑出 6 个技能，再把每个技能的成败和下一球色都算一遍，选最好的。

![每一步是怎么选出来的](assets/求解.png)

**训练：** 自己出题、自己做、自己改，没有用别人的手法或记录。

![网络是怎么练出来的](assets/训练.png)

网络结构、特征、剪枝、多档目标和训练参数，都写在 **[技术细节](技术细节.md)** 里。求解器是纯 C#，没有第三方依赖，不联网。

## 插件

需要国服 Dalamud（API 15）。打开 Dalamud 设置 → 实验性 → 自定义插件仓库，加上这条链接并保存，就能在插件列表里搜到 SirenCraft：

```
https://raw.githubusercontent.com/extrant/DalamudPlugins/main/pluginmaster.json
```

想自己编译的话，装好 .NET 10 SDK：

```powershell
dotnet build plugin/SirenCraft.Plugin -c Release
```

然后在“开发插件位置”里填上 `plugin/SirenCraft.Plugin/bin/Release/SirenCraft.dll`。

开始制作后，窗口会贴在制作界面旁边，告诉你下一步按什么、有几成把握、大概还要多久，热键栏上对应的技能也会框出来。下面还有一块引擎面板，列出候选走法、后续变化和把握的走势，嫌占地方可以在设置里关掉。

做宇宙探索任务时，它会认出当前任务做到第几件，宇宙稳手和奇迹之材这类整个任务共用的次数会给后面的留着（【超难】任务件数不固定，就不留）。任务收藏品过了最高档只有 700 分，满品质才是 1000 分；绝大多数任务的金星线正好等于每件都做满，所以会一直冲到满。提示里也会写金星要几分、已经有几分。

- `/sirencraft` 打开设置
- `/sirencraft 演示` 用模拟器演一局，不碰游戏
- `/sirencraft 复盘` 看上一局哪步是运气，哪步按错了

有个“自动按技能”的开关，**默认关着**。两个技能之间等多久可以自己调，默认 500 毫秒。它违反游戏条款，有封号风险，开不开自己决定。

设置里的“求解参数”可以调四样：节奏（稳还是快）、求稳时机、限时任务节奏、搜索层数。平时选档位，每档都写着实测效果，也能自己填数。不确定就用默认的，单机版（右键窗口）和网页版也有同样的设置。

制作记录只存在本机，里面没有角色名和服务器，也可以关掉。

### 给其他插件用

走 Dalamud 的 IPC，只传基本类型和 JSON，不用引用 DLL：

```csharp
var solve = pi.GetIpcSubscriber<string, string>("SirenCraft.Solve");
var reply = solve.InvokeFunc("""{ "recipe": 38253, "craftsmanship": 5700, "control": 5600, "cp": 650, "level": 100 }""");
// { "ok": true, "name": "闲静", "actionId": 100394, "chance": 0.8, "seconds": 170.4, ... }
```

请求里还可以带 `"tuning": { "pace": 0.04, "safeBelow": 40, "timedPace": 0.6, "depth": 2 }`，就是设置里那四个求解参数，不写的用默认值。

正在制作时，`SirenCraft.GetNextAction` 直接返回下一步的技能编号，`SirenCraft.AdviceChanged` 在建议变化时通知你。能直接抄的封装在[调用示例.cs](plugin/示例/调用示例.cs)。其他插件打不开自动按技能。

## 单机版

不想装卫月的话用这个。到 [单机版发布页](https://github.com/extrant/SirenCraft/releases/tag/desktop-v0.1.4) 下载压缩包，整个解压，开着游戏双击 `SirenCraft.exe`。不用另外装 .NET，只支持国服。

窗口里的提示和插件是同一套。点一下大图标，游戏就用出这个技能；勾上“自动操作”会一直做到完成，间隔也能调。

用之前先看这几条：

- **点图标和自动操作都违反游戏条款，有封号风险。** 它们靠 Windows 消息钩子让游戏加载一个小模块（[hook.c](src/SirenCraft.Hook/native/hook.c)，一百行不到），由它调用游戏自己的“使用技能”函数。
- 只看提示的话，它只读游戏内存，小模块不会进游戏。读内存同样不被条款允许，只是动静小一些。
- 程序没有数字签名，又会往游戏里加载模块，杀毒软件可能报警。不放心就自己编译。
- 别和插件的“自动按技能”同时开，两边会抢着按。

每局的步骤会记在本机的 `%LOCALAPPDATA%\SirenCraft\records`，不联网，没有角色名和服务器，右键窗口可以关掉。觉得哪一局打得不对，把记录附在 issue 里就能查。

游戏更新后它会自己重新找位置。每个位置都有好几条线索互相印证，对不上就停用，不会硬读。

自己编译要多装一个带 C++ 的 Visual Studio：

```powershell
src\SirenCraft.Hook\native\build.cmd src\SirenCraft.Hook\bin\native
python desktop/pack.py release
```

## 还不行的地方

- 90 级以上普通配方出高品质的概率，实机记录是 12% 左右（587 次里 72 次），样本还不大，而且只来自一台电脑。求解时普通配方都按 18% 算：90 级以上实测和按 12% 算差不多，90 级以下没有实机记录，真实是 12% 时 HQ 率更高，是 25% 时 HQ 率不变、满品质少 1 个百分点上下；网页的操练台和模拟按 12% 抽。
- `main` 只做国服。国际服在 [gl](https://github.com/extrant/SirenCraft/tree/gl) 分支，要自己编译。

## 不进游戏也能玩

```powershell
dotnet build src/SirenCraft.Cli -c Release
dotnet src/SirenCraft.Cli/bin/Release/net10.0/sirencraft.dll selftest
dotnet src/SirenCraft.Cli/bin/Release/net10.0/sirencraft.dll play 38253 --preset high --specialist
```

不带参数运行会列出所有命令。

## 自己复现

先下载 craft-solver-bench，给它的 `runner` 打上 `tools/bench/runner-windows.patch`（原版只能在 Linux 上跑，补丁只改了启动进程和量内存的部分，模拟器和随机数没动），用 cargo 编译。然后：

```powershell
dotnet build tools/bench -c Release
python -X utf8 -I tools/bench/run.py --bench <评测集目录> --runner <bench-runner.exe> --cmd "dotnet tools/bench/bin/Release/net10.0/sirencraft-bench.dll" --out results/bench/sirencraft-1231-1000.json --episodes-normal 1000 --episodes-expert 1000
python -X utf8 -I tools/chart/charts.py --bench <评测集目录>
python -X utf8 -I tools/chart/report.py
```

去掉最后两个参数，就是评测公布成绩时用的局数：普通题 30 局，高难 200 局。

宇宙探索任务分两步，先打每种情况，再算任务分：

```
<bench-runner.exe> --mode cosmic-sweep --mission-dataset <评测集目录>/dataset/cosmic_missions_7x.json --profile pen_fp_ns_150 --episodes 1000 --threads 1 --solver-cmd "dotnet tools/bench/bin/Release/net10.0/sirencraft-bench.dll" --solver-id sirencraft --solver-label SirenCraft --out sweep.json
<bench-runner.exe> --mode cosmic-dp --mission-dataset <评测集目录>/dataset/cosmic_missions_7x.json --sweep-input sweep.json --out dp.json
```

想换成自己的网，`tools/train` 是训练程序，只用 CPU。游戏更新以后跑 `tools/update.py`，它会拉新数据、补练，再让新旧两张网对打，没退步才换。

## 感谢

评测用的是 [icexiv](https://github.com/icexiv) 做的 [craft-solver-bench](https://github.com/icexiv/craft-solver-bench)。[Artisan](https://github.com/PunishXIV/Artisan)、[Craftimizer](https://github.com/WorkingRobot/Craftimizer)、[raphael-rs](https://github.com/KonaeAkira/raphael-rs) 和 [Teamcraft](https://github.com/ffxiv-teamcraft/simulator) 帮我们核对了规则，数据来自 [ffxiv-datamining-cn](https://github.com/thewakingsands/ffxiv-datamining-cn)。具体用了什么见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。

国际服版本是 [KnightK9915](https://github.com/KnightK9915) 做起来的：国际服 SDK、从本地客户端导出数据，还有插件界面的简中、繁中、英、日、韩五种语言。

代码用 MIT 许可。游戏数据和名称归 SQUARE ENIX 所有，本项目和它没有关系。
