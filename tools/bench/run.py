"""用 craft-solver-bench 的评测器跑一个求解器，把配方分给几个进程，再合成一张表。

python -X utf8 -I tools/bench/run.py --bench <craft-solver-bench 目录> --runner <bench-runner 程序> --cmd "<适配器命令>" --out <结果.json>
其余参数原样传给 bench-runner，例如 --orb-model-override community。
"""
import argparse
import concurrent.futures
import json
import os
import subprocess
import tempfile

p = argparse.ArgumentParser()
p.add_argument("--bench", required=True)
p.add_argument("--runner", required=True)
p.add_argument("--cmd", required=True)
p.add_argument("--out", required=True)
p.add_argument("--workers", type=int, default=8)
p.add_argument("--episodes-normal", default="30")
p.add_argument("--episodes-expert", default="200")
o, rest = p.parse_known_args()
dataset = os.path.join(o.bench, "dataset", "recipes_2x_to_7x.json")
with open(dataset, encoding="utf-8") as f:
    recipes = json.load(f)["recipes"]
order = [r["id"] for r in recipes]
# 高难的一局长得多，先发出去
queue = sorted(recipes, key=lambda r: not r["is_expert"])


def one(recipe, folder):
    out = os.path.join(folder, recipe["id"] + ".json")
    subprocess.run([o.runner, "--dataset", dataset, "--solver-cmd", o.cmd, "--solver-id", "x", "--solver-label", "x", "--threads", "1", "--only-recipes", recipe["id"],
                    "--episodes-normal", o.episodes_normal, "--episodes-expert", o.episodes_expert, "--out", out, *rest], check=True, stderr=subprocess.DEVNULL, stdout=subprocess.DEVNULL)
    with open(out, encoding="utf-8") as f:
        return json.load(f)["per_recipe"][0]


with tempfile.TemporaryDirectory() as folder, concurrent.futures.ThreadPoolExecutor(o.workers) as pool:
    rows = list(pool.map(lambda r: one(r, folder), queue))
rows.sort(key=lambda r: order.index(r["recipe_id"]) if r.get("recipe_id") in order else order.index(r["id"]))
with open(o.out, "w", encoding="utf-8", newline="\n") as f:
    json.dump(rows, f, ensure_ascii=False, indent=1)
expert = [r for r in rows if r["is_expert"]]
print(os.path.basename(o.out), *(f"{name} {sum(r[k] for r in part) / len(part):.4f}" for name, k, part in
      [("达标", "target_success_rate", rows), ("规则分", "mean_utility", rows), ("高难达标", "target_success_rate", expert), ("高难规则分", "mean_utility", expert)]))
