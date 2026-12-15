using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml.Linq;
using Microsoft.Win32;
using static JinYongX.Rules;

namespace JinYongX;

public partial class MainWindow : Window
{
    private sealed record Slot(string Path, string Title, string? Error);
    private static readonly string[] Pages = ["角色養成", "武學與天賦", "背包與圖鑑", "換裝與詞綴", "時間與江湖", "比較進度", "變更與復原", "好感與道德", "主角突破", "批次修改", "遊戲測試包", "隊友養成", "即時戰鬥"];
    private LiveBattlePage? livePage;
    private string? liveRoot;

    private void ReleaseLivePage()
    {
        livePage?.Dispose();
        livePage = null;
        liveRoot = null;
    }
    internal static readonly string DesktopGame = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "金庸群俠傳X 紳士版");
    private bool switching = true;
    private string? directorySource;
    private bool DirectoryMode => directorySource != null;
    private int page;
    private Slot? selected;
    private SaveStore? store;
    private SaveDraft? draft;
    private Catalog? catalog;
    private ModLab? lab;
    private readonly string baseTitle;
    private int actor;
    private XElement Save => draft!.Root;
    private XElement Person => Role(Save, actor);
    private Catalog Books => catalog!;
    private string WorkingFolder => directorySource ?? Path.GetDirectoryName(store!.Source)!;
    private bool IsVanilla => store?.IsVanilla == true;
    private static Brush Ink(string color) => (SolidColorBrush)new BrushConverter().ConvertFromString(color)!;

    public MainWindow(string? path = null)
    {
        InitializeComponent();
        Closed += (_, _) => ReleaseLivePage();
        ConfirmCombat = text => Confirm("主角戰鬥設定", text);
        baseTitle = Title;
        switching = false;
        ShowPage(0);
        Run(() => Open(path ?? DesktopGame));
    }

    private static TextBlock Label(string text, double size = 15, string color = "#27483F", bool bold = false) =>
        new() { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size, Foreground = Ink(color),
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(0,5,10,5),
            VerticalAlignment = VerticalAlignment.Center };

    private static TextBox Input(string name, string value, double width)
    {
        var field = new TextBox { Text = value, Width = width, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(field, name);
        field.GotKeyboardFocus += (_, _) => field.SelectAll();
        return field;
    }

    private static ComboBox Choices(string name, IEnumerable<string> options, double width, int selectedIndex = 0)
    {
        var combo = new ComboBox { Width = width, ItemsSource = options.ToArray(), SelectedIndex = selectedIndex };
        AutomationProperties.SetName(combo, name);
        return combo;
    }

    private Button ActionButton(string label, Action action, bool primary = false)
    {
        var button = new Button { Content = label, VerticalAlignment = VerticalAlignment.Center };
        if (primary) button.Style = (Style)FindResource("Primary");
        button.Click += (_, _) => Run(action);
        return button;
    }

    private static WrapPanel Row(params UIElement[] children)
    {
        var row = new WrapPanel { Margin = new Thickness(0,2,0,2) };
        foreach (var child in children) row.Children.Add(child);
        return row;
    }

    private static StackPanel Stack(params UIElement[] children)
    {
        var stack = new StackPanel();
        foreach (var child in children) stack.Children.Add(child);
        return stack;
    }

    private void Card(string title, params UIElement[] children)
    {
        var content = Stack(Label(title, 17, "#145548", true));
        foreach (var child in children) content.Children.Add(child);
        Body.Children.Add(new Border { Child = content, Background = Brushes.White, BorderBrush = (Brush)FindResource("Rule"),
            BorderThickness = new Thickness(1), Padding = new Thickness(20,9,20,11), CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0,0,0,12) });
    }

    private static TextBlock Hint(string text) => Label(text, 14, "#536D65");
    private static TextBlock Warning(string text) => Label(text, 14, "#965813");
    private static ListBox List(string name, double height)
    {
        var list = new ListBox { Height = height, Margin = new Thickness(0,6,6,6) };
        AutomationProperties.SetName(list, name);
        return list;
    }

    private void Status(string message, bool error = false)
    {
        Notice.Text = message;
        Notice.Foreground = Ink(error ? "#A13924" : "#365E53");
        Notice.ScrollToHome();
    }

    private void Run(Action action)
    {
        try { action(); }
        catch (Exception ex) when (GameXml.Expected(ex)) { Status(ex.Message, true); }
    }

    private bool Confirm(string title, string message) =>
        MessageBox.Show(this, message, title, MessageBoxButton.YesNo, MessageBoxImage.Question,
            MessageBoxResult.No) == MessageBoxResult.Yes;

    private bool Discardable() => draft?.Dirty != true ||
        Confirm("尚有未寫回的草稿", "繼續會捨棄目前草稿。要繼續嗎？\n若要保存，請先另存獨立副本。");

    private void OnClosing(object? sender, CancelEventArgs e) => e.Cancel = exportingLab || !Discardable();

    private static string SummaryOf(XElement root) =>
        $"{root.ValueOf("maleName")}　{root.ValueOf("currentBigMap")}　{root.ValueOf("date")}　{root.Elements("Roles").Count()} 人";

    private static Slot Describe(string path)
    {
        string mode = SaveStore.IsVanillaSlot(path) ? "原版" : SaveStore.IsModSlot(path) ? "SSWS MOD" : "獨立檔案";
        string name = $"{mode}　{Path.GetFileName(path)}";
        try
        {
            var root = new SaveDraft(new SaveStore(path).Original).Root;
            return new(path, $"{name}　{SummaryOf(root)}　{File.GetLastWriteTime(path):MM/dd HH:mm:ss}", null);
        }
        catch (Exception ex) when (GameXml.Expected(ex)) { return new(path, $"{name}　無法辨識", ex.Message); }
    }

    internal static string[] FindSlots(string input)
    {
        var full = Path.GetFullPath(input);
        if (File.Exists(full)) return [full];
        string[] paths = [Path.Combine(full, "gamedata", "modcache", "SSWS", "saves"), Path.Combine(full, "saves"), full];
        var directory = paths.FirstOrDefault(Directory.Exists)
            ?? throw new DirectoryNotFoundException("找不到 SSWS 存檔，請選擇遊戲資料夾或開啟檔案。");
        var files = EnumerateSlots(directory).ToArray();
        Check(files.Length > 0, "資料夾內沒有 save 加數字的進度，請選擇其他位置或直接開啟單檔。");
        return files;
    }

    private static IEnumerable<string> EnumerateSlots(string directory) =>
        Directory.EnumerateFiles(directory, "save*").Where(p => SaveStore.IsSlotName(Path.GetFileName(p)))
            .OrderBy(p => p.Length).ThenBy(p => p, StringComparer.OrdinalIgnoreCase);

    internal static string[] FindEditableSlots(string input)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(input));
        if (File.Exists(full)) return [full];
        string gameData = Path.GetFileName(full).Equals("gamedata", StringComparison.OrdinalIgnoreCase)
            ? full : Path.Combine(full, "gamedata");
        string[] folders = [Path.Combine(gameData, "modcache", "SSWS", "saves"), Path.Combine(gameData, "saves")];
        string[] existing = folders.Where(Directory.Exists).ToArray();
        if (existing.Length == 0) return FindSlots(full);
        string[] slots = existing.SelectMany(EnumerateSlots).ToArray();
        Check(slots.Length > 0, "資料夾內沒有 save 加數字的原版或 SSWS 進度，請選擇其他位置或直接開啟單檔。");
        return slots;
    }

    private void Open(string input, string? preferred = null, bool keepRole = false)
    {
        var options = FindEditableSlots(input).Select(Describe).ToArray();
        var chosen = options.FirstOrDefault(x => x.Path.Equals(preferred, StringComparison.OrdinalIgnoreCase))
            ?? (preferred == null ? options.FirstOrDefault(x => x.Error == null) ?? options[0] :
                throw new IOException("原槽位已移動，請重新選擇來源。"));
        LoadSlot(chosen, options, keepRole);
        directorySource = Directory.Exists(input) ? Path.GetFullPath(input) : null;
    }

    private void LoadSlot(Slot slot, Slot[]? options = null, bool keepRole = false)
    {
        if (slot.Error != null && store != null) throw new InvalidDataException(slot.Error);
        var data = slot.Error == null ? new SaveStore(slot.Path) : null;
        var session = data == null ? null : new SaveDraft(data.Original);
        int role = 0;
        if (session != null && draft != null &&
            (keepRole || string.Equals(store?.Source, data!.Source, StringComparison.OrdinalIgnoreCase)))
        {
            string key = actor < 0 ? "" : Person.Attr("key");
            var matches = session.Root.Elements("Roles").Select((r,i) => (r,i)).Where(pair => pair.r.Attr("key") == key).ToArray();
            role = key != "" && matches.Length == 1 && Save.Elements("Roles").Count(r => r.Attr("key") == key) == 1
                ? matches[0].i : -1;
        }
        var parent = Directory.GetParent(Path.GetDirectoryName(slot.Path)!)?.FullName ?? "";
        var tables = Path.Combine(parent, "Scripts");
        var books = session == null || data!.IsVanilla ? null : new Catalog(tables, data.WriteBlock == null ? Path.Combine(parent, "moddata.xml") : null);
        var workspace = books == null ? null : ModLab.FromScripts(tables);
        switching = true;
        try
        {
            selected = slot;
            heroFolder = data?.IsVanilla == true ? null : GameFolder(slot.Path);
            store = data;
            draft = session;
            catalog = books;
            if (lab?.Root != workspace?.Root) lastPackage = null;
            lab = workspace;
            Title = baseTitle + (lab == null ? "" : "　｜　隔離副本");
            Write.Content = lab == null ? "備份並寫回" : "備份並寫回副本";
            if (options != null) SlotBox.ItemsSource = options;
            SlotBox.SelectedItem = slot;
            actor = role;
            RoleBox.ItemsSource = session?.Root.Elements("Roles").Select((r, i) => $"{i+1}　{Identity(r)}").ToArray();
            RoleBox.SelectedIndex = session == null ? -1 : actor;
            FileLabel.Text = slot.Path;
            FileLabel.ToolTip = slot.Path;
            ClearSelectionState();
        }
        finally { switching = false; }
        ShowPage(page);
        if (session == null) Status(slot.Error!, true);
        else if (actor < 0) Status("原隊員已離隊或識別碼重複，請重新選擇隊員。", true);
        else if (IsVanilla) Status("原版進度　可編輯角色基本數值與銀兩。" + (data!.WriteBlock ?? "寫回後請在遊戲內重新讀取原版槽位。"));
        else Status((data!.WriteBlock ?? (lab == null ? "SSWS V19　建議先另存副本，遊戲內效果待驗證。" : "隔離副本　寫回只影響此副本內的資料。"))
            + (books!.Issues.Count == 0 ? "" : "　" + string.Join("、", books.Issues)));
    }

    private void SelectSlot(object sender, SelectionChangedEventArgs e)
    {
        if (switching || SlotBox.SelectedItem is not Slot choice || choice == selected) return;
        if (Discardable()) Run(() => LoadSlot(choice));
        switching = true;
        SlotBox.SelectedItem = selected;
        switching = false;
    }

    private void SelectRole(object sender, SelectionChangedEventArgs e)
    {
        if (switching || RoleBox.SelectedIndex < 0) return;
        actor = RoleBox.SelectedIndex;
        ClearSelectionState();
        ShowPage(page);
    }

    private void Reload(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (!Discardable()) return;
        if (selected == null) Open(DesktopGame);
        else Open(directorySource ?? selected.Path, selected.Path);
    });

    private void Browse(object sender, RoutedEventArgs e) => Run(() =>
    {
        var dialog = new OpenFolderDialog { Title = "選擇遊戲、gamedata、SSWS 或 saves 資料夾" };
        if (dialog.ShowDialog(this) == true && Discardable()) Open(dialog.FolderName);
    });

    private void OpenFile(object sender, RoutedEventArgs e) => Run(() =>
    {
        var dialog = new OpenFileDialog { Title = "開啟存檔或獨立副本", Filter = "存檔與副本|save*;*.xml|所有檔案|*.*" };
        if (dialog.ShowDialog(this) == true && Discardable()) Open(dialog.FileName);
    });

    private void ShowPage(int number, int? suggestedLevel = null)
    {
        if (IsVanilla && number is not (0 or 5 or 6)) number = 0;
        page = number;
        Body.Children.Clear();
        Scroller.ScrollToHome();
        RefreshNavigation();
        Review.IsEnabled = ExportButton.IsEnabled = draft != null;
        Write.IsEnabled = draft?.Dirty == true && store?.WriteBlock == null;
        DraftLabel.Text = draft == null ? "尚未開啟進度" : draft.Dirty ? $"草稿　{draft.Changes.Count} 項尚未寫回" : "目前沒有待寫回變更";
        VersionLabel.Text = store == null ? "等待選槽" : IsVanilla ? "原版" : lab != null ? "隔離副本　／　V19"
            : store.WriteBlock == null ? "SSWS　／　V19" : "獨立副本模式";
        string sect = draft?.Root.ValueOf("menpai") is { Length: > 0 } name ? GameXml.Traditional(name) : "未記錄";
        Summary.Text = draft == null || actor < 0 ? "" : $"等級 {Person.Attr("level")}　｜　門派 {sect}　｜　銀兩 {Save.ValueOf("money")}";
        if (Summary.Text.Length > 0 && !IsVanilla) Summary.Text += $"　｜　金元寶 {YuanbaoBalance}";
        Summary.ToolTip = Summary.Text;
        if (livePage != null && (IsVanilla || !string.Equals(liveRoot, heroFolder, StringComparison.OrdinalIgnoreCase)))
            ReleaseLivePage();
        if (page == 12)
        {
            liveRoot = heroFolder;
            Run(() => Body.Children.Add(livePage ??= new LiveBattlePage(liveRoot)));
            return;
        }
        if (page == 8)
        {
            ShowHeroLimit();
            return;
        }
        if (draft != null && actor < 0 && page is not (7 or 11))
        {
            Card("請重新選擇隊員", Hint("原角色已離隊或識別碼不唯一。請依目前的隊伍順序與角色名稱核對。"));
            return;
        }
        if (draft == null)
        {
            Card("選擇一份進度", Label("從上方選擇遊戲資料夾，或直接開啟 save 檔。"),
                Hint("支援原版及紳士武俠無雙版 V19 明文存檔。從遊戲資料夾開啟可在上方切換兩種進度。"));
            return;
        }
        var title = Label(Pages[page], 26, "#103A35", true);
        title.Margin = new Thickness(0);
        Body.Children.Add(new Border
        {
            BorderBrush = (Brush)FindResource("Gold"), BorderThickness = new Thickness(3, 0, 0, 0),
            Margin = new Thickness(0, 3, 0, 12), Padding = new Thickness(10, 1, 0, 2), Child = title
        });
        Run(() =>
        {
            switch (page)
            {
                case 0: ShowRoles(suggestedLevel); break;
                case 1: ShowSkills(); break;
                case 2: ShowItems(); break;
                case 3: ShowGear(); break;
                case 4: ShowTime(); break;
                case 5: ShowCompare(); break;
                case 6: ShowReview(); break;
                case 7: ShowRelations(); break;
                case 9: ShowBatch(); break;
                case 10: ShowSandbox(); break;
                case 11: ShowCompanions(); break;
            }
        });
    }

    private void RefreshNavigation()
    {
        MenuPanel.Children.Clear();
        void AddGroup(string heading, params int[] pages)
        {
            if (MenuPanel.Children.Count != 0)
                MenuPanel.Children.Add(new Border { Height = 1, Background = Ink("#385C53"), Margin = new Thickness(0, 5, 0, 5) });

            MenuPanel.Children.Add(new TextBlock { Text = heading, Style = (Style)FindResource("NavigationHeading") });
            foreach (int index in pages)
            {
                var button = AddEntry($"{index + 1:00}　{Pages[index]}", () => ShowPage(index));
                if (index != page) continue;
                button.Style = (Style)FindResource("SelectedNavigation");
                AutomationProperties.SetItemStatus(button, "目前頁面");
            }
        }

        Button AddEntry(string label, Action action)
        {
            var button = ActionButton(label, action);
            button.Style = (Style)FindResource("Navigation");
            MenuPanel.Children.Add(button);
            return button;
        }

        if (IsVanilla)
        {
            WorkshopButton.IsEnabled = false;
            WorkshopButton.ToolTip = "道具與武學工作室需要 SSWS MOD 資料表。";
            AddGroup("隊伍", 0);
            AddGroup("進度管理", 5, 6);
            return;
        }

        bool hasScripts = draft != null && actor >= 0 && Directory.Exists(Books.Scripts);
        const string scriptsRequired = "請選擇隊員，並開啟含 Scripts 資料表的 SSWS 進度。";
        WorkshopButton.IsEnabled = hasScripts;
        WorkshopButton.ToolTip = hasScripts ? "直接編輯道具、圖示與武學，或另建隔離副本。" : scriptsRequired;

        AddGroup("隊伍與物品", 0, 11, 1, 2, 3);
        AddGroup("江湖與突破", 12, 4, 7, 8);
        var adventure = AddEntry("奧義與劇情條件", OpenAdventure);
        adventure.IsEnabled = hasScripts;
        ToolTipService.SetShowOnDisabled(adventure, true);
        adventure.ToolTip = hasScripts ? "查看目前隊員的奧義與劇情條件。" : scriptsRequired;

        AddGroup("進度管理", 9, 5, 6, 10);
        var shared = AddEntry("共用進度", OpenShared);
        shared.IsEnabled = store is { WriteBlock: null };
        ToolTipService.SetShowOnDisabled(shared, true);
        shared.ToolTip = "開啟 SSWS V19 進度後，可調整金元寶及各槽共用的武學解鎖。";
        if (lab != null)
            AddEntry("返回來源進度", () =>
            {
                if (Discardable()) Open(lab.Source, Path.Combine(lab.Source, "saves", Path.GetFileName(store!.Source)), true);
            });
    }

    private void Stage(Change change)
    {
        draft!.Apply(change);
        ShowPage(page);
        Status($"已更新草稿　{change}");
    }

    private void ReviewChanges(object sender, RoutedEventArgs e) => ShowPage(6);

    private void OpenShared()
    {
        Check(!IsVanilla, "共用進度需要 SSWS V19 進度。");
        Check(!draft!.Dirty, "請先寫回或取消本槽草稿，再開啟共用進度。");
        var window = new SharedWindow(Path.GetDirectoryName(Books.Scripts)!) { Owner = this };
        window.ShowDialog();
        if (!window.Changed) return;
        var path = store!.Source;
        Open(DirectoryMode ? WorkingFolder : path, path);
        Status("已重新讀取共用進度及目前槽位。" + (lab == null ? "請重啟遊戲並核對各槽。" : "只影響隔離副本。"));
    }

    internal Workshop CreateWorkshop()
    {
        var session = store ?? throw new InvalidOperationException("請先選擇進度。");
        Check(!session.IsVanilla, "道具與武學工作室需要 SSWS MOD 資料表。");
        var window = new Workshop(Books.Scripts, draft!.Encode(), actor, Path.GetFileName(session.Source),
            session.WriteBlock == null && !draft.Dirty);
        window.BindDirect(session, Books, GameFolder(session.Source), lab != null, draft.Dirty);
        return window;
    }

    private void OpenWorkshop()
    {
        var window = CreateWorkshop();
        window.Owner = this;
        window.ShowDialog();
        if (window.DirectResult is { } saved) OpenDirect(saved);
        else if (window.Result is { } result) OpenLab(result);
        else if (window.ArtworkChanged && !draft!.Dirty)
        {
            var path = store!.Source;
            Open(DirectoryMode ? WorkingFolder : path, path, true);
            Status("已重載目前模組的圖示資源表。");
        }
    }

    private void LaunchWorkshop(object sender, RoutedEventArgs e) => Run(OpenWorkshop);

    internal void OpenLab(Workshop.LabResult result)
    {
        Check(!draft!.Dirty, "請先處理本槽草稿。");
        var path = Path.Combine(result.Lab.Module, "saves", Path.GetFileName(store!.Source));
        try { Open(result.Lab.Root, path, true); }
        catch (Exception error) when (GameXml.Expected(error))
        {
            throw new IOException($"已更新隔離副本，請重開 {result.Lab.Root}。{error.Message}", error);
        }
        if (result.NewKey != null && actor >= 0)
        {
            if (result.SkillKind is string kind)
            {
                skillKind = Array.IndexOf(Catalog.SkillTypes.Keys.ToArray(), kind);
                Check(skillKind >= 0, "無法判斷新增的武學類別。");
                skillQuery = result.NewKey;
                ShowPage(1);
                Status($"副本已新增「{result.NewKey}」。請核對隊員並按「學習」，再寫回副本。\n定義備份　{result.Backup}");
                return;
            }
            itemQuery = itemName = result.NewKey;
            itemRow = -1;
            category = 0;
            heldOnly = false;
            ShowPage(2);
        }
        Status($"隔離副本已{result.Action}並重讀。"
            + (actor < 0 ? "請重新選擇隊員。" : result.NewKey == null ? "" : "核對新品，加入背包後再寫回副本。") + $"\n定義備份　{result.Backup}");
    }
    private void OpenAdventure() => new Adventure(Books.Scripts, new XElement(Save), actor, Prepare) { Owner = this }.ShowDialog();

    private void Prepare(string kind, string name, int value)
    {
        Check(value > 0, "未確認此項條件的數值。");
        if (kind == "money")
        {
            Check(Number(Key(Save, "money").Attr("v")) < value, "銀兩已足夠。");
            Stage(Money(Save, value));
        }
        else if (kind == "item")
        {
            var rows = Save.Elements("i").ToList();
            if (Catalog.IsGear(Books.Items.GetValueOrDefault(name)))
            {
                long owned = rows.Where(i => i.Attr("n") == name).Sum(i => (long)Number(i.Attr("c"), 1));
                Check(value - owned == 1, "裝備請在背包頁逐件新增。");
                Stage(CharacterEdits.Item(Save, Books, name, -1, 1));
                return;
            }
            Check(rows.Count(r => r.Attr("n") == name) <= 1, "有多筆同名物品，請到背包頁選擇。");
            int row = rows.FindIndex(r => r.Attr("n") == name);
            Check(row < 0 || Number(rows[row].Attr("c")) < value, "物品數量已足夠。");
            Stage(CharacterEdits.Item(Save, Books, name, row, value));
        }
        else
        {
            Check(kind is "sk" or "i", "該項無法自動補足。");
            var existing = Person.Elements(kind).FirstOrDefault(k => k.Attr("name") == name);
            Check(existing == null || Number(existing.Attr("level")) < value, "武學已符合等級。");
            Stage(CharacterEdits.Skill(Save, Books, actor, kind, name, value,
                existing == null ? 0 : Number(existing.Attr("exp"))));
        }
    }
}
