using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SirenCraft.Solver;

namespace SirenCraft.Desktop;

/// <summary>求解参数：平时选档位，要细调就拖滑块。名字、范围和说明都在 <see cref="Knob"/> 里。</summary>
public sealed class TuningWindow : Window
{
    private readonly Settings _settings;
    private readonly List<Action> _refresh = [];
    private bool _filling;

    public TuningWindow(Settings settings)
    {
        _settings = settings;
        (Title, Width, SizeToContent, ResizeMode, Background, FontFamily) = ("SirenCraft 求解参数", 520, SizeToContent.Height, ResizeMode.NoResize, Paint.Of(0x15181C), new("Microsoft YaHei UI"));
        (WindowStartupLocation, Topmost, MaxHeight) = (WindowStartupLocation.CenterScreen, true, SystemParameters.WorkArea.Height);
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        var all = new StackPanel { Margin = new(20, 14, 20, 18) };
        all.Children.Add(Words("默认值适合大多数配方，不确定就不用动。改动从下一次制作开始生效。\n百分数是评测里的实测结果，你的装备和配方会有出入。目标选“只冲最高”时，求稳时机和限时任务节奏不起作用。", 12.5, Paint.Faint));
        foreach (var k in Knob.All) all.Children.Add(Row(k));
        var reset = new Button { Content = "全部恢复默认", Padding = new(12, 5, 12, 5), HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 18, 0, 0) };
        reset.Click += (_, _) => Change(new());
        _refresh.Add(() => reset.IsEnabled = _settings.Tuning?.IsDefault() == false);
        all.Children.Add(reset);
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = all };
        Refresh();
    }

    private StackPanel Row(Knob k)
    {
        var row = new StackPanel { Margin = new(0, 16, 0, 0) };
        row.Children.Add(Words(k.Name, 15, Paint.Text, true));
        row.Children.Add(Words(k.About, 12.5, Paint.Faint));

        var picks = new WrapPanel { Margin = new(0, 6, 0, 0) };
        foreach (var p in k.Presets)
        {
            var pick = new RadioButton { Content = p.Value == k.Default ? $"{p.Name}（默认）" : p.Name, GroupName = k.Id, Foreground = Paint.Text, FontSize = 13, Margin = new(0, 2, 18, 2), VerticalContentAlignment = VerticalAlignment.Center };
            pick.Checked += (_, _) => { if (!_filling) Change(k.Set(_settings.Tuning ?? new(), p.Value)); };
            _refresh.Add(() => pick.IsChecked = k.PresetOf(_settings.Tuning) == p);
            picks.Children.Add(pick);
        }
        row.Children.Add(picks);

        // 只有两档的没有中间值可调
        if (k.Presets.Count > 2)
        {
            var slider = new Slider { Minimum = k.Min, Maximum = k.Max, SmallChange = k.Step, LargeChange = k.Step * 5, TickFrequency = k.Step, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
            slider.ValueChanged += (_, e) => { if (!_filling) Change(k.Set(_settings.Tuning ?? new(), (float)e.NewValue), save: false); };
            slider.LostMouseCapture += (_, _) => _settings.Save();
            slider.LostKeyboardFocus += (_, _) => _settings.Save();
            var typed = new TextBox { Width = 64, FontSize = 13, Padding = new(4, 2, 4, 2), TextAlignment = TextAlignment.Right, Margin = new(10, 0, 6, 0), ToolTip = $"{k.Min.ToString("F" + k.Digits)}～{k.Max.ToString("F" + k.Digits)}，回车确认" };
            void Take()
            {
                // 认不出的数字就放回原来的
                if (float.TryParse(typed.Text.Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var x)) Change(k.Set(_settings.Tuning ?? new(), x)); else Refresh();
            }
            typed.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Take(); typed.SelectAll(); } };
            typed.LostKeyboardFocus += (_, _) => Take();
            typed.GotKeyboardFocus += (_, _) => typed.SelectAll();
            _refresh.Add(() => (slider.Value, typed.Text) = (k.Of(_settings.Tuning), k.Of(_settings.Tuning).ToString("F" + k.Digits, CultureInfo.InvariantCulture)));
            var unit = Words(k.Unit, 13, Paint.Faint);
            (unit.VerticalAlignment, unit.Width) = (VerticalAlignment.Center, 36);
            var fine = new DockPanel { Margin = new(0, 6, 0, 0) };
            foreach (var x in new UIElement[] { unit, typed }) { DockPanel.SetDock(x, Dock.Right); fine.Children.Add(x); }
            fine.Children.Add(slider);
            row.Children.Add(fine);
        }
        var note = Words("", 12.5, Paint.Text);
        note.Margin = new(0, 4, 0, 0);
        _refresh.Add(() => note.Text = k.PresetOf(_settings.Tuning)?.Note ?? "自己填的数，没有实测数据。");
        row.Children.Add(note);
        return row;
    }

    private void Change(Tuning t, bool save = true)
    {
        _settings.Tuning = t;
        if (save) _settings.Save();
        Refresh();
    }

    private void Refresh()
    {
        _filling = true;
        foreach (var x in _refresh) x();
        _filling = false;
    }

    private static TextBlock Words(string text, double size, Brush color, bool bold = false)
        => new() { Text = text, FontSize = size, Foreground = color, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap };
}
