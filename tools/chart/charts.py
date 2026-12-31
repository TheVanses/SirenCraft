"""画 results/ 里的成绩图，只比自己的前后两版。

python -X utf8 -I tools/chart/charts.py --bench <craft-solver-bench 目录>
配方信息读它的 dataset，成绩读 results/bench/*.json。图用本机的 Edge 或 Chrome 截成 PNG。
"""
import argparse
import csv
import json
import math
import os
import subprocess
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
RESULTS = os.path.join(HERE, "..", "..", "results")
BROWSERS = [r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", r"C:\Program Files\Google\Chrome\Application\chrome.exe"]
OLD, NEW, NOW = "1229", "1230", "1231"
WHO = f"{OLD} 是 2026-12-29 的旧版，{NEW} 是 12-30 的。各版遇到的球色和随机数完全一样。现在的版本是 {NOW}，网络和 {NEW} 是同一份，这 45 题每一局的结果也相同。"
GEARS = {"pen_fp_sp_175": "禁断 食药 专家", "pen_fp_ns_150": "禁断 食药", "unm_fp_sp_150": "不禁断 食药 专家", "pen_no_ns_150": "禁断 不吃食药"}
GREY, WHITE, GREEN = "#9aa3b5", "#ffffff", "#4fc08d"
CSS = """
*{box-sizing:border-box;margin:0}body{background:#1b1d25;color:#eef0f4;font:15px/1.45 "Noto Sans SC","Microsoft YaHei",sans-serif;padding:36px 44px 30px}
h1{font-size:30px;font-weight:700}.sub{color:#9ba1ad;margin:5px 0 22px;font-size:15.5px}.foot{color:#9ba1ad;font-size:14.5px;margin-top:20px;line-height:1.65}
table{border-collapse:separate;border-spacing:4px;width:100%;table-layout:fixed}th{font-weight:500;text-align:center;color:#c3c8d2;font-size:15px}th small{display:block;color:#9ba1ad;font-size:13.5px;font-weight:400}
.name{text-align:left;font-size:15.5px;color:#dfe3ea;white-space:nowrap}.name i{display:inline-block;width:8px;height:8px;border-radius:4px;margin-right:9px}
.us .name{font-weight:750;color:#fff;font-size:16.5px}td{height:50px;border-radius:4px;font-size:17.5px;color:#e6f2ec;text-align:center;font-variant-numeric:tabular-nums}.us td{font-weight:800;color:#fff}
svg text{font-family:"Noto Sans SC","Microsoft YaHei",sans-serif;font-variant-numeric:tabular-nums}
"""


def read(path):
    with open(path, encoding="utf-8-sig") as f:
        return list(csv.DictReader(f, delimiter="\t")) if path.endswith(".tsv") else json.load(f)


def heat(v):
    """0 红，50 橙，100 绿；越高越亮。"""
    stops = [(0, (150, 42, 48)), (50, (196, 92, 38)), (75, (190, 140, 44)), (90, (84, 146, 84)), (100, (18, 150, 104))]
    for (a, x), (b, y) in zip(stops, stops[1:]):
        if v <= b:
            t = (v - a) / (b - a)
            return "#%02x%02x%02x" % tuple(round(p + (q - p) * t) for p, q in zip(x, y))
    return "#129668"


def pct(v):
    return "100" if v >= 99.95 else f"{v:.1f}"


def mean(x):
    return sum(x) / len(x)


class Data:
    def __init__(self, bench):
        self.recipes = {r["id"]: r for r in read(os.path.join(bench, "dataset", "recipes_2x_to_7x.json"))["recipes"]}
        self.keys = list(self.recipes)
        self.expert = [k for k in self.keys if self.recipes[k]["is_expert"]]
        self.normal = [k for k in self.keys if k not in self.expert]
        self.runs = {f[len("sirencraft-"):-5]: {r["id"]: r for r in read(os.path.join(RESULTS, "bench", f))} for f in os.listdir(os.path.join(RESULTS, "bench"))}
        self.games = self.runs[f"{NEW}-1000"][self.keys[0]]["episodes_run"]

    def rate(self, run, keys, field="target_success_rate"):
        return mean([self.runs[run][k][field] for k in keys]) * 100

    def error(self, keys):
        """两版同局相减，95% 误差"""
        v = 0
        for k in keys:
            e = [q - p for p, q in zip(*(self.runs[f"{s}-1000"][k]["episode_target_success"] for s in (OLD, NEW)))]
            v += sum((x - mean(e)) ** 2 for x in e) / (len(e) - 1) / len(e)
        return 196 * math.sqrt(v) / len(keys)

    def label(self, k):
        r = self.recipes[k]
        name = "损毁的水道 高难部件" if k == "dt_7_55_aqueduct_5star" else r["name_zh"].replace("辉煌工具的", "")
        return r["patch"], name


def page(name, title, sub, body, foot, height, width=1400):
    html = f'<!doctype html><meta charset=utf-8><style>{CSS}</style><h1>{title}</h1><div class=sub>{sub}</div>{body}<div class=foot>{"<br>".join(foot)}</div>'
    out = os.path.abspath(os.path.join(RESULTS, name + ".png"))
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as work:
        p = os.path.join(work, "p.html")
        with open(p, "w", encoding="utf-8") as f:
            f.write(html)
        subprocess.run([next(b for b in BROWSERS if os.path.exists(b)), "--headless=new", "--disable-gpu", "--hide-scrollbars", "--force-device-scale-factor=2", f"--user-data-dir={work}",
                        f"--window-size={width},{height}", f"--screenshot={out}", "file:///" + p.replace("\\", "/")], check=True, timeout=60, stderr=subprocess.DEVNULL)
    print(out)


def dots(x, y, p, q):
    """灰点旧版，白点新版，中间连线：涨是绿，跌是橙"""
    return (f'<line x1="{x(p):.1f}" x2="{x(q):.1f}" y1="{y}" y2="{y}" stroke="{GREEN if q >= p else "#e08a4a"}" stroke-width="4"/>'
            f'<circle cx="{x(p):.1f}" cy="{y}" r="6" fill="{GREY}" stroke="#1b1d25" stroke-width="2"/><circle cx="{x(q):.1f}" cy="{y}" r="6.5" fill="{WHITE}" stroke="#1b1d25" stroke-width="2"/>')


def legend(x, y):
    return (f'<circle cx="{x}" cy="{y}" r="6" fill="{GREY}"/><text x="{x + 14}" y="{y + 5}" fill="#c3c8d2" font-size="15">SirenCraft{OLD}</text>'
            f'<circle cx="{x + 150}" cy="{y}" r="6.5" fill="{WHITE}"/><text x="{x + 164}" y="{y + 5}" fill="#c3c8d2" font-size="15">SirenCraft{NEW}</text>')


def every(d):
    """每道题一行，三栏"""
    low, out, per = 75, [], math.ceil(len(d.keys) / 3)
    for c in range(3):
        x0 = c * 482
        x = lambda v: x0 + 236 + (v - low) / (100 - low) * 110
        for t, at, color in ((OLD, 394, "#9ba1ad"), (NEW, 446, "#fff")):
            out.append(f'<text x="{x0 + at}" y="0" fill="{color}" font-size="13.5" text-anchor="end">{t}</text>')
        for t in (80, 90, 100):
            out.append(f'<line x1="{x(t)}" x2="{x(t)}" y1="8" y2="{per * 32 + 8}" stroke="#343946"/><text x="{x(t)}" y="{per * 32 + 28}" fill="#9ba1ad" font-size="13.5" text-anchor="middle">{t}</text>')
        for i, k in enumerate(d.keys[c * per:(c + 1) * per]):
            y, (patch, name) = 24 + i * 32, d.label(k)
            hard = k in d.expert
            out.append(f'<text x="{x0}" y="{y + 5}" fill="#9ba1ad" font-size="14">{patch}</text><text x="{x0 + 40}" y="{y + 5}" fill="{"#f0b43c" if hard else "#dfe3ea"}" font-size="14.5">{name}</text>')
            p, q = (d.rate(f"{s}-1000", [k]) for s in (OLD, NEW))
            out.append(dots(x, y, p, q))
            # 涨跌满 1 个百分点的标颜色
            color = GREEN if q - p >= 1 else "#e08a4a" if q - p <= -1 else "#fff"
            out.append(f'<text x="{x0 + 394}" y="{y + 5}" fill="#9ba1ad" font-size="15" text-anchor="end">{pct(p)}</text><text x="{x0 + 446}" y="{y + 5}" fill="{color}" font-size="15" font-weight="650" text-anchor="end">{pct(q)}</text>')
    page("每道题", f"{len(d.keys)} 道配方，每题 {d.games} 局：全部 {d.rate(f'{NEW}-1000', d.keys):.1f}%，高难 {d.rate(f'{NEW}-1000', d.expert):.1f}%",
         f"达标率（%），从 2.0 排到 7.55，黄字是高难，绿色分数是涨了 1 个百分点以上，橙色是跌了 1 个以上",
         f'<svg style="margin-top:10px" width="1412" height="{per * 32 + 72}" overflow="visible">{"".join(out)}{legend(8, per * 32 + 58)}</svg>', [WHO], per * 32 + 270, 1500)


def zones(d):
    """按版本分区"""
    short = {None: "常规", "5.x 天穹街高难": "天穹街", "5.51 辉煌工具高难": "辉煌工具", "6.x 莫雯/辉煌工具与水城高难": "莫雯水城", "7.x 损毁的水道高难": "水道"}
    groups = {}
    for k in d.keys:
        r = d.recipes[k]
        zone = r["highlight_zone"] if r["is_expert"] else None
        groups.setdefault((r["expansion"], short.get(zone, zone)), []).append(k)
    order = sorted(groups, key=lambda g: (g[0], g[1] != "常规"))
    cols = [groups[g] for g in order] + [d.keys, d.expert]
    head = "".join(f"<th>{a}<small>{b} {len(groups[a, b])} 题</small></th>" for a, b in order) + f'<th style="width:20px"></th><th style="width:100px">全部<small>{len(d.keys)} 题</small></th><th style="width:100px">高难<small>{len(d.expert)} 题</small></th>'
    body = ""
    for s, color in ((NEW, WHITE), (OLD, GREY)):
        cells = [f'<td style="background:{heat(v)}">{pct(v)}</td>' for v in (d.rate(f"{s}-1000", c) for c in cols)]
        body += f'<tr class="{"us" if s == NEW else ""}"><th class=name><i style="background:{color}"></i>SirenCraft{s}</th>{"".join(cells[:-2])}<td></td>{"".join(cells[-2:])}</tr>'
    page("分区", "按版本看达标率", f"达标率（%），每题 {d.games} 局", f'<table><tr><th class=name style="width:180px"></th>{head}</tr>{body}</table>', [WHO], 370)


def progress(d):
    """1229 → 1230，同题同球色逐局比"""
    a, b, m = f"{OLD}-1000", f"{NEW}-1000", f"{NEW}-oldnet-1000"
    last = [k for k in d.normal if d.recipes[k]["expansion"] == "7.x"]
    groups = [(f"全部 {len(d.keys)} 题", d.keys), (f"高难 {len(d.expert)} 题", d.expert), (f"普通 {len(d.normal)} 题", d.normal), (f"其中 7.x 普通 {len(last)} 题", last)]
    best = sorted(d.keys, key=lambda k: d.rate(a, [k]) - d.rate(b, [k]))[:8]
    out = []

    def panel(x0, name, width, title, rows, low, ticks):
        x = lambda v: x0 + name + (v - low) / (100 - low) * width
        out.append(f'<text x="{x0}" y="18" fill="#eef0f4" font-size="17" font-weight="650">{title}</text>')
        end = 56 + 44 * len(rows)
        for t in ticks:
            out.append(f'<line x1="{x(t)}" x2="{x(t)}" y1="38" y2="{end}" stroke="#343946"/><text x="{x(t)}" y="{end + 20}" fill="#9ba1ad" font-size="13.5" text-anchor="middle">{t}</text>')
        for i, (label, p, q, note, doubt) in enumerate(rows):
            y = 66 + 44 * i
            out.append(f'<text x="{x0}" y="{y + 5}" fill="#dfe3ea" font-size="15.5">{label}</text>' + dots(x, y, p, q))
            out.append(f'<text x="{x0 + name + width + 18}" y="{y + 5}" fill="#c3c8d2" font-size="15.5">{p:.1f} → <tspan fill="#fff" font-weight="700">{q:.1f}</tspan></text>'
                       f'<text x="{x0 + name + width + 128}" y="{y + 5}" fill="{GREEN if q - p > doubt else "#c3c8d2"}" font-size="15.5" font-weight="650">{q - p:+.1f}<tspan fill="#9ba1ad" font-weight="400">{note}</tspan></text>')
    panel(0, 158, 200, "总成绩", [(n, d.rate(a, k), d.rate(b, k), f" ±{d.error(k):.1f}", d.error(k)) for n, k in groups], 94, (94, 96, 98, 100))
    panel(640, 190, 270, "涨得最多的 8 题", [(" ".join(d.label(k)), d.rate(a, [k]), d.rate(b, [k]), "", 0) for k in best], 78, (80, 85, 90, 95, 100))
    out.append(legend(7, 292))
    line, net = d.rate(m, d.keys) - d.rate(a, d.keys), d.rate(b, d.keys) - d.rate(m, d.keys)
    text = lambda y, t, head=False: out.append(f'<text x="0" y="{y}" fill="{"#eef0f4" if head else "#c3c8d2"}" font-size="{16 if head else 15}" font-weight="{650 if head else 400}">{t}</text>')
    text(346, "为什么涨", True)
    text(374, f"程序改动，主要是把握低于四成才求稳，以前是八成：{line:+.2f}")
    text(400, f"重新训练的网络：{net:+.2f}")
    k = min(d.keys, key=lambda k: d.rate(b, [k]) - d.rate(a, [k]))
    hard = [r for r in mission_rows() if r["kind"] == "超难"]
    score = {(r["version"], r["gear"], r["mission"]): float(r["score"]) for r in hard}
    g, n = min({(r["gear"], r["mission"]) for r in hard if r["version"] == OLD}, key=lambda x: score[(NEW, *x)] - score[(OLD, *x)])
    reward = [mean([float(r["reward"]) for r in gear_rows(20, s)]) * 100 for s in (OLD, NEW)]
    text(440, "代价", True)
    text(468, f"{len(d.keys)} 题里降得最多的是{d.label(k)[1]}：{d.rate(a, [k]):.1f} → {d.rate(b, [k]):.1f}（±{d.error([k]):.1f}{'，在误差以内' if d.rate(a, [k]) - d.rate(b, [k]) <= d.error([k]) else ''}）")
    text(494, f"宇宙任务也有退的：{GEARS[g]}时，{next(r['name'] for r in hard if r['mission'] == n).split('】')[1]} {score[OLD, g, n]:.0f} → {score[NEW, g, n]:.0f} 分")
    text(520, f"装备低 20 级时，平均奖励略少：{reward[0]:.1f} → {reward[1]:.1f}")
    page("进步", f"{OLD} → {NEW}：全部 {len(d.keys)} 题 {d.rate(a, d.keys):.1f}% → {d.rate(b, d.keys):.1f}%", f"达标率（%），每题 {d.games} 局。± 是 95% 误差，涨幅没超过误差的不标绿",
         f'<svg width="1312" height="536" overflow="visible">{"".join(out)}</svg>', [WHO], 741)


def mission_rows():
    """限定技能按最优分法算的那些"""
    return [r for r in read(os.path.join(RESULTS, "missions.tsv")) if r["policy"] == "dp_optimal"]


def gear_rows(level, version):
    return read(os.path.join(RESULTS, "gear", f"低{level}级-SirenCraft{version}.tsv"))


def gear():
    """装备跟不上时"""
    out = []
    for g, (level, title) in enumerate(((0, "当级混搭装"), (10, "装备低 10 级"), (20, "装备低 20 级"))):
        x0 = g * 452
        out.append(f'<text x="{x0}" y="22" fill="#eef0f4" font-size="17" font-weight="650">{title}</text>')
        for k, (key, label) in enumerate((("reward", "平均奖励"), ("made", "做成"), ("goal_rate", "满分"))):
            y = 46 + k * 100
            out.append(f'<text x="{x0}" y="{y + 12}" fill="#9ba1ad" font-size="15">{label}</text>')
            for i, (s, color) in enumerate(((NEW, WHITE), (OLD, GREY))):
                v, yy = mean([float(r[key]) for r in gear_rows(level, s)]) * 100, y + 22 + i * 28
                out.append(f'<text x="{x0}" y="{yy + 14}" fill="{"#fff" if i == 0 else "#c3c8d2"}" font-size="15" font-weight="{750 if i == 0 else 400}">SirenCraft{s}</text><rect x="{x0 + 130}" y="{yy + 2}" width="225" height="15" rx="3" fill="#262a35"/>'
                           f'<rect x="{x0 + 130}" y="{yy + 2}" width="{225 * v / 100:.1f}" height="15" rx="3" fill="{color}"/><text x="{x0 + 366}" y="{yy + 14}" fill="{"#fff" if i == 0 else "#c3c8d2"}" font-size="15" font-weight="{750 if i == 0 else 400}">{v:.1f}</text>')
    page("低装", "装备跟不上时：够不到满分就退一档", "17 道 20～99 级的配方，混搭装、不镶嵌、不吃食药（%）。奖励按收藏品档位或 HQ 率折算，做坏算 0",
         f'<svg width="1312" height="340" overflow="visible">{"".join(out)}</svg>', [f"在 SirenCraft 的模拟器里打，每题 150 局。{OLD} 是 2026-12-29 的旧版。"], 540)


def missions():
    """宇宙探索任务：3 个超难看平均分，7 个标准看金星率"""
    rows = mission_rows()
    gears = [(g, name, "1.75 倍主手" if g.endswith("175") else "1.5 倍主手") for g, name in GEARS.items()]
    pick = lambda s, g, hard, key: [float(r[key]) for r in rows if r["version"] == s and r["gear"] == g and (r["kind"] == "超难") == hard]
    versions = ((NOW, GREEN), (NEW, WHITE), (OLD, GREY))
    out = []
    for x0, title, hard, key, scale, text in ((190, "3 个超难任务，平均每次得分", True, "score", 18000, "{:.0f}"), (800, "7 个标准任务，金星率（%）", False, "gold", 100, "{:.1f}")):
        out.append(f'<text x="{x0}" y="18" fill="#eef0f4" font-size="17" font-weight="650">{title}</text>')
        for i, (g, _, _) in enumerate(gears):
            for j, (s, color) in enumerate(versions):
                v, y = mean(pick(s, g, hard, key)), 40 + i * 104 + j * 26
                out.append(f'<rect x="{x0}" y="{y}" width="{400 * v / scale:.1f}" height="18" rx="3" fill="{color}"/><text x="{x0 + 400 * v / scale + 10:.1f}" y="{y + 15}" fill="{"#fff" if j == 0 else "#c3c8d2"}" font-size="15.5" font-weight="{750 if j == 0 else 400}">{text.format(v)}</text>')
    for i, (_, a, b) in enumerate(gears):
        out.append(f'<text x="0" y="{70 + i * 104}" fill="#dfe3ea" font-size="15.5">{a}</text><text x="0" y="{92 + i * 104}" fill="#9ba1ad" font-size="14">{b}</text>')
    for i, (s, color) in enumerate(versions):
        out.append(f'<circle cx="{7 + i * 150}" cy="474" r="6.5" fill="{color}"/><text x="{21 + i * 150}" y="479" fill="#c3c8d2" font-size="15">SirenCraft{s}</text>')
    page("任务分", "宇宙探索任务：三版对比", f"每种情况 {rows[0]['games']} 局，各版遇到的球色和随机数完全一样",
         f'<svg width="1312" height="488" overflow="visible">{"".join(out)}</svg>',
         [f"{NOW} 没有重新训练，网络和 {NEW} 是同一份，涨的分来自超难任务的参数调整：宁可少满几件，也要在限时里多做几件。标准任务的打法没变。",
          "分数按国服 7.55 的任务计分和限时规则算。限定技能怎么分给每一件，由评测程序算出最好的分法，所以这是理论上限，不是实机成绩。"], 745)


if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("--bench", required=True)
    data = Data(p.parse_args().bench)
    every(data)
    zones(data)
    progress(data)
    gear()
    missions()
