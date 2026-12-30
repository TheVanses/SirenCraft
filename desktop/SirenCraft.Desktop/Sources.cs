using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using SirenCraft.Core;
using SirenCraft.Hook;
using SirenCraft.Memory;
using SirenCraft.Solver;

namespace SirenCraft.Desktop;

/// <summary>制作状态从哪来：游戏，或演示。</summary>
public interface ISource : IDisposable
{
    Sighting? Read(Settings settings, LiveCraft live);
    /// <summary>不在制作时显示的说明；要提醒的情况 <c>Warn</c> 为真</summary>
    (string Text, bool Warn) Status { get; }
    /// <summary>窗口该放的位置（屏幕像素），没有为 null</summary>
    (int X, int Y)? Place { get; }
    /// <summary>执行一个技能。</summary>
    /// <returns>执行不了的原因，发出去了为 null</returns>
    string? Use(CraftAction action);
    /// <summary>现在允不允许用这个技能</summary>
    bool Usable(CraftAction action);
    /// <summary>执行不了技能的原因（没权限、被拦、游戏没反应），正常时为 null</summary>
    string? Fault { get; }
    /// <summary>游戏主程序的路径，还没找到为 null。技能图标从它旁边的文件里读</summary>
    string? Client { get; }
}

/// <summary>找到游戏、定位、读取。游戏没开就等着，关掉就重新找。</summary>
public sealed partial class GameSource(SolveService service, string data) : ISource
{
    private GameProcess? _game;
    private MemoryReader? _reader;
    private GameHand? _hand;
    private int _job;
    private Task<(GameProcess, MemoryReader?, string?)>? _opening;
    private long _next, _lookAt;

    private string _text = "正在找游戏…", _note = "";
    private bool _warn;

    public (string, bool) Status => (_text, _warn);
    public string? Client => _game?.Path;
    public string? Use(CraftAction action) => _hand is { } h ? h.Use(service.Data.ActionId(action, _job)) : Lost;
    public bool Usable(CraftAction action) => _hand?.Usable(service.Data.ActionId(action, _job)) == true;
    public string? Fault => _hand == null ? Lost : _hand.Fault;
    private const string Lost = "没找到游戏里使用技能的函数，请在游戏里按";

    public (int X, int Y)? Place
    {
        get
        {
            if (_reader?.Beside is not { } b || _game == null) return null;
            var p = new Point();
            return ClientToScreen(_game.Window, ref p) ? (p.X + b.X + 4, p.Y + b.Y) : null;
        }
    }

    public Sighting? Read(Settings settings, LiveCraft live)
    {
        var now = Environment.TickCount64;
        if (_game is { Alive: false }) Close();
        if (_game == null) { if (now >= _next) Open(now); return null; }
        if (_reader == null) return null;
        (_reader.Goal, _reader.Specialist, _reader.Tuning) = (settings.Goal, settings.Specialist, settings.Tuning);
        var seen = _reader.Read();
        if (seen is { } s && service.Data.Recipes.TryGetValue(s.Who.Recipe, out var r)) _job = r.Job;
        if (seen == null && now >= _lookAt)
        {
            _lookAt = now + 1000;
            (_text, _warn) = _reader.Problem is { } why ? ($"读数对不上（{why}），已停用。多半是游戏更新了", true)
                : _reader.Look() is { } w ? ($"{Labels.Jobs[w.Job - 8]} {w.Level} 级　{w.Craftsmanship} / {w.Control} / {w.Cp}{(w.Specialist ? "　专家" : "")}　图纸 {w.Delineations}\n等待制作{_note}", false) : ("换成能工巧匠后开始制作即可" + _note, false);
        }
        return seen;
    }

    private void Open(long now)
    {
        if (_opening is { IsCompleted: true } done)
        {
            _opening = null;
            _next = now + 2000;
            if (!done.IsCompletedSuccessfully)
            {
                var e = done.Exception!.InnerException!;
                (_text, _warn) = (e is Win32Exception { NativeErrorCode: 5 } ? "没有权限读取游戏。游戏是用管理员身份运行的，请也用管理员身份打开本程序" : $"打不开游戏：{e.Message}", true);
                return;
            }
            (_game, _reader, var problem) = done.Result;
            if (problem != null) (_text, _warn) = (problem, true);
            else _hand = GameHand.For(_game, _reader!.Layout, AppContext.BaseDirectory);
            return;
        }
        if (_opening != null) return;
        var all = GameProcess.Running();
        if (all.Length == 0) { (_text, _warn, _next) = ("等待游戏启动…", false, now + 2000); return; }
        GetWindowThreadProcessId(GetForegroundWindow(), out var front);
        var id = all.Contains(front) ? front : all[0];
        if (!_warn) _text = "正在定位…";
        _opening = Task.Run<(GameProcess, MemoryReader?, string?)>(() =>
        {
            var game = new GameProcess(id);
            try
            {
                var layout = Layout.Find(new(game.Path), Path.Combine(data, "client"));
                if (layout.Missing.Count > 0) return (game, null, $"认不出这个版本的游戏（缺 {string.Join("、", layout.Missing)}），需要更新本程序");
                return (game, new(game, layout, service.Data, MemoryReader.LoadQuests(Path.Combine(data, "manipulation_quests.tsv"))), null);
            }
            catch { game.Dispose(); throw; }
        });
    }

    private void Close()
    {
        _hand?.Dispose();
        _hand = null;
        _game?.Dispose();
        (_game, _reader, _text, _warn) = (null, null, "等待游戏启动…", false);
    }

    public void Dispose() => Close();

    private struct Point { public int X, Y; }
    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ClientToScreen(nint window, ref Point p);
    [LibraryImport("user32")]
    private static partial nint GetForegroundWindow();
    [LibraryImport("user32")]
    private static partial uint GetWindowThreadProcessId(nint window, out int id);
}

/// <summary>不需要游戏的演示：按建议打一局模拟的高难配方。</summary>
public sealed class Demo : ISource
{
    private const int RecipeId = 38253;
    private readonly SolveRequest _who = new() { Recipe = RecipeId, Craftsmanship = 5853, Control = 5469, Cp = 664, Specialist = true };
    private readonly CraftSpec _spec;
    private readonly Random _random = new(7);
    private CraftState _state;
    private CraftAction _doing;
    private long _until;
    private int _sheets = 12;

    /// <summary>技能动画快进几倍</summary>
    public double Speed { get; init; } = 2;

    public Demo(SolveService service)
    {
        _spec = service.Prepare(_who).Spec;
        _state = Simulator.Initial(_spec);
    }

    public (string, bool) Status => ("演示", false);
    /// <summary>自己打，还是等人点图标</summary>
    public bool Plays { get; init; }
    public string? Client { get; init; }
    public string? Fault => null;

    public bool Usable(CraftAction action) => _doing == CraftAction.None && Environment.TickCount64 >= _until && Simulator.Check(_spec, _state, action) == ActionError.None;

    public string? Use(CraftAction action)
    {
        var now = Environment.TickCount64;
        if (_doing != CraftAction.None || now < _until) return "上一个技能还没做完";
        if (Simulator.Check(_spec, _state, action) != ActionError.None) return "现在用不了这个技能";
        Start(action, now);
        return null;
    }

    private void Start(CraftAction a, long now) => (_doing, _until) = (a, now + (long)(ActionInfo.Of(a).Seconds * 1000 / Speed));
    public (int X, int Y)? Place => null;

    public Sighting? Read(Settings settings, LiveCraft live)
    {
        var now = Environment.TickCount64;
        if (_doing != CraftAction.None && now >= _until)
        {
            var ok = _random.NextDouble() < Simulator.SuccessRate(_state, _doing);
            var next = _state.Condition;
            if (Simulator.ChangesCondition(_spec, _doing))
            {
                var x = _random.NextDouble();
                var odds = Simulator.NextConditionOdds(_spec, _state, _doing);
                for (var c = 0; c < odds.Length; c++) if ((x -= odds[c]) < 0) { next = (Condition)c; break; }
            }
            if (_doing is CraftAction.CarefulObservation or CraftAction.HeartAndSoul or CraftAction.QuickInnovation) _sheets--;
            _state = Simulator.Apply(_spec, _state, _doing, ok, next);
            (_doing, _until) = (CraftAction.None, now + 400);
        }
        else if (Plays && _doing == CraftAction.None && now >= _until && !Simulator.IsFinished(_spec, _state) && live.Advice is { Ok: true } a && live.State.Step == _state.Step)
            Start(a.Action, now);
        if (Simulator.IsFinished(_spec, _state) && now >= _until + 3000) { _state = Simulator.Initial(_spec); return null; }
        return new(_who, _state, (_spec.MaxProgress, _spec.MaxQuality, _spec.MaxDurability), _doing != CraftAction.None, _sheets, true, null, now);
    }

    public void Dispose() { }
}
