using System.IO;
using System.Text.Json;
using SirenCraft.Memory;
using SirenCraft.Solver;

namespace SirenCraft.Desktop;

public sealed class Settings
{
    public Aim Goal { get; set; } = Aim.Best;
    /// <summary>用户调过的求解参数</summary>
    public Tuning Tuning { get; set; } = new();
    public SpecialistUse Specialist { get; set; } = SpecialistUse.ExpertRecipesOnly;
    /// <summary>贴着制作界面；拖动过就不跟了</summary>
    public bool Follow { get; set; } = true;
    public bool Details { get; set; } = true;
    /// <summary>自动操作时，上一个技能做完后等多少毫秒再按下一个。自动操作本身不保存，每次打开都是关的</summary>
    public int IntervalMs { get; set; } = 500;
    /// <summary>在本机记录每次制作</summary>
    public bool KeepRecords { get; set; } = true;
    public double Left { get; set; } = 200;
    public double Top { get; set; } = 200;
    public double Size { get; set; } = 1;

    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SirenCraft");
    private static readonly string File_ = Path.Combine(Folder, "desktop.json");
    public static readonly string Records = Path.Combine(Folder, "records");

    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(File_)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
            File.WriteAllText(File_, JsonSerializer.Serialize(this));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* 存不了就只在这次有效 */ }
    }
}
