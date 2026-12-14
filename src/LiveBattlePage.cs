using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace JinYongX;

internal sealed class LiveBattlePage : StackPanel, IDisposable
{
    private static readonly Brush Ink = ColorBrush(0x10, 0x3A, 0x35);
    private static readonly Brush Muted = ColorBrush(0x4D, 0x66, 0x5F);
    private static readonly Brush Green = ColorBrush(0x14, 0x69, 0x57);
    private static readonly Brush Rule = ColorBrush(0xDA, 0xE2, 0xD9);
    private static readonly Brush Gold = ColorBrush(0xE9, 0xC6, 0x87);
    private static readonly Brush Paper = ColorBrush(0xF5, 0xF7, 0xF3);
    private static readonly Brush Rust = ColorBrush(0x96, 0x46, 0x2F);
    private static readonly Brush WhiteGreen = ColorBrush(0xD8, 0xEB, 0xE1);

    private readonly string? gameRoot;
    private readonly LiveBattleClient? client;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly TextBlock installation = Named(Label("組件尚未檢查", 13, WhiteGreen), "組件狀態");
    private readonly TextBlock connection = Named(Label("等待戰鬥連線", 14, Gold, true), "戰鬥連線狀態");
    private readonly TextBlock applied = Named(Label("", 13, Muted), "遊戲回報設定");
    private readonly TextBlock feedback = Named(Label("", 13, Muted), "即時操作結果");
    private readonly Button install;
    private readonly Button remove;
    private readonly Button refill;
    private readonly Button clearCooldown;
    private readonly Button setMultiplier;
    private readonly TextBox multiplier = Named(new TextBox { Text = "2", Width = 65, VerticalAlignment = VerticalAlignment.Center }, "傷害倍率");
    private readonly CheckBox damageToggle = Toggle("傷害倍率", "開啟所填倍率，只影響我方對敵方造成的傷害。");
    private readonly (int Flag, CheckBox Control)[] effects =
    [
        (1, Toggle("鎖血", "戰鬥中持續補滿存活我方的生命。")),
        (2, Toggle("鎖內力", "戰鬥中持續補滿存活我方的內力。")),
        (4, Toggle("無冷卻", "清除我方武學冷卻。")),
        (8, Toggle("怒氣全滿", "戰鬥中補滿存活我方的怒氣。")),
        (16, Toggle("免負面狀態", "移除並阻止遊戲判定為負面的狀態。")),
        (32, Toggle("一擊必殺", "我方對敵方造成大於零的直接傷害時，目標生命扣至零，後續仍由遊戲處理復活等規則。"))
    ];
    private readonly TeamPanel allies = new("我方", Green);
    private readonly TeamPanel opponents = new("敵方", Rust);
    private int damagePercent = 100;
    private bool updatingControls;
    private bool connected;
    private bool disposed;
    private bool awaitingPulse;

    internal LiveBattlePage(string? gameRoot)
    {
        this.gameRoot = gameRoot;
        client = gameRoot == null ? null : new LiveBattleClient(gameRoot);

        var title = Label("即時戰鬥", 27, Brushes.White, true);
        title.Margin = new Thickness(0, 0, 0, 4);
        var path = Label(gameRoot ?? "請從主畫面選擇遊戲資料夾，或開啟該安裝的存檔。", 12, WhiteGreen);
        path.TextWrapping = TextWrapping.NoWrap;
        path.TextTrimming = TextTrimming.CharacterEllipsis;
        path.ToolTip = gameRoot;
        path.Margin = new Thickness(0, 0, 8, 0);
        install = Action("安裝橋接", () => SetInstalled(true));
        remove = Action("移除橋接", () => SetInstalled(false));
        install.ToolTip = remove.ToolTip = "請先關閉遊戲。完成後重新啟動遊戲。";
        var check = Action("檢查組件", InspectInstallation);
        var installActions = Row(install, remove, check);
        installActions.IsEnabled = client != null;
        var identity = Stack(title, connection, path);
        var controls = Stack(installation, installActions);
        controls.VerticalAlignment = VerticalAlignment.Center;
        var header = Columns(identity, controls, 12);
        header.ColumnDefinitions[0].Width = new GridLength(1.4, GridUnitType.Star);
        Children.Add(new Border
        {
            Child = header,
            Background = Ink,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(17, 12, 17, 12),
            Margin = new Thickness(0, 0, 0, 10)
        });

        foreach (var (_, control) in effects)
        {
            control.Checked += (_, _) => SettingsChanged();
            control.Unchecked += (_, _) => SettingsChanged();
        }
        damageToggle.Checked += (_, _) => SetMultiplier();
        damageToggle.Unchecked += (_, _) =>
        {
            damagePercent = 100;
            SettingsChanged();
        };
        setMultiplier = Action("套用倍率", SetMultiplier);
        setMultiplier.IsEnabled = false;
        multiplier.TextChanged += (_, _) => setMultiplier.IsEnabled = damageToggle.IsChecked == true;
        multiplier.ToolTip = "倍率 1 至 100，最多兩位小數。開啟後可按「套用倍率」更新。";
        var unit = Label("倍", 14);
        unit.VerticalAlignment = VerticalAlignment.Center;
        unit.Margin = new Thickness(0, 0, 8, 0);
        var damageRow = Row(damageToggle, multiplier, unit, setMultiplier);
        var options = Row(effects.Select(option => (UIElement)option.Control).ToArray());
        options.IsEnabled = damageRow.IsEnabled = client != null;
        refill = Action("一次補滿生命與內力", () => Pulse(1, "補滿生命與內力"));
        clearCooldown = Action("一次清除冷卻", () => Pulse(2, "清除冷卻"));
        var reset = Action("全關", AllOff);
        reset.IsEnabled = client != null;
        var heading = Label("戰鬥控制", 17, Ink, true);
        var scope = Label("本場存活我方全體　·　換頁後持續生效", 13, Muted);
        scope.VerticalAlignment = VerticalAlignment.Center;
        scope.Margin = new Thickness(10, 0, 0, 0);
        var note = Label("全關後恢復正常消耗。已回補的數值不會倒扣，遊戲另存時可能保留。", 12, Muted);
        Children.Add(Card(Stack(Row(heading, scope), options, damageRow, Row(refill, clearCooldown, reset), applied, note, feedback)));

        var monitor = Label("戰況監控", 19, Ink, true);
        monitor.Margin = new Thickness(1, 2, 0, 7);
        Children.Add(monitor);
        Children.Add(Columns(allies.View, opponents.View));
        Feedback("");
        Render(new LiveSnapshot(false, client == null ? "尚未指定遊戲" : "等待戰鬥連線", 0, 100, []));
        if (client != null)
        {
            InspectInstallation();
            timer.Tick += (_, _) => Refresh();
            timer.Start();
        }
    }

    private int RequestedFlags => effects.Sum(option => option.Control.IsChecked == true ? option.Flag : 0);

    private void SettingsChanged()
    {
        if (updatingControls) return;
        setMultiplier.IsEnabled = damageToggle.IsChecked == true;
        Feedback("");
        Refresh();
    }

    private void SetMultiplier()
    {
        if (updatingControls) return;
        if (!decimal.TryParse(multiplier.Text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal value)
            || value is < 1 or > 100 || value * 100 != decimal.Truncate(value * 100))
        {
            if (damagePercent == 100)
            {
                updatingControls = true;
                damageToggle.IsChecked = false;
                updatingControls = false;
            }
            Feedback("請輸入 1 至 100 倍，最多兩位小數。", true);
            return;
        }
        damagePercent = (int)(value * 100);
        SettingsChanged();
        setMultiplier.IsEnabled = false;
    }

    private void AllOff()
    {
        updatingControls = true;
        foreach (var (_, control) in effects) control.IsChecked = false;
        damageToggle.IsChecked = false;
        damagePercent = 100;
        updatingControls = false;
        SettingsChanged();
    }

    private void Feedback(string message, bool error = false)
    {
        feedback.Foreground = error ? Rust : Muted;
        feedback.Text = message;
        feedback.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void InspectInstallation()
    {
        if (client == null) return;
        try { ShowInstallation(client.Installed); }
        catch (Exception error) when (GameXml.Expected(error))
        {
            installation.Text = "無法核對組件";
            install.IsEnabled = remove.IsEnabled = true;
            Feedback(error.Message, true);
        }
    }

    private void ShowInstallation(bool installed)
    {
        installation.Text = installed ? "橋接已安裝" : "橋接尚未安裝";
        install.IsEnabled = !installed;
        remove.IsEnabled = installed;
        Feedback("");
    }

    private void SetInstalled(bool enabled)
    {
        if (client == null || Window.GetWindow(this) is not { } owner) return;
        string caption = enabled ? "安裝即時戰鬥橋接" : "移除即時戰鬥橋接";
        string action = enabled ? "將備份並修改下列安裝的遊戲組件，限 SSWS V19。" : "將從下列安裝移除即時戰鬥橋接。";
        string prompt = $"{action}\n\n{gameRoot}\n\n請先關閉遊戲。{caption}後，重新啟動遊戲並進入戰鬥。\n\n已關閉遊戲並確認繼續嗎？";
        if (MessageBox.Show(owner, prompt, caption, MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            client.SetInstalled(enabled);
            if (!enabled) AllOff();
            ShowInstallation(enabled);
            Feedback(enabled ? "請重新啟動遊戲並進入戰鬥。" : "已移除即時戰鬥橋接。請重新啟動遊戲。");
            Refresh();
        }
        catch (Exception error) when (GameXml.Expected(error)) { Feedback(error.Message, true); }
    }

    private void Pulse(int command, string label)
    {
        if (!connected) return;
        if (Refresh(command)) Feedback($"已送出「{label}」，請核對本場戰況。");
        else Feedback($"「{label}」未確認，請等戰鬥連線後核對。", true);
    }

    private bool Refresh(int pulse = 0)
    {
        if (client == null || disposed) return false;
        try { Render(client.Poll(RequestedFlags, damagePercent, pulse)); }
        catch (Exception error) when (GameXml.Expected(error))
        {
            Render(new LiveSnapshot(false, "連線中斷", 0, 100, []));
            connection.ToolTip = error.Message;
        }
        return connected;
    }

    internal void Render(LiveSnapshot snapshot)
    {
        if (disposed) return;
        connected = snapshot.Connected;
        connection.Text = snapshot.Status;
        connection.ToolTip = null;
        connection.Foreground = connected ? WhiteGreen : Gold;
        refill.IsEnabled = clearCooldown.IsEnabled = connected && !snapshot.AwaitingPulse &&
            snapshot.Units.Any(unit => unit.Team == 1 && unit.Hp > 0 && !unit.Status.StartsWith("已倒下", StringComparison.Ordinal));
        if (snapshot.ConfirmedPulse != 0)
            Feedback(snapshot.ConfirmedPulse == 1 ? "遊戲已回報補滿生命與內力。" : "遊戲已回報清除武學冷卻。");
        else if (awaitingPulse && !snapshot.AwaitingPulse)
            Feedback("單次操作未收到本場回報，請核對戰況。", true);
        awaitingPulse = snapshot.AwaitingPulse;
        string names = string.Join("、", effects.Where(option => (snapshot.AppliedFlags & option.Flag) != 0)
            .Select(option => (string)option.Control.Content));
        bool synced = RequestedFlags == snapshot.AppliedFlags && damagePercent == snapshot.DamagePercent;
        string damage = (snapshot.DamagePercent / 100m).ToString("0.##", CultureInfo.InvariantCulture);
        string pending = synced ? "" : "　·　等候新設定生效";
        applied.Text = connected
            ? $"遊戲回報　{(names.Length == 0 ? "持續效果全關" : names)}　·　傷害 ×{damage}{pending}"
            : "持續設定將在戰鬥連線後生效。";
        allies.Update(connected ? snapshot.Units.Where(unit => unit.Team == 1).ToArray() : []);
        opponents.Update(connected ? snapshot.Units.Where(unit => unit.Team == 2).ToArray() : []);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        timer.Stop();
        client?.Dispose();
    }

    private static CheckBox Toggle(string label, string hint) => new()
    {
        Content = label,
        ToolTip = hint,
        Margin = new Thickness(0, 5, 16, 5),
        Padding = new Thickness(5, 1, 0, 1),
        Foreground = Ink,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static Button Action(string text, Action action)
    {
        var button = new Button { Content = text, Padding = new Thickness(9, 5, 9, 5) };
        button.Click += (_, _) => action();
        return button;
    }

    private sealed class TeamPanel
    {
        private readonly string name;
        private readonly Brush accent;
        private readonly StackPanel team = new();
        private readonly TextBlock title;
        private UnitCard[] cards = [];
        internal Border View { get; }

        internal TeamPanel(string name, Brush accent)
        {
            this.name = name;
            this.accent = accent;
            title = Label(name, 16, accent, true);
            title.Margin = new Thickness(0, 0, 0, 5);
            View = Card(Stack(title, Named(team, $"{name}戰況")));
            View.VerticalAlignment = VerticalAlignment.Top;
        }

        internal void Update(LiveUnit[] units)
        {
            title.Text = $"{name}　{units.Length} 人";
            if (team.Children.Count == 0 || cards.Length != units.Length ||
                cards.Where((card, index) => card.Name != units[index].Name).Any())
            {
                team.Children.Clear();
                cards = units.Select(unit => new UnitCard(unit.Name, accent)).ToArray();
                foreach (var card in cards) team.Children.Add(card.View);
                if (cards.Length == 0) team.Children.Add(Label("目前沒有角色資料。", 13, Muted));
            }
            for (int i = 0; i < units.Length; ++i) cards[i].Update(units[i]);
        }
    }

    private sealed class UnitCard
    {
        private readonly Gauge hp = new("生命", Rust);
        private readonly Gauge mp = new("內力", Green);
        private readonly Gauge rage = new("怒氣", ColorBrush(0x8C, 0x66, 0x28));
        private readonly TextBlock current = Label("行動中", 12, Green, true);
        private readonly TextBlock state = Label("", 13, Muted);
        private readonly TextBlock cooldown = Label("", 13, Muted);
        private LiveUnit? previous;
        internal string Name { get; }
        internal Border View { get; }

        internal UnitCard(string name, Brush accent)
        {
            Name = name;
            var caption = Row(Label(name, 15, Ink, true), current);
            current.Margin = new Thickness(8, 0, 0, 0);
            var gauges = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(0, 5, 0, 4) };
            foreach (var view in new[] { hp.View, mp.View, rage.View }) gauges.Children.Add(view);
            var detail = new Expander { Header = "武學冷卻", Content = cooldown, FontSize = 13, Foreground = Ink, Margin = new Thickness(0, 4, 0, 0) };
            View = new Border
            {
                Child = Stack(caption, gauges, state, detail),
                Background = Paper,
                BorderBrush = accent,
                BorderThickness = new Thickness(2, 0, 0, 0),
                CornerRadius = new CornerRadius(4),
                Margin = new Thickness(0, 4, 0, 2),
                Padding = new Thickness(9, 7, 6, 8)
            };
        }

        internal void Update(LiveUnit unit)
        {
            if (unit == previous) return;
            previous = unit;
            current.Visibility = unit.Current ? Visibility.Visible : Visibility.Collapsed;
            hp.Update(unit.Hp, unit.MaxHp);
            mp.Update(unit.Mp, unit.MaxMp);
            rage.Update(unit.Balls, 100);
            string action = string.IsNullOrWhiteSpace(unit.Action) ? "—" : unit.Action;
            string status = string.IsNullOrWhiteSpace(unit.Status) ? "—" : unit.Status;
            state.Text = $"行動條 {action}　·　狀態 {status}";
            cooldown.Text = string.IsNullOrWhiteSpace(unit.Cooldowns) ? "沒有冷卻資料。" : unit.Cooldowns.Replace("、", "\n");
        }
    }

    private sealed class Gauge
    {
        private readonly string name;
        private readonly TextBlock text = Label("", 12, Ink);
        private readonly ProgressBar bar;
        internal StackPanel View { get; }

        internal Gauge(string name, Brush accent)
        {
            this.name = name;
            bar = Named(new ProgressBar
            {
                Height = 3, Maximum = 1, Foreground = accent, Background = Rule, BorderThickness = new Thickness(0),
                Margin = new Thickness(0, 2, 12, 0), Focusable = false
            }, name);
            View = Stack(text, bar);
        }

        internal void Update(int value, int maximum)
        {
            text.Text = $"{name} {value}/{maximum}";
            bar.Value = maximum > 0 ? Math.Clamp((double)value / maximum, 0, 1) : 0;
        }
    }

    private static Brush ColorBrush(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }

    private static T Named<T>(T element, string name) where T : DependencyObject
    {
        AutomationProperties.SetName(element, name);
        return element;
    }

    private static TextBlock Label(string text, double size = 14, Brush? color = null, bool bold = false) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = color ?? Ink,
        TextWrapping = TextWrapping.Wrap,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal
    };

    private static StackPanel Stack(params UIElement[] children)
    {
        var stack = new StackPanel();
        foreach (var child in children) stack.Children.Add(child);
        return stack;
    }

    private static WrapPanel Row(params UIElement[] children)
    {
        var row = new WrapPanel();
        foreach (var child in children) row.Children.Add(child);
        return row;
    }

    private static Border Card(UIElement child) => new()
    {
        Child = child,
        Background = Brushes.White,
        BorderBrush = Rule,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(16, 12, 16, 12),
        Margin = new Thickness(0, 0, 0, 10)
    };

    private static Grid Columns(UIElement first, UIElement second, double gap = 10)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(second, 2);
        grid.Children.Add(first);
        grid.Children.Add(second);
        return grid;
    }
}
