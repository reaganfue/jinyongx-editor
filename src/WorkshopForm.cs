using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Xml.Linq;

namespace JinYongX;

internal sealed class WorkshopNameConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not string key) return "";
        if (!Equals(parameter, "Effect")) return GameXml.Traditional(key);
        string name = Workshop.EffectTitle(key);
        return name == key ? key : $"{name}    {key}";
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

internal sealed partial class Workshop
{
    private sealed record Entry(string Key, string Category, string Search, bool Quantity);
    private List<Entry> entries = [];
    private Dictionary<string, string[]> suggested = [];
    private CheckBox? drop;
    private TextBox? picture;
    private string priorDrop = "false";

    private static TextBlock Caption(string text, bool heading = false) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, FontSize = heading ? 16 : 13,
        FontWeight = heading ? FontWeights.SemiBold : FontWeights.Normal,
        Foreground = Brush(heading ? "#18594A" : "#506B61"),
        VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 5)
    };

    private static T Named<T>(T input, string title) where T : FrameworkElement
    {
        AutomationProperties.SetName(input, title);
        return input;
    }

    private static bool Quantity(XElement child) =>
        child.Name == "require" && child.Attr("name") is "item" or "!item";

    private void ResetFilters()
    {
        var rows = table?.Entries.ToArray() ?? [];
        bool item = table?.Definition == WorkshopDefinition.Items;
        entries = rows.Select(row =>
        {
            string name = row.Attr("name");
            var term = string.Join(" ", name, row.Attr("desc"), row.Attr("talent"), row.Attr("info"));
            return new Entry(name, item ? Catalog.Category(row) : "", term + " " + GameXml.Traditional(term),
                row.Elements().Any(Quantity));
        }).OrderBy(e => e.Key, StringComparer.CurrentCulture).ToList();
        suggested.Clear();
        if (item)
        {
            formulas = rows.SelectMany(item => item.Elements("skills").Elements("skill"))
                .Select(node => node.Attr("levelformula")).Prepend("").Distinct().ToArray();
            var book = new Catalog(scriptsDir, null);
            externalNames = book.Skills["sk"].Keys.Order().ToArray();
            specialNames = book.Skills["sp"].Keys.Order().ToArray();
            foreach (string kind in new[] { "trigger", "require" })
            {
                var names = rows.SelectMany(row => row.Elements(kind)).Select(node => node.Attr("name"));
                if (kind == "require") names = names.Concat(["item", "!item"]);
                suggested[kind] = names.Where(n => n.Length > 0).Distinct().Order().ToArray();
            }
        }
        UpdateControls(() =>
        {
            search.Clear();
            limitOnly.IsChecked = false;
            fromType.Visibility = categoryFilter.Visibility = limitOnly.Visibility = item ? Visibility.Visible : Visibility.Collapsed;
            categoryFilter.ItemsSource = new[] { "全部類別" }.Concat(entries.Select(e => e.Category).Distinct().Order()).ToArray();
            categoryFilter.SelectedIndex = 0;
        });
    }

    private void StartTemplate()
    {
        if (table?.Definition != WorkshopDefinition.Items) return;
        var kind = categoryFilter.SelectedIndex > 0 ? categoryFilter.SelectedItem as string : null;
        var target = kind switch
        {
            "消耗品" => "小还丹", "兵器" => "木刀", "防具" => "粗布道袍", "飾品" => "银手镯",
            _ => null
        };
        var candidates = entries.Where(e => kind == null || e.Category == kind).ToArray();
        var basis = candidates.FirstOrDefault(e => e.Key == target) ?? candidates.FirstOrDefault(e => e.Key == key)
            ?? candidates.FirstOrDefault() ?? throw new InvalidOperationException("找不到此類別的範本。");
        if (!AllowDiscard()) return;
        UpdateControls(() =>
        {
            limitOnly.IsChecked = false;
            search.Clear();
        });
        SetSubject(basis.Key);
        RefreshResults();
        results.ScrollIntoView(basis.Key);
        custom.IsChecked = true;
        newKey.Focus();
        message.Text = $"已帶入「{GameXml.Traditional(basis.Key)}」的欄位、圖示及效果。請命名並核對保留的條件。";
    }

    private string[] FilteredKeys()
    {
        string term = GameXml.Traditional(search.Text.Trim());
        return entries.Where(e => (categoryFilter.SelectedIndex <= 0 || e.Category == (string?)categoryFilter.SelectedItem)
            && (limitOnly.IsChecked != true || e.Quantity)
            && e.Search.Contains(term, StringComparison.OrdinalIgnoreCase)).Select(e => e.Key).Distinct().ToArray();
    }

    private void SetDropMode(bool copy)
    {
        if (drop == null) return;
        if (copy) priorDrop = drop.IsChecked == true ? "true" : "false";
        drop.IsChecked = !copy && priorDrop == "true";
    }

    private void BuildFields(WorkshopDraft? design)
    {
        form.Children.Clear();
        formScroll.ScrollToHome();
        picture = null;
        drop = null;
        UpdateArtwork(null);
        if (key == null || table == null)
        {
            form.Children.Add(Caption("從範本庫選擇項目，檢視原值並調整參數。"));
            return;
        }
        var categories = entries.FirstOrDefault(e => e.Key == key)?.Category;
        string family = string.IsNullOrEmpty(categories) ? table.Definition.Title : categories;
        subject.Text = $"{GameXml.Traditional(key)}　·　{family}";
        glyph.Text = family[..1];
        form.Children.Add(Caption("基本資料", true));
        var pair = new UniformGrid { Columns = 2 };
        form.Children.Add(pair);
        bool childSection = false;
        foreach (var row in fieldRows)
        {
            bool full = row.Id is "desc" or "info";
            if (!childSection && row.Id.Contains('/'))
            {
                childSection = true;
                form.Children.Add(Caption("分級與招式效果", true));
                pair = new UniformGrid { Columns = 2 };
                form.Children.Add(pair);
            }
            var block = new StackPanel { Margin = new Thickness(1, 6, 12, 6) };
            var label = Caption(row.Label);
            label.ToolTip = row.Hint;
            block.Children.Add(label);
            void Value(string value)
            {
                row.Value = value;
                bool changed = value != row.Original;
                string previous = row.Rule == "drop" && row.Original is "true" or "false"
                    ? row.Original == "true" ? "開啟" : "關閉" : Short(row.Original);
                label.Text = changed ? $"{row.Label}　·　原值 {previous}" : row.Label;
                label.Foreground = Brush(changed ? "#915318" : "#46645B");
                label.ToolTip = row.Hint + "\n原值　" + row.Original;
                if (!updating) InvalidatePreview();
            }
            if (row.Id == "drop")
            {
                priorDrop = row.Original;
                if (design?.NewKey != null && !design.Values.ContainsKey("drop")) row.Value = "false";
                var toggle = Named(new CheckBox { Content = "允許隨機掉落", IsChecked = row.Value == "true",
                    Margin = new Thickness(1, 7, 0, 6) }, row.Label);
                toggle.Checked += (_, _) => Value("true");
                toggle.Unchecked += (_, _) => Value("false");
                drop = toggle;
                block.Children.Add(toggle);
            }
            else if (row.Rule == "type")
            {
                var options = table.Entries.GroupBy(e => e.Attr("type")).Where(g => g.Key != "")
                    .Select(group => new { Code = group.Key, Title = $"{Catalog.Category(group.First())}　·　{group.Key}" }).ToArray();
                var combo = Named(new ComboBox { ItemsSource = options, SelectedValuePath = "Code", DisplayMemberPath = "Title",
                    SelectedValue = row.Value }, row.Label);
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedValue is string code) Value(code);
                };
                block.Children.Add(combo);
            }
            else
            {
                var box = Named(new TextBox { Text = row.Value, ToolTip = row.Hint, TextWrapping = TextWrapping.Wrap,
                    MaxHeight = full ? 126 : 80, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    MinHeight = full ? 65 : 32, AcceptsReturn = full }, row.Label);
                box.TextChanged += (_, _) =>
                {
                    Value(box.Text);
                    if (row.Id == "pic") UpdateArtwork(box.Text);
                };
                block.Children.Add(box);
                if (row.Id == "pic")
                {
                    picture = box;
                    UpdateArtwork(box.Text);
                }
            }
            Value(row.Value);
            if (full)
            {
                form.Children.Add(block);
                pair = new UniformGrid { Columns = 2 };
                form.Children.Add(pair);
            }
            else pair.Children.Add(block);
        }
        form.Children.Add(Caption("改動的欄位會標出原值。按「檢查差異」核對所有變更，儲存設計稿可稍後繼續。"));
    }

    private static string Short(string value) => value.Length switch
    {
        0 => "（空白）",
        > 20 => value[..20] + "…",
        _ => value
    };
}
