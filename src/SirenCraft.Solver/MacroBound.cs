using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using SirenCraft.Core;

namespace SirenCraft.Solver;

/// <summary>
/// 一个局面往后最多还能加多少品质，只会高估、不会低估，所以够不到的路线可以放心扔掉。
/// 做法是把耐久按最便宜的修法折成制作力，再从预算少的往多的推；进展按几种单价折成品质，取最紧的一个。
/// 只管通常球色下必成的技能，不含能工巧匠和任务专用的技能。
/// </summary>
public sealed class MacroBound
{
    /// <summary>防黑球时上一步留下的处境：下一下加工可能是低品质；刚挨过低品质；安全。不防时只用 <see cref="Safe"/>。</summary>
    public const int Cold = 0, Hit = 1, Safe = 2;
    private const int Prices = 8;
    private static readonly float[] Rates = [0, .3f, .5f, .7f, .85f, 1, 1.25f, 1.7f];

    // 专心致志和快速改革各当作多少制作力。这两个是估的，所以专家算出来的不敢说一定是最好的
    private const float Heart = 10, Quick = 5;

    private readonly CraftSpec _s;
    private readonly bool _black;
    private readonly int _flags, _shapes, _budgets, _quantum;
    private readonly float _dura, _waste, _perfect, _muscle;
    // 每格两个字节，省一半内存；存的时候往上取整，仍然只会高估
    private readonly ushort[] _v;
    private readonly float _unit;
    private readonly Pair _price;
    public long Bytes => _v.LongLength * 2;

    public static readonly int Shapes = Shape(10, 4, 3, 4, 2) + 1;
    public static int Shape(in CraftState st) => Shape(st.InnerQuiet, st.Innovation, st.GreatStrides, st.Veneration, ComboOf(st.Combo));
    public static CraftState Unpack(int shape) => new()
    {
        Condition = Condition.Normal, Combo = (shape % 3) switch { 1 => Combo.BasicTouch, 2 => Combo.StandardTouch, _ => Combo.None },
        Veneration = (byte)(shape / 3 % 5), GreatStrides = (byte)(shape / 15 % 4), Innovation = (byte)(shape / 60 % 5), InnerQuiet = (byte)(shape / 300),
    };

    private static int Shape(int iq, int inno, int gs, int ven, int combo) => (((iq * 5 + inno) * 4 + gs) * 5 + ven) * 3 + combo;
    private static int ComboOf(Combo c) => c == Combo.BasicTouch ? 1 : c is Combo.StandardTouch or Combo.Observe ? 2 : 0;

    /// <summary>八种单价一起算。网页里一次只能算四个，所以拆成两半</summary>
    private readonly struct Pair(Vector128<float> a, Vector128<float> b)
    {
        public readonly Vector128<float> A = a, B = b;
        public static Pair Of(float x) => new(Vector128.Create(x), Vector128.Create(x));
        public static Pair operator +(Pair x, Pair y) => new(x.A + y.A, x.B + y.B);
        public static Pair operator -(Pair x, Pair y) => new(x.A - y.A, x.B - y.B);
        public static Pair operator *(Pair x, float y) => new(x.A * y, x.B * y);
        public static Pair Min(Pair x, Pair y) => new(Vector128.Min(x.A, y.A), Vector128.Min(x.B, y.B));
        public static Pair Max(Pair x, Pair y) => new(Vector128.Max(x.A, y.A), Vector128.Max(x.B, y.B));
    }

    private readonly record struct Move(int To, int Cost, float Progress, float Quality, float Poor, bool Touch);

    public MacroBound(CraftSpec s, in CraftState root, bool black, int quantum = 3)
    {
        _s = s; _black = black; _flags = black ? 3 : 1; _quantum = quantum;
        bool Has(CraftAction a) => s.Level >= ActionInfo.Of(a).Level && (a != CraftAction.Manipulation || s.ManipulationUnlocked);
        // 每 5 点耐久最便宜要多少制作力；俭约每一下最便宜多少
        _dura = 88 / 6f;
        if (Has(CraftAction.Manipulation)) _dura = Math.Min(_dura, 96 / 8f);
        if (Has(CraftAction.ImmaculateMend)) _dura = Math.Min(_dura, 112 / ((s.MaxDurability - 5) / 5f));
        _waste = Has(CraftAction.WasteNot2) ? 98 / 8f : Has(CraftAction.WasteNot) ? 56 / 4f : 1e6f;
        _perfect = Math.Min(4 * _dura, 2 * _dura + _waste);
        _muscle = s.BaseProgress * 3.6f;
        _shapes = Shapes;
        var unit = .8f * s.BaseQuality / s.BaseProgress;
        _price = new(Vector128.Create(Rates[0], Rates[1], Rates[2], Rates[3]) * unit, Vector128.Create(Rates[4], Rates[5], Rates[6], Rates[7]) * unit);
        _budgets = Budget(Spot.Of(root)) + 1;
        _v = new ushort[(long)_budgets * _shapes * _flags * Prices];
        var moves = Moves(Has).Select(m => m.ToArray()).ToArray();
        // 按每点资源最多能换多少来估最大值，定一格代表多少
        var most = 0f;
        foreach (var list in moves) foreach (var m in list) most = Math.Max(most, (m.Quality + Rates[^1] * unit * m.Progress) / m.Cost);
        _unit = Math.Max(1 / 16f, most * _budgets / 65000f);
        Fill(moves);
    }

    private List<Move>[] Moves(Func<CraftAction, bool> has)
    {
        var all = new List<Move>[_shapes];
        Combo[] combos = [Combo.None, Combo.BasicTouch, Combo.StandardTouch];
        for (var iq = 0; iq <= 10; iq++) for (var inno = 0; inno < 5; inno++) for (var gs = 0; gs < 4; gs++) for (var ven = 0; ven < 5; ven++) for (var combo = 0; combo < 3; combo++)
        {
            // 进展给得很低、耐久给得很高，免得一下就做完或做坏，后面的效果都没了
            var st = new CraftState { Progress = -1_000_000, Durability = 1000, CP = 5000, Step = 2, Condition = Condition.Normal, Combo = combos[combo], InnerQuiet = (byte)iq, Innovation = (byte)inno, GreatStrides = (byte)gs, Veneration = (byte)ven };
            var list = all[Shape(iq, inno, gs, ven, combo)] = [];
            foreach (ref readonly var info in ActionInfo.All)
            {
                var a = info.Action;
                if (info.Has(ActionTraits.Specialist) || info.Has(ActionTraits.Mission) || info.Has(ActionTraits.Free) || !has(a)) continue;
                // 这几样已经折进单价
                if (a is CraftAction.MastersMend or CraftAction.ImmaculateMend or CraftAction.Manipulation or CraftAction.WasteNot or CraftAction.WasteNot2 or CraftAction.TrainedPerfection) continue;
                if (!MacroSolver.Certain(_s, st, a)) continue;
                var to = Simulator.Apply(_s, st, a, true, Condition.Normal);
                var units = info.Durability / 5;
                var cost = Simulator.CPCost(st, a) + (units == 0 ? 0 : Math.Min(units * _dura, (units + 1) / 2 * _dura + _waste));
                var touch = info.Has(ActionTraits.Quality);
                list.Add(new(Shape(to.InnerQuiet, to.Innovation, to.GreatStrides, to.Veneration, ComboOf(to.Combo)), Math.Max(1, (int)(cost / _quantum)), Simulator.ProgressGain(_s, st, a),
                    touch ? Simulator.QualityGain(_s, st, a) : 0, touch ? Simulator.QualityGain(_s, st with { Condition = Condition.Poor }, a) : 0, touch));
            }
        }
        return all;
    }

    private void Fill(Move[][] packed)
    {
        var row = _shapes * _flags * Prices;
        for (var b = 0; b < _budgets; b++)
            for (var shape = 0; shape < _shapes; shape++)
                for (var flag = 0; flag < _flags; flag++)
                {
                    var top = default(Pair);
                    foreach (ref readonly var m in packed[shape].AsSpan())
                    {
                        if (m.Cost > b) continue;
                        var at = (b - m.Cost) * row + m.To * _flags * Prices;
                        Pair next;
                        if (!_black) next = Pair.Of(m.Quality) + Load(at);
                        else if (!m.Touch) next = Load(at + (flag == Hit ? Safe : Cold) * Prices);
                        else
                        {
                            next = Pair.Of(m.Quality) + Load(at + Safe * Prices);
                            if (flag == Cold) next = Pair.Min(next, Pair.Of(m.Poor) + Load(at + Hit * Prices));
                        }
                        top = Pair.Max(top, next + _price * m.Progress);
                    }
                    var to = b * row + (shape * _flags + flag) * Prices;
                    Save(top, to);
                }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Pair Load(int at)
    {
        var (a, b) = Vector128.Widen(Vector128.LoadUnsafe(ref _v[at]));
        return new(Vector128.ConvertToSingle(a.AsInt32()) * _unit, Vector128.ConvertToSingle(b.AsInt32()) * _unit);
    }

    private void Save(Pair x, int at)
    {
        var up = Vector128.Create(.999f);
        var (a, b) = (Vector128.ConvertToInt32(x.A / _unit + up), Vector128.ConvertToInt32(x.B / _unit + up));
        Vector128.Narrow(a.AsUInt32(), b.AsUInt32()).StoreUnsafe(ref _v[at]);
    }

    /// <summary>剩下的制作力和耐久一共还值多少，任何技能都不会让它变多。</summary>
    public int Budget(in Spot st)
        => (int)Math.Ceiling((st.CP + (st.Durability / 5 + 1 + st.Manipulation) * _dura + (st.WasteNot > 0 ? st.WasteNot * _waste : 0) + (st.PerfectReady || st.PerfectActive ? _perfect : 0)
            + (st.HeartReady || st.HeartActive ? Heart : 0) + st.Quick * Quick) / _quantum);

    public float Most(in CraftState st, int normal, int excellent, int poor) => Most(Spot.Of(st), normal, excellent, poor);

    /// <summary>最后最多能有多少品质；三个数是现在分别是通常、最高品质、低品质时已有的品质。做不完时会小于 0。</summary>
    public float Most(in Spot st, int normal, int excellent, int poor)
    {
        var b = Math.Min(Budget(st), _budgets - 1);
        var at = (b * _shapes + st.Shape) * _flags * Prices;
        var need = _price * Math.Max(0, _s.MaxProgress - st.Progress - (st.Muscle > 0 ? _muscle : 0));
        Pair v;
        if (!_black) v = Pair.Of((float)normal) + Load(at);
        else
        {
            v = Pair.Of((float)normal) + Load(at + Hit * Prices);
            if (excellent != int.MaxValue) v = Pair.Min(v, Pair.Of((float)Math.Max(normal, excellent)) + Load(at + Safe * Prices));
            if (poor != int.MaxValue && excellent != int.MaxValue) v = Pair.Min(v, Pair.Of((float)Math.Max(poor, Math.Max(normal, excellent))) + Load(at + Cold * Prices));
        }
        v -= need;
        var low = Vector128.Min(v.A, v.B);
        low = Vector128.Min(low, Vector128.Shuffle(low, Vector128.Create(2, 3, 0, 1)));
        return Math.Min(low[0], low[1]);
    }
}
