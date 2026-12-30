using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Player;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.Game.WKS;
using FFXIVClientStructs.FFXIV.Component.GUI;
using SirenCraft.Core;
using SirenCraft.Solver;
using Condition = SirenCraft.Core.Condition;
using PlayerAttribute = Dalamud.Game.Player.PlayerAttribute;

namespace SirenCraft.Plugin;

/// <summary>从游戏读取制作状态，以及替人按一次技能。不挂钩子、不扫描特征码、不写内存；只能在主线程调用。</summary>
public sealed unsafe class GameReader(IGameGui gui, ICondition condition, IObjectTable objects, IPlayerState player, IUnlockState unlocks, IDataManager excel, GameData data, Settings settings)
{
    private const uint Delineation = 28724;
    private const int SoulCrystalSlot = 13;

    // 制作界面数值的位置
    private const int Progress = 5, MaxProgress = 6, Durability = 7, MaxDurability = 8, Quality = 9, ConditionValue = 12, StepCount = 15, MaxQuality = 17, Needed = 26;

    // 状态编号
    private const uint InnerQuiet = 251, WasteNot = 252, GreatStrides = 254, WasteNot2 = 257, Manipulation = 1164, Innovation = 2189, FinalAppraisal = 2190, MuscleMemory = 2191, Veneration = 2226,
        HeartAndSoul = 2665, Expedience = 3812, TrainedPerfection = 3813, MaterialMiracle = 4220, SteadyHand = 4839;

    private readonly Dictionary<uint, bool> _manipulation = [];

    /// <summary>不在制作，或界面还没准备好时返回 null。</summary>
    public Sighting? Read()
    {
        if (!condition[ConditionFlag.Crafting] || objects.LocalPlayer is not { } me) return null;
        var addon = (AtkUnitBase*)gui.GetAddonByName("Synthesis").Address;
        if (addon == null || !addon->IsVisible || addon->AtkValuesCount < Needed) return null;
        var values = new ReadOnlySpan<AtkValue>(addon->AtkValues, addon->AtkValuesCount);
        var recipe = RecipeNote.Instance()->ActiveCraftRecipeId;
        if (recipe == 0 || values[MaxProgress].Int <= 0 || !Enum.IsDefined((Condition)(byte)values[ConditionValue].Int)) return null;

        var state = new CraftState
        {
            Progress = values[Progress].Int, Quality = values[Quality].Int, Durability = (short)values[Durability].Int, Step = (short)Math.Max(1, values[StepCount].Int), Condition = (Condition)(byte)values[ConditionValue].Int,
            CP = (short)me.CurrentCp,
        };
        foreach (var s in me.StatusList)
        {
            var n = (byte)s.Param;
            switch (s.StatusId)
            {
                case InnerQuiet: state.InnerQuiet = n; break;
                case WasteNot or WasteNot2: state.WasteNot = n; break;
                case Manipulation: state.Manipulation = n; break;
                case GreatStrides: state.GreatStrides = n; break;
                case Innovation: state.Innovation = n; break;
                case Veneration: state.Veneration = n; break;
                case MuscleMemory: state.MuscleMemory = n; break;
                case FinalAppraisal: state.FinalAppraisal = n; break;
                case SteadyHand: state.SteadyHand = n; break;
                case Expedience: state.Expedience = 1; break;
                case HeartAndSoul: state.HeartAndSoulActive = true; break;
                case TrainedPerfection: state.TrainedPerfectionActive = true; break;
                case MaterialMiracle: state.MaterialMiracleMs = (int)(Math.Abs(s.RemainingTime) * 1000); break;
            }
        }
        return new(Crafter(recipe), state, (values[MaxProgress].Int, values[MaxQuality].Int, values[MaxDurability].Int), condition[ConditionFlag.ExecutingCraftingAction], Delineations, MayUseDelineations(recipe), MissionCharges(recipe), Environment.TickCount64, Mission);
    }

    private SolveRequest Crafter(int recipe)
    {
        return new()
        {
            Recipe = recipe, Level = player.Level, Craftsmanship = player.GetAttribute(PlayerAttribute.Craftsmanship), Control = player.GetAttribute(PlayerAttribute.Control), Cp = player.GetAttribute(PlayerAttribute.CraftingPoints),
            Specialist = Specialist, EnhancedGood = data.Gear.TryGetValue(Equipped(0), out var tool) && tool.EnhancedGood, Manipulation = KnowsManipulation(recipe), Goal = settings.Goal, Tuning = settings.Tuning,
        };
    }

    /// <summary>掌握要做职业任务才学得到，每个职业分开。</summary>
    private bool KnowsManipulation(int recipe)
    {
        if (!data.Recipes.TryGetValue(recipe, out var r)) return true;
        var id = data.ActionId(CraftAction.Manipulation, r.Job);
        // 学会就不会再忘；没学会的每次都重查
        if (_manipulation.GetValueOrDefault(id)) return true;
        return _manipulation[id] = excel.GetExcelSheet<Lumina.Excel.Sheets.Action>().TryGetRow(id, out var row) && unlocks.IsActionUnlocked(row);
    }

    private bool MayUseDelineations(int recipe)
        => settings.Specialist switch { SpecialistUse.Never => false, SpecialistUse.ExpertRecipesOnly => data.Recipes.TryGetValue(recipe, out var r) && r.ExpertFlag, _ => true };

    /// <summary>背包里的能工巧匠图纸张数</summary>
    private static int Delineations => InventoryManager.Instance()->GetInventoryItemCount(Delineation);

    /// <summary>制作笔记里选中的配方会用到专家技能、但图纸不够用满时，返回现有张数和最多要用的张数。</summary>
    public (int Have, int Need)? ShortBeforeCrafting()
    {
        var note = (AtkUnitBase*)gui.GetAddonByName("RecipeNote").Address;
        if (note == null || !note->IsVisible) return null;
        var list = RecipeNote.Instance()->RecipeList;
        if (list == null || list->SelectedRecipe is var selected && selected == null) return null;
        var recipe = (int)list->SelectedRecipe->RecipeId;
        if (!data.Recipes.TryGetValue(recipe, out var r) || !MayUseDelineations(recipe)) return null;
        // 只看得到当前职业的水晶；选了别的职业的配方就不判断
        if (!player.ClassJob.IsValid || (int)player.ClassJob.RowId - 8 != r.Job || !Specialist) return null;
        var need = SolveService.MostDelineations(player.Level);
        var have = Delineations;
        return have < need ? (have, need) : null;
    }

    private static int Equipped(int slot)
    {
        var bag = InventoryManager.Instance()->GetInventoryContainer(InventoryType.EquippedItems);
        if (bag == null || !bag->IsLoaded) return 0;
        var item = bag->GetInventorySlot(slot);
        return item == null ? 0 : (int)item->ItemId;
    }

    private static bool Specialist => Equipped(SoulCrystalSlot) != 0;

    private static ActionType TypeOf(uint id) => id >= 100000 ? ActionType.CraftAction : ActionType.Action;

    /// <summary>游戏现在允不允许用这个技能</summary>
    public static bool Usable(uint id) => id != 0 && ActionManager.Instance()->GetActionStatus(TypeOf(id), id) == 0;

    /// <summary>用一次技能，和点热键栏走同一个游戏函数。</summary>
    public static bool Press(uint id) => ActionManager.Instance()->UseAction(TypeOf(id), id);

    /// <summary>正在做的宇宙探索任务和当前评价分，不在宇宙探索或没接任务为 null</summary>
    private static MissionProgress? Mission
    {
        get
        {
            var w = WKSManager.Instance();
            return w != null && w->State.CurrentMission is { MissionUnitRowId: not 0 } m ? new(m.MissionUnitRowId, (int)m.ScoreUInt) : null;
        }
    }

    private int? MissionCharges(int recipe)
    {
        if (!data.Recipes.TryGetValue(recipe, out var r) || r.MissionAction == 0) return null;
        var duty = DutyActionManager.GetInstanceIfReady();
        if (duty == null) return null;
        for (var i = 0; i < duty->CurCharges.Length; i++)
            if (duty->ActionId[i] == r.MissionAction) return duty->CurCharges[i];
        return null;
    }
}
