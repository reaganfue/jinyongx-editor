using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static JinYongX.Program;
using static JinYongX.Rules;

namespace JinYongX;

internal static class LivePageChecks
{
    internal static void Run(string gameRoot, string? screenshots)
    {
        if (screenshots != null) Directory.CreateDirectory(screenshots);
        using var unconfigured = new LiveBattlePage(null);
        Check(!FindButton(unconfigured, "安裝橋接").IsEnabled && !FindButton(unconfigured, "一次補滿生命與內力").IsEnabled,
            "沒有遊戲根目錄時，安裝與單次戰鬥操作應停用。");

        var fixture = Directory.CreateTempSubdirectory("JinYongX-LivePage-");
        try { CheckWindow(gameRoot, fixture.FullName, screenshots); }
        finally { fixture.Delete(recursive: true); }
        Console.WriteLine("即時戰鬥 WPF　預設關閉、敵我分組、數值與冷卻更新、倍率輸入、全關及斷線通過");
    }

    private static void CheckWindow(string gameRoot, string folder, string? screenshots)
    {
        string module = Path.Combine(folder, "gamedata", "modcache", "SSWS");
        string saves = Directory.CreateDirectory(Path.Combine(module, "saves")).FullName;
        string slot = Path.Combine(saves, "save0");
        const string original = "<gamesave name=\"save\"><Roles key=\"田青文\" name=\"田青文\" level=\"1\" /></gamesave>";
        File.WriteAllText(slot, original);
        File.WriteAllText(module + ".xml", "<root><mod key=\"SSWS\" version=\"19\" /></root>");
        File.WriteAllText(Path.Combine(module, "moddata.xml"), "<globalsave />");
        var store = new HeroLimitStore(folder);
        Directory.CreateDirectory(Path.GetDirectoryName(store.Source)!);
        File.Copy(new HeroLimitStore(gameRoot).Source, store.Source);
        var scripts = Directory.CreateDirectory(Path.Combine(module, "Scripts"));
        foreach (string file in Directory.EnumerateFiles(Path.Combine(gameRoot, "gamedata", "modcache", "SSWS", "Scripts"), "*.xml"))
            File.Copy(file, Path.Combine(scripts.FullName, Path.GetFileName(file)));
        store.SetLive(store.State, true);
        var window = new MainWindow(folder);
        try
        {
            SelectPage(window, "13　即時戰鬥");
            var page = Controls<LiveBattlePage>(window).Single();
            var settings = Controls<CheckBox>(page).ToArray();
            Check(settings.Length == 7 && settings.All(control => control.IsChecked == false), "所有持續效果應預設關閉。");
            Check(!FindButton(page, "一次清除冷卻").IsEnabled && FindButton(page, "移除橋接").IsEnabled,
                "未連線時應能檢查及管理橋接，單次操作須等到進入戰鬥。");

            var ally = new LiveUnit(1, "田青文", 625, 1000, 240, 600, 80, "正常", "南山刀法 2、五虎斷門刀 0", true, "100");
            var support = new LiveUnit(1, "阿福", 1500, 1000, 0, 600, 0, "中毒", "吐納 3", false, "36.5");
            var enemy = new LiveUnit(2, "田青文", 490, 700, 163, 200, 19, "虛弱", "羅漢拳 1", false, "-12");
            var battle = new LiveSnapshot(true, "戰鬥已連線", 0, 100, [ally, support, enemy]);
            page.Render(battle);
            var allies = Named<StackPanel>(page, "我方戰況");
            var enemies = Named<StackPanel>(page, "敵方戰況");
            Check(HasText(page, "我方　2 人") && HasText(page, "敵方　1 人"), "沒有主角的戰鬥也要列出全部我方角色。");
            Check(HasText(allies, "生命 625/1000") && HasText(enemies, "生命 490/700") &&
                HasText(allies, "生命 1500/1000") && HasText(allies, "內力 240/600") && HasText(allies, "怒氣 80/100"),
                "同名角色須依陣營呈現獨立資料，並保留超額生命的原值。");
            Check(HasText(allies, "行動條 100　·　狀態 正常") && HasText(enemies, "行動條 -12　·　狀態 虛弱") &&
                Controls<TextBlock>(allies).Count(label => label.Text == "行動中" && label.Visibility == Visibility.Visible) == 1,
                "須標示目前行動中的角色，並呈現敵我各自的行動條與狀態。");
            var detail = Controls<Expander>(allies).First();
            detail.IsExpanded = true;
            Check(HasText(detail, "南山刀法 2\n五虎斷門刀 0"), "武學冷卻應逐項呈現。");
            page.Render(battle with { Units = [ally with { Hp = 550, Cooldowns = "南山刀法 1" }, support, enemy] });
            Check(ReferenceEquals(detail, Controls<Expander>(allies).First()) && detail.IsExpanded &&
                HasText(detail, "南山刀法 1") && HasText(allies, "生命 550/1000"), "刷新時應保留已展開的冷卻細節並更新數值。");
            Check(FindButton(page, "一次補滿生命與內力").IsEnabled && FindButton(page, "一次清除冷卻").IsEnabled,
                "戰鬥連線後應可使用單次操作。");
            Render(window, screenshots, "LiveBattle-Monitor");

            var multiplier = Named<TextBox>(page, "傷害倍率");
            var damage = settings.Single(control => Equals(control.Content, "傷害倍率"));
            multiplier.Text = "0.99";
            damage.IsChecked = true;
            Check(damage.IsChecked == false && Named<TextBlock>(page, "即時操作結果").Text.Contains("1 至 100", StringComparison.Ordinal),
                "倍率低於下限時須拒絕啟用並保留輸入。");
            multiplier.Text = "2.50";
            damage.IsChecked = true;
            settings.Single(control => Equals(control.Content, "鎖血")).IsChecked = true;
            SelectPage(window, "06　比較進度");
            SelectPage(window, "13　即時戰鬥");
            Check(ReferenceEquals(page, Controls<LiveBattlePage>(window).Single()) && damage.IsChecked == true,
                "在相同遊戲安裝切換頁面時應保存持續設定。");
            page.Render(battle with { AppliedFlags = 1, DamagePercent = 250 });
            Check(Named<TextBlock>(page, "遊戲回報設定").Text == "遊戲回報　鎖血　·　傷害 ×2.5", "須對照遊戲回報設定，而非把勾選視為生效。");
            FindButton(page, "全關").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            page.Render(battle);
            Check(settings.All(control => control.IsChecked == false) &&
                Named<TextBlock>(page, "遊戲回報設定").Text == "遊戲回報　持續效果全關　·　傷害 ×1", "全關應同時取消各效果及傷害倍率。");

            page.Render(new LiveSnapshot(false, "戰鬥已結束", 0, 100, [ally, enemy]));
            Check(Named<TextBlock>(page, "戰鬥連線狀態").Text == "戰鬥已結束" && !FindButton(page, "一次清除冷卻").IsEnabled &&
                !HasText(allies, "田青文") && !HasText(enemies, "田青文"), "斷線後須清空上一場名單並停用單次操作。");
            Check(File.ReadAllText(slot) == original && !window.Write.IsEnabled, "即時設定不可寫入存檔或建立草稿。");
            Render(window, screenshots, "LiveBattle-Standby");
        }
        finally { window.Close(); }
    }

    private static bool HasText(DependencyObject root, string text) => Controls<TextBlock>(root).Any(label => label.Text == text);

    private static Button FindButton(DependencyObject root, string label) => Controls<Button>(root).Single(control => Equals(control.Content, label));

    private static void SelectPage(MainWindow window, string label) =>
        FindButton(window, label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static T Named<T>(DependencyObject root, string name) where T : DependencyObject =>
        Controls<T>(root).Single(control => AutomationProperties.GetName(control) == name);
}
