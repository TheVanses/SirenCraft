using System.Text.Json;
using SirenCraft.Core;

namespace SirenCraft.Solver;

/// <summary>记下来的一局。后面几项是后加的，旧记录里没有。</summary>
/// <param name="FromStart">从第一步看起的；中途接手的不完整</param>
/// <param name="Outcome">中途关掉、没看到结果时为 InProgress</param>
/// <param name="Unexplained">有几步没认出来</param>
/// <param name="App">哪个程序记的，带版本号</param>
/// <param name="UseSpecialist">当时的设置允不允许在这个配方上用专家技能</param>
/// <param name="Notice">当时界面上的提醒</param>
/// <param name="Tuning">当时调过的参数，没调过就没有</param>
public sealed record CraftRecord(DateTime Time, int Recipe, int Level, int Craftsmanship, int Control, int Cp, bool Specialist, bool FromStart, CraftOutcome Outcome, int Quality, int MaxQuality, int Unexplained,
    int DelineationsBefore, int DelineationsAfter, bool Auto, IReadOnlyList<LiveStep> Steps, string? App = null, Aim Goal = Aim.Best, bool UseSpecialist = false, bool EnhancedGood = false, bool Manipulation = true, string? Notice = null, Tuning? Tuning = null);

/// <summary>
/// 把每次制作记到本机文件，一行一局，用来查问题、核对球色概率和技能耗时。
/// 不联网，不记角色名、服务器或任何能认出人的内容。
/// </summary>
public sealed class CraftLog(string directory, string app, Action<Exception>? failed = null)
{
    private readonly Lock _gate = new();
    private Task _writing = Task.CompletedTask;
    public string Directory { get; } = directory;
    /// <summary>普通配方里随机抽出的球色：总数和高品质次数，90 级以上配方单独算</summary>
    public (int Total, int Good) High { get; private set; }
    public (int Total, int Good) Low { get; private set; }
    public int Crafts { get; private set; }

    /// <summary>读一个记录文件，写到一半断电之类的坏行跳过。</summary>
    public static IEnumerable<CraftRecord> Read(string file)
    {
        foreach (var text in File.ReadLines(file))
        {
            CraftRecord? x = null;
            try { x = JsonSerializer.Deserialize<CraftRecord>(text, SolveService.Json); }
            catch (JsonException) { }
            if (x is { Steps: not null }) yield return x;
        }
    }

    /// <summary>读回以前的记录做统计。</summary>
    public void Load(GameData data)
    {
        if (!System.IO.Directory.Exists(Directory)) return;
        foreach (var file in System.IO.Directory.GetFiles(Directory, "*.jsonl"))
            foreach (var x in Read(file)) Count(data, x);
    }

    /// <summary>在 <see cref="LiveCraft.Ended"/> 里调用。写文件在后台，不占游戏的时间。</summary>
    public void Save(GameData data, LiveCraft live, CraftOutcome outcome, bool auto)
    {
        if (live.Who is not { } who || live.Steps.Count == 0) return;
        var x = new CraftRecord(DateTime.UtcNow, who.Recipe, who.Level, who.Craftsmanship, who.Control, who.Cp, who.Specialist, live.FromStart, outcome, live.State.Quality, live.Spec!.MaxQuality, live.Unexplained,
            live.Delineations.Start, live.Delineations.Now, auto, [.. live.Steps], app, who.Goal, live.UseSpecialist, who.EnhancedGood, who.Manipulation, live.Notice, who.Tuning?.IsDefault() == false ? who.Tuning : null);
        Count(data, x);
        var text = JsonSerializer.Serialize(x, SolveService.Json) + "\n";
        _writing = _writing.ContinueWith(_ =>
        {
            try
            {
                System.IO.Directory.CreateDirectory(Directory);
                File.AppendAllText(Path.Combine(Directory, $"{x.Time:yyyy-MM}.jsonl"), text);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed?.Invoke(e); }
        }, TaskScheduler.Default);
    }

    /// <summary>退出前等没写完的写完。</summary>
    public void Flush() => _writing.Wait(2000);

    private void Count(GameData data, CraftRecord x)
    {
        lock (_gate)
        {
            Crafts++;
            if (!data.Recipes.TryGetValue(x.Recipe, out var r) || r.ExpertFlag) return;
            // 高品质、最高品质之后的球色是固定的，只数真正抽出来的
            var drawn = x.Steps.Where(s => s.Drawn && s.Action != CraftAction.None).ToArray();
            var good = drawn.Count(s => s.Next == Condition.Good);
            if (data.RecipeLevels[r.RecipeLevel].Level >= 90) High = (High.Total + drawn.Length, High.Good + good);
            else Low = (Low.Total + drawn.Length, Low.Good + good);
        }
    }
}
