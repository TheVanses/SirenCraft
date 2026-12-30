<h1 align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/logo-dark.svg">
    <img src="assets/logo-light.svg" alt="SirenCraft" width="760">
  </picture>
</h1>

最终幻想14 的生产求解器。每按一下技能，它看着当前的球色和剩余资源重新算下一步，普通、收藏品、练级和高难配方用的是同一套东西。

仓库里有求解器本体、国服 Dalamud 插件、不装卫月也能用的单机版、一个能离线跑的模拟器，还有训练和评测用的全部代码。

![21 组求解器 × 56 道配方](results/全景.png)

## 成绩

题目和裁判都用 icexiv 的模拟评测 [craft-solver-bench](https://github.com/icexiv/craft-solver-bench)：56 道配方，从 2.0 到 7.55，19 道是高难。SirenCraft 两版每题打了 1000 局，icexiv 是作者公布的局数，普通题 30 局、高难 50 局：

| | 每题局数 | 全部 56 题 | 高难 19 题 | 高难每步思考 |
|---|---|---|---|---|
| **SirenCraft1230**（现在的版本） | 1000 | **98.7%** | **97.8%** | 1 毫秒 |
| SirenCraft1229（2026-12-29 的旧版） | 1000 | 97.9% | 97.4% | 1 毫秒 |
| icexiv 最强档，作者公布 | 30～50 | 98.0% | 95.8% | |
| icexiv 最强档，在我们机器上重跑 | 30～50 | 97.8% | 95.4% | 43 毫秒 |

![按版本分区](results/分区.png)

高难比 icexiv 高 2 个百分点左右，主要赢在 6.x 莫雯水城那几道。全部 56 题高 0.7 个百分点，也是高难拉开的；普通题两家都是 99.1%，打平。

一题只打 30 到 50 局，运气成分不小。两版也照公布的局数跑过，球色和随机数跟别家完全一样：1230 是 99.0% / 高难 97.7%，1229 是 98.3% / 97.9%。高难看着像退步，打到 1000 局就反过来了，没有哪道题的退步超出误差。

默认看 2 层。看 3 层也试过，每步从 1 毫秒变成 12 毫秒，每题 200 局只多 0.1 个百分点，不划算。

1230 比 1229 好在哪，代价是什么：

![1229 到 1230 的进步](results/进步.png)

达标率只看有没有到最高档。按游戏实际给的东西算分是这样：

![规则得分](results/规则得分.png)

内存是短板，91 MB，icexiv 是 Rust 写的，只要十来 MB。算得倒是不慢：

![开销](results/开销.png)

装备跟不上的时候，它会先估一下把握，够不到满分就改冲低一档。装备低 20 级时满分率比 icexiv 略低，换来的是做坏的少得多：

![装备跟不上时](results/低装.png)

原始数据都在 `results/`，每道题的成绩、步数、耗时都能查到。

## 它是怎么算的

生产是一个带随机转移的单人博弈：技能可能失败，下一个球色是抽出来的，但两者的概率都已知。所以这里没有用蒙特卡洛，而是一个学出来的估值函数加有限深度的期望搜索（expectimax），概率全部精确加权，同一个局面永远给出同一个答案。

**估值函数。** 估的是后状态（afterstate），也就是技能已经结算、下一个球色还没揭晓的那一刻。网络是 385 维稀疏输入的小型 MLP，256 → 32 → 32，约 10.8 万个参数，两个输出头：一个是带时间折扣的达标概率，一个是剩余用时。球色分布、耐久上限、已解锁技能这些整局不变的特征只在开局累加一次，思路和 NNUE 的累加器相近。前向用 256 位 SIMD 手写，一次大约 1 微秒。

**特征。** 剩余进展和剩余品质都除以人物的基础作业、基础加工值，换成“还差几倍”，再做分段线性编码。球色分布、最大耐久、已解锁和被禁用的技能也是输入。网络看不到配方编号，换装备、换配方、换等级都只是换一组输入，不用为每个配方单独训练。

**搜索。** 默认 2 层。根节点先用网络给所有合法技能粗排，取前 6 个往下展开，粗估不到当前最优 80% 的直接剪掉；每种成败、每种球色各走一支，到了下一层再用网络给全部候选技能估值，取最好的往回传。最后按“价值 − 用时 × 时间单价”选，胜率接近时走快的那条。

**多档目标。** 收藏品和 HQ 不是非成即败。最高档的把握低于 40% 时，根节点改用各档收益的加权和做估值，由搜索自己决定是继续冲还是稳稳拿下一档。必要品质的配方没有退路，只优化达标概率。

**训练。** 自我对弈加近似值迭代。ε-贪心走子，路过的每个后状态都对全部技能和球色做一次完整的一步 Bellman 备份，再用 TD(λ) 把后面的结果往回传；样本进 300 万条的回放池，Adam 优化，达标概率用交叉熵，用时用平方误差。1.3 万多个配方按参数归并成 772 道题，每局随机抽等级、三维、专家身份和掌握是否习得，并扰动难度、耐久和球色概率，免得网络背题。还有一部分局从随机的中盘局面开始，补上正常对局很少走到的状态。整个过程只用 CPU。

求解器是纯 C#，没有第三方依赖，不联网。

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

制作记录只存在本机，里面没有角色名和服务器，也可以关掉。

### 给其他插件用

走 Dalamud 的 IPC，只传基本类型和 JSON，不用引用 DLL：

```csharp
var solve = pi.GetIpcSubscriber<string, string>("SirenCraft.Solve");
var reply = solve.InvokeFunc("""{ "recipe": 38253, "craftsmanship": 5700, "control": 5600, "cp": 650, "level": 100 }""");
// { "ok": true, "name": "闲静", "actionId": 100394, "chance": 0.8, "seconds": 170.4, ... }
```

正在制作时，`SirenCraft.GetNextAction` 直接返回下一步的技能编号，`SirenCraft.AdviceChanged` 在建议变化时通知你。能直接抄的封装在[调用示例.cs](plugin/示例/调用示例.cs)。其他插件打不开自动按技能。

## 单机版

不想装卫月的话用这个。到 [单机版发布页](https://github.com/extrant/SirenCraft/releases/tag/desktop-v0.1.2) 下载压缩包，整个解压，开着游戏双击 `SirenCraft.exe`。不用另外装 .NET，只支持国服。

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

- 90 级以上普通配方出高品质的概率，实机记录是 12% 左右（587 次里 72 次），样本还不大，而且只来自一台电脑。求解仍按 18% 算，实测和按 12% 算差不多；网页的操练台和模拟按 12% 抽。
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
python -X utf8 -I tools/bench/run.py --bench <评测集目录> --runner <bench-runner.exe> --cmd "dotnet tools/bench/bin/Release/net10.0/sirencraft-bench.dll" --out results/bench/sirencraft.json
python -X utf8 -I tools/bench/run.py --bench <评测集目录> --runner <bench-runner.exe> --cmd "dotnet tools/bench/bin/Release/net10.0/sirencraft-bench.dll" --out results/bench/sirencraft-1000.json --episodes-normal 1000 --episodes-expert 1000
python -X utf8 -I tools/chart/charts.py --bench <评测集目录>
```

想换成自己的网，`tools/train` 是训练程序，只用 CPU。游戏更新以后跑 `tools/update.py`，它会拉新数据、补练，再让新旧两张网对打，没退步才换。

## 感谢

[icexiv-craft](https://github.com/icexiv/icexiv-craft) 是我们一路追着打的对手，评测集也是它的作者做的。[Artisan](https://github.com/PunishXIV/Artisan)、[Craftimizer](https://github.com/WorkingRobot/Craftimizer)、[raphael-rs](https://github.com/KonaeAkira/raphael-rs) 和 [Teamcraft](https://github.com/ffxiv-teamcraft/simulator) 帮我们核对了规则，数据来自 [ffxiv-datamining-cn](https://github.com/thewakingsands/ffxiv-datamining-cn)。具体用了什么见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。

国际服版本是 [KnightK9915](https://github.com/KnightK9915) 做起来的：国际服 SDK、从本地客户端导出数据，还有插件界面的简中、繁中、英、日、韩五种语言。

代码用 MIT 许可。游戏数据和名称归 SQUARE ENIX 所有，本项目和它没有关系。
