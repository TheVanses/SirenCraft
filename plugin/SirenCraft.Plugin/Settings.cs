using Dalamud.Configuration;
using SirenCraft.Solver;

namespace SirenCraft.Plugin;

/// <summary>什么时候可以用消耗能工巧匠图纸的专家技能。</summary>
public enum SpecialistUse { Always, ExpertRecipesOnly, Never }

public sealed class Settings : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public bool ShowHint { get; set; } = true;
    /// <summary>像象棋引擎那样显示求解器在想什么</summary>
    public bool ShowEngine { get; set; } = true;
    public bool ShowOptions { get; set; } = true;
    public bool HighlightHotbar { get; set; } = true;
    public bool KeepRecords { get; set; } = true;
    /// <summary>自动按技能。违反游戏条款，默认关闭，只能由使用者自己打开。</summary>
    public bool AutoPress { get; set; }
    /// <summary>自动按技能时，上一个技能做完后等多少毫秒再按下一个</summary>
    public int IntervalMs { get; set; } = 500;
    /// <summary>图纸不够把专家技能用满时提醒</summary>
    public bool WarnDelineations { get; set; } = true;
    public Aim Goal { get; set; } = Aim.Best;
    /// <summary>用户调过的求解参数</summary>
    public Tuning Tuning { get; set; } = new();
    public SpecialistUse Specialist { get; set; } = SpecialistUse.ExpertRecipesOnly;
}
