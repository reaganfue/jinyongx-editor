using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml.Linq;

namespace JinYongX;

internal sealed class Adventure : Window
{
    private static readonly Brush Ink = Brush("#16382F");
    private static readonly Brush Green = Brush("#15584D");
    private static readonly Brush Muted = Brush("#51665E");
    private static readonly Brush Paper = Brush("#F8F6F0");
    private static readonly Brush Canvas = Brush("#FFFFFF");
    private static readonly Brush Line = Brush("#DCE5DD");
    private static readonly Brush Amber = Brush("#80520D");
    private static readonly ConditionalWeakTable<Window, SearchPosition> Positions = new();

    private readonly AdventureConditions conditions;
    private readonly Action<string, string, int> prepare;
    private readonly ComboBox category = new() { ItemsSource = new[] { "奧義搭配", "劇情與任務" }, SelectedIndex = 0 };
    private readonly TextBox query = new() { VerticalContentAlignment = VerticalAlignment.Center };
    private readonly ListBox results = new() { DisplayMemberPath = nameof(SearchResult.Label) };
    private readonly TextBlock count = new() { Foreground = Muted };
    private readonly StackPanel detail = new();
    private readonly TextBlock feedback = new() { Foreground = Amber, TextWrapping = TextWrapping.Wrap };
    private readonly ScrollViewer viewport;

    public Adventure(string scriptsDir, XElement save, int roleIndex, Action<string, string, int> prepare,
        string? story = null)
    {
        conditions = new AdventureConditions(scriptsDir, save, roleIndex);
        this.prepare = prepare;
        Title = "奧義與劇情";
        Width = 1000;
        Height = 735;
        MinWidth = 745;
        MinHeight = 525;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Paper;
        Foreground = Ink;
        FontFamily = new FontFamily("Microsoft JhengHei UI");
        FontSize = 14;
        UseLayoutRounding = true;

        var page = new DockPanel { Margin = new Thickness(24, 18, 24, 18) };
        var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        heading.Children.Add(Text(Title, 27, Green, FontWeights.Bold));
        heading.Children.Add(Text($"奧義比對隊員　{AdventureConditions.Traditional(conditions.RoleName)}", 14, Muted));
        DockPanel.SetDock(heading, Dock.Top);
        page.Children.Add(heading);
        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var close = Button("返回編輯器", false);
        close.IsCancel = true;
        close.Click += (_, _) => Close();
        DockPanel.SetDock(close, Dock.Right);
        footer.Children.Add(close);
        footer.Children.Add(Text("加入草稿後，可在主介面檢查差異、撤銷或儲存。", 13, Muted));
        DockPanel.SetDock(footer, Dock.Bottom);
        page.Children.Add(footer);
        DockPanel.SetDock(feedback, Dock.Bottom);
        page.Children.Add(feedback);

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(275) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        var sidebar = new DockPanel();
        AutomationProperties.SetName(category, "查詢種類");
        category.Padding = new Thickness(10, 6, 10, 6);
        category.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(category, Dock.Top);
        sidebar.Children.Add(category);
        var label = new Label { Content = "搜尋名稱、起手、分支或原始條件", Target = query, Padding = new Thickness(0, 3, 0, 5) };
        DockPanel.SetDock(label, Dock.Top);
        sidebar.Children.Add(label);
        query.Padding = new Thickness(8, 2, 8, 2);
        query.MinHeight = 33;
        DockPanel.SetDock(query, Dock.Top);
        sidebar.Children.Add(query);
        count.Margin = new Thickness(0, 8, 0, 6);
        DockPanel.SetDock(count, Dock.Top);
        sidebar.Children.Add(count);
        results.BorderBrush = Line;
        results.Background = Canvas;
        ScrollViewer.SetHorizontalScrollBarVisibility(results, ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(results, "搜尋結果");
        sidebar.Children.Add(results);
        body.Children.Add(sidebar);

        viewport = new ScrollViewer
        {
            Content = detail,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Grid.SetColumn(viewport, 2);
        body.Children.Add(viewport);
        page.Children.Add(body);
        Content = page;
        category.SelectionChanged += (_, _) => Search();
        query.TextChanged += (_, _) => Search();
        results.SelectionChanged += (_, _) => RenderSelection();
        Loaded += (_, _) =>
        {
            if (story != null)
            {
                category.SelectedIndex = 1;
                query.Text = AdventureConditions.Traditional(story);
                results.SelectedItem = (results.ItemsSource as SearchResult[])
                    ?.FirstOrDefault(item => item.Entry.Name == story);
                if (results.SelectedItem == null) feedback.Text = "沒有找到相符的劇情，請重新載入核對資料表。";
            }
            else if (Owner is { } owner && Positions.TryGetValue(owner, out SearchPosition? position))
            {
                category.SelectedIndex = position.Category;
                query.Text = position.Query;
                results.SelectedItem = (results.ItemsSource as SearchResult[])
                    ?.FirstOrDefault(item => item.Entry.Name == position.Name) ?? results.SelectedItem;
            }
            query.Focus();
            query.SelectAll();
        };
        Closing += (_, _) =>
        {
            if (Owner is { } owner)
            {
                var position = Positions.GetValue(owner, _ => new SearchPosition());
                position.Category = category.SelectedIndex;
                position.Query = query.Text;
                position.Name = (results.SelectedItem as SearchResult)?.Entry.Name;
            }
        };
        Search();
    }

    private void Search()
    {
        bool aoyi = category.SelectedIndex == 0;
        var entries = aoyi ? conditions.Aoyis : conditions.Stories;
        string phrase = AdventureConditions.Traditional(query.Text.Trim());
        var selected = (results.SelectedItem as SearchResult)?.Entry;
        var matches = entries.Where(entry => entry.Search.Contains(phrase, StringComparison.OrdinalIgnoreCase))
            .Select(entry => new SearchResult(entry, AdventureConditions.Traditional(entry.Name))).ToArray();
        results.ItemsSource = matches;
        count.Text = $"{matches.Length:N0} 筆";
        results.SelectedItem = matches.FirstOrDefault(item => item.Entry == selected) ?? matches.FirstOrDefault();
        if (results.SelectedItem is null)
        {
            RenderSelection();
        }
    }

    private void RenderSelection()
    {
        detail.Children.Clear();
        feedback.Text = "";
        viewport.ScrollToTop();
        bool aoyi = category.SelectedIndex == 0;
        detail.Children.Add(Text(aoyi
            ? "每條起手路線獨立比對同一人。武學等級、啟用狀態及實際觸發請分開核對。"
            : $"草稿所在　{AdventureConditions.Traditional(conditions.CurrentLocation)}。此處列出可讀腳本，地圖進入條件可能另有限制。對話、戰鬥與領獎仍由玩家在遊戲內完成。",
            13, Muted));
        if (conditions.Warnings.Count > 0)
        {
            var warning = Text(string.Join("\n", conditions.Warnings), 12, Amber);
            warning.Margin = new Thickness(0, 4, 0, 8);
            detail.Children.Add(warning);
        }
        if (results.SelectedItem is not SearchResult selection)
        {
            detail.Children.Add(Text("查無結果。可縮短關鍵字或切換查詢種類。", 15, Muted));
            return;
        }

        var name = Text(selection.Label, 22, Green, FontWeights.Bold);
        name.Margin = new Thickness(0, 12, 0, 3);
        detail.Children.Add(name);
        if (selection.Label != selection.Entry.Name)
        {
            detail.Children.Add(Text($"原始鍵　{selection.Entry.Name}", 12, Muted));
        }
        foreach (var group in selection.Entry.ReadGroups())
        {
            var groupContent = new StackPanel();
            var card = new Border
            {
                Child = groupContent,
                Background = Canvas,
                BorderBrush = Line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Margin = new Thickness(0, 10, 2, 2),
                Padding = new Thickness(14, 11, 14, 12)
            };
            groupContent.Children.Add(Text(AdventureConditions.Traditional(group.Title), 16, Green, FontWeights.Bold));
            var description = Text(AdventureConditions.Traditional(group.Caption), 13, Muted);
            description.Margin = new Thickness(0, 4, 0, 0);
            groupContent.Children.Add(description);
            if (group.Conditions.Count == 0)
            {
                groupContent.Children.Add(Text("可讀腳本未列額外條件。", 13, Muted));
            }
            foreach (var condition in group.Conditions)
            {
                groupContent.Children.Add(ConditionView(condition));
            }
            detail.Children.Add(card);
        }
    }

    private FrameworkElement ConditionView(AdventureCondition condition)
    {
        var (status, color) = condition.Status switch
        {
            AdventureStatus.Met => ("符合表列條件", Green),
            AdventureStatus.Insufficient => ("不足", Amber),
            AdventureStatus.Unknown => ("待確認", Muted),
            _ => ("參考", Muted)
        };
        var row = new StackPanel();
        row.Children.Add(Text($"{status}　{AdventureConditions.Traditional(condition.Label)}", 14, color, FontWeights.SemiBold));
        row.Children.Add(Text(AdventureConditions.Traditional(condition.Detail), 13, Muted));
        if (condition.Preparation is AdventurePreparation operation)
        {
            string preview = AdventureConditions.Traditional(operation.Preview);
            var action = Button($"加入草稿　{preview}", true);
            action.HorizontalAlignment = HorizontalAlignment.Left;
            action.Margin = new Thickness(0, 5, 0, 0);
            action.Click += (_, _) =>
            {
                try
                {
                    prepare(operation.Kind, operation.Name, operation.Value);
                    Close();
                }
                catch (Exception error)
                {
                    feedback.Text = $"無法加入草稿。{error.Message}";
                }
            };
            row.Children.Add(action);
        }
        return new Border
        {
            Child = row,
            BorderBrush = Line,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Margin = new Thickness(0, 8, 0, 0),
            Padding = new Thickness(0, 8, 0, 0)
        };
    }

    private static Button Button(string label, bool primary) => new()
    {
        Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap },
        Padding = new Thickness(10, 6, 10, 6),
        BorderBrush = primary ? Green : Line,
        Background = primary ? Green : Canvas,
        Foreground = primary ? Canvas : Ink,
        FontSize = 13
    };

    private static TextBlock Text(string content, double size, Brush color, FontWeight? weight = null) => new()
    {
        Text = content,
        TextWrapping = TextWrapping.Wrap,
        Foreground = color,
        FontSize = size,
        FontWeight = weight ?? FontWeights.Normal
    };

    private static Brush Brush(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

    private sealed record SearchResult(AdventureEntry Entry, string Label);

    private sealed class SearchPosition
    {
        public int Category { get; set; }
        public string Query { get; set; } = "";
        public string? Name { get; set; }
    }
}
