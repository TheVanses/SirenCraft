using SirenCraft.Core;
using SirenCraft.Solver;

namespace SirenCraft.Training;

/// <summary>核对把握准不准：抽一批题，逐个禁用技能，比较开局说的把握和实打的达标率。</summary>
public static class Calibration
{
    /// <summary>和 <see cref="Advisor"/> 显示的把握同一个算法</summary>
    private static double Said(Planner p, Estimate e) => Math.Clamp(e.Value / MathF.Pow(p.Net.TimeFactor, e.Seconds / ValueNet.TimeStep), 0, 1);

    private sealed record Row(string Ban, string Problem, double Said, double Made);

    public static void Run(Curriculum c, string path, int threads, int games, int every, int from)
    {
        var planner = new Planner(ValueNet.Load(path)) { TimePrice = Planner.UsualTimePrice };
        // 高难用满级便宜装，普通用配方当年的装备：太稳的题看不出差别
        var specs = c.Train.Where((_, i) => i % every == from).Select(p => (p.Name, p.Recipe.Name + (p.Expert ? "（高难）" : ""), Spec: p.Expert ? c.Create(p.Recipe, c.Level, "budget", false) : c.AtOwnLevel(p) ?? c.Create(p.Recipe, c.Level, "budget", false))).ToArray();
        var luck = ActionInfo.All.ToArray().Where(a => a.SuccessPercent < 100).Aggregate(0UL, (m, a) => m | 1UL << (int)a.Action);
        var bans = new List<(string Name, ulong Mask)> { ("不禁", 0), ("靠运气的全禁", luck) };
        foreach (var a in ActionInfo.All) if (a.Action != CraftAction.None) bans.Add((a.Name, 1UL << (int)a.Action));
        var work = specs.SelectMany(s => bans.Where(b => b.Mask == 0 || b.Mask == luck || ActionInfo.All.ToArray().Any(a => (b.Mask >> (int)a.Action & 1) != 0 && s.Spec.Knows(a.Action))).Select(b => (s.Item1, s.Item2, Spec: s.Spec.With(banned: b.Mask), Ban: b.Name))).ToArray();
        var rows = new Row[work.Length];
        Parallel.For(0, work.Length, new ParallelOptions { MaxDegreeOfParallelism = threads }, i =>
        {
            var (id, name, s, ban) = work[i];
            var start = Simulator.Initial(s);
            var made = 0;
            for (var g = 0; g < games; g++)
            {
                var rng = new Rng((ulong)g * 7919 + 1);
                var st = start;
                for (var k = 0; k < 120 && !Simulator.IsFinished(s, st); k++)
                {
                    var a = planner.Search(s, st, 2).Action;
                    if (a == CraftAction.None) break;
                    st = Simulator.Step(s, st, a, ref rng);
                }
                if (Simulator.Outcome(s, st) == CraftOutcome.Completed) made++;
            }
            rows[i] = new(ban, $"{id} {name}", Said(planner, planner.Search(s, start, 2).Estimate), (double)made / games);
        });
        Console.WriteLine($"{specs.Length} 题，每种 {games} 局\n{"禁用",-10} 题数  说的把握  实打达标  多说");
        foreach (var g in rows.GroupBy(r => r.Ban).OrderByDescending(g => g.Average(r => r.Said - r.Made)))
            Console.WriteLine($"{g.Key,-10} {g.Count(),4}  {g.Average(r => r.Said) * 100,6:0.0}  {g.Average(r => r.Made) * 100,6:0.0}  {g.Average(r => r.Said - r.Made) * 100,6:+0.0;-0.0}");
        Console.WriteLine($"{"全部禁用",-10} {rows.Count(r => r.Ban != "不禁"),4}  {rows.Where(r => r.Ban != "不禁").Average(r => r.Said) * 100,6:0.0}  {rows.Where(r => r.Ban != "不禁").Average(r => r.Made) * 100,6:0.0}");
        Console.WriteLine("说的把握分段，实打多少：" + string.Join("  ", rows.GroupBy(r => Math.Min(9, (int)(r.Said * 10))).OrderBy(g => g.Key).Select(g => $"{g.Average(r => r.Said) * 100:0}→{g.Average(r => r.Made) * 100:0}（{g.Count()}）")));
        foreach (var r in rows.OrderByDescending(r => r.Said - r.Made).Take(12)) Console.WriteLine($"  说 {r.Said * 100:0}% 实打 {r.Made * 100:0}%  禁{r.Ban}  {r.Problem}");
    }
}
