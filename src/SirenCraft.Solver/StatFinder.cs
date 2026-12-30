using SirenCraft.Core;

namespace SirenCraft.Solver;

/// <summary>一套属性下的制作。</summary>
/// <param name="Real">抽球色用的，和求解用的可以不同</param>
/// <param name="Quick">只看一层的求解器：快十几倍，成功率低一点，用来粗找</param>
public sealed record StatTrial(CraftSpec Spec, CraftSpec Real, Advisor Advisor, Advisor Quick, CraftState Start, int Goal);

/// <summary><see cref="All"/> 是三项按同样的比例一起加，相当于整体换更好的装备</summary>
public enum StatKind { Craftsmanship, Control, CP, All }

/// <summary>加属性的结论。</summary>
/// <param name="To">加到多少就够；不够时是试过的最高值</param>
/// <param name="Rate">在 <paramref name="To"/> 时实打的达标率</param>
public sealed record StatNeed(StatKind Kind, Stats From, Stats To, bool Enough, double Rate, int Games);

/// <summary>换一套食药的结论。</summary>
public sealed record FoodNeed(Consumable? Food, Consumable? Potion, Stats Total, bool Enough, double Rate, int Games);

/// <summary>算到哪了：正在试的属性，这一档打了几局、达标几局，一共打了几局。<paramref name="Sure"/> 表示在用正式的求解器确认。</summary>
public readonly record struct StatNews(Stats Trying, bool Sure, int Games, int Reached, long All);

/// <summary>
/// 反推还差多少属性。够不够只看正式求解器实打的达标率；从哪里试起由网络的把握和快的求解器来找。
/// 属性除以系数后取整，跨过整数门槛才有变化，所以只试这些门槛。
/// </summary>
/// <param name="build">按总属性建立制作；开不了工返回 null</param>
/// <param name="want">要的达标率</param>
public sealed class StatFinder(Func<Stats, StatTrial?> build, double want, Action<StatNews>? progress = null)
{
    /// <summary>每批几局</summary>
    private const int Batch = 25;
    /// <summary>粗找时一档最多打几局，看出够或不够就提前停；定下来之后换一批球色，用正式的求解器再打几局</summary>
    private const int Rough = 400, Confirm = 300;
    /// <summary>快的求解器成功率低一点，粗找时少要求这么多</summary>
    private const double Handicap = 0.01;
    /// <summary>单加一项最多加这么多，再多装备配不出来；三项一起可以多一些</summary>
    private const double MostOne = 0.15, MostAll = 0.3, AllStep = 0.005;
    /// <summary>粗找的位置不够时，往上再试几次</summary>
    private const int Retries = 4;

    private readonly record struct Key(int Progress, int Quality, int Cp, bool Sure);
    private readonly Dictionary<Key, (int Games, int Reached)> _seen = [];
    private long _all;

    /// <summary>这套属性实打的达标率；开不了工时局数是 0。</summary>
    public (double Rate, int Games) Measure(Stats s)
    {
        if (build(s) is not { } t) return (0, 0);
        var (games, reached) = Play(s, t, true);
        return ((double)reached / games, games);
    }

    /// <summary>加到多少够。<paramref name="from"/> 本身应当不够。</summary>
    public StatNeed Find(StatKind kind, Stats from)
    {
        var steps = Steps(kind, from);
        if (steps.Count == 0) return new(kind, from, from, false, Measure(from).Rate, Confirm);
        // 从猜的位置往两边迈，步子越来越大，直到一头够一头不够，再对半找。low 不够，high 够
        int low = -1, high = steps.Count, at = Guess(steps);
        for (var jump = 1; high - low > 1; jump *= 2)
        {
            if (Passes(steps[at])) high = at; else low = at;
            at = low >= 0 && high < steps.Count ? (low + high) / 2 : high < steps.Count ? Math.Max(low + 1, high - jump) : Math.Min(high - 1, low + jump);
        }
        // 快的求解器只负责找位置，够不够由正式的说了算；不够就往上再试
        for (int i = 0, up = high; i < Retries && up < steps.Count; up += 1 << i++)
            if (Measure(steps[up]) is var m && m.Rate >= want) return new(kind, from, steps[up], true, m.Rate, m.Games);
        var top = Measure(steps[^1]);
        return new(kind, from, steps[^1], top.Rate >= want, top.Rate, top.Games);
    }

    /// <summary>
    /// 换食药够不够。先试只换一样的，再试两样都换；找到两种够的就停。都不够时只返回最好的一种。
    /// </summary>
    /// <param name="panel">不吃食药的面板</param>
    public IReadOnlyList<FoodNeed> Foods(IReadOnlyList<Consumable> all, Stats panel, Consumable? food, Consumable? potion)
    {
        const int each = 4, enough = 2;
        var now = Total(panel, food, potion);
        var options = new List<(Consumable? Food, Consumable? Potion, Stats Total, bool One, float Win)>();
        foreach (var f in all.Where(c => !c.IsPotion).Prepend(null))
            foreach (var p in all.Where(c => c.IsPotion).Prepend(null))
            {
                var t = Total(panel, f, p);
                if (t.Craftsmanship <= now.Craftsmanship && t.Control <= now.Control && t.CP <= now.CP) continue;
                options.Add((f, p, t, Same(f, food) || Same(p, potion), 0));
            }
        // 有别的三项都不比它低的，就不用看它
        static bool Covers(Stats a, Stats b) => a != b && a.Craftsmanship >= b.Craftsmanship && a.Control >= b.Control && a.CP >= b.CP;
        var best = options.Where(a => !options.Any(b => b.One == a.One && Covers(b.Total, a.Total))).DistinctBy(a => (a.One, a.Total)).Select(a => a with { Win = Win(a.Total) }).ToArray();
        var found = new List<FoodNeed>();
        FoodNeed? closest = null;
        foreach (var one in new[] { true, false })
        {
            foreach (var o in best.Where(o => o.One == one).OrderByDescending(o => o.Win).Take(each))
            {
                if (!Passes(o.Total) && closest != null) continue;
                var (rate, games) = Measure(o.Total);
                var need = new FoodNeed(o.Food, o.Potion, o.Total, rate >= want, rate, games);
                if (need.Enough) { found.Add(need); if (found.Count >= enough) return found; }
                else if (closest == null || need.Rate > closest.Rate) closest = need;
            }
            if (found.Count > 0) return found;
        }
        return closest == null ? [] : [closest];
    }

    public static Stats Total(Stats panel, Consumable? food, Consumable? potion) => panel + Crafter.Bonus(food, panel) + Crafter.Bonus(potion, panel);
    private static bool Same(Consumable? a, Consumable? b) => (a?.Item, a?.Hq) == (b?.Item, b?.Hq);

    private static IEnumerable<Stats> Up(StatKind kind, Stats s)
    {
        static IEnumerable<int> To(int now) => Enumerable.Range(now + 1, (int)Math.Ceiling(now * MostOne));
        static int More(int now, double by) => (int)Math.Round(now * (1 + by));
        return kind switch
        {
            StatKind.Craftsmanship => To(s.Craftsmanship).Select(v => s with { Craftsmanship = v }),
            StatKind.Control => To(s.Control).Select(v => s with { Control = v }),
            StatKind.CP => To(s.CP).Select(v => s with { CP = v }),
            _ => Enumerable.Range(1, (int)Math.Round(MostAll / AllStep)).Select(i => new Stats(More(s.Craftsmanship, i * AllStep), More(s.Control, i * AllStep), More(s.CP, i * AllStep))),
        };
    }

    /// <summary>往上每一套让数值有变化的属性。</summary>
    private List<Stats> Steps(StatKind kind, Stats from)
    {
        var list = new List<Stats>();
        Key? last = build(from) is { } t ? KeyOf(t, false) : null;
        foreach (var s in Up(kind, from))
        {
            if (build(s) is not { } x || KeyOf(x, false) is var k && k == last) continue;
            last = k;
            list.Add(s);
        }
        return list;
    }

    /// <summary>网络觉得够的第一档；都觉得不够就从最高档试起。</summary>
    private int Guess(List<Stats> steps)
    {
        int low = -1, high = steps.Count - 1;
        while (high - low > 1) { var mid = (low + high) / 2; if (Win(steps[mid]) >= want) high = mid; else low = mid; }
        return high;
    }

    private float Win(Stats s)
    {
        if (build(s) is not { } t) return 0;
        var a = t.Quick.Decide(t.Start);
        return a == CraftAction.None ? 0 : t.Quick.Judge(t.Start, a).Win;
    }

    private bool Passes(Stats s) => build(s) is { } t && Play(s, t, false) is var (games, reached) && (double)reached / games >= want - Handicap;

    private static Key KeyOf(StatTrial t, bool sure) => new(t.Spec.BaseProgress, t.Spec.BaseQuality, t.Spec.MaxCP, sure);

    private (int Games, int Reached) Play(Stats s, StatTrial t, bool sure)
    {
        var key = KeyOf(t, sure);
        if (_seen.TryGetValue(key, out var hit)) return hit;
        int games = 0, reached = 0;
        while (games < (sure ? Confirm : Rough))
        {
            for (var i = 0; i < Batch; i++, games++, _all++) if (One(t, sure ? t.Advisor : t.Quick, (sure ? 1_000_000 : 0) + games)) reached++;
            progress?.Invoke(new(s, sure, games, reached, _all));
            if (games < 2 * Batch) continue;
            // 粗找时够不够已经很明显，不用打满；确认时只有明显不够才提前停，说够就要打满
            var (line, gap) = sure ? (want, 4.0) : (want - Handicap, 2.2);
            var off = (double)reached / games - line;
            if ((sure ? -off : Math.Abs(off)) > gap * Math.Sqrt(line * (1 - line) / games)) break;
        }
        return _seen[key] = (games, reached);
    }

    private static bool One(StatTrial t, Advisor advisor, int seed)
    {
        // 每一档都用同一批随机数，差别才是属性带来的。种子不能按 Rng 内部的步长隔开，那样各局只是同一串数错开一位
        var rng = new Rng((ulong)seed + 20261230);
        var st = t.Start;
        for (var k = 0; k < 150 && !Simulator.IsFinished(t.Real, st); k++)
        {
            var a = advisor.Decide(st);
            if (a == CraftAction.None) break;
            st = Simulator.Step(t.Real, st, a, ref rng);
        }
        return Simulator.Outcome(t.Real, st) == CraftOutcome.Completed && st.Quality >= t.Goal;
    }
}
