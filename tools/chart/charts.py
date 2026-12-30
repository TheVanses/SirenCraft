"""画 results/ 里的对比图。

python -X utf8 -I tools/chart/charts.py --bench <craft-solver-bench 目录>
别家的成绩读它的 results/tables，我们的和本机重测的读 results/bench/*.json。图用本机的 Edge 或 Chrome 截成 PNG。
"""
import argparse
import csv
import json
import math
import os
import random
import subprocess
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
RESULTS = os.path.join(HERE, "..", "..", "results")
BROWSERS = [r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", r"C:\Program Files\Google\Chrome\Application\chrome.exe"]
ZONES = [("2.x", "常规"), ("3.x", "常规"), ("4.x", "常规"), ("5.x", "常规"), ("5.x", "天穹街"), ("5.51", "辉煌工具"), ("6.x", "常规"), ("6.x", "莫雯水城"), ("7.x", "常规"), ("7.x", "宇宙探索"), ("7.55", "水道")]
GROUPS = [
    ["icexiv-sh-det-50ms", "icexiv-sh-det-20ms", "icexiv-puct-20ms", "icexiv-pure-rl", "icexiv-heuristic-20ms"],
    ["craftzero-192", "artisan-expert", "artisan-standard", "craftimizer-step-50ms", "ruri-cs-search", "ruri-g1-onnx"],
    ["raphael-optimal", "raphael-backload", "craftimizer-macro", "bestcraft-dp", "crafty"],
    ["advancedtouch", "teamcraft", "fco", "ffxiv-python-craft"]]
OURS = ["sirencraft", "sirencraft-1229"]
NAMES = {"sirencraft": "SirenCraft1230", "sirencraft-1229": "SirenCraft1229", "icexiv-sh-det-50ms": "icexiv SH-Det 50ms", "icexiv-sh-det-20ms": "icexiv SH-Det 20ms", "icexiv-puct-20ms": "icexiv PUCT 20ms", "icexiv-pure-rl": "icexiv Pure RL",
         "icexiv-heuristic-20ms": "icexiv Heuristic 20ms", "craftzero-192": "CraftZero 192", "artisan-expert": "Artisan 高难", "artisan-standard": "Artisan 普通", "craftimizer-step-50ms": "Craftimizer 逐步 50ms", "ruri-cs-search": "RURI-Craft 搜索 150ms",
         "ruri-g1-onnx": "RURI-Craft G1", "raphael-optimal": "Raphael 最优", "raphael-backload": "Raphael 后置品质", "craftimizer-macro": "Craftimizer 宏", "bestcraft-dp": "BestCraft", "crafty": "Crafty",
         "advancedtouch": "AdvancedTouch", "teamcraft": "Teamcraft", "fco": "FCO", "ffxiv-python-craft": "FFxivPythonCraft"}
CSS = """
*{box-sizing:border-box;margin:0}body{background:#1b1d25;color:#eef0f4;font:15px/1.45 "Noto Sans SC","Microsoft YaHei",sans-serif;padding:36px 44px 30px}
h1{font-size:30px;font-weight:700}.sub{color:#9ba1ad;margin:5px 0 22px;font-size:15.5px}.foot{color:#9ba1ad;font-size:14.5px;margin-top:20px;line-height:1.65}
table{border-collapse:separate;width:100%;table-layout:fixed}th{font-weight:500;text-align:center;color:#c3c8d2;font-size:15px}th small{display:block;color:#9ba1ad;font-size:13.5px;font-weight:400}
.name{text-align:left;font-size:15.5px;color:#dfe3ea;white-space:nowrap}.name i{display:inline-block;width:8px;height:8px;border-radius:4px;margin-right:9px}
.us .name{font-weight:750;color:#fff;font-size:16.5px}td{text-align:center;font-variant-numeric:tabular-nums}
svg text{font-family:"Noto Sans SC","Microsoft YaHei",sans-serif;font-variant-numeric:tabular-nums}
"""
DOT = {"sirencraft-1229": "#9aa3b5", "sirencraft": "#ffffff", "icexiv": "#4aa8ff", "craftzero": "#ff6b74", "artisan": "#ff9a3c", "craftimizer": "#c58bff", "raphael": "#9a86ff"}


def dot(s):
    return next((c for k, c in DOT.items() if s.startswith(k)), "#8a909c")


def read(path):
    with open(path, encoding="utf-8-sig") as f:
        return list(csv.DictReader(f)) if path.endswith(".csv") else json.load(f)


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


def mem(v):
    return f"{v / 1024:.2f} GB" if v >= 1024 else f"{v:.0f} MB" if v >= 100 else f"{v:.1f} MB"


def mean(x):
    return sum(x) / len(x)


def bootstrap(x, n=4000):
    r = random.Random(20261227)
    m = sorted(mean(r.choices(x, k=len(x))) for _ in range(n))
    return m[int(n * .025)], m[int(n * .975)]


class Data:
    def __init__(self, bench):
        t = os.path.join(bench, "results", "tables")
        self.matrix = read(os.path.join(t, "per_recipe_matrix.csv"))
        self.summary = {r["solver_id"]: r for r in read(os.path.join(t, "overall_summary.csv"))}
        self.recipes = {}
        for r in self.matrix:
            self.recipes.setdefault(r["recipe_id_key"], r)
        self.keys = sorted(self.recipes, key=lambda k: int(self.recipes[k]["recipe_index"]))
        self.expert = [k for k in self.keys if self.recipes[k]["is_expert"] == "1"]
        self.cells = {(r["solver_id"], r["recipe_id_key"]): (r["effective_status"], float(r["target_success_rate_pct"] or 0)) for r in self.matrix}
        self.local = {}
        for f in os.listdir(os.path.join(RESULTS, "bench")):
            if f.endswith(".json"):
                self.local[f[:-5]] = {r["id"]: r for r in read(os.path.join(RESULTS, "bench", f))}
        for s in OURS:
            for k, r in self.local[s].items():
                self.cells[s, k] = ("supported", r["target_success_rate"] * 100)
        self.zones = []
        for k in self.keys:
            z = self.recipes[k]["zone"]
            if z not in self.zones:
                self.zones.append(z)

    def rates(self, solver, keys):
        return [self.cells[solver, k][1] for k in keys if self.cells[solver, k][0] == "supported"]

    def hard(self, s, key="target_success_rate"):
        """高难 19 题：我们的两版用每题 1000 局的，别家用公布的 50 局"""
        return [self.local[s + "-1000"][k][key] * 100 for k in self.expert] if s in OURS else self.rates(s, self.expert)

    def name(self, s):
        return NAMES.get(s) or self.summary[s]["solver_label"]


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


def panorama(d):
    """全部求解器 × 56 题"""
    rows, w, x0, y = [], 11.6, 210, 70
    step = 14.6
    def x(i):
        return x0 + i * step
    ends = {}
    for i, k in enumerate(d.keys):
        ends.setdefault(d.recipes[k]["expansion"], []).append(i)
    for e, ii in ends.items():
        rows.append(f'<rect x="{x(ii[0])}" y="14" width="{x(ii[-1]) + w - x(ii[0])}" height="24" rx="3" fill="#262a35"/><text x="{(x(ii[0]) + x(ii[-1]) + w) / 2}" y="31" fill="#d5d9e2" font-size="15" text-anchor="middle">{e}（{len(ii)}）</text>')
    for i, k in enumerate(d.keys):
        if k in d.expert:
            rows.append(f'<rect x="{x(i)}" y="50" width="{w}" height="4" fill="#f0b43c"/>')
    rows.append('<text x="0" y="57" fill="#9ba1ad" font-size="14.5">求解器</text>')
    for t, p in (("支持题数", 1085), ("全部 56 题", 1180), ("高难 19 题", 1282)):
        rows.append(f'<text x="{p}" y="57" fill="#9ba1ad" font-size="14.5" text-anchor="middle">{t}</text>')
    rows.append('<text x="1510" y="57" fill="#9ba1ad" font-size="14.5" text-anchor="end">峰值内存（对数）</text>')
    for g, group in enumerate([["sirencraft", "sirencraft-1229"]] + GROUPS):
        for s in group:
            us = s == "sirencraft"
            h = 30 if us else 24
            if us:
                rows.append(f'<rect x="-8" y="{y - 5}" width="1526" height="{h + 10}" rx="5" fill="#2b3346" stroke="#fff" stroke-width="1.4"/>')
            rows.append(f'<circle cx="5" cy="{y + h / 2}" r="4" fill="{dot(s)}"/><text x="18" y="{y + h / 2 + 5}" fill="{"#fff" if us else "#dfe3ea"}" font-size="{17 if us else 15.5}" font-weight="{750 if us else 400}">{d.name(s)}</text>')
            for i, k in enumerate(d.keys):
                status, v = d.cells[s, k]
                fill = heat(v) if status == "supported" else "#6b1420" if status == "broken" else "#252831"
                rows.append(f'<rect x="{x(i)}" y="{y}" width="{w}" height="{h}" rx="1.5" fill="{fill}"/>')
                if status == "broken":
                    rows.append(f'<text x="{x(i) + w / 2}" y="{y + 16}" fill="#ffb3b8" font-size="10" text-anchor="middle">B</text>')
            n, a, e = len(d.rates(s, d.keys)), d.rates(s, d.keys), d.hard(s)
            c = "#fff" if us else "#c3c8d2"
            rows.append(f'<text x="1085" y="{y + h / 2 + 5}" fill="{c}" font-size="15" text-anchor="middle">{n}/56</text>')
            for values, need, p in ((a, 56, 1180), (e, 19, 1282)):
                if values:
                    v = mean(values)
                    rows.append(f'<rect x="{p - 44}" y="{y}" width="88" height="{h}" rx="3" fill="{heat(v)}"/><text x="{p}" y="{y + h / 2 + 5}" fill="#fff" font-size="15" text-anchor="middle" font-weight="{750 if us else 500}">{v:.1f}%{"" if len(values) == need else " *"}</text>')
                else:
                    rows.append(f'<text x="{p}" y="{y + h / 2 + 5}" fill="#777d89" font-size="13" text-anchor="middle">–</text>')
            m = max(r["peak_rss_mib"] for r in d.local[s].values()) if s in OURS else float(d.summary[s]["peak_rss_mib_max"])
            length = 90 * math.log(m / 3) / math.log(4096 / 3)
            rows.append(f'<rect x="1346" y="{y + h / 2 - 4}" width="90" height="8" rx="2" fill="#262a35"/><rect x="1346" y="{y + h / 2 - 4}" width="{length:.1f}" height="8" rx="2" fill="#4aa8ff"/><text x="1510" y="{y + h / 2 + 5}" fill="{c}" font-size="15" text-anchor="end">{mem(m)}</text>')
            y += h + (9 if us else 4)
        y += 13
    legend = "".join(f'<rect x="{1040 + i * 34}" y="-16" width="34" height="11" fill="{heat(v)}"/><text x="{1057 + i * 34}" y="-22" fill="#9ba1ad" font-size="13" text-anchor="middle">{v}</text>' for i, v in enumerate((0, 25, 50, 75, 90, 95, 100)))
    legend += '<rect x="1300" y="-18" width="14" height="14" rx="2" fill="#6b1420"/><text x="1320" y="-6" fill="#9ba1ad" font-size="14">失效</text><rect x="1366" y="-18" width="14" height="14" rx="2" fill="#252831" stroke="#444a57"/><text x="1386" y="-6" fill="#9ba1ad" font-size="14">不支持</text><rect x="1446" y="-13" width="14" height="4" fill="#f0b43c"/><text x="1466" y="-6" fill="#9ba1ad" font-size="14">高难</text>'
    a, e = mean(d.rates("sirencraft", d.keys)), mean(d.hard("sirencraft"))
    page("全景", f"21 组求解器 × 56 道配方：SirenCraft1230 全部 {a:.1f}%，高难 {e:.1f}%", "一格一道配方，从 2.0 排到 7.55，颜色是达标率（%）。普通题每题 30 局，高难 50 局，球色和随机数各家相同",
         f'<svg width="1512" height="{y + 28}" viewBox="0 -34 1512 {y + 22}" overflow="visible">{legend}{"".join(rows)}</svg>',
         ["SirenCraft1230 是现在的版本，1229 是 2026-12-29 的旧版，都在 Windows 上测，“高难 19 题”一列是每题 1000 局的成绩；其余 20 组是 craft-solver-bench 公布的成绩（Linux）。带 * 的只算它支持的题；内存受系统影响，跨系统只看量级。"], y + 240, 1600)


def table(d):
    """头部求解器按版本分区"""
    solvers = OURS + GROUPS[0] + ["craftzero-192"]
    head = "".join(f'<th>{a}<small>{b}</small></th>' for a, b in ZONES) + '<th style="width:20px"></th><th style="width:92px">全部 56 题</th><th style="width:92px">高难 19 题</th>'
    values = {s: [mean(d.rates(s, [k for k in d.keys if d.recipes[k]["zone"] == z])) for z in d.zones] + [mean(d.rates(s, d.keys)), mean(d.hard(s))] for s in solvers}
    top = [max(round(values[s][i], 1) for s in solvers) for i in range(13)]
    body = ""
    for s in solvers:
        cells = [f'<td style="background:{heat(v)}" class="{"best" if round(v, 1) == top[i] else ""}">{pct(v)}</td>' for i, v in enumerate(values[s])]
        body += f'<tr class="{"us" if s == "sirencraft" else ""}"><th class=name><i style="background:{dot(s)}"></i>{d.name(s)}</th>{"".join(cells[:11])}<td></td>{"".join(cells[11:])}</tr>'
    css = "<style>table{border-spacing:4px}td{height:46px;border-radius:4px;font-size:17.5px;color:#e6f2ec}td.best{font-weight:800;color:#fff}td.best::after{content:'';display:block;width:16px;height:2px;background:#fff;margin:0 auto}.us td:not(:empty){box-shadow:0 0 0 1.5px #fff}</style>"
    x, y = d.hard("sirencraft"), d.hard("icexiv-sh-det-50ms")
    lo, hi = bootstrap([p - q for p, q in zip(x, y)])
    page("分区", f"头部对比：高难 19 题 {mean(x):.1f}% 对 {mean(y):.1f}%", "按版本分区的达标率（%），普通题每题 30 局，高难 50 局。白线是每列最高的，一位小数相同算并列",
         f'{css}<table><tr><th class=name style="width:220px"></th>{head}</tr>{body}</table>',
         [f"高难比 icexiv 最强档高 {mean(x) - mean(y):.1f} 个百分点，按配方配对重采样的 95% 区间 [{lo:+.1f}, {hi:+.1f}]。icexiv 和 CraftZero 是 craft-solver-bench 公布的成绩。1230 是现在的版本，1229 是 2026-12-29 的旧版。",
          "最右一列，SirenCraft 两版是每题 1000 局的成绩，别家是 50 局；其他列都是 30 或 50 局，所以和左边分区的平均对不上。"], 710)
    return mean(x) - mean(y), lo, hi


def rules(d):
    """达标率和按游戏规则折算的得分"""
    solvers = OURS + GROUPS[0] + ["craftzero-192", "raphael-optimal"]
    def pair(s, expert):
        keys = d.expert if expert else d.keys
        if s in OURS:
            return (mean(d.hard(s)), mean(d.hard(s, "mean_utility"))) if expert else (mean(d.rates(s, keys)), mean([d.local[s][k]["mean_utility"] for k in keys]) * 100)
        r = d.summary[s]
        return mean(d.rates(s, keys)), float(r["expert_utility_pct" if expert else "mean_utility_pct"])
    rows = OURS + sorted(solvers[len(OURS):], key=lambda s: -pair(s, False)[1])
    out, y = [], 62
    panels = [(False, 220, 84, 4, "全部 56 题"), (True, 790, 84, 4, "高难 19 题")]
    for expert, x0, low, step, t in panels:
        out.append(f'<text x="{x0}" y="18" fill="#eef0f4" font-size="16" font-weight="650">{t}</text>')
        for v in range(low, 101, step):
            p = x0 + (v - low) / (100 - low) * 380
            out.append(f'<line x1="{p}" x2="{p}" y1="34" y2="{58 + 50 * len(rows)}" stroke="#343946"/><text x="{p}" y="{78 + 50 * len(rows)}" fill="#9ba1ad" font-size="13.5" text-anchor="middle">{v}</text>')
        out.append(f'<text x="{x0 + 528}" y="40" fill="#9ba1ad" font-size="12.5" text-anchor="end">达标 → 得分</text>')
    for s in rows:
        us = s == "sirencraft"
        if us:
            out.insert(0, f'<rect x="-8" y="{y - 12}" width="1334" height="42" rx="6" fill="#2b3346" stroke="#fff" stroke-width="1.4"/>')
        out.append(f'<circle cx="5" cy="{y + 9}" r="4" fill="{dot(s)}"/><text x="18" y="{y + 14}" fill="{"#fff" if us else "#dfe3ea"}" font-size="16" font-weight="{750 if us else 400}">{d.name(s)}</text>')
        for expert, x0, low, *_ in panels:
            a, b = pair(s, expert)
            if b < low:
                out.append(f'<path d="M{x0 + 14} {y + 2} l-11 7 l11 7 z" fill="{dot(s)}"/><text x="{x0 + 24}" y="{y + 14}" fill="#9ba1ad" font-size="13.5">不到 {low}</text>')
                out.append(f'<text x="{x0 + 528}" y="{y + 14}" fill="#c3c8d2" font-size="15.5" text-anchor="end">{a:.1f} → {b:.1f}</text>')
                continue
            p, q = (x0 + (v - low) / (100 - low) * 380 for v in (max(a, low), b))
            out.append(f'<rect x="{x0}" y="{y + 5}" width="{q - x0:.1f}" height="8" rx="4" fill="{dot(s)}" opacity=".4"/><circle cx="{p:.1f}" cy="{y + 9}" r="6" fill="#1b1d25" stroke="{dot(s)}" stroke-width="2.5"/><circle cx="{q:.1f}" cy="{y + 9}" r="6.5" fill="{dot(s)}" stroke="#1b1d25" stroke-width="1.5"/>')
            out.append(f'<text x="{x0 + 528}" y="{y + 14}" fill="{"#fff" if us else "#c3c8d2"}" font-size="15.5" text-anchor="end" font-weight="{750 if us else 400}">{a:.1f} → {b:.1f}</text>')
        y += 50
    page("规则得分", f"按游戏规则算分：SirenCraft1230 全部 {pair('sirencraft', False)[1]:.1f}，高难 {pair('sirencraft', True)[1]:.1f}", "空心圆是达标率，实心圆是得分（%）。能出 HQ 的按 HQ 概率算，收藏品和宇宙探索按档位算，有必要品质的差一点也是 0 分。横轴只画 84 分以上",
         f'<svg width="1312" height="{y + 40}" overflow="visible">{"".join(out)}</svg>', ["普通题每题 30 局，高难 50 局；右边一栏 SirenCraft 两版是每题 1000 局。得分由 craft-solver-bench 的评测器计算，其他求解器是它公布的成绩。"], y + 235)


def cost(d):
    """高难达标率对内存、CPU、步数，只画高分的一块"""
    points, low = [], 90
    for s in OURS + GROUPS[0] + ["craftzero-192", "artisan-expert", "craftimizer-step-50ms", "raphael-optimal"]:
        rate = d.hard(s)
        if s in d.local:
            r = [d.local[s][k] for k in d.expert]
            m, cpu, steps = max(x["peak_rss_mib"] for x in d.local[s].values()), mean([x["cpu_core_ms_per_recipe"] / x["episodes_run"] for x in r]), mean([x["mean_steps"] for x in r])
        else:
            r = d.summary[s]
            m, cpu, steps = float(r["peak_rss_mib_max"]), float(r["expert_cpu_per_episode_ms"]), float(r["expert_mean_steps"])
        points.append((s, mean(rate), bootstrap(rate), m, cpu, steps))
    below = [p for p in points if p[1] < low]
    points = [p for p in points if p[1] >= low]
    ms = lambda v: f"{v / 1000:.2f} 秒" if v >= 1000 else f"{v:.0f} 毫秒" if v >= 10 else f"{v:.1f} 毫秒"
    short = lambda s: {"sirencraft": "SirenCraft1230", "sirencraft-1229": "SirenCraft1229", "craftzero-192": "CraftZero"}.get(s) or d.name(s).replace("icexiv ", "")
    panels = [("峰值内存（对数）", 3, True, 4, 6000, [(4, "4 MB"), (16, "16 MB"), (64, "64 MB"), (256, "256 MB"), (1024, "1 GB"), (4096, "4 GB")], mem),
              ("高难每局 CPU 时间（对数）", 4, True, 1.5, 12000, [(3, "3 毫秒"), (10, "10"), (30, "30"), (100, "100"), (300, "300"), (1000, "1 秒"), (3000, "3 秒")], ms),
              ("高难每局步数", 5, False, 41, 45, [(v, str(v)) for v in range(41, 46)], lambda v: f"{v:.1f} 步")]
    out, W, H, top = [], 402, 560, 44
    fy = lambda v: top + (100 - v) / (100 - low) * H
    for n, (title, idx, log, a, b, ticks, show) in enumerate(panels):
        x0 = 34 + n * 438
        fx = (lambda v: x0 + math.log(v / a) / math.log(b / a) * W) if log else (lambda v: x0 + (v - a) / (b - a) * W)
        out.append(f'<text x="{x0}" y="20" fill="#eef0f4" font-size="18" font-weight="650">{title}</text>')
        for v in range(low, 101, 2):
            out.append(f'<line x1="{x0}" x2="{x0 + W}" y1="{fy(v)}" y2="{fy(v)}" stroke="#343946"/>')
            if n == 0:
                out.append(f'<text x="{x0 - 8}" y="{fy(v) + 5}" fill="#9ba1ad" font-size="14" text-anchor="end">{v}</text>')
        for t, label in ticks:
            out.append(f'<text x="{fx(t)}" y="{top + H + 25}" fill="#9ba1ad" font-size="14" text-anchor="middle">{label}</text>')
        at = [(fx(p[idx]), fy(p[1])) for p in points]
        # 三格的纵轴相同，区间只在第一格画，免得挡字
        for p, (x, y) in zip(points, at) if n == 0 else []:
            lo, hi = p[2]
            out.append(f'<line x1="{x}" x2="{x}" y1="{fy(min(hi, 100))}" y2="{fy(max(lo, low))}" stroke="{dot(p[0])}" stroke-width="2" opacity=".28"/>')
        for p, (x, y) in zip(points, at):
            out.append(f'<circle cx="{x}" cy="{y}" r="{9 if p[0] in OURS else 7.5}" fill="{dot(p[0])}" stroke="#1b1d25" stroke-width="2"/>')
        placed = []
        for p, (x, y) in zip(points, at):
            us = p[0] in OURS
            name, value = short(p[0]), show(p[idx])
            w = max(sum(16 if ord(c) > 255 else 8.8 for c in t) for t in (name, value)) + 4
            # 两行字放在点的四周，挑第一个不压到别的点和字的位置，实在不行再往外挪
            spots = [(x + side * 15, y + dy, "start" if side > 0 else "end") for dy in (0, -16, 16, -30, 30) for side in (1, -1)] + [(x + dx, y + dy, "middle") for dy in (-34, 34, 42, -42) for dx in (0, 25, -25, 45, -45)]
            for sx, sy, anchor in spots + [(x + g, y + dy, "start") for g in (15, 40) for dy in (-60, 60, -90, 90)]:
                left = sx if anchor == "start" else sx - w if anchor == "end" else sx - w / 2
                box = (left, sy - 19, left + w, sy + 19)
                if box[0] < x0 or box[2] > x0 + W + 14 or box[1] < top - 6 or box[3] > top + H:
                    continue
                if any(box[0] < q[2] + 3 and box[2] > q[0] - 3 and box[1] < q[3] and box[3] > q[1] for q in placed):
                    continue
                if any(box[0] - 9 < qx < box[2] + 9 and box[1] - 7 < qy < box[3] + 7 for qx, qy in at if (qx, qy) != (x, y)):
                    continue
                break
            else:
                raise SystemExit(f"{title}：{name} 没有地方放字")
            placed.append(box)
            out.append(f'<text x="{sx}" y="{sy - 3}" fill="{"#fff" if us else "#dfe3ea"}" font-size="15.5" text-anchor="{anchor}" font-weight="{750 if us else 500}" paint-order="stroke" stroke="#1b1d25" stroke-width="5">{name}</text><text x="{sx}" y="{sy + 15}" fill="{"#fff" if us else "#b4bac6"}" font-size="14.5" text-anchor="{anchor}" paint-order="stroke" stroke="#1b1d25" stroke-width="5">{value}</text>')
    us, ice = (next(p for p in points if p[0] == s) for s in ("sirencraft", "icexiv-sh-det-50ms"))
    page("开销", f"开销：高难每局用 {ms(us[4])} CPU，icexiv 最强档 {ms(ice[4])}", f"纵轴是高难 19 题达标率（%），SirenCraft 每题 1000 局，别家 50 局，只画 {low} 以上，越靠左上越好。第一格的淡竖线是按配方重采样的 95% 区间",
         f'<svg width="1312" height="{top + H + 36}" overflow="visible">{"".join(out)}</svg>',
         [f"达标率不到 {low}% 没画：" + "，".join(f"{d.name(p[0])} {p[1]:.1f}%{'（只支持 13 题）' if p[0] == 'artisan-expert' else ''}" for p in below) + "。",
          "1230 是现在的 SirenCraft，1229 是 2026-12-29 的旧版。SirenCraft 和 icexiv 的开销在同一台 Windows 机器上量，单线程；icexiv 的达标率和 CraftZero 的全部数据是 craft-solver-bench 公布的。"], 880)


def progress(d):
    """1229 → 1230，同题同球色逐局比"""
    a, b = d.local["sirencraft-1229-1000"], d.local["sirencraft-1000"]
    rate = lambda t, keys: mean([t[k]["target_success_rate"] for k in keys]) * 100
    def error(keys):
        v = 0
        for k in keys:
            e = [q - p for p, q in zip(a[k]["episode_target_success"], b[k]["episode_target_success"])]
            v += sum((x - mean(e)) ** 2 for x in e) / (len(e) - 1) / len(e)
        return 196 * math.sqrt(v) / len(keys)
    normal = [k for k in d.keys if k not in d.expert]
    groups = [("全部 56 题", d.keys), ("高难 19 题", d.expert), ("普通 37 题", normal), ("其中 7.x 普通 11 题", [k for k in normal if a[k]["patch"].startswith("7")])]
    best = sorted(d.keys, key=lambda k: a[k]["target_success_rate"] - b[k]["target_success_rate"])[:8]
    out = []
    def panel(x0, name, width, title, rows, low, ticks):
        x = lambda v: x0 + name + (v - low) / (100 - low) * width
        out.append(f'<text x="{x0}" y="18" fill="#eef0f4" font-size="17" font-weight="650">{title}</text>')
        end = 56 + 44 * len(rows)
        for t in ticks:
            out.append(f'<line x1="{x(t)}" x2="{x(t)}" y1="38" y2="{end}" stroke="#343946"/><text x="{x(t)}" y="{end + 20}" fill="#9ba1ad" font-size="13.5" text-anchor="middle">{t}</text>')
        for i, (label, p, q, note) in enumerate(rows):
            y = 66 + 44 * i
            out.append(f'<text x="{x0}" y="{y + 5}" fill="#dfe3ea" font-size="15.5">{label}</text><line x1="{x(p)}" x2="{x(q)}" y1="{y}" y2="{y}" stroke="#4fc08d" stroke-width="4"/>')
            out.append(f'<circle cx="{x(p)}" cy="{y}" r="6.5" fill="#9aa3b5" stroke="#1b1d25" stroke-width="2"/><circle cx="{x(q)}" cy="{y}" r="7" fill="#fff" stroke="#1b1d25" stroke-width="2"/>')
            out.append(f'<text x="{x0 + name + width + 18}" y="{y + 5}" fill="#c3c8d2" font-size="15.5">{p:.1f} → <tspan fill="#fff" font-weight="700">{q:.1f}</tspan></text><text x="{x0 + name + width + 128}" y="{y + 5}" fill="#4fc08d" font-size="15.5" font-weight="700">{q - p:+.1f}<tspan fill="#9ba1ad" font-weight="400" font-size="13.5">{note}</tspan></text>')
    panel(0, 158, 200, "总成绩", [(n, rate(a, k), rate(b, k), f" ±{error(k):.1f}") for n, k in groups], 94, (94, 96, 98, 100))
    panel(640, 190, 270, "涨得最多的 8 题", [(f'{a[k]["patch"]} {a[k]["name_zh"]}', rate(a, [k]), rate(b, [k]), "") for k in best], 78, (80, 85, 90, 95, 100))
    out.append('<circle cx="7" cy="292" r="6.5" fill="#9aa3b5"/><text x="22" y="297" fill="#c3c8d2" font-size="15">SirenCraft1229</text><circle cx="157" cy="292" r="7" fill="#fff"/><text x="172" y="297" fill="#c3c8d2" font-size="15">SirenCraft1230</text>')
    m = d.local["sirencraft-1230-oldnet-1000"]
    line, net = rate(m, d.keys) - rate(a, d.keys), rate(b, d.keys) - rate(m, d.keys)
    out.append(f'<text x="0" y="346" fill="#eef0f4" font-size="16" font-weight="650">为什么涨</text><text x="0" y="374" fill="#c3c8d2" font-size="15">程序改动，主要是把握低于四成才求稳，以前是八成：{line:+.2f}</text><text x="0" y="400" fill="#c3c8d2" font-size="15">换上补练过的网络：{net:+.2f}</text>')
    k = best[0]
    reward = [mean([float(r["reward"]) for r in gear_rows(f"低20级-SirenCraft{s}.tsv")["siren2"]]) * 100 for s in ("1229", "-Artisan")]
    out.append('<text x="0" y="440" fill="#eef0f4" font-size="16" font-weight="650">代价</text>')
    out.append(f'<text x="0" y="468" fill="#c3c8d2" font-size="15">冲得更狠，最难的武器做坏的略多：{a[k]["name_zh"]}做成 {a[k]["completion_rate"] * 100:.1f} → {b[k]["completion_rate"] * 100:.1f}</text>')
    out.append(f'<text x="0" y="494" fill="#c3c8d2" font-size="15">装备低 20 级时，平均奖励略少：{reward[0]:.1f} → {reward[1]:.1f}</text>')
    page("进步", f"1229 → 1230：全部 56 题 {rate(a, d.keys):.1f}% → {rate(b, d.keys):.1f}%", "达标率（%），每题 1000 局，两版遇到的球色和随机数完全一样。± 是 95% 误差",
         f'<svg width="1312" height="510" overflow="visible">{"".join(out)}</svg>', ["SirenCraft1230 是现在的版本，1229 是 2026-12-29 的旧版。"], 715)


def gear_rows(name):
    out = {}
    with open(os.path.join(RESULTS, "gear", name), encoding="utf-8-sig") as f:
        for r in csv.DictReader(f, delimiter="\t"):
            out.setdefault(r["policy"], []).append(r)
    return out


def gear():
    """装备跟不上时"""
    solvers = [("SirenCraft1230", "siren2", "#ffffff"), ("SirenCraft1229", "1229", "#9aa3b5"), ("icexiv SH-Det 20ms", "ice-shdet20", "#4aa8ff"), ("Artisan", "artisan", "#ff9a3c")]
    out = []
    for g, (level, title) in enumerate(((0, "当级混搭装"), (10, "装备低 10 级"), (20, "装备低 20 级"))):
        d = {**gear_rows(f"低{level}级-SirenCraft-Artisan.tsv"), **gear_rows(f"低{level}级-icexiv.tsv"), "1229": gear_rows(f"低{level}级-SirenCraft1229.tsv")["siren2"]}
        x0 = g * 452
        out.append(f'<text x="{x0}" y="22" fill="#eef0f4" font-size="17" font-weight="650">{title}</text>')
        for k, (key, label) in enumerate((("reward", "平均奖励"), ("made", "做成"), ("goal_rate", "满分"))):
            y = 46 + k * 156
            out.append(f'<text x="{x0}" y="{y + 12}" fill="#9ba1ad" font-size="15">{label}</text>')
            for i, (name, policy, color) in enumerate(solvers):
                v = mean([float(r[key]) for r in d[policy]]) * 100
                yy = y + 22 + i * 28
                out.append(f'<text x="{x0}" y="{yy + 14}" fill="{"#fff" if i == 0 else "#c3c8d2"}" font-size="15" font-weight="{750 if i == 0 else 400}">{name}</text><rect x="{x0 + 150}" y="{yy + 2}" width="205" height="15" rx="3" fill="#262a35"/><rect x="{x0 + 150}" y="{yy + 2}" width="{v * 2.05:.1f}" height="15" rx="3" fill="{color}"/><text x="{x0 + 362}" y="{yy + 14}" fill="#eef0f4" font-size="15" font-weight="{750 if i == 0 else 400}">{v:.1f}</text>')
    page("低装", "装备跟不上时：够不到满分就退一档", "17 道 20～99 级的配方，混搭装、不镶嵌、不吃食药（%）。奖励按收藏品档位或 HQ 率折算，做坏算 0",
         f'<svg width="1312" height="509" overflow="visible">{"".join(out)}</svg>',
         ["在 SirenCraft 的模拟器里打。SirenCraft、Artisan 每题 150 局，icexiv 每题 40 局。icexiv 只冲满分：低 20 级时满分率比我们略高，但做坏的多得多。1229 是 2026-12-29 的旧版。"], 725)


if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("--bench", required=True)
    data = Data(p.parse_args().bench)
    panorama(data)
    print("高难差值 %.2f [%.2f, %.2f]" % table(data))
    rules(data)
    cost(data)
    progress(data)
    gear()
