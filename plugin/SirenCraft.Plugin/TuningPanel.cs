using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using SirenCraft.Solver;

namespace SirenCraft.Plugin;

/// <summary>设置窗口里的求解参数：平时选档位，要细调就展开自己填。名字、范围和说明都在 <see cref="Knob"/> 里。</summary>
internal static class TuningPanel
{
    public static void Draw(Settings settings, Action save)
    {
        if (!ImGui.CollapsingHeader("求解参数")) return;
        Faint("默认值适合大多数配方，不确定就不用动。百分数是评测里的实测结果，你的装备和配方会有出入。目标选“只冲最高”时，求稳时机和限时任务节奏不起作用。");
        foreach (var k in Knob.All)
        {
            var now = k.PresetOf(settings.Tuning);
            ImGui.SetNextItemWidth(170 * ImGuiHelpers.GlobalScale);
            using (var combo = ImRaii.Combo($"{k.Name}##{k.Id}", now?.Name ?? $"自己填的 {k.Text(k.Of(settings.Tuning))}"))
            {
                if (combo)
                    foreach (var p in k.Presets)
                    {
                        if (ImGui.Selectable(p.Value == k.Default ? $"{p.Name}（默认）" : p.Name, p == now)) Set(settings, k, p.Value, save);
                        if (ImGui.IsItemHovered()) Tip(p.Note);
                    }
            }
            if (ImGui.IsItemHovered()) Tip(k.About);
            Faint(now?.Note ?? k.About);
        }

        using (var tree = ImRaii.TreeNode("自己填数值"))
        {
            if (tree)
                foreach (var k in Knob.All.Where(k => k.Presets.Count > 2))
                {
                    var x = k.Of(settings.Tuning);
                    ImGui.TextUnformatted(k.Name);
                    ImGui.SetNextItemWidth(190 * ImGuiHelpers.GlobalScale);
                    // 数值看旁边的框，滑块上就不写了
                    if (ImGui.SliderFloat($"##slide{k.Id}", ref x, k.Min, k.Max, "")) settings.Tuning = k.Set(settings.Tuning ?? new(), x);
                    // 拖的时候不停写盘没有意义，松手再存
                    if (ImGui.IsItemDeactivatedAfterEdit()) save();
                    ImGui.SameLine();
                    ImGui.SetNextItemWidth(150 * ImGuiHelpers.GlobalScale);
                    if (ImGui.InputFloat($"{k.Unit}##type{k.Id}", ref x, k.Step, k.Step * 10, $"%.{k.Digits}f")) settings.Tuning = k.Set(settings.Tuning ?? new(), x);
                    if (ImGui.IsItemDeactivatedAfterEdit()) save();
                    Faint($"{k.About}范围 {k.Min.ToString("F" + k.Digits)}～{k.Text(k.Max)}，默认 {k.Text(k.Default)}。");
                }
        }

        using (ImRaii.Disabled(settings.Tuning?.IsDefault() != false))
            if (ImGui.Button("全部恢复默认")) { settings.Tuning = new(); save(); }
    }

    private static void Set(Settings settings, Knob k, float value, Action save)
    {
        settings.Tuning = k.Set(settings.Tuning ?? new(), value);
        save();
    }

    private static void Tip(string text)
    {
        using var tip = ImRaii.Tooltip();
        ImGui.TextUnformatted(Wrap(text, 360 * ImGuiHelpers.GlobalScale));
    }

    /// <summary>灰色说明，跟着窗口宽度换行。</summary>
    internal static void Faint(string text) => ImGui.TextDisabled(Wrap(text, Math.Max(200 * ImGuiHelpers.GlobalScale, ImGui.GetContentRegionAvail().X)));

    /// <summary>ImGui 只在空格处换行，中文会断得长短不齐，所以自己按宽度断。标点不放在行首，数字不拆开。</summary>
    private static string Wrap(string text, float width)
    {
        var (lines, from) = (new List<string>(), 0);
        while (from < text.Length)
        {
            var to = from + 1;
            while (to < text.Length && ImGui.CalcTextSize(text[from..(to + 1)]).X <= width) to++;
            if (to < text.Length)
            {
                var cut = to;
                while (cut > from + 1 && ("，。、；：”）%～".Contains(text[cut]) || "“（".Contains(text[cut - 1]) || char.IsAsciiDigit(text[cut - 1]) && (char.IsAsciiDigit(text[cut]) || text[cut] == '.') || text[cut - 1] == '.' && char.IsAsciiDigit(text[cut]))) cut--;
                if (cut > from + 1) to = cut;
            }
            lines.Add(text[from..to].Trim());
            from = to;
        }
        // 只有一两个字的尾巴也照放，总比超宽好
        return string.Join('\n', lines);
    }
}
