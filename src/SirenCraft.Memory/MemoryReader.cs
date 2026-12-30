using System.Runtime.InteropServices;
using System.Text;
using SirenCraft.Core;
using SirenCraft.Solver;

namespace SirenCraft.Memory;

/// <summary>什么时候可以用消耗能工巧匠图纸的专家技能。</summary>
public enum SpecialistUse { Always, ExpertRecipesOnly, Never }

/// <summary>角色现在的情况，不在制作时也能看。</summary>
public sealed record Who(int Job, int Level, int Craftsmanship, int Control, int Cp, bool Specialist, bool EnhancedGood, bool Manipulation, int Delineations);

/// <summary>
/// 从运行中的游戏读制作状态，只读。读到的数要互相印证：角色的制作力上限要等于属性表里的制作力，状态表要指回角色自己，
/// 界面上的数值要合理，配方的上限要和数据一致。对不上就在原处附近重新找，还对不上就停用，不拿错的数去算。
/// </summary>
public sealed class MemoryReader(IMemory game, Layout layout, GameData data, int[] manipulationQuests)
{
    public Layout Layout => layout;
    private const uint Delineation = 28724;
    private const int Crafting = 5, ExecutingCraftingAction = 40;
    private const int SoulCrystalSlot = 13, EquippedItems = 1000, Bags = 4;
    private const int CraftingPoints = 11, Craftsmanship = 70, Control = 71, Attributes = 74;
    /// <summary>制作界面数值的位置</summary>
    private const int Progress = 5, MaxProgress = 6, Durability = 7, MaxDurability = 8, Quality = 9, ConditionValue = 12, StepCount = 15, MaxQuality = 17, Needed = 26;
    private const uint InnerQuiet = 251, WasteNot = 252, GreatStrides = 254, WasteNot2 = 257, Manipulation = 1164, Innovation = 2189, FinalAppraisal = 2190, MuscleMemory = 2191, Veneration = 2226,
        HeartAndSoul = 2665, Expedience = 3812, TrainedPerfection = 3813, MaterialMiracle = 4220, SteadyHand = 4839;

    private static readonly byte[] Synthesis = [.. "Synthesis"u8, 0];

    private nint _addon;
    private int _recipe, _failures;

    public SpecialistUse Specialist { get; set; } = SpecialistUse.ExpertRecipesOnly;
    public Aim Goal { get; set; } = Aim.Best;
    public Tuning? Tuning { get; set; }
    /// <summary>读数对不上时的说明，正常为 null</summary>
    public string? Problem { get; private set; }
    /// <summary>运行中自动改正过的偏移</summary>
    public IReadOnlyList<string> Corrected => _corrected;
    private readonly List<string> _corrected = [];
    /// <summary>制作界面右上角在屏幕上的位置（像素，相对游戏窗口），读不到为 null</summary>
    public (int X, int Y)? Beside { get; private set; }

    /// <summary>制作中偶尔一下没读到时，先当作画面没变，超过这么久才算真的读不到</summary>
    private const int HoldMs = 500;
    private Sighting? _held;
    /// <summary>完整读成过一次，说明位置都对。之后读不到只是界面关了：制作结束后游戏还会保持“制作中”约 10 秒</summary>
    private bool _proven;

    /// <summary>不在制作，或数值还没准备好、对不上时返回 null。</summary>
    public Sighting? Read()
    {
        if (Once(out var crafting) is { } now) return _held = now;
        var time = Environment.TickCount64;
        if (crafting && _held is { } last && time - last.Time < HoldMs) return last with { Time = time };
        return _held = null;
    }

    private Sighting? Once(out bool crafting)
    {
        // 连状态标志都没读到，不能说明制作结束了
        crafting = true;
        Span<byte> flags = stackalloc byte[ExecutingCraftingAction + 1];
        if (!game.Read(game.Base + layout["Conditions"], flags)) return Fail("读不到游戏状态");
        if (flags[Crafting] != 1) { crafting = false; (_addon, Problem, _failures, _recipe) = (0, null, 0, 0); return null; }
        if (Me() is not { } me) return Fail("角色数据对不上");
        if (!Window(out var values)) return null; // 界面还没打开
        var state = new CraftState
        {
            Progress = values[Progress], Quality = values[Quality], Durability = (short)values[Durability], Step = (short)Math.Max(1, values[StepCount]), Condition = (Condition)(byte)values[ConditionValue], CP = (short)me.Points,
        };
        if (!Statuses(me.Address, ref state)) return Fail("状态列表对不上");
        if (Describe(me) is not { } who) return Fail("读不到装备和背包");
        if (Recipe(who, values) is not (> 0 and var recipe)) return Fail("认不出正在做的配方");
        (Problem, _failures, _proven) = (null, 0, true);
        var mayUse = Specialist switch { SpecialistUse.Never => false, SpecialistUse.ExpertRecipesOnly => data.Recipes.TryGetValue(recipe, out var r) && r.ExpertFlag, _ => true };
        return new(Request(who, recipe), state, (values[MaxProgress], values[MaxQuality], values[MaxDurability]), flags[ExecutingCraftingAction] == 1, who.Delineations, mayUse, MissionCharges(recipe), Environment.TickCount64, Mission());
    }

    /// <summary>角色现在的职业和属性；没登录、不是能工巧匠或读数对不上时返回 null。</summary>
    public Who? Look() => Me() is { } me ? Describe(me) : null;

    private Sighting? Fail(string why)
    {
        // 切换界面的一瞬间读到一半很正常，连续很多次才算有问题
        if (++_failures > 60 && !_proven) Problem = why;
        return null;
    }

    private readonly record struct Self(nint Address, int Points, int MaxPoints, int Job, int Level, int Craft, int Control);

    private Self? Me()
    {
        var address = game.Pointer(game.Base + layout["LocalPlayer"]);
        if (address == 0) return null;
        Span<byte> block = stackalloc byte[0x600];
        if (!game.Read(game.Base + layout["PlayerState"], block) || block[0] == 0) return null;
        int job = block[layout["PlayerState.ClassJob"]], level = MemoryMarshal.Read<short>(block[layout["PlayerState.Level"]..]);
        if (job is < 8 or > 15 || level is < 1 or > 200) return null;
        Span<byte> body = stackalloc byte[0x400];
        if (!game.Read(address, body)) return null;

        var (at, points) = (layout["PlayerState.Attributes"], layout["Character.CraftingPoints"]);
        (int Now, int Max) Points(ReadOnlySpan<byte> b, int o) => (MemoryMarshal.Read<ushort>(b[o..]), MemoryMarshal.Read<ushort>(b[(o + 2)..]));
        static int Attribute(ReadOnlySpan<byte> b, int o, int i) => MemoryMarshal.Read<int>(b[(o + i * 4)..]);
        bool Agree(ReadOnlySpan<byte> b, ReadOnlySpan<byte> c, int o, int p)
            => Points(c, p) is var (now, max) && max is >= 100 and < 5000 && now <= max && Attribute(b, o, CraftingPoints) == max && Attribute(b, o, Craftsmanship) is > 0 and < 50000 && Attribute(b, o, Control) is > 0 and < 50000;
        if (!Agree(block, body, at, points))
        {
            // 两边必须相等，挪一边或两边去找能对上的，离原来最近的优先
            var best = (Far: int.MaxValue, At: 0, Points: 0);
            for (var p = 0x100; p + 4 <= body.Length; p += 2)
            {
                if (Points(body, p) is not (var now, >= 100 and < 5000 and var max) || now > max) continue;
                for (var o = 0x40; o + Attributes * 4 <= block.Length; o += 4)
                {
                    var far = Math.Abs(o - at) + Math.Abs(p - points);
                    if (far < best.Far && Agree(block, body, o, p)) best = (far, o, p);
                }
            }
            if (best.At == 0) return null;
            Correct("PlayerState.Attributes", best.At);
            Correct("Character.CraftingPoints", best.Points);
            (at, points) = (best.At, best.Points);
        }
        var cp = Points(body, points);
        return new(address, cp.Now, cp.Max, job, level, Attribute(block, at, Craftsmanship), Attribute(block, at, Control));
    }

    private void Correct(string name, int value)
    {
        if (layout[name] == value) return;
        _corrected.Add($"{name} 0x{layout[name]:X} → 0x{value:X}");
        layout[name] = value;
    }

    /// <summary>状态表开头是指回角色的指针，后面每项 16 字节。</summary>
    private bool Statuses(nint me, ref CraftState state)
    {
        Span<byte> block = stackalloc byte[8 + 60 * 16];
        bool Good(int offset, Span<byte> b)
        {
            if (!game.Read(me + offset, b) || MemoryMarshal.Read<nint>(b) != me) return false;
            for (var i = 0; i < 60; i++)
                if (MemoryMarshal.Read<ushort>(b[(8 + i * 16)..]) is var id && (id > 20000 || id != 0 && !float.IsFinite(MemoryMarshal.Read<float>(b[(12 + i * 16)..])))) return false;
            return true;
        }
        var at = layout["BattleChara.StatusManager"];
        if (!Good(at, block))
        {
            var best = 0;
            for (var o = 0x1800; o < 0x4000; o += 8)
                if (game.Read(me + o, out nint owner) && owner == me && Good(o, block) && (best == 0 || Math.Abs(o - at) < Math.Abs(best - at))) best = o;
            if (best == 0 || !Good(best, block)) return false;
            Correct("BattleChara.StatusManager", best);
        }
        for (var i = 0; i < 60; i++)
        {
            var s = block[(8 + i * 16)..];
            var n = (byte)MemoryMarshal.Read<ushort>(s[2..]);
            switch (MemoryMarshal.Read<ushort>(s))
            {
                case (ushort)InnerQuiet: state.InnerQuiet = n; break;
                case (ushort)WasteNot or (ushort)WasteNot2: state.WasteNot = n; break;
                case (ushort)Manipulation: state.Manipulation = n; break;
                case (ushort)GreatStrides: state.GreatStrides = n; break;
                case (ushort)Innovation: state.Innovation = n; break;
                case (ushort)Veneration: state.Veneration = n; break;
                case (ushort)MuscleMemory: state.MuscleMemory = n; break;
                case (ushort)FinalAppraisal: state.FinalAppraisal = n; break;
                case (ushort)SteadyHand: state.SteadyHand = n; break;
                case (ushort)Expedience: state.Expedience = 1; break;
                case (ushort)HeartAndSoul: state.HeartAndSoulActive = true; break;
                case (ushort)TrainedPerfection: state.TrainedPerfectionActive = true; break;
                case (ushort)MaterialMiracle: state.MaterialMiracleMs = (int)(Math.Abs(MemoryMarshal.Read<float>(s[4..])) * 1000); break;
            }
        }
        return true;
    }

    /// <summary>找到制作界面，取出它显示的数值。</summary>
    private bool Window(out int[] values)
    {
        values = [];
        if ((_addon = FindWindow()) == 0) return false;
        var body = new byte[0x238];
        if (!game.Read(_addon, body)) return false;
        var at = layout["AtkUnitBase.AtkValues"];
        if (!Values(MemoryMarshal.Read<nint>(body.AsSpan(at)), out values))
        {
            // 刚打开时数值是空的，等一会儿再去别处找
            if (_failures++ < 30 || _proven) return false;
            for (var o = 0x100; o + 8 <= body.Length; o += 8)
                if (o != at && Values(MemoryMarshal.Read<nint>(body.AsSpan(o)), out values)) { Correct("AtkUnitBase.AtkValues", o); break; }
            if (values.Length == 0) { Fail("制作界面的数值对不上"); return false; }
        }
        Place(body);
        return true;
    }

    private void Place(ReadOnlySpan<byte> body)
    {
        var x = layout["AtkUnitBase.X"];
        var (left, top, scale) = (MemoryMarshal.Read<short>(body[x..]), MemoryMarshal.Read<short>(body[(x + 2)..]), MemoryMarshal.Read<float>(body[layout["AtkUnitBase.Scale"]..]));
        var root = MemoryMarshal.Read<nint>(body[0xC8..]);
        Beside = scale is > 0.3f and < 5 && left is > -4000 and < 8000 && top is > -4000 and < 8000 && game.Read(root + 0xA0, out ushort width) && width is > 50 and < 2000 ? ((int)(left + width * scale), top) : null;
    }

    private bool Named(nint addon)
    {
        Span<byte> name = stackalloc byte[Synthesis.Length];
        return addon != 0 && game.Read(addon + 8, name) && name.SequenceEqual(Synthesis);
    }

    /// <summary>
    /// 每次都从游戏的界面列表里找。不能只记住上次的地址：蹲着连搓时“制作中”一直亮着，旧界面关掉后那块内存还留着名字，
    /// 新一局的界面却开在别处。
    /// </summary>
    private nint FindWindow()
    {
        var manager = game.Pointer(game.Pointer(game.Base + layout["AtkStage"]) + 0x20);
        if (manager == 0) return 0;
        nint In(int list)
        {
            var entries = new byte[0x810];
            if (!game.Read(manager + list, entries) || MemoryMarshal.Read<ushort>(entries.AsSpan(0x808)) is not (> 0 and <= 256 and var n)) return 0;
            var all = MemoryMarshal.Cast<byte, nint>(entries.AsSpan(8, n * 8));
            if (all.Contains(_addon) && Named(_addon)) return _addon;
            foreach (var p in all) if (Named(p)) return p;
            return 0;
        }
        var at = layout["AtkUnitManager.AllLoadedUnits"];
        if (In(at) is not 0 and var found) return found;
        if (_failures++ < 30 || _proven) return 0;
        for (var o = at - 0x800; o <= at + 0x800; o += 8)
            if (In(o) is not 0 and var moved) { Correct("AtkUnitManager.AllLoadedUnits", o); return moved; }
        Fail("找不到制作界面");
        return 0;
    }

    private bool Values(nint address, out int[] values)
    {
        values = [];
        Span<byte> raw = stackalloc byte[Needed * 16];
        if (address == 0 || !game.Read(address, raw)) return false;
        var v = new int[Needed];
        for (var i = 0; i < Needed; i++) v[i] = MemoryMarshal.Read<int>(raw[(i * 16 + 8)..]);
        if (v[MaxProgress] is <= 0 or > 1_000_000 || v[Progress] < 0 || v[Progress] > v[MaxProgress] || v[MaxQuality] is < 0 or > 1_000_000 || v[Quality] < 0 || v[Quality] > Math.Max(v[MaxQuality], 0)
            || v[MaxDurability] is <= 0 or > 500 || v[Durability] < 0 || v[Durability] > v[MaxDurability] || v[StepCount] is < 0 or > 999 || !Enum.IsDefined((Condition)(byte)v[ConditionValue]) || v[ConditionValue] is < 0 or > 255) return false;
        values = v;
        return true;
    }

    /// <summary>正在做的配方：先信游戏记的编号；和界面上的上限对不上时，在同一块数据里找唯一对得上的。</summary>
    private int Recipe(Who who, int[] values)
    {
        var block = new byte[0x400];
        if (!game.Read(game.Base + layout["RecipeNote"], block)) return 0;
        var at = layout["RecipeNote.ActiveCraftRecipeId"];
        int now = MemoryMarshal.Read<ushort>(block.AsSpan(at));
        if (now != 0 && now == _recipe) return now;
        bool Fits(int id)
        {
            if (!data.Recipes.TryGetValue(id, out var r) || r.Job != who.Job - 8) return false;
            try { return CraftFactory.Create(data, r, Person(who)) is var s && (s.MaxProgress, s.MaxQuality, s.MaxDurability) == (values[MaxProgress], values[MaxQuality], values[MaxDurability]); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or KeyNotFoundException) { return false; }
        }
        if (Fits(now)) return _recipe = now;
        var others = new List<(int Id, int At)>();
        for (var o = 0; o + 2 <= block.Length; o += 2) if (MemoryMarshal.Read<ushort>(block.AsSpan(o)) is var id && id != 0 && others.All(x => x.Id != id) && Fits(id)) others.Add((id, o));
        if (others is [var only]) { Correct("RecipeNote.ActiveCraftRecipeId", only.At); return _recipe = only.Id; }
        // 编号本身有效、只是数据版本不同：交给后面提示“数据对不上”
        return data.Recipes.TryGetValue(now, out var known) && known.Job == who.Job - 8 ? _recipe = now : 0;
    }

    /// <summary>正在做的宇宙探索任务和当前评价分。编号不在任务表里就当读不到，那时按配方所属的任务算。</summary>
    private MissionProgress? Mission()
    {
        if (!layout.Has("WKSManager") || game.Pointer(game.Base + layout["WKSManager"]) is not (not 0 and var w)) return null;
        Span<byte> id = stackalloc byte[2], score = stackalloc byte[4];
        if (!game.Read(w + layout["WKSManager.Mission"], id) || !game.Read(w + layout["WKSManager.Score"], score)) return null;
        var (now, points) = (MemoryMarshal.Read<ushort>(id), MemoryMarshal.Read<int>(score));
        return data.Missions.ContainsKey(now) && points is >= 0 and < 100_000 ? new(now, points) : null;
    }

    /// <summary>任务技能还剩几次。技能编号对不上就当读不到，那时由增益从无到有来推断。</summary>
    private int? MissionCharges(int recipe)
    {
        if (!data.Recipes.TryGetValue(recipe, out var r) || r.MissionAction == 0 || !layout.Has("EventFramework")) return null;
        var events = game.Pointer(game.Base + layout["EventFramework"]);
        if (events == 0) return null;
        if (game.Pointer(events + layout["EventFramework.Director"]) is not 0 and var one && Charges(one + layout["Director.MissionActions"], r.MissionAction) is { } n) return n;
        // 列表的开头和结尾两个指针
        var (from, to) = (game.Pointer(events + layout["EventFramework.DirectorList"]), game.Pointer(events + layout["EventFramework.DirectorList"] + 8));
        if (from == 0 || to < from || to - from > 64 * 8) return null;
        for (var at = from; at < to; at += 8)
            if (game.Pointer(at) is not 0 and var director && Charges(director + layout["ListedDirector.MissionActions"], r.MissionAction) is { } m) return m;
        return null;
    }

    private int? Charges(nint at, int action)
    {
        const int Current = 1, Ids = 0x20, Left = 0x9A, Counted = 2;
        Span<byte> d = stackalloc byte[0xA0];
        if (!game.Read(at, d) || d[Current] == 0) return null;
        for (var i = 0; i < Counted; i++)
            if (MemoryMarshal.Read<int>(d[(Ids + i * 4)..]) == action && d[Left + i] <= 9) return d[Left + i];
        return null;
    }

    private static Crafter Person(Who w) => Crafter.FromTotal(new(w.Craftsmanship, w.Control, w.Cp), w.Level, w.Specialist, w.Manipulation, w.EnhancedGood);

    private static SolveRequest Request(Who w, int recipe, Aim goal) => new()
    {
        Recipe = recipe, Level = w.Level, Craftsmanship = w.Craftsmanship, Control = w.Control, Cp = w.Cp, Specialist = w.Specialist, EnhancedGood = w.EnhancedGood, Manipulation = w.Manipulation, Goal = goal,
    };

    private SolveRequest Request(Who w, int recipe) => Request(w, recipe, Goal) with { Tuning = Tuning };

    private Who? Describe(in Self me)
    {
        if (Items() is not var (tool, crystal, sheets)) return null;
        return new(me.Job, me.Level, me.Craft, me.Control, me.MaxPoints, crystal != 0, data.Gear.TryGetValue(tool, out var g) && g.EnhancedGood, Learned(me.Job), sheets);
    }

    /// <summary>主手、灵魂水晶的物品编号和背包里的图纸张数。有一处没读到就整份不算，免得当成没有图纸。</summary>
    private (int Tool, int Crystal, int Sheets)? Items()
    {
        var containers = new byte[0x20 * 80];
        var (tool, crystal, sheets, worn) = (0, 0, 0, false);
        if (!game.Read(game.Pointer(game.Base + layout["InventoryManager"] + layout["InventoryManager.Inventories"]), containers)) return null;
        for (var i = 0; i < 80; i++)
        {
            var c = containers.AsSpan(i * 0x20);
            var (items, type, size) = (MemoryMarshal.Read<nint>(c[8..]), MemoryMarshal.Read<int>(c[0x10..]), MemoryMarshal.Read<int>(c[0x14..]));
            if (c[0x18] != 1 || size is <= 0 or > 200 || type is not (EquippedItems or (>= 0 and < Bags))) continue;
            var slots = new byte[size * 0x48];
            if (!game.Read(items, slots)) return null;
            int Id(int slot) => slot < size ? MemoryMarshal.Read<int>(slots.AsSpan(slot * 0x48 + 0x10)) : 0;
            if (type == EquippedItems) (tool, crystal, worn) = (Id(0), Id(SoulCrystalSlot), true);
            else for (var s = 0; s < size; s++) if (Id(s) == Delineation) sheets += MemoryMarshal.Read<int>(slots.AsSpan(s * 0x48 + 0x14));
        }
        return worn ? (tool, crystal, sheets) : null;
    }

    /// <summary>掌握要做职业任务才学得到。读不到时当作学过，和大多数人一样。</summary>
    private bool Learned(int job)
    {
        if (!layout.Has("QuestManager")) return true;
        var id = manipulationQuests[job - 8] & 0xFFFF;
        return !game.Read(game.Base + layout["QuestManager"] + layout["QuestManager.Completed"] + id / 8, out byte bits) || (bits & 0x80 >> (id & 7)) != 0;
    }

    public static int[] LoadQuests(string path) => [.. File.ReadLines(path).Skip(1).First().Split('\t').Select(int.Parse)];
}
