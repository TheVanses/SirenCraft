"""画 README 的两张示意图和技术细节的四幅流程图，存到 assets/。
流程图用 Mermaid 写，画的时候要联网取它的程序。

python -X utf8 -I tools/chart/diagrams.py
例子是真实局面：配方 38253，禁断装加食药，自己模拟的一局第 48 步。数字是求解器当时算出来的，不是编的。
"""
import json
import os
import re
import subprocess
import sys
import tempfile
import zlib

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from charts import BROWSERS, RESULTS, page

ROUGH = [("仓促", 86.8), ("观察", 86.5), ("工匠的神技", 85.2), ("俭约加工", 84.7), ("阔步", 79.8), ("加工", 79.2)]
DEEP = {"仓促": 86.0, "观察": 90.3, "工匠的神技": 86.5, "俭约加工": 84.2, "阔步": 80.8, "加工": 78.7}
# 球色、概率、颜色，然后是观察之后、仓促成功之后、仓促失败之后各自最好的下一步值多少
NEXT = [("通常", 20, "#c9cdd3", 85.3, 86.3, 73.4), ("高品质", 12, "#f2606b", 94.2, 99.2, 87.7), ("安定", 15, "#e8c547", 85.3, 90.2, 76.1), ("结实", 8, "#6fb7f2", 96.7, 92.7, 79.2),
        ("高效", 15, "#6bd08a", 97.5, 98.1, 87.6), ("大进展", 10, "#4f7be8", 85.3, 86.3, 73.4), ("长持续", 10, "#b47be8", 85.3, 89.5, 73.2), ("强韧", 10, "#9ad3e8", 98.1, 92.4, 78.3)]
CSS = """<style>
.step{display:grid;grid-template-columns:44px 1fr;column-gap:16px;position:relative;padding-bottom:26px}.step:not(:last-child):before{content:"";position:absolute;left:21px;top:46px;bottom:2px;width:2px;background:#3d4250}
.no{width:44px;height:44px;border-radius:22px;background:#2b3040;color:#fff;font-size:21px;font-weight:700;display:flex;align-items:center;justify-content:center}
h2{font-size:22px;line-height:1.35;padding-top:5px}h2 small{font-size:16.5px;font-weight:400;color:#a9afbb;margin-left:10px}.in{margin-top:12px}
.row{display:flex;gap:10px}.box{background:#262a35;border-radius:8px;padding:13px 16px;font-size:17px}.box b{font-size:20px;display:block;white-space:nowrap}.box span{color:#a9afbb;font-size:15.5px}
.dot{display:inline-block;width:12px;height:12px;border-radius:6px;margin-right:7px}
.bar{display:grid;grid-template-columns:110px 1fr 66px;align-items:center;height:32px;font-size:17.5px}.bar i{height:16px;border-radius:0 4px 4px 0;background:#6d7588;display:block}.bar em{font-style:normal;text-align:right;font-variant-numeric:tabular-nums}
.tile{flex:1;background:#262a35;border-radius:6px;text-align:center;padding:7px 0;font-size:14.5px;color:#a9afbb;white-space:nowrap}.tile b{display:block;color:#fff;font-size:18px;font-variant-numeric:tabular-nums}
.card{flex:1;background:#20232d;border:1.5px solid #353a47;border-radius:10px;padding:15px 18px}.card.win{border-color:#4fc08d}.card h3{font-size:20px;display:flex;justify-content:space-between}.card p{color:#a9afbb;font-size:15.5px;margin:9px 0 6px}
.win h3 u{color:#4fc08d}u{text-decoration:none}.tech{margin-top:4px;background:#20232d;border-radius:10px;padding:14px 20px;font-size:16.5px;color:#c3c8d2;line-height:1.75}.tech b{color:#fff}
.foot{font-size:15.5px}.sub{font-size:17px}
</style>"""


def step(no, title, note, body):
    return f'<div class=step><div class=no>{no}</div><div><h2>{title}<small>{note}</small></h2><div class=in>{body}</div></div></div>'


def average(i):
    return sum(c[1] * c[i] for c in NEXT) / 100


def tiles(i):
    return "<div class=row style='gap:6px'>" + "".join(f'<div class=tile><i class=dot style="background:{c[2]};width:10px;height:10px;margin-right:4px"></i>{c[0]}<br>{c[1]}%<b>{c[i]:.0f}</b></div>' for c in NEXT) + "</div>"


def solve():
    # 期望再乘上这一步的时间和冒险折扣，应当正好等于求解器给的值
    assert abs(average(3) - DEEP["观察"]) < 0.3 and abs(0.6 * average(4) + 0.4 * average(5) - DEEP["仓促"]) < 0.6
    facts = [("球色", '<i class=dot style="background:#4f7be8"></i>大进展'), ("品质", "22829 / 31500"), ("耐久", "30 / 60"), ("制作力", "149"), ("内静", "10 层"), ("能用的技能", "15 个")]
    now = "<div class=row>" + "".join(f"<div class=box style='flex:{1.5 if a == "品质" else 1}'><span>{a}</span><b>{b}</b></div>" for a, b in facts) + "</div>"
    bars = "".join(f'<div class=bar><span>{n}</span><i style="width:{(v - 60) / 30 * 100:.0f}%"></i><em>{v:.1f}</em></div>' for n, v in ROUGH)
    rough = f"<div class=row style='gap:28px;align-items:center'><div style='flex:1.5'>{bars}</div><div class=box style='flex:1;line-height:1.6'><b>另外 9 个先不看</b><span>网络觉得它们差得远。只留前 6 个细看，所以快。</span></div></div>"
    cards = (f'<div class="card win"><h3><span>用“观察”</span><u>90.3</u></h3><p>什么都不做，等下一个球色。每种球色下，最好的下一步值：</p>{tiles(3)}</div>'
             f'<div class=card style="margin-top:12px"><h3><span>用“仓促”</span><u>86.0</u></h3><p>成功（60%）时，平均 {average(4):.0f}：</p>{tiles(4)}<p>失败（40%）时，平均 {average(5):.0f}：</p>{tiles(5)}</div>')
    pick = ("<div class=row style='align-items:center'><div class=box style='background:#1f4437'><b>建议：观察</b></div><div style='font-size:17.5px;color:#c3c8d2;padding-left:10px;line-height:1.6'>"
            "网络第一眼觉得“仓促”最好，往后看才发现等一等更值。<br>两招差不多时，会选更快做完的那招。</div></div>")
    body = CSS + step(1, "看现在的局面", "高难配方，已经做到第 48 步", now) + step(2, "网络先给每个技能打分", "满分 100，大致等于做成的把握", rough) \
        + step(3, "前 6 个逐个往后看", "成功或失败、下一个是什么球色，全都算进去", cards) + step(4, "选分最高的", "整个过程不到 1 毫秒", pick) \
        + '<div class=tech><b>技术参数</b>　2 层期望搜索（expectimax），概率精确加权，不抽样　·　粗排留 6 个，粗估不到当前最好 80% 的剪掉<br>估值网络 385 → 256 → 32 → 32，约 10.8 万参数，估一次约 1 微秒　·　算过的局面进缓存</div>'
    page("../assets/求解", "每一步是怎么选出来的", "和象棋引擎一个思路：先凭棋感挑几手，再往后算。", body, ["例子是真实局面，数字都是求解器当时算出来的。第 2 步的横条从 60 开始画，第 3 步只画了 6 个里的 2 个。"], 1395, 1200)


def train():
    def card(no, title, text, tech):
        tech = "<br>".join(tech.split("　·　"))
        return f'<div class=card style="padding:20px 22px"><div style="display:flex;align-items:center;gap:12px"><div class=no>{no}</div><h3 style="font-size:22px">{title}</h3></div><p style="font-size:17.5px;color:#dfe3ea;line-height:1.6;margin:12px 0">{text}</p><p style="line-height:1.6;margin:0;border-top:1px solid #353a47;padding-top:10px">{tech}</p></div>'
    arrow = lambda d, s="": f'<div style="color:#4fc08d;font-size:34px;font-weight:700;line-height:1;text-align:center;{s}">{d}</div>'
    grid = ("<div style='display:grid;grid-template-columns:1fr 56px 1fr;grid-template-rows:auto 48px auto;align-items:stretch'>"
            + card(1, "出题", "随机挑一个配方，配上随机的等级、装备和球色概率。题目总在变，所以背不下来，只能学会看条件。", "1.3 万多个配方归成 772 道题　·　35% 的局改动难度和耐久，30% 的局禁掉几个技能") + arrow("→", "align-self:center")
            + card(2, "自己做", "用现在的网络从头做到尾。偶尔故意换一招，看看会不会更好。", "8% 的步数换招（ε-贪心）　·　30% 的局从随机的半路开始，补上少见的局面")
            + arrow("↑", "align-self:center") + "<div></div>" + arrow("↓", "align-self:center")
            + card(4, "改网络", "拿新答案去纠正网络，让它下次一眼就估得更准。然后回到第 1 步。", "300 万条的回放池，每批 4096 条，Adam 优化　·　把握用交叉熵，用时用平方误差") + arrow("←", "align-self:center")
            + card(3, "回头打分", "对走过的每个局面，把所有技能、所有球色都往后算一步，得到更准的分数。", "一步 Bellman 备份　·　后面走出来的结果再用 TD(λ) 往回传") + "</div>")
    scale = lambda v: (v - 80) / 15 * 100
    row = lambda n, v, c: f'<div class=bar style="grid-template-columns:270px 1fr 66px;height:36px"><span>{n}</span><i style="width:{scale(v):.0f}%;background:{c}"></i><em>{v:.1f}</em></div>'
    example = (f"<div class=card style='margin-top:26px;padding:18px 22px'><h3 style='font-size:20px'>打分的例子：刚用完“观察”的那个局面</h3><div style='margin-top:10px'>{row('网络原来估', 86.6, '#6d7588')}{row('往后算一步得出', average(3), '#4fc08d')}</div>"
               "<p style='font-size:16.5px;margin-bottom:0'>网络估低了，这个更高的分数就成了它要学的新答案。这样的修正，每一轮有十几万条。</p></div>")
    page("../assets/训练", "网络是怎么练出来的", "没有人教它手法，也没有喂别人的记录。自己出题、自己做、自己改，一圈一圈地转。", CSS + grid + example, ["只用 CPU 训练。练完要和旧网络打同样的题，没退步才换上。例子里的横条从 80 开始画。"], 920, 1200)


FLOWS = {
    "网络结构": """flowchart LR
    A["<b>还差多少，162 维</b><br>品质、进展、耐久<br>制作力、奇迹之材剩余时间"]:::blue --> L1
    B["<b>身上有什么，129 维</b><br>内静、增益、连击<br>下一球色、剩余次数"]:::blue --> L1
    C["<b>这是道什么题，94 维</b><br>球色概率、最大耐久<br>等级、禁用的技能"]:::blue -->|整局只算一次| L1
    L1["<b>256</b><br>ReLU"]:::net --> L2["<b>32</b><br>ReLU"]:::net --> L3["<b>32</b><br>ReLU"]:::net
    L3 --> V["<b>达标把握</b><br>Sigmoid"]:::good
    L3 --> T["<b>剩余用时</b><br>秒"]:::good""",
    "搜索": """flowchart TD
    S["<b>当前局面</b>，球色已知"]:::blue --> N["网络给所有合法技能估值"]:::net
    N -->|前 6 名| A["<b>技能 A</b>"]
    N -->|前 6 名| B["<b>技能 B</b>……"]
    N -.->|其余| X["不展开"]:::off
    A -->|"成功 p"| A1["后状态"]
    A -->|"失败 1 − p"| A2["后状态"]
    A1 -->|"每种球色 q"| C1["网络给下一步的<br>所有技能估值，取最大"]:::net
    A2 -->|"每种球色 q"| C2["网络给下一步的<br>所有技能估值，取最大"]:::net
    C1 --> E["按 p 和 q 加权<br>得到 A 的价值和用时"]
    C2 --> E
    B ----> F["同样展开<br>得到 B 的价值和用时"]
    E --> G["选 <b>价值 − 用时 × 时间单价</b> 最大的"]:::good
    F --> G""",
    "多档目标": """flowchart LR
    Q{"最高档的把握<br>低于 40%？"}:::blue -->|否| H["<b>只冲最高档</b>"]
    Q -->|是| L["<b>各档一起算</b><br>每一档的把握 × 多拿的奖励<br>再加起来"]
    H --> S["往后搜索，选出下一步"]:::good
    L --> S""",
    "训练循环": """flowchart LR
    D["<b>出题</b><br>配方、等级、装备<br>球色概率随机"]:::blue --> P["<b>自我对弈</b><br>ε = 8%"]
    P --> K["<b>重新打分</b><br>一步 Bellman 备份<br>加 TD(λ) 回传"]
    K --> R[("<b>回放池</b><br>300 万条")]
    R -->|每批 4096 条| O["<b>更新网络</b><br>Adam"]:::net
    O -->|下一轮| D""",
}
LOOK = """
    classDef default fill:#262a35,stroke:#4a5163,color:#eef0f4,stroke-width:1.5px
    classDef blue fill:#24384f,stroke:#5b9bd5,color:#fff,stroke-width:1.5px
    classDef net fill:#3a3158,stroke:#9b86e0,color:#fff,stroke-width:1.5px
    classDef good fill:#1f4437,stroke:#4fc08d,color:#fff,stroke-width:1.5px
    classDef off fill:#1b1d25,stroke:#4a5163,color:#9ba1ad,stroke-dasharray:5 4"""


def crop(path, height):
    """只留 PNG 上面 height 行"""
    with open(path, "rb") as f:
        data = f.read()
    at, head, body = 8, b"", b""
    while at < len(data):
        n = int.from_bytes(data[at:at + 4], "big")
        kind, part = data[at + 4:at + 8], data[at + 8:at + 8 + n]
        head, body = (part, body) if kind == b"IHDR" else (head, body + part) if kind == b"IDAT" else (head, body)
        at += n + 12
    # 每行开头有 1 字节的预测方式，只依赖上面的行，所以可以直接截断
    line = int.from_bytes(head[:4], "big") * {2: 3, 6: 4}[head[9]] + 1
    assert head[8] == 8 and head[12] == 0
    chunk = lambda kind, part: len(part).to_bytes(4, "big") + kind + part + zlib.crc32(kind + part).to_bytes(4, "big")
    with open(path, "wb") as f:
        f.write(data[:8] + chunk(b"IHDR", head[:4] + height.to_bytes(4, "big") + head[8:]) + chunk(b"IDAT", zlib.compress(zlib.decompress(body)[:line * height], 9)) + chunk(b"IEND", b""))


def flow(name, source):
    """先问浏览器图有多大，再按这个大小截图"""
    font = '"Noto Sans SC","Microsoft YaHei",sans-serif'
    look = {"startOnLoad": False, "theme": "base", "flowchart": {"useMaxWidth": False, "nodeSpacing": 42, "rankSpacing": 58, "padding": 18, "wrappingWidth": 420},
            "themeVariables": {"fontFamily": font, "fontSize": "20px", "lineColor": "#8d95a6", "textColor": "#c3c8d2", "edgeLabelBackground": "#1b1d25", "background": "#1b1d25"}}
    html = (f"<!doctype html><meta charset=utf-8><style>*{{margin:0}}body{{background:#1b1d25;font-family:{font}}}#o{{display:inline-block;padding:36px}}svg{{display:block;overflow:visible!important}}#g .edgeLabel,#g .edgeLabel *{{color:#d5d9e2!important;font-size:18px}}#g .edgeLabel p{{padding:0 6px}}#g .flowchart-link{{stroke-width:2px}}.node rect{{rx:9px;ry:9px}}.nodeLabel{{line-height:1.55}}</style><div id=o></div>"
            f'<script type=module>import m from "https://cdn.jsdelivr.net/npm/mermaid@11.4.1/dist/mermaid.esm.min.mjs";m.initialize({json.dumps(look)});'
            f'await document.fonts.ready;o.innerHTML=(await m.render("g",{json.dumps(source + LOOK)})).svg;const b=o.getBoundingClientRect();document.body.dataset.size=Math.ceil(b.width)+"x"+Math.ceil(b.height)</script>')
    out = os.path.abspath(os.path.join(RESULTS, "..", "assets", name + ".png"))
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as work:
        p = os.path.join(work, "p.html")
        with open(p, "w", encoding="utf-8") as f:
            f.write(html)

        def run(*args):
            return subprocess.run([next(b for b in BROWSERS if os.path.exists(b)), "--headless=new", "--disable-gpu", "--hide-scrollbars", "--force-device-scale-factor=2", "--virtual-time-budget=20000", f"--user-data-dir={work}",
                                   *args, "file:///" + p.replace("\\", "/")], check=True, timeout=60, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL).stdout.decode("utf-8", "replace")
        size = re.search(r'data-size="(\d+)x(\d+)"', run("--window-size=2400,2400", "--dump-dom"))
        # 窗口太矮时浏览器会少画底下一截：放进够高的窗口里画，再按原来的大小裁
        run(f"--window-size={size[1]},{int(size[2]) + 200}", f"--screenshot={out}")
    crop(out, int(size[2]) * 2)
    print(out, size[1], size[2])


if __name__ == "__main__":
    for draw in (solve, train):
        draw()
    for name, source in FLOWS.items():
        flow(name, source)
