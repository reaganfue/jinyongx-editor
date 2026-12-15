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
    internal Dictionary<string, string> QuantityHints { get; } = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not string key) return "";
        if (Equals(parameter, "Quantity")) return QuantityHints.GetValueOrDefault(key, "");
        if (!Equals(parameter, "Effect")) return GameXml.Traditional(key);
        return Workshop.EffectDisplay(key);
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

internal sealed partial class Workshop
{
    private sealed record Entry(string Key, string Category, string Search, bool Quantity);
    private List<Entry> entries = [];
    private Dictionary<string, string[]> suggested = [];
    private StackPanel? communityTemplateControls;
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
        var hints = ((WorkshopNameConverter)Resources["DisplayName"]).QuantityHints;
        hints.Clear();
        entries = rows.Select(row =>
        {
            string name = row.Attr("name");
            if (item && row.Elements().Any(Quantity))
            {
                var limits = ItemDesign.Read(row).Where(e => e.Kind == "require" && e.Name is "item" or "!item");
                hints[name] = string.Join("\n", limits.Select(e => EffectSummary(e, name)
                    .Replace($"條件 · 「{GameXml.Traditional(name)}」", "")));
            }
            var term = string.Join(" ", name, row.Attr("desc"), row.Attr("talent"), row.Attr("info"));
            return new Entry(name, item ? Catalog.Category(row) : "", term + " " + GameXml.Traditional(term),
                row.Elements().Any(Quantity));
        }).OrderBy(e => e.Key, StringComparer.CurrentCulture).ToList();
        suggested.Clear();
        LoadArgumentOptions(rows);
        if (item)
        {
            formulas = rows.SelectMany(item => item.Elements("skills").Elements("skill"))
                .Select(node => node.Attr("levelformula")).Prepend("").Distinct().ToArray();
            externalNames = argumentOptions["skill"];
            specialNames = argumentOptions["specialskill"];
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
            if (communityTemplateControls != null)
                communityTemplateControls.Visibility = item ? Visibility.Visible : Visibility.Collapsed;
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

    private void AddCommunityTemplates(StackPanel panel)
    {
        var controls = new StackPanel
        {
            Visibility = table?.Definition == WorkshopDefinition.Items ? Visibility.Visible : Visibility.Collapsed
        };
        communityTemplateControls = controls;
        panel.Children.Add(controls);
        controls.Children.Add(Caption("從社群範本建立新品", true));
        var actions = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        var choices = Named(new ComboBox
        {
            ItemsSource = WorkshopTable.CommunityTemplates, DisplayMemberPath = nameof(CommunityItemTemplate.Title),
            SelectedIndex = 0, MinWidth = 130
        }, "社群物品範本");
        var description = Caption(WorkshopTable.CommunityTemplates[0].Hint);
        choices.SelectionChanged += (_, _) =>
            description.Text = (choices.SelectedItem as CommunityItemTemplate)?.Hint ?? "";
        var create = MakeButton("帶入新品草稿");
        create.Click += (_, _) => Perform(() =>
        {
            if (table?.Definition != WorkshopDefinition.Items || choices.SelectedItem is not CommunityItemTemplate template)
                return;
            if (!AllowDiscard()) return;
            var design = table.CreateTemplate(template);
            table.Preview(design);
            UpdateControls(() =>
            {
                search.Clear();
                categoryFilter.SelectedIndex = 0;
                limitOnly.IsChecked = false;
            });
            SetSubject(design.Key);
            var baseline = cleanDraft;
            SetSubject(design.Key, design);
            cleanDraft = baseline;
            RefreshResults();
            results.ScrollIntoView(design.Key);
            newKey.Focus();
            newKey.SelectAll();
            message.Text = $"已帶入「{template.Title}」新品草稿。{template.Hint}";
        });
        actions.Children.Add(choices);
        actions.Children.Add(create);
        controls.Children.Add(actions);
        controls.Children.Add(description);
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
        bool newFromBlank = design?.FromBlank == true;
        string family = newFromBlank ? ItemTypeTitle(fieldRows.First(row => row.Id == "type").Value) :
            string.IsNullOrEmpty(categories) ? table.Definition.Title : categories;
        subject.Text = newFromBlank ? $"新品草稿　·　{family}" : $"{GameXml.Traditional(key)}　·　{family}";
        glyph.Text = family[..1];
        if (newSkillOnly) ShowCreationTitle();
        if (table.Definition == WorkshopDefinition.Items)
        {
            form.Children.Add(Caption("道具數值", true));
            form.Children.Add(itemNumbers);
        }
        bool internalSkill = table.Definition == WorkshopDefinition.Internals;
        if (internalSkill)
        {
            form.Children.Add(Caption("內功增幅", true));
            form.Children.Add(Caption("以 10 級為基準，填 65 代表 65%。攻防增幅隨等級等比例成長，暴擊率增幅到 10 級為止。"));
            form.Children.Add(Caption("基礎暴擊率 20% 配上 50% 增幅，結果為 30%。指定內功加成只另外放大攻防。"));
        }
        else form.Children.Add(Caption("基本資料", true));
        var pair = new UniformGrid { Columns = 2 };
        form.Children.Add(pair);
        bool childSection = false;
        bool advancedSection = false;
        foreach (var row in fieldRows)
        {
            if (row.Rule is "range" or "optional-range" || creationMoves != null && row.Node >= 0) continue;
            if (newSkillOnly && design?.RemovedTriggers?.Contains(row.Node) == true) continue;
            bool full = row.Attribute is "desc" or "info" || newSkillOnly && row.Attribute == "buff";
            if (!advancedSection && table.Definition == WorkshopDefinition.Items && row.Id == "buff")
            {
                advancedSection = true;
                form.Children.Add(Caption("進階道具欄位", true));
                form.Children.Add(Caption("留空可省略。使用前請核對參數格式與遊戲效果。"));
                pair = new UniformGrid { Columns = 2 };
                form.Children.Add(pair);
            }
            if (!childSection && row.Id.Contains('/'))
            {
                childSection = true;
                form.Children.Add(Caption("分級與招式效果", true));
                pair = new UniformGrid { Columns = 2 };
                form.Children.Add(pair);
            }
            var block = new StackPanel { Margin = new Thickness(1, 6, 12, 6) };
            bool ratio = internalSkill && row.Id is "attack" or "defence" or "critical";
            string fieldLabel = ratio ? row.Label + "（%）" : row.Label;
            if (newSkillOnly && row.Node >= 0 && fieldRows.Find(f => f.Id == $"{row.Node}/name") is { } move)
                fieldLabel = $"絕技 · {move.Value} · {row.Label.Split(" · ")[^1]}";
            var label = Caption(fieldLabel);
            label.ToolTip = row.Hint;
            block.Children.Add(label);
            void Value(string value)
            {
                row.Value = value;
                bool changed = value != row.Original;
                string previous = row.Rule == "drop" && row.Original is "true" or "false"
                    ? row.Original == "true" ? "開啟" : "關閉" : Short(row.Original);
                label.Text = changed ? $"{fieldLabel}　·　{(ratio ? "原係數" : "原值")} {previous}" : fieldLabel;
                label.Foreground = Brush(changed ? "#915318" : "#46645B");
                label.ToolTip = row.Hint + "\n原值　" + row.Original;
                if (!updating)
                {
                    if (row.Node >= 0 && row.Attribute is "name" or "level") BuildRanges();
                    InvalidatePreview();
                }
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
                var observed = table.ObservedItemTypes();
                var options = table.ItemTypes().Select(code => new
                {
                    Code = code,
                    Title = $"{ItemTypeTitle(code)}　·　{code}{(observed.Contains(code) ? "" : "（來源表未見）")}"
                }).ToArray();
                var combo = Named(new ComboBox { ItemsSource = options, SelectedValuePath = "Code", DisplayMemberPath = "Title",
                    SelectedValue = row.Value }, row.Label);
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedValue is not string code) return;
                    Value(code);
                    if (newFromBlank) subject.Text = $"新品草稿　·　{ItemTypeTitle(code)}";
                };
                block.Children.Add(combo);
            }
            else
            {
                var box = Named(new TextBox { Text = row.Value, ToolTip = row.Hint, TextWrapping = TextWrapping.Wrap,
                    MaxHeight = full ? 126 : 80, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    MinHeight = full && row.Attribute != "buff" ? 65 : 32, AcceptsReturn = full && row.Attribute != "buff" }, row.Label);
                box.TextChanged += (_, _) =>
                {
                    Value(box.Text);
                    if (row.Id == "pic") UpdateArtwork(box.Text);
                };
                if (newSkillOnly && row.Attribute == "buff") block.Children.Add(MoveEffectsEditor(box, "武功本體"));
                else if (ratio) block.Children.Add(RatioEditor(box, row.Label, row.Original));
                else if (row.Effect != null) block.Children.Add(ArgumentEditor(box, row.Label, row.Effect, row.Condition));
                else
                {
                    block.Children.Add(box);
                    if (row.Id == "buff" || row.Id.EndsWith("/buff", StringComparison.Ordinal))
                        block.Children.Add(Caption(table.Definition != WorkshopDefinition.Items
                            ? "狀態名.強度.回合.機率，多項用 # 分隔。例　定身.1.2.100" : row.Hint));
                }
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

    private static string ItemTypeTitle(string code) => code switch
    {
        "11" => "場景／禮包", "12" => "心得／秘籍", "13" => "武學秘籍（NLS2）", "14" => "暗器",
        _ => Catalog.Category(new XElement("item", new XAttribute("type", code)))
    };

    private static string Short(string value) => value.Length switch
    {
        0 => "（空白）",
        > 20 => value[..20] + "…",
        _ => value
    };
}
