using System.Collections.Concurrent;
using System.Diagnostics;
using SirenCraft.Core;

namespace SirenCraft.Solver;

/// <summary>某一帧从游戏界面读到的内容。</summary>
/// <param name="Who">配方、人物属性和目标，不含状态</param>
/// <param name="State">看得到的状态，连击等看不到的字段留空</param>
/// <param name="Max">界面显示的进展、品质、耐久上限</param>
/// <param name="Busy">正在执行技能，数值可能只更新了一半</param>
/// <param name="Delineations">背包里的能工巧匠图纸张数，每用一次专家技能消耗一张</param>
/// <param name="MayUseThem">愿不愿意在这个配方上用</param>
/// <param name="MissionCharges">任务技能剩余次数，读不到为 null</param>
/// <param name="Mission">正在做的宇宙探索任务，读不到为 null</param>
/// <param name="Time">毫秒</param>
public readonly record struct Sighting(SolveRequest Who, CraftState State, (int Progress, int Quality, int Durability) Max, bool Busy, int Delineations, bool MayUseThem, int? MissionCharges, long Time, MissionProgress? Mission = null);

/// <summary>已经认出的一步。<paramref name="Next"/> 是随后出现的球色，<paramref name="Drawn"/> 表示它是随机抽出来的；<paramref name="Millis"/> 是技能实际耗时，<paramref name="Seen"/> 是起手后多久看到结果，没量到为 0。
/// <paramref name="Gap"/> 是上一个技能结束到这个起手的空档，<paramref name="Read"/> 是动作结束后多久才认出结果，<paramref name="Lag"/> 是画面开始变化后又等了多久。都是毫秒。
/// <paramref name="Chance"/> 是按之前建议的把握，后四项是按完后的数值。</summary>
public sealed record LiveStep(CraftAction Action, bool Success, Condition Next, bool Drawn, int Millis, CraftAction Suggested, int Seen = 0, int Gap = 0, int Read = 0, int Lag = 0,
    float Chance = 0, int Progress = 0, int Quality = 0, int Durability = 0, int Cp = 0);

/// <summary>
/// 跟踪一次正在进行的制作：每帧喂一次看到的画面，它负责等数值稳定、认出用了什么技能、算出下一步。
/// 不依赖游戏，所以能离线测试。<see cref="Update"/> 只在同一个线程调用，求解在后台线程。
/// </summary>
public sealed class LiveCraft(SolveService service, bool background = true)
{
    /// <summary>解释不了的画面保持这么久不变，才认定是真的</summary>
    private const int SettleMs = 800;
    /// <summary>解释得了的也要保持这么久：没有增益时，球色晚几帧更新看不出来</summary>
    private const int StableMs = 100;
    /// <summary>动作已经结束时只需再等这么久（约两帧）：实机里球色变了的步骤，动作结束的那一帧都已经是新球色</summary>
    private const int StableAfterMs = 30;

    private readonly List<LiveStep> _steps = [];
    private Sighting _last;
    private long _changedAt, _busyFrom;
    private int _busyMs;
    private long _idleAt;
    /// <summary>正在放的这个技能，结果已经认出来了</summary>
    private bool _taken;
    private int _gap;
    /// <summary>这一步的画面从什么时候开始变，还没变为 0</summary>
    private long _firstChange;
    private int _sheetsAtBusy, _foreseenAt;
    /// <summary>技能一起手就先算好的下一步，按可能出现的状态和图纸张数存</summary>
    private volatile ConcurrentDictionary<(CraftState, int), SolveReply> _ahead = [];
    /// <summary>往后看几层；0 表示按用户的设置</summary>
    public int SearchDepth { get; init; }
    private SolveRequest? _asked;
    private Task<SolveReply>? _thinking;

    public Recipe? Recipe { get; private set; }
    public CraftSpec? Spec { get; private set; }
    public SolveRequest? Who { get; private set; }
    public CraftState State { get; private set; }
    public IReadOnlyList<LiveStep> Steps => _steps;
    /// <summary>当前这一步的建议；还没算好或不在制作时为 null</summary>
    public SolveReply? Advice { get; private set; }
    /// <summary>需要告诉使用者的情况，没有为 null</summary>
    public string? Notice { get; private set; }
    /// <summary>从第一步开始看到的，记录才完整</summary>
    public bool FromStart { get; private set; }
    /// <summary>宇宙探索任务做到第几件、任务技能给后面留了几次；不是任务或件数不固定时为 null</summary>
    public MissionPlan? Plan { get; private set; }
    /// <summary>开始时和现在的能工巧匠图纸张数</summary>
    public (int Start, int Now) Delineations { get; private set; }
    /// <summary>图纸不够把剩下的专家技能都用上。不打算用时不算。</summary>
    public bool ShortOfDelineations => Spec != null && _mayUse && Delineations.Now < Advisor.SpecialistUses(State);
    private bool _mayUse, _redo;
    /// <summary>当前设置允许在这个配方上用专家技能</summary>
    public bool UseSpecialist => _mayUse;
    /// <summary>刚放完技能，结果还没认出来</summary>
    public bool Waiting => _busyFrom != 0 || _busyMs > 0;
    /// <summary>配方数据和游戏对不上</summary>
    public bool DataMismatch { get; private set; }
    /// <summary>有几步的建议是提前算好的</summary>
    public int Foreseen { get; private set; }
    /// <summary>要不要算供显示的分析</summary>
    public bool Analyse { get; set; }
    /// <summary>这一局的经过；结束后保留到下一局开始</summary>
    public Chronicle? Game { get; private set; }
    /// <summary>动画期间要预判几种结果，已经算好几种</summary>
    public (int Ready, int Total) Ahead => (_ahead.Count, _aheadTotal);
    private int _aheadTotal;
    /// <summary>往后看几层</summary>
    public int Depth => _advisor?.Depth ?? 0;
    private readonly List<(int Step, Chronicle Game, Task<Insight> Look)> _looks = [];
    private readonly List<(int Step, Chronicle Game, Task<double> Loss)> _losses = [];
    /// <summary>有几步没认出来</summary>
    public int Unexplained { get; private set; }

    /// <summary>建议有变化，包括清空。</summary>
    public event Action<SolveReply?>? AdviceChanged;
    /// <summary>一次制作结束。参数是最后的结果；中途关掉、没看到结果时为 InProgress。</summary>
    public event Action<CraftOutcome>? Ended;

    private Advisor? _advisor;

    /// <param name="seen">不在制作时传 null</param>
    public void Update(Sighting? seen)
    {
        Gather();
        if (seen is not { } now) { End(); return; }
        // 换了配方，或步数倒退：是新的一次
        if (Spec != null && (now.Who.Recipe != Who!.Recipe || now.State.Step < State.Step)) End();
        if (Spec == null)
        {
            if (now.Max.Progress <= 0) return;
            var pressed = now.Busy && !_last.Busy;
            var same = now.State == _last.State && now.Who == _last.Who;
            if (!same) _changedAt = now.Time;
            _last = now;
            // 连按时几乎看不到空档。第一下刚起手、数值还没动，和没按一样；中途接手就趁又一次起手，那时上一步的结果已经齐了
            var opening = now.State.Step == 1 && now.State.Progress == 0 && now.State.Condition == Condition.Normal && now.State.CP == now.Who.Cp && now.State.Durability == now.Max.Durability;
            var between = pressed && same && now.State.Step > 1 && now.State.Progress < now.Max.Progress;
            if (now.Busy && !opening && !between) return;
            Begin(now, between);
            if (Spec != null && now.Busy) _busyFrom = now.Time;
            return;
        }

        var started = now.Busy && _busyFrom == 0;
        if (started) (_busyFrom, _sheetsAtBusy, _gap) = (now.Time, Delineations.Now, _idleAt > 0 ? (int)(now.Time - _idleAt) : 0);
        else if (!now.Busy && _busyFrom != 0)
        {
            var took = (int)(now.Time - _busyFrom);
            if (_taken) _steps[^1] = _steps[^1] with { Millis = took }; else _busyMs = took;
            (_busyFrom, _idleAt, _taken) = (0, now.Time, false);
        }

        // 图纸张数或意愿变了，专家技能要重新安排；技能放到一半时先不动
        var redo = ((now.Delineations, now.MayUseThem) != (Delineations.Now, _mayUse) || _redo) && Advisor.SpecialistUses(State) > 0;
        _redo = redo && _busyFrom != 0 && !_taken;
        redo &= !_redo;
        (Delineations, _mayUse) = ((Delineations.Start, now.Delineations), now.MayUseThem);
        // 奇迹之材的倒计时每帧都在变，只看有没有
        if (CraftTracker.Visible(now.State) != CraftTracker.Visible(_last.State)) _changedAt = now.Time;
        _last = now;
        if (Simulator.IsFinished(Spec, State)) return;

        var visible = CraftTracker.Visible(now.State);
        if (visible == CraftTracker.Visible(State))
        {
            (_pending, _pressedOn, _lost) = (null, false, 0);
            // 只是奇迹之材的时间在走，或专家技能的开关变了
            State = State with { MaterialMiracleMs = now.State.MaterialMiracleMs };
            // 用过技能却什么都没变：设计变动抽到了同样的球色
            if (_busyMs > 0 && (started || now.Time - _idleAt >= (Delineations.Now < _sheetsAtBusy || _suggested == CraftAction.CarefulObservation ? SettleMs / 3 : SettleMs)))
            {
                if (Simulator.Check(Spec, State, CraftAction.CarefulObservation) == ActionError.None)
                {
                    var after = Simulator.Apply(Spec, State, CraftAction.CarefulObservation, true, State.Condition) with { MaterialMiracleMs = now.State.MaterialMiracleMs }; // 看到的已经是用完之后的时间，不能再扣
                    Record(CraftAction.CarefulObservation, true, after);
                    State = after;
                    Think();
                    if (started) Foresee();
                    return;
                }
                _busyMs = 0;
            }
            // 任务技能还剩几次以游戏显示的为准；只往下改，因为刚用完的一瞬间游戏可能还没扣
            if (!now.Busy && _busyMs == 0 && now.MissionCharges is { } charges && (State.SteadyHandLeft > charges || State.MaterialMiracleLeft > charges))
            {
                State = State with { SteadyHandLeft = (byte)Math.Min(State.SteadyHandLeft, charges), MaterialMiracleLeft = (byte)Math.Min(State.MaterialMiracleLeft, charges) };
                redo = true;
            }
            if (_asked != null && !redo) Collect(); else Think();
            if (started) Foresee();
            return;
        }
        // 没用技能，只是奇迹之材到时间了
        if (State.MaterialMiracleMs > 0 && now.State.MaterialMiracleMs == 0 && _busyMs == 0 && (_busyFrom == 0 || _taken) && visible == CraftTracker.Visible(State with { MaterialMiracleMs = 0 }))
        {
            State = State with { MaterialMiracleMs = 0 };
            Think();
            return;
        }
        // 没用技能，只有球色变了：上次读到的球色是旧的，改正它
        if (_busyMs == 0 && (_busyFrom == 0 || _taken) && _steps.Count > 0 && visible == CraftTracker.Visible(State with { Condition = now.State.Condition }))
        {
            State = State with { Condition = now.State.Condition };
            _steps[^1] = _steps[^1] with { Next = State.Condition };
            Think();
            return;
        }
        if (_firstChange == 0) _firstChange = now.Time;
        if (_asked != null || Advice != null) { _asked = null; _thinking = null; Publish(null); }

        var found = CraftTracker.Advance(Spec, State, now.State, _suggested);
        if (found.Action != CraftAction.None && (found.Action != CraftAction.CarefulObservation || !now.Busy)) _pending = found;
        // 还没等到稳定就又按了下一个：两步的变化混在一起就谁也认不出，先把前一步认下
        else if (found.Action == CraftAction.None && _pending is { } earlier && (_pressedOn || now.State.CP < earlier.State.CP))
        {
            Record(earlier.Action, earlier.Success, earlier.State);
            State = earlier.State;
            if (Simulator.IsFinished(Spec, State)) return;
            Think();
            Update(seen);
            return;
        }
        if (started) (_pressedOn, _lost) = (_pending != null, _lost + 1);
        // 增益和数值可能不在同一帧更新：对不上先等等，稳定了还对不上才认。一直有人在按就等不到稳定，隔了一整步还对不上也认
        if (found.Action == CraftAction.None && !(started && _lost > 1) && (now.Busy || now.Time - _changedAt < SettleMs)) return;
        // 做完的瞬间界面会关闭，所以完成的那一下不等。其余的，球色确定已经更新才能马上认，否则等它稳定
        if (found.Action != CraftAction.None && !Simulator.IsFinished(Spec, found.State) && !Settled(found, now)) return;

        if (found.Action == CraftAction.None) Unexplained++;
        Record(found.Action, found.Success, found.State);
        State = found.State;
        if (Simulator.IsFinished(Spec, State)) return;
        Think();
    }

    private CraftAction _suggested;
    private float _chance;
    /// <summary>像是一步的结果，还在等它稳定</summary>
    private Observed? _pending;
    /// <summary>等的时候又起手了下一个技能</summary>
    private bool _pressedOn;
    /// <summary>对不上之后又起手了几次</summary>
    private int _lost;

    /// <summary>
    /// 数值先到、球色后到时，看起来也像一个完整的结果。球色和之前不同，或本来就只有一种可能，说明已经更新，不用等；
    /// 和之前相同就等一小会儿。万一还是认早了，球色变化时会改正。
    /// </summary>
    private bool Settled(Observed found, in Sighting now)
    {
        var wait = now.Time - _changedAt;
        // 别的技能放到一半时只有球色先变，看着就像设计变动，所以它要等动作结束
        if (found.Action == CraftAction.CarefulObservation) return !now.Busy && wait >= StableMs;
        if (!Simulator.ChangesCondition(Spec!, found.Action)) return true;
        var p = Simulator.NextConditionOdds(Spec!, State, found.Action)[(int)now.State.Condition];
        return p >= 1 || (p > 0 ? now.State.Condition != State.Condition || wait >= (now.Busy ? StableMs : StableAfterMs) : !now.Busy && wait >= SettleMs);
    }

    /// <summary>记下一步。<see cref="State"/> 此时还是用之前的状态。</summary>
    private void Record(CraftAction a, bool success, in CraftState after)
    {
        (_pending, _pressedOn, _lost) = (null, false, 0);
        var drawn = false;
        if (a != CraftAction.None && !Simulator.IsFinished(Spec!, after) && Simulator.ChangesCondition(Spec!, a) && State.MaterialMiracleMs <= 0)
            foreach (var p in Simulator.NextConditionOdds(Spec!, State, a)) drawn |= p is > 0 and < 1;
        if (Analyse && a != CraftAction.None && _suggested != CraftAction.None && a != _suggested && Game != null && _advisor is { } judge)
        {
            var (before, best) = (Plan?.Own(State) ?? State, _suggested);
            _losses.Add((_steps.Count, Game, Start(() => judge.Loss(before, best, a))));
        }
        _steps.Add(new(a, success, after.Condition, drawn, _busyMs, _suggested, _busyFrom != 0 && _busyMs == 0 ? (int)(_last.Time - _busyFrom) : 0,
            _gap, _busyMs > 0 ? (int)(_last.Time - _idleAt) : 0, _firstChange > 0 ? (int)(_last.Time - _firstChange) : 0,
            _chance, after.Progress, after.Quality, after.Durability, after.CP));
        (_gap, _firstChange) = (0, 0);
        if (Game != null) { Game.Steps.Add(_steps[^1]); Game.Quality = after.Quality; if (Simulator.IsFinished(Spec!, after)) Game.Finish(Simulator.Outcome(Spec!, after)); }
        if (_busyMs == 0 && _busyFrom != 0) _taken = true;
        _busyMs = 0;
    }

    /// <param name="settled">数值已经齐了，不用再等</param>
    private void Begin(Sighting now, bool settled = false)
    {
        (_pending, _pressedOn, _lost) = (null, false, 0);
        (_busyFrom, _busyMs, _taken, _redo, DataMismatch, Foreseen) = (0, 0, false, false, false, 0);
        _ahead = [];
        (_gap, _firstChange, _idleAt) = (0, 0, 0);
        (Delineations, _mayUse) = ((now.Delineations, now.Delineations), now.MayUseThem);
        _steps.Clear();
        (Notice, Unexplained, Who, Plan) = (null, 0, now.Who, null);
        try { (Recipe, Spec, _advisor) = service.Prepare(SearchDepth > 0 ? now.Who with { Depth = SearchDepth } : now.Who); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException)
        {
            // 建不出来的也占住位置，免得每帧重试
            Notice = e.Message;
            Recipe = null;
            _advisor = null;
            Spec = Unknown(now);
            State = now.State;
            return;
        }
        if (now.Max != (Spec.MaxProgress, Spec.MaxQuality, Spec.MaxDurability))
        {
            // 通常是游戏更新后数据没跟上：上限以界面为准，能解多少算多少
            Notice = "配方数据和游戏对不上，建议仅供参考";
            DataMismatch = true;
            Spec = Spec.With(maxProgress: now.Max.Progress, maxQuality: now.Max.Quality, maxDurability: now.Max.Durability);
            _advisor = service.AdvisorFor(now.Who, Recipe, Spec);
        }
        var first = Simulator.Initial(Spec);
        if (now.MissionCharges is { } n) first = first with { MaterialMiracleLeft = (byte)Math.Min(n, first.MaterialMiracleLeft), SteadyHandLeft = (byte)Math.Min(n, first.SteadyHandLeft) };
        FromStart = CraftTracker.Visible(now.State) == CraftTracker.Visible(first with { Quality = now.State.Quality });
        // 界面刚打开时数值可能还没刷新完，看着不像第一步就先等等
        if (!FromStart && !settled && now.Time - _changedAt < SettleMs) { (Recipe, Spec, Who, _advisor, Notice) = (null, null, null, null, null); return; }
        // 中途接手看不到用过哪些一次性技能，当作都用过了，免得建议按不出来的
        var known = now.MissionCharges != null;
        State = FromStart ? first with { Quality = now.State.Quality } : now.State with { MaterialMiracleLeft = known ? first.MaterialMiracleLeft : (byte)0, SteadyHandLeft = known ? first.SteadyHandLeft : (byte)0 };
        Plan = Recipe.Mission == 0 ? null : MissionPlan.Make(service, Who, Recipe, _advisor!, State, now.Mission);
        Game = new(Recipe, Spec);
        if (!FromStart) Notice ??= "中途接手，看不到用没用过的技能当作已用过";
        Think();
    }

    private static CraftSpec Unknown(Sighting now) => new()
    {
        MaxProgress = now.Max.Progress, MaxQuality = now.Max.Quality, MaxDurability = now.Max.Durability, MaxCP = now.Who.Cp, BaseProgress = 1, BaseQuality = 1, Level = now.Who.Level,
        GoodReturnsToNormal = true, ConditionOdds = [1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
    };

    private void Think()
    {
        if (_advisor == null || Simulator.IsFinished(Spec!, State)) return;
        var (work, st, sheets) = (Solver(), State, Sheets);
        _asked = Who;
        if (_ahead.TryGetValue(Key(st, sheets), out var ready)) (_thinking, Foreseen, _foreseenAt) = (Task.FromResult(ready), _foreseenAt == _steps.Count ? Foreseen : Foreseen + 1, _steps.Count);
        else _thinking = background ? Task.Run(() => work(st, sheets)) : Task.FromResult(work(st, sheets));
        Collect();
    }

    private int Sheets => _mayUse ? Delineations.Now : 0;

    /// <summary>把当前配方固定下来，之后可以在后台线程用。</summary>
    private Func<CraftState, int, SolveReply> Solver()
    {
        var (r, s, advisor, plan) = (Recipe!, Spec!, _advisor!, Plan);
        return (st, sheets) =>
        {
            var t = Stopwatch.GetTimestamp();
            var nodes = Planner.Evaluated;
            st = plan?.Own(st) ?? st;
            var advice = advisor.Advise(st, delineations: sheets);
            return service.Reply(r, s, st, advice, Stopwatch.GetElapsedTime(t).TotalMilliseconds) with { Nodes = Planner.Evaluated - nodes };
        };
    }

    // 图纸超过用得上的次数时，多几张没有区别；奇迹之材的剩余时间推演和实际会差一点，不影响下一步
    private static (CraftState, int) Key(in CraftState st, int sheets) => (st with { MaterialMiracleMs = st.MaterialMiracleMs > 0 ? 1 : 0 }, Math.Min(sheets, Advisor.SpecialistUses(st)));

    /// <summary>
    /// 技能刚起手，结果还没出来：假定按的是建议的技能，把成败和各种球色都先算好，可能性大的先算。
    /// 按了别的技能就用不上，照常现算。
    /// </summary>
    private void Foresee()
    {
        if (_advisor == null || Advice is not { Ok: true } || Simulator.IsFinished(Spec!, State)) return;
        var (a, st, s, sheets, ahead, work) = (Advice.Action, State, Spec!, Sheets, new ConcurrentDictionary<(CraftState, int), SolveReply>(), Solver());
        (_ahead, _aheadTotal) = (ahead, 0);
        if (Simulator.Check(s, st, a) != ActionError.None) return;
        if (a is CraftAction.CarefulObservation or CraftAction.HeartAndSoul or CraftAction.QuickInnovation) sheets--;
        var futures = new List<(double P, CraftState After)>();
        var success = Simulator.SuccessRate(st, a);
        double[] odds = Simulator.ChangesCondition(s, a) ? [.. Simulator.NextConditionOdds(s, st, a)] : [];
        for (var failed = 0; failed < 2; failed++)
        {
            var p = failed == 0 ? success : 1 - success;
            if (p <= 0) continue;
            if (odds.Length == 0) futures.Add((p, Simulator.Apply(s, st, a, failed == 0, st.Condition)));
            for (var c = 0; c < odds.Length; c++) if (odds[c] > 0) futures.Add((p * odds[c], Simulator.Apply(s, st, a, failed == 0, (Condition)c)));
        }
        _aheadTotal = futures.DistinctBy(f => Key(f.After, sheets)).Count(f => !Simulator.IsFinished(s, f.After));
        void Work()
        {
            foreach (var (_, after) in futures.OrderByDescending(f => f.P))
            {
                if (_ahead != ahead) return; // 已经换了一步
                if (!Simulator.IsFinished(s, after)) ahead[Key(after, sheets)] = work(after, sheets);
            }
        }
        if (background) Task.Run(Work); else Work();
    }

    private void Collect()
    {
        if (_thinking is not { IsCompleted: true } done) return;
        _thinking = null;
        if (done.IsFaulted) { Notice = $"求解出错：{done.Exception!.InnerException?.Message}"; Publish(null); return; }
        (_suggested, _chance) = (done.Result.Action, (float)Math.Round(done.Result.Chance, 4));
        Publish(done.Result);
        if (!Analyse || Game == null || _advisor is not { } advisor || !done.Result.Ok) return;
        var (st, sheets, reply) = (Plan?.Own(State) ?? State, Sheets, done.Result);
        var advice = new Advice(reply.Action, reply.GoalQuality, (float)reply.Chance, (float)reply.Seconds, [.. reply.Options.Select(o => new Option(o.Action, (float)o.Chance, (float)o.Seconds))]);
        _looks.Add((_steps.Count, Game, Start(() => advisor.Look(st, advice, sheets))));
    }

    private Task<T> Start<T>(Func<T> work) => background ? Task.Run(work) : Task.FromResult(work());

    /// <summary>把后台算好的分析收进这一局的经过。只供显示，出错就当没有。</summary>
    private void Gather()
    {
        _looks.RemoveAll(x =>
        {
            if (x.Look.IsCompletedSuccessfully) x.Game.Add(x.Step, x.Look.Result);
            return x.Look.IsCompleted;
        });
        _losses.RemoveAll(x =>
        {
            if (x.Loss.IsCompletedSuccessfully) x.Game.Losses[x.Step] = x.Loss.Result;
            return x.Loss.IsCompleted;
        });
    }

    private void Publish(SolveReply? advice)
    {
        if (Advice == null && advice == null) return;
        Advice = advice;
        AdviceChanged?.Invoke(advice);
    }

    private void End()
    {
        if (Spec == null) return;
        var outcome = Recipe == null ? CraftOutcome.InProgress : Simulator.Outcome(Spec, State);
        (_asked, _thinking, _suggested, _chance, _ahead) = (null, null, CraftAction.None, 0, []);
        Publish(null);
        if (Recipe != null) Ended?.Invoke(outcome);
        (Recipe, Spec, Who, _advisor, Notice, Plan) = (null, null, null, null, null, null);
        _steps.Clear();
    }
}
