using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using SirenCraft.Core;
using SirenCraft.Solver;

namespace SirenCraft.Plugin;

/// <summary>制作时贴在制作界面旁边的提示。</summary>
public sealed class HintWindow : Window
{
    private readonly LiveCraft _live;
    private readonly Settings _settings;
    private readonly IGameGui _gui;
    private readonly EnginePanel _panel;
    private readonly AutoPilot _auto;
    private readonly Action _save;
    private SolveReply? _shown;

    public HintWindow(LiveCraft live, Settings settings, IGameGui gui, EnginePanel panel, AutoPilot auto, Action save) : base("SirenCraft 提示###SirenCraftHint", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoSavedSettings)
    {
        (_live, _settings, _gui, _panel, _auto, _save) = (live, settings, gui, panel, auto, save);
        (IsOpen, RespectCloseHotkey) = (true, false);
    }

    public static readonly Vector4 Warning = new(1f, 0.75f, 0.3f, 1f);

    public override bool DrawConditions() => _settings.ShowHint && _live.Spec != null;

    public override void PreDraw()
    {
        var addon = _gui.GetAddonByName("Synthesis");
        Position = addon.Address != 0 ? addon.Position + new Vector2(addon.ScaledWidth + 4, 0) : null;
        PositionCondition = ImGuiCond.Always;
        if (_live.Advice is { } a) _shown = a;
    }

    public override void Draw()
    {
        if (_live.Spec != null && Labels.MissionOf(_live.Plan, _live.State) is { } mission) ImGui.TextDisabled(mission);
        if (_live.Notice is { } notice) ImGui.TextColored(Warning, notice);
        if (_live.Recipe == null) return;
        AutoPress.Checkbox(_settings, _auto, _save);
        if (_settings.AutoPress) AutoPress.Interval(_settings, _save);
        if (_settings.WarnDelineations && _live.ShortOfDelineations)
            ImGui.TextColored(Warning, _live.Delineations.Now == 0 ? "没有能工巧匠图纸了，专家技能用不了" : $"能工巧匠图纸只剩 {_live.Delineations.Now} 张，不够把专家技能用满（还可用 {Advisor.SpecialistUses(_live.State)} 次）");
        if (Simulator.IsFinished(_live.Spec!, _live.State)) { ImGui.TextUnformatted("制作结束"); return; }
        // 正在放技能时先留着上一条，变灰，免得窗口忽大忽小
        var fresh = _live.Advice != null;
        if ((_live.Advice ?? _shown) is not { } a || a.Recipe != _live.Recipe.Id) { ImGui.TextUnformatted("计算中…"); return; }
        using (ImRaii.PushStyle(ImGuiStyleVar.Alpha, 0.45f, !fresh)) Next(a);
        if (_settings.ShowEngine && _live.Game is { } game) { ImGui.Separator(); _panel.Draw(game, _live, 5); }
    }

    private void Next(SolveReply a)
    {
        if (!a.Ok) { ImGui.TextUnformatted(a.Error); return; }
        _panel.Icon(a.Action, _live.Recipe!.Job, 40 * ImGuiHelpers.GlobalScale);
        ImGui.SameLine();
        ImGui.BeginGroup();
        ImGui.TextUnformatted(a.Name);
        ImGui.TextDisabled($"把握 {a.Chance:P0}　约 {a.Seconds:0} 秒");
        ImGui.EndGroup();
        ImGui.TextUnformatted(a.GoalQuality <= 0 ? "目标：先做完" : a.GoalQuality >= a.MaxQuality ? "目标：满品质" : $"目标：品质 {a.GoalQuality}（{100.0 * a.GoalQuality / a.MaxQuality:0}%）");
        if (_settings.ShowEngine || !_settings.ShowOptions || a.Options.Length < 2) return;
        ImGui.Separator();
        foreach (var o in a.Options.Skip(1)) ImGui.TextDisabled($"{o.Name}　{o.Chance:P0}　{o.Seconds:0} 秒");
    }
}

/// <summary>自动按技能的开关，提示窗口和设置里共用。</summary>
internal static class AutoPress
{
    public static void Checkbox(Settings settings, AutoPilot auto, Action save)
    {
        var on = settings.AutoPress;
        if (ImGui.Checkbox("自动按技能", ref on))
        {
            settings.AutoPress = on;
            auto.Reset();
            save();
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("按提示自动用技能，直到这次制作结束，不会自动开始下一次。\n违反游戏条款，有封号风险，请自己决定要不要用。");
        if (on && auto.Stopped is { } why) ImGui.TextColored(HintWindow.Warning, $"已停下：{why}。请手动继续，或重新勾选");
    }

    public static void Interval(Settings settings, Action save)
    {
        var ms = settings.IntervalMs;
        ImGui.SetNextItemWidth(150 * ImGuiHelpers.GlobalScale);
        if (ImGui.SliderInt("间隔##SirenCraftInterval", ref ms, 0, 3000, "%d 毫秒")) settings.IntervalMs = Math.Clamp(ms, 0, 10_000);
        // 拖的时候不停写盘没有意义，松手再存
        if (ImGui.IsItemDeactivatedAfterEdit()) save();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("上一个技能做完后，等这么久再按下一个。\n按住 Ctrl 点一下可以直接输入数字。");
    }
}

/// <summary>还没开工时，在制作笔记旁边提醒图纸不够。</summary>
public sealed class PrepareWindow : Window
{
    private readonly GameReader _reader;
    private readonly Settings _settings;
    private readonly IGameGui _gui;
    private (int Have, int Need)? _short;

    public PrepareWindow(GameReader reader, Settings settings, IGameGui gui) : base("SirenCraft 图纸###SirenCraftPrepare", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoSavedSettings)
    {
        (_reader, _settings, _gui) = (reader, settings, gui);
        (IsOpen, RespectCloseHotkey) = (true, false);
    }

    public override bool DrawConditions() => _settings.WarnDelineations && (_short = _reader.ShortBeforeCrafting()) != null;

    public override void PreDraw()
    {
        var addon = _gui.GetAddonByName("RecipeNote");
        Position = addon.Address != 0 ? addon.Position + new Vector2(8, addon.ScaledHeight + 4) : null;
        PositionCondition = ImGuiCond.Always;
    }

    public override void Draw()
    {
        if (_short is not { } x) return;
        ImGui.TextColored(HintWindow.Warning, x.Have == 0 ? "没有能工巧匠图纸" : $"能工巧匠图纸只有 {x.Have} 张");
        ImGui.TextUnformatted($"这个配方一次最多用 {x.Need} 张。不够也能做，成功率会低一些。");
    }
}

public sealed class SettingsWindow : Window
{
    private readonly Settings _settings;
    private readonly CraftLog _recorder;
    private readonly Action _save;
    private readonly AutoPilot _auto;
    private readonly ReviewWindow _review;
    private static readonly string[] Goals = ["自动：先冲最高，把握不够就退一档", "只冲最高", "做完就行，收藏品保最低档"];
    private static readonly string[] Uses = ["任何配方都用", "只在高难配方用", "不用"];

    public SettingsWindow(Settings settings, CraftLog recorder, AutoPilot auto, ReviewWindow review, Action save) : base("SirenCraft 设置###SirenCraftSettings")
    {
        (_settings, _recorder, _auto, _review, _save) = (settings, recorder, auto, review, save);
        (Size, SizeCondition) = (new(480, 560), ImGuiCond.FirstUseEver);
    }

    /// <summary>窗口可以拖大小，最高到屏幕高度；放不下的部分用滚动条看。</summary>
    public override void PreDraw() => SizeConstraints = new() { MinimumSize = new(440, 240), MaximumSize = new(900, Math.Max(240, ImGui.GetMainViewport().WorkSize.Y / ImGuiHelpers.GlobalScale)) };

    public override void Draw()
    {
        AutoPress.Checkbox(_settings, _auto, _save);
        AutoPress.Interval(_settings, _save);
        TuningPanel.Faint("默认关闭，只提示下一步，由你来按。打开后会替你按技能，违反游戏条款，有封号风险。");
        ImGui.Separator();
        Check("制作时显示提示窗口", _settings.ShowHint, v => _settings.ShowHint = v);
        Check("引擎面板：把握、变化、走势和着法", _settings.ShowEngine, v => _settings.ShowEngine = v);
        if (ImGui.Button("看一局演示")) _review.Demonstrate();
        ImGui.SameLine();
        if (ImGui.Button("复盘上一局")) _review.Review();
        if (!_settings.ShowEngine) Check("显示其他可选技能", _settings.ShowOptions, v => _settings.ShowOptions = v);
        Check("在热键栏上框出建议的技能", _settings.HighlightHotbar, v => _settings.HighlightHotbar = v);
        Check("能工巧匠图纸不够时提醒", _settings.WarnDelineations, v => _settings.WarnDelineations = v);
        ImGui.Separator();
        var goal = (int)_settings.Goal;
        ImGui.SetNextItemWidth(235 * ImGuiHelpers.GlobalScale);
        if (ImGui.Combo("目标", ref goal, Goals, Goals.Length)) { _settings.Goal = (Aim)goal; _save(); }
        var use = (int)_settings.Specialist;
        ImGui.SetNextItemWidth(235 * ImGuiHelpers.GlobalScale);
        if (ImGui.Combo("专家技能（消耗能工巧匠图纸）", ref use, Uses, Uses.Length)) { _settings.Specialist = (SpecialistUse)use; _save(); }
        TuningPanel.Draw(_settings, _save);
        TuningPanel.Faint("改动从下一次制作开始生效。");
        ImGui.Separator();
        Check("在本机记录制作过程", _settings.KeepRecords, v => _settings.KeepRecords = v);
        TuningPanel.Faint("只存在这台电脑上，不含角色名，用来核对球色概率和技能耗时。");
        ImGui.TextUnformatted($"已记录 {_recorder.Crafts} 次制作");
        Odds("90 级以上普通配方", _recorder.High);
        Odds("90 级以下普通配方", _recorder.Low);
    }

    private static void Odds(string name, (int Total, int Good) x)
    {
        if (x.Total > 0) ImGui.TextUnformatted($"{name}：高品质 {x.Good} / {x.Total}（{100.0 * x.Good / x.Total:0.0}%）");
    }

    private void Check(string label, bool value, Action<bool> set)
    {
        if (!ImGui.Checkbox(label, ref value)) return;
        set(value);
        _save();
    }
}
