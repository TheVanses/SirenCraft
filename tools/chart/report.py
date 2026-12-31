"""从 results/ 里的原始数据生成 results/详细成绩.md，表里的数字都是现算的。

python -X utf8 -I tools/chart/report.py
说明文字在同一目录的 report.md 里。
"""
import csv
import json
import math
import os

RESULTS = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "results")
OLD, MID, NOW = "1229", "1230", "1231"
GOALS = {"hq_max_quality": "HQ", "collectable_tiers": "收藏品分档", "hard_threshold": "必须够品质"}
ZONES = {None: "常规", "5.x 天穹街高难": "天穹街高难", "5.51 辉煌工具高难": "辉煌工具高难", "6.x 莫雯/辉煌工具与水城高难": "莫雯、水城高难", "7.x 损毁的水道高难": "损毁的水道高难"}
MAIN = {"pen_fp_sp_175": "禁断、食药、专家，1.75 倍主手", "pen_fp_ns_150": "禁断、食药", "unm_fp_sp_150": "不禁断、食药、专家", "pen_no_ns_150": "禁断、不吃食药"}
POLICIES = (("zero_duty", "都不用"), ("passthrough", "有多少用多少"), ("cap_first", "先给第一件"), ("cap_second", "先给第二件"), ("even_cap", "平均分"), ("dp_optimal", "最优分法"))


def read(name):
    with open(os.path.join(RESULTS, name), encoding="utf-8-sig") as f:
        return list(csv.DictReader(f, delimiter="\t")) if name.endswith(".tsv") else json.load(f)


def mean(x):
    x = list(x)
    return sum(x) / len(x)


def table(head, rows, left=1):
    line = lambda r: "| " + " | ".join(str(c) for c in r) + " |"
    return "\n".join([line(head), "|" + "|".join("---" if i < left else "---:" for i in range(len(head))) + "|", *map(line, rows)])


class Runs:
    def __init__(self):
        self.runs = {n: {r["id"]: r for r in read(f"bench/sirencraft-{n}.json")} for n in (f"{OLD}-1000", f"{MID}-1000", f"{NOW}-1000", f"{NOW}-community-1000", f"{NOW}-3ply-1000", f"{MID}-timing", f"{NOW}-timing")}
        self.all = list(self.runs[f"{NOW}-1000"])
        now = self.runs[f"{NOW}-1000"]
        self.hard = [k for k in self.all if now[k]["is_expert"]]
        self.normal = [k for k in self.all if k not in self.hard]
        self.late = [k for k in self.normal if now[k]["expansion"] == "7.x"]
        assert all(r["episodes_run"] == 1000 for n, x in self.runs.items() if n.endswith("-1000") for r in x.values())

    def __call__(self, run, keys, field="target_success_rate", scale=100):
        return mean(self.runs[run][k][field] for k in keys) * scale

    def spread(self, run, keys):
        """同样这些题重打一遍，成绩大约会差多少（95%）"""
        v = 0
        for k in keys:
            p, n = self.runs[run][k]["target_success_rate"], self.runs[run][k]["episodes_run"]
            v += p * (1 - p) / (n - 1)
        return 196 * math.sqrt(v) / len(keys)

    def change(self, a, b, keys):
        """同局相减，95% 误差"""
        d = v = 0
        for k in keys:
            e = [float(q) - float(p) for p, q in zip(self.runs[a][k]["episode_target_success"], self.runs[b][k]["episode_target_success"])]
            m = mean(e)
            d += m
            v += sum((x - m) ** 2 for x in e) / (len(e) - 1) / len(e)
        d, err = d * 100 / len(keys), 196 * math.sqrt(v) / len(keys)
        return d, err

    def verdict(self, a, b, keys):
        d, err = self.change(a, b, keys)
        same = all(self.runs[a][k]["episode_target_success"] == self.runs[b][k]["episode_target_success"] for k in keys)
        return f"{d:+.2f} ±{err:.2f}", "每一局都相同" if same else "真的更高" if d > err else "真的更低" if -d > err else "分不出高下"


def single(d):
    groups = (("全部 45 题", d.all), ("高难 11 题", d.hard), ("普通 34 题", d.normal), ("其中 7.x 普通 8 题", d.late))
    out = ["## 45 道配方", "### 总成绩", table(
        ["版本", "全部达标", "高难达标", "普通达标", "做成", "规则分", "平均品质", "高难步数"],
        [[f"**{v}**" if v == NOW else v, *(f"{d(r, k):.1f}% ±{d.spread(r, k):.1f}" for k in (d.all, d.hard, d.normal)), f"{d(r, d.all, 'completion_rate'):.1f}%", f"{d(r, d.all, 'mean_utility'):.1f}%",
          f"{d(r, d.all, 'mean_quality_ratio'):.1f}%", f"{d(r, d.hard, 'mean_steps', 1):.1f}"] for v in (NOW, MID, OLD) for r in [f"{v}-1000"]]),
        "± 是同样这些题重打一遍大约会差多少（95%）。“规则分”按实际给的东西算：能出 HQ 的按 HQ 概率，收藏品按档位，必须够品质的不够就是 0。"]
    out += ["### 新旧差多少", table(["范围", f"{OLD} → {MID}", "", f"{MID} → {NOW}", ""], [[n, *d.verdict(f"{OLD}-1000", f"{MID}-1000", k), *d.verdict(f"{MID}-1000", f"{NOW}-1000", k)] for n, k in groups]),
            "单位是百分点。两版打的是同一局，逐局相减再算误差，所以误差比上一张表小。", "![1229 到 1230 的进步](进步.png)"]
    now = d.runs[f"{NOW}-1000"]
    zones = {}
    for k in d.all:
        zones.setdefault((now[k]["expansion"], ZONES[now[k]["highlight_zone"] if now[k]["is_expert"] else None]), []).append(k)
    order = sorted(zones, key=lambda z: (z[0], z[1] != "常规"))
    out += ["### 按版本分区", table(["分区", "题数", OLD, f"{MID}、{NOW}", "做成", "规则分"], [[f"{a} {b}", len(zones[a, b]), f"{d(f'{OLD}-1000', zones[a, b]):.1f}%", f"**{d(f'{NOW}-1000', zones[a, b]):.1f}%**",
            f"{d(f'{NOW}-1000', zones[a, b], 'completion_rate'):.1f}%", f"{d(f'{NOW}-1000', zones[a, b], 'mean_utility'):.1f}%"] for a, b in order]), "“做成”和“规则分”是 1231 的。", "![按版本分区](分区.png)"]
    kinds = [(GOALS[g], [k for k in d.all if now[k]["objective_type"] == g]) for g in GOALS]
    out += ["### 按目标类型", table(["类型", "题数", "达标", "规则分", "平均品质"], [[n, len(k), f"{d(f'{NOW}-1000', k):.1f}%", f"{d(f'{NOW}-1000', k, 'mean_utility'):.1f}%", f"{d(f'{NOW}-1000', k, 'mean_quality_ratio'):.1f}%"] for n, k in kinds])]
    old, quiet = d.runs[f"{OLD}-1000"], d.runs[f"{NOW}-timing"]
    out += ["### 每道题", table(["版本", "配方", "类型", OLD, NOW, "做成", "规则分", "步数", "每步毫秒"], [[r["patch"], "损毁的水道 高难部件" if k == "dt_7_55_aqueduct_5star" else r["name_zh"], ("高难，" if r["is_expert"] else "") + GOALS[r["objective_type"]], f"{old[k]['target_success_rate'] * 100:.1f}%", f"**{r['target_success_rate'] * 100:.1f}%**",
            f"{r['completion_rate'] * 100:.1f}%", f"{r['mean_utility'] * 100:.1f}%", f"{r['mean_steps']:.1f}", f"{quiet[k]['step_ms_mean']:.2f}"] for k, r in now.items()], 3), "![每道题](每道题.png)"]
    base, other, deep = f"{NOW}-1000", f"{NOW}-community-1000", f"{NOW}-3ply-1000"
    out += ["### 换一套球色概率", "评测默认用按国服校准的球色概率，另外备了一套社区常用的。换过去再跑一遍：",
            table(["范围", "国服校准", "社区", "差"], [[n, f"{d(base, k):.1f}%", f"{d(other, k):.1f}%", d.verdict(base, other, k)[0]] for n, k in groups])]
    out += ["### 看 2 层和看 3 层", table(["范围", "2 层（默认）", "3 层", "差", "判断"], [[n, f"{d(base, k):.1f}%", f"{d(deep, k):.1f}%", *d.verdict(base, deep, k)] for n, k in groups]),
            f"同时开 12 个进程跑时，高难每步平均 {d(base, d.hard, 'step_ms_mean', 1):.2f} 毫秒对 {d(deep, d.hard, 'step_ms_mean', 1):.2f} 毫秒。"]
    cols = lambda t, k: [*(f"{d(t, k, f, 1):.2f} 毫秒" for f in ("step_ms_mean", "step_ms_p50", "step_ms_p95")), f"{d(t, k, 'episode_wall_ms_mean', 1):.0f} 毫秒", f"{d(t, k, 'peak_rss_mib', 1):.0f} MB"]
    out += ["### 速度和占用", table(["范围", "版本", "每步平均", "每步中位数", "每步 95% 不超过", "一局一共", "内存"], [[n if v == MID else "", v, *cols(f"{v}-timing", k)] for n, k in groups[:3] for v in (MID, NOW)], 2),
            f"一次只跑一个，电脑上没跑别的任务，每题 {next(iter(d.runs[f'{NOW}-timing'].values()))['episodes_run']} 局，数字是各题的平均。刚启动的前几局会慢一些。处理器是 AMD Ryzen 7 9800X3D。"]
    return out


def gear():
    rows = []
    for level, name in ((0, "当级混搭装"), (10, "装备低 10 级"), (20, "装备低 20 级")):
        for v in (OLD, MID):
            r = read(f"gear/低{level}级-SirenCraft{v}.tsv")
            rows.append([name if v == OLD else "", v if v == OLD else f"{MID}、{NOW}", *(f"{mean(float(x[k]) for x in r) * 100:.1f}%" for k in ("reward", "made", "goal_rate"))])
    return ["## 装备跟不上时", "17 道 20～99 级的配方，不镶嵌、不吃食药，在 SirenCraft 自己的模拟器里打，每题 150 局。奖励按收藏品档位或 HQ 率折算，做坏算 0。",
            table(["装备", "版本", "平均奖励", "做成", "满分"], rows, 2), "1231 没有单独重跑：这项测试直接告诉求解器真实的球色概率，用不到 1231 改的那几个参数。", "![装备跟不上时](低装.png)"]


def missions():
    rows = read("missions.tsv")
    pick = lambda v, g, kind, policy="dp_optimal": [r for r in rows if (r["version"], r["gear"], r["kind"], r["policy"]) == (v, g, kind, policy)]
    avg = lambda r, k: mean(float(x[k]) for x in r)
    out = ["## 宇宙探索任务", "10 个任务，每种情况 1000 局，按国服 7.55 的任务计分和限时规则算。限定技能怎么分给每一件，默认用评测程序算出来的最优分法，所以是理论上限，不是实机成绩。",
           "### 三个版本", table(["装备", *(f"超难 {v}" for v in (OLD, MID, NOW)), f"金星 {OLD}", f"金星 {MID}、{NOW}"], [[n, *(f"{avg(pick(v, g, '超难'), 'score'):.0f}" for v in (OLD, MID, NOW)), *(f"{avg(pick(v, g, '标准'), 'gold'):.1f}%" for v in (OLD, NOW))] for g, n in MAIN.items()]),
           "超难是 3 个任务的平均分，金星是 7 个标准任务的平均金星率。", "![宇宙探索任务分](任务分.png)"]
    for kind, title in (("超难", "3 个超难任务的分数"), ("标准", "7 个标准任务的金星率")):
        names = [r["name"] for r in pick(NOW, "pen_fp_sp_175", kind)]
        cell = lambda r: f"{float(r['score']):.0f}" if kind == "超难" else f"{float(r['gold']):.1f}%"
        body = []
        for i, n in enumerate(names):
            line = [n.split("】")[1] if kind == "超难" else n]
            for g in MAIN:
                a, b = (next(cell(r) for r in pick(v, g, kind) if r["name"] == n) for v in (MID, NOW))
                line.append(a if kind == "标准" else f"{a} → **{b}**")
            body.append(line)
        out += [f"### {title}", table(["任务", *MAIN.values()], body)] + ([f"{MID} → {NOW}。"] if kind == "超难" else [f"{MID} 和 {NOW} 每一局都相同。"])
    out += ["### 限定技能怎么分", "宇宙稳手、奇迹之材这类技能整个任务共用几次。同样的 1231，换不同的分法："]
    out.append(table(["装备", *(n for _, n in POLICIES)], [[n, *(f"{avg(pick(NOW, g, '超难', p), 'score'):.0f}" for p, _ in POLICIES)] for g, n in MAIN.items()]))
    out.append("上面是超难平均分，下面是标准任务金星率。")
    out.append(table(["装备", *(n for _, n in POLICIES)], [[n, *(f"{avg(pick(NOW, g, '标准', p), 'gold'):.1f}%" for p, _ in POLICIES)] for g, n in MAIN.items()]))
    label = {"pen": "禁断", "unm": "不禁断", "fp": "食药", "no": "不吃食药", "sp": "专家", "ns": "非专家", "175": "1.75 倍", "150": "1.5 倍"}
    gears = sorted({r["gear"] for r in rows if r["version"] == NOW}, key=lambda g: -avg(pick(NOW, g, "超难"), "score"))
    assert len(gears) == 16
    out += ["### 16 种配装", table(["镶嵌", "食药", "专家", "主手", "超难平均分", "标准金星率"], [[*(label[p] for p in g.split("_")), f"{avg(pick(NOW, g, '超难'), 'score'):.0f}", f"{avg(pick(NOW, g, '标准'), 'gold'):.1f}%"] for g in gears], 4)]
    gain = []
    for i, (name, on, off) in enumerate((("禁断", "pen", "unm"), ("食药", "fp", "no"), ("专家", "sp", "ns"), ("1.75 倍主手", "175", "150"))):
        pairs = [(g, "_".join(off if j == i else p for j, p in enumerate(g.split("_")))) for g in gears if g.split("_")[i] == on]
        gain.append((name, mean(avg(pick(NOW, a, "超难"), "score") - avg(pick(NOW, b, "超难"), "score") for a, b in pairs), mean(avg(pick(NOW, a, "标准"), "gold") - avg(pick(NOW, b, "标准"), "gold") for a, b in pairs)))
    gain.sort(key=lambda x: -x[1])
    out += ["只改一项，其他三项不变，平均能多多少：", table(["改什么", "超难平均分", "标准金星率"], [[n, f"{a:+.0f}", f"{b:+.1f} 个百分点"] for n, a, b in gain])]
    crafts = read("missions_crafts.tsv")
    hard = sorted({(int(r["mission"]), r["name"]) for r in rows if r["kind"] == "超难"})
    body = []
    for g, n in MAIN.items():
        for i, (m, name) in enumerate(hard):
            f = lambda v, k: mean(float(r[k]) for r in crafts if (r["version"], r["gear"], int(r["mission"])) == (v, g, m))
            body.append([n if i == 0 else "", name.split("】")[1], *(f"{f(MID, k) * s:.1f}{u} → {f(NOW, k) * s:.1f}{u}" for k, s, u in (("full", 100, "%"), ("completed", 100, "%"), ("seconds", 1, "")))])
    out += [f"### {NOW} 在超难任务里拿什么换了分", "单件的满品质率、做成率和用时（秒），是用不同次数限定技能时的平均：", table(["装备", "任务", "满品质", "做成", "每件秒数"], body, 2)]
    return out


if __name__ == "__main__":
    here = os.path.join(os.path.dirname(os.path.abspath(__file__)), "report.md")
    with open(here, encoding="utf-8") as f:
        head, tail = f.read().split("<!-- 表 -->")
    text = "\n\n".join([head.strip(), *single(Runs()), *gear(), *missions(), tail.strip()]) + "\n"
    with open(os.path.join(RESULTS, "详细成绩.md"), "w", encoding="utf-8", newline="\n") as f:
        f.write(text)
    print(len(text), "字")
