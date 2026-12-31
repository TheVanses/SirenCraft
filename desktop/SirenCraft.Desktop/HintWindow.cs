using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SirenCraft.Core;
using SirenCraft.Memory;
using SirenCraft.Solver;

namespace SirenCraft.Desktop;

/// <summary>置顶的提示窗口，不抢游戏的焦点。读取、跟踪、显示都在这一个线程里，求解在后台。</summary>
public sealed partial class HintWindow : Window
{
    private readonly ISource _source;
    private readonly Settings _settings;
    private readonly LiveCraft _live;
    private readonly CraftLog? _log;
    /// <summary>这一局用过自动操作</summary>
    private bool _autoUsed;
    private readonly string? _shot;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(15) };

    private readonly TextBlock _title = Text(12, Paint.Faint), _status = Text(13, Paint.Text), _notice = Text(12.5, Paint.Warn), _name = Text(27, Paint.Text, true), _chance = Text(13, Paint.Faint), _goal = Text(12.5, Paint.Faint), _why = Text(12.5, Paint.Text), _tiers = Text(12, Paint.Faint), _told = Text(12.5, Paint.Warn), _wait = Text(12, Paint.Faint);
    private readonly LinesView _options = new();
    private readonly IconBox _icon = new(54, true) { Margin = new(0, 2, 12, 0), VerticalAlignment = VerticalAlignment.Top };
    private readonly CheckBox _auto = new() { Content = "自动操作", Foreground = Paint.Text, FontSize = 12.5, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "按建议自动执行每一步。违反游戏条款，有封号风险" };
    private readonly Slider _interval = new() { Minimum = 0, Maximum = 3000, SmallChange = 50, LargeChange = 100, TickFrequency = 50, IsSnapToTickEnabled = true, Width = 110, VerticalAlignment = VerticalAlignment.Center };
    private readonly AutoPilot _pilot = new();
    private readonly Icons _icons;
    private string? _client;
    private TuningWindow? _tuning;
    private string _said = "";
    private long _saidAt;
    private readonly Border _ball = new() { Width = 10, Height = 10, CornerRadius = new(5), Margin = new(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _condition = Text(13, Paint.Text);
    private readonly StackPanel _craft = new(), _next = new(), _details = new();
    private readonly Meters _meters = new();
    private readonly PhaseBar _phases = new();
    private readonly OddsBar _odds = new();
    private readonly ScaleTransform _scale = new();

    private SolveReply? _shown;
    private Insight? _look;
    private long _slow;

    public HintWindow(SolveService service, ISource source, Settings settings, CraftLog? log, string? shot)
    {
        (_source, _settings, _log, _shot) = (source, settings, log, shot);
        _live = new(service) { Analyse = true };
        _live.Ended += outcome => { if (settings.KeepRecords) log?.Save(service.Data, _live, outcome, _autoUsed); _autoUsed = false; };
        _icons = new(service.Data);
        (Title, WindowStyle, AllowsTransparency, Background, Topmost, ShowActivated, ResizeMode, SizeToContent) = ("SirenCraft", WindowStyle.None, true, Brushes.Transparent, true, false, ResizeMode.NoResize, SizeToContent.WidthAndHeight);
        (Left, Top, FontFamily) = (settings.Left, settings.Top, new("Microsoft YaHei UI"));
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        var head = new DockPanel { Margin = new(0, 0, 0, 6) };
        var state = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        state.Children.Add(_ball);
        state.Children.Add(_condition);
        DockPanel.SetDock(state, Dock.Right);
        head.Children.Add(state);
        head.Children.Add(_title);

        var words = new StackPanel();
        foreach (var x in new UIElement[] { _name, _chance, _goal }) words.Children.Add(x);
        var advice = new DockPanel();
        DockPanel.SetDock(_icon, Dock.Left);
        advice.Children.Add(_icon);
        advice.Children.Add(words);
        _next.Children.Add(advice);
        _icon.ToolTip = "点一下执行这个技能";
        _icon.MouseLeftButtonDown += (_, e) => { e.Handled = true; Click(); };

        var control = new DockPanel { Margin = new(0, 8, 0, 0) };
        var time = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        _wait.VerticalAlignment = VerticalAlignment.Center;
        (_wait.Width, _wait.TextAlignment) = (96, TextAlignment.Right);
        time.Children.Add(_interval);
        time.Children.Add(_wait);
        DockPanel.SetDock(time, Dock.Right);
        control.Children.Add(time);
        control.Children.Add(_auto);
        _interval.Value = settings.IntervalMs;
        void Interval() => (_pilot.IntervalMs, _wait.Text) = (settings.IntervalMs, $"间隔 {settings.IntervalMs} 毫秒");
        Interval();
        _interval.ValueChanged += (_, e) => { settings.IntervalMs = (int)e.NewValue; Interval(); };
        _interval.LostMouseCapture += (_, _) => settings.Save();
        _auto.Click += (_, _) => { _pilot.Reset(); Say(""); _source.Usable(CraftAction.None); };
        foreach (var x in new UIElement[] { _phases, _why, _odds, _tiers, _options }) _details.Children.Add(x);
        _phases.Margin = new(0, 8, 0, 3);
        _odds.Margin = new(0, 8, 0, 3);
        _options.Margin = new(0, 5, 0, 0);
        foreach (var x in new UIElement[] { _next, _told, control, _meters, _details }) _craft.Children.Add(x);
        _meters.Margin = new(0, 8, 0, 0);

        var all = new StackPanel { Width = 330 };
        foreach (var x in new UIElement[] { head, _notice, _status, _craft }) all.Children.Add(x);
        Content = new Border { Background = Paint.Of(0x15181C, 0.93), BorderBrush = Paint.Of(0xFFFFFF, 0.14), BorderThickness = new(1), CornerRadius = new(8), Padding = new(14, 10, 14, 12), Child = all, LayoutTransform = _scale };
        ContextMenu = Menu();
        MouseLeftButtonDown += (_, e) => Drag();
        _timer.Tick += (_, _) => Tick();
        SourceInitialized += (_, _) => NoActivate();
        Loaded += (_, _) => _timer.Start();
        Closed += (_, _) =>
        {
            _timer.Stop();
            _live.Update(null); // 没做完就退出，也把这半局记下来
            log?.Flush();
            _source.Dispose();
        };
        Rescale();
        Show(null);
    }

    private static TextBlock Text(double size, Brush color, bool bold = false) => new() { FontSize = size, Foreground = color, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap };

    private void Rescale() => (_scale.ScaleX, _scale.ScaleY) = (_settings.Size, _settings.Size);

    private void Drag()
    {
        var (left, top) = (Left, Top);
        DragMove();
        if (Left == left && Top == top) return;
        (_settings.Left, _settings.Top, _settings.Follow) = (Left, Top, false);
        _settings.Save();
    }

    private ContextMenu Menu()
    {
        var menu = new ContextMenu();
        MenuItem Item(ItemsControl parent, string text, Func<bool>? on, Action click)
        {
            var i = new MenuItem { Header = text };
            i.Click += (_, _) => { click(); _settings.Save(); };
            if (on != null) menu.Opened += (_, _) => i.IsChecked = on();
            parent.Items.Add(i);
            return i;
        }
        MenuItem Group(string text) { var g = new MenuItem { Header = text }; menu.Items.Add(g); return g; }

        var goal = Group("目标");
        foreach (var (aim, text) in new[] { (Aim.Best, "自动：先冲最高，把握不够就退一档"), (Aim.Top, "只冲最高"), (Aim.Finish, "做完就行，收藏品保最低档") }) Item(goal, text, () => _settings.Goal == aim, () => _settings.Goal = aim);
        var use = Group("专家技能（消耗图纸）");
        foreach (var (u, text) in new[] { (SpecialistUse.Always, "任何配方都用"), (SpecialistUse.ExpertRecipesOnly, "只在高难配方用"), (SpecialistUse.Never, "不用") }) Item(use, text, () => _settings.Specialist == u, () => _settings.Specialist = u);
        Item(menu, "求解参数…", null, () => { if (_tuning is not { IsLoaded: true }) (_tuning = new(_settings) { Icon = Icon }).Show(); _tuning.Activate(); });
        var size = Group("大小");
        foreach (var s in new[] { 0.85, 1, 1.2, 1.5 }) Item(size, $"{s:P0}", () => _settings.Size == s, () => { _settings.Size = s; Rescale(); });
        Item(menu, "贴着制作界面", () => _settings.Follow, () => _settings.Follow = !_settings.Follow);
        Item(menu, "显示把握和变化", () => _settings.Details, () => _settings.Details = !_settings.Details);
        Item(menu, "在本机记录每次制作", () => _settings.KeepRecords, () => _settings.KeepRecords = !_settings.KeepRecords);
        if (_log is { } log) Item(menu, "打开记录文件夹", null, () => { Directory.CreateDirectory(log.Directory); Process.Start("explorer.exe", [log.Directory]); });
        menu.Items.Add(new Separator());
        Item(menu, "退出", null, Close);
        return menu;
    }

    private void Tick()
    {
        try
        {
            var seen = _source.Read(_settings, _live);
            _live.Update(seen);
            Auto();
            Show(seen);
            Follow();
            // 不在制作时也一样勤：两步之间常常只空 20 毫秒，看慢了会整局都插不进去。读一次约 0.01 毫秒
            _timer.Interval = TimeSpan.FromMilliseconds(15);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or ArgumentException)
        {
            (_status.Text, _status.Visibility) = ($"读取出错：{e.Message}", Visibility.Visible);
            _timer.Interval = TimeSpan.FromSeconds(5);
        }
        if (_shot != null && _live.Steps.Count >= 14 && _live.Advice != null && _look != null) Shoot(_shot);
    }

    private void Say(string text) => (_said, _saidAt) = (text, Environment.TickCount64);

    /// <summary>点图标：只执行窗口上正显示的这一步，还在算或上一个没做完就不执行。</summary>
    private void Click()
    {
        if (_live.Waiting || _live.Advice is not { Ok: true } a || Simulator.IsFinished(_live.Spec!, _live.State)) { Say("上一个技能还没做完"); return; }
        Say(_source.Use(a.Action) ?? "");
    }

    private void Auto()
    {
        if (_auto.IsChecked != true) return;
        var spec = _live.Spec;
        if (spec != null && Simulator.IsFinished(spec, _live.State)) return;
        var next = _pilot.Next(_live, Environment.TickCount64, a => Simulator.Check(_live.Spec!, _live.State, a) == ActionError.None && _source.Usable(a));
        _autoUsed |= next != CraftAction.None;
        if ((_source.Fault ?? (next != CraftAction.None ? _source.Use(next) : null)) is { } why) { _auto.IsChecked = false; Say($"自动操作停了：{why}"); }
        else if (_pilot.Stopped is { } stopped) { _auto.IsChecked = false; Say($"自动操作停了：{stopped}"); }
    }

    private static void Set(UIElement x, bool visible)
    {
        var v = visible ? Visibility.Visible : Visibility.Collapsed;
        if (x.Visibility != v) x.Visibility = v;
    }

    private void Show(Sighting? seen)
    {
        var crafting = _live.Spec != null && _live.Recipe != null;
        if (_source.Client is { } client && client != _client) _icons.Open(_client = client);
        // 自动操作停下的原因一直留着，点一下的提示过几秒就收
        Set(_told, _said.Length > 0 && (_said.StartsWith("自动") || Environment.TickCount64 - _saidAt < 4000));
        _told.Text = _said;
        Set(_craft, crafting);
        Set(_ball, crafting);
        Set(_condition, crafting);
        Set(_status, !crafting);
        var notice = _live.Notice;
        if (crafting && _live.ShortOfDelineations)
            notice = (notice == null ? "" : notice + "\n") + (_live.Delineations.Now == 0 ? "没有能工巧匠图纸了，专家技能用不了" : $"能工巧匠图纸只剩 {_live.Delineations.Now} 张，不够把专家技能用满");
        Set(_notice, notice != null);
        _notice.Text = notice ?? "";
        if (!crafting)
        {
            _title.Text = "SirenCraft";
            var (text, warn) = _source.Status;
            (_status.Text, _status.Foreground) = (text, warn ? Paint.Warn : Paint.Text);
            (_shown, _look) = (null, null);
            return;
        }

        var (recipe, spec, st) = (_live.Recipe!, _live.Spec!, _live.State);
        _title.Text = $"{recipe.Name}　第 {st.Step} 步";
        _ball.Background = Paint.Of(Labels.ColorOf(st.Condition));
        _condition.Text = Labels.NameOf(st.Condition);
        _meters.Set(st, spec);
        if (Simulator.IsFinished(spec, st))
        {
            (_name.Text, _chance.Text, _goal.Text, _next.Opacity) = (Simulator.Outcome(spec, st) switch { CraftOutcome.Broken => "做坏了", CraftOutcome.BelowRequirement => "没达到要求", _ => "制作结束" }, $"品质 {st.Quality} / {spec.MaxQuality}　用了 {_live.Steps.Count} 步", "", 1);
            Set(_details, false);
            Set(_icon, false);
            return;
        }
        if (_live.Advice is { } a) _shown = a;
        Set(_icon, _shown is { Ok: true });
        // 正在放技能时留着上一条，变灰，免得窗口忽大忽小
        _next.Opacity = _live.Advice != null ? 1 : 0.4;
        if (_shown is not { } s || s.Recipe != recipe.Id) { (_name.Text, _chance.Text, _goal.Text) = ("计算中…", "", ""); Set(_details, false); return; }
        if (!s.Ok) { (_name.Text, _chance.Text, _goal.Text) = (s.Error ?? "没有可用的技能", "", ""); Set(_details, false); return; }
        _name.Text = s.Name;
        _icon.Set(_icons.Of(s.Action, recipe.Job), s.Name);
        _chance.Text = $"把握 {s.Chance:P0}　约还要 {s.Seconds:0} 秒　{Phases.PurposeOf(s.Action)}";
        _goal.Text = s.GoalQuality <= 0 ? "目标：先做完" : s.GoalQuality >= s.MaxQuality ? "目标：满品质" : $"目标：品质 {s.GoalQuality}（{100.0 * s.GoalQuality / s.MaxQuality:0}%）";
        if (Labels.MissionOf(_live.Plan, st) is { } mission) _goal.Text += "\n" + mission;

        Set(_details, _settings.Details && _live.Game != null);
        if (!_settings.Details || _live.Game is not { } game) return;
        foreach (var (i, x) in game.Looks) if (i <= game.Steps.Count) _look = x;
        _phases.Set(game.Done);
        var phase = Phases.Of(game.Done);
        _why.Text = $"{Phases.Name(phase)}：{Phases.Plan(phase)}";
        Set(_odds, _look != null);
        Set(_tiers, _look != null);
        if (_look is not { } look) { Set(_options, false); return; }
        _odds.Set(look.Win, look.Made);
        _tiers.Text = $"{Labels.GoalOf(recipe)} {look.Win:P0}　" + (look.Tiers.Length > 1 ? $"做成但不到顶 {look.Made - look.Win:P0}　" : "") + $"失败 {1 - look.Made:P0}";
        Set(_options, true);
        _options.Set([.. look.Lines.Take(3).Select(l => (l.Chance, l.Actions))], x => _icons.Of(x, recipe.Job));
    }

    /// <summary>贴到制作界面右边；屏幕放不下就放左边。</summary>
    private void Follow()
    {
        if (Environment.TickCount64 < _slow) return;
        _slow = Environment.TickCount64 + 100;
        if (!_settings.Follow || _live.Spec == null || _source.Place is not { } at || PresentationSource.FromVisual(this)?.CompositionTarget is not { } target) return;
        var p = target.TransformFromDevice.Transform(new Point(at.X, at.Y));
        var (left, right) = (SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth);
        var x = Math.Max(left, Math.Min(p.X, right - ActualWidth));
        if (Math.Abs(Left - x) > 0.5) Left = x;
        if (Math.Abs(Top - p.Y) > 0.5) Top = p.Y;
    }

    private void Shoot(string path)
    {
        _timer.Stop();
        UpdateLayout();
        var image = new RenderTargetBitmap((int)Math.Ceiling(ActualWidth * 2), (int)Math.Ceiling(ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        image.Render((Visual)Content);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using (var f = File.Create(path)) png.Save(f);
        Close();
    }

    /// <summary>点窗口时焦点仍留在游戏里。</summary>
    private void NoActivate()
    {
        const int exStyle = -20, noActivate = 0x08000000;
        var h = new WindowInteropHelper(this).Handle;
        SetWindowLong(h, exStyle, GetWindowLong(h, exStyle) | noActivate);
    }

    [LibraryImport("user32", EntryPoint = "GetWindowLongPtrW")]
    private static partial nint GetWindowLong(nint window, int index);
    [LibraryImport("user32", EntryPoint = "SetWindowLongPtrW")]
    private static partial nint SetWindowLong(nint window, int index, nint value);
}
