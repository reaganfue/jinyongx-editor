using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;

namespace JinYongX;

internal sealed partial class Workshop
{
    private readonly Dictionary<string, string[]> argumentOptions = [];
    private readonly Dictionary<(string Kind, string Code), string> examples = [];

    private void LoadArgumentOptions(XElement[] rows)
    {
        examples.Clear();
        foreach (var node in rows.SelectMany(row => row.Elements()).Where(e => e.Name == "trigger" || e.Name == "require"))
        {
            var key = (node.Name.LocalName, node.Attr("name"));
            if (!examples.ContainsKey(key) || examples[key] == "") examples[key] = node.Attr("argvs");
        }

        var catalog = new Catalog(scriptsDir, null);
        argumentOptions["powerup_skill"] = argumentOptions["skill"] = catalog.Skills["sk"].Keys.Order().ToArray();
        argumentOptions["powerup_internalskill"] = argumentOptions["internalskill"] = catalog.Skills["i"].Keys.Order().ToArray();
        argumentOptions["specialskill"] = catalog.Skills["sp"].Keys.Order().ToArray();
        argumentOptions["attribute"] = catalog.Attributes.Order().ToArray();
        argumentOptions["talent"] = argumentOptions["eq_talent"] = catalog.Talents.Keys.Order().ToArray();
        var triggers = catalog.Items.Values.Concat(catalog.Skills.Values.SelectMany(t => t.Values))
            .SelectMany(row => row.Elements("trigger")).ToLookup(t => t.Attr("name"), t => t.Attr("argvs"));
        void Collect(string code, IEnumerable<string> names, char separator = ',') =>
            argumentOptions[code] = triggers[code].Select(a => a.Split(separator)[0]).Concat(names)
                .Where(a => a.Length != 0).Distinct().Order().ToArray();
        Collect("AddBuff", table?.BuffNames ?? [], '.');
        Collect("powerup_aoyi", table?.AoyiNames ?? []);
        Collect("powerup_uniqueskill", catalog.Skills.Values.SelectMany(t => t.Values)
            .SelectMany(row => row.Elements("unique")).Select(node => node.Attr("name")));
    }

    // 原文框是設計稿的單一輸入來源。載入、切換和預覽都不主動改寫舊值。
    private FrameworkElement ArgumentEditor(TextBox raw, string id, string code, bool condition = false)
    {
        var guide = EffectGuide.For(code, condition, table?.Definition != WorkshopDefinition.Items);
        var panel = new StackPanel();
        var fields = new WrapPanel();
        panel.Children.Add(fields);
        string sample = examples.GetValueOrDefault((condition ? "require" : "trigger", code), "");
        string example = sample != "" ? $"本表範例　{sample}" : guide.Example != "" ? $"格式示例　{guide.Example}" : "";
        if (example != "" || guide.Note != "")
            panel.Children.Add(Caption(string.Join("　", new[] { example, guide.Note }.Where(t => t != ""))));
        var advanced = new Expander { Header = "原始參數", Content = raw, Margin = new Thickness(0, 2, 0, 4) };
        panel.Children.Add(advanced);
        bool editing = false;
        void Draw()
        {
            fields.Children.Clear();
            var parts = guide.Split(code, raw.Text);
            if (parts == null)
            {
                advanced.IsExpanded = true;
                advanced.Header = "原始參數（格式未確認，保留完整內容）";
                return;
            }
            advanced.Header = "原始參數";
            for (int i = 0; i < parts.Length; i++)
            {
                int index = i;
                string label = guide.Labels[i];
                string name = id + " " + label;
                var group = new StackPanel { Margin = new Thickness(0, 2, 10, 6) };
                group.Children.Add(Caption(label));
                void Change(string value)
                {
                    parts[index] = value;
                    editing = true;
                    try { raw.Text = guide.Join(code, parts); }
                    finally { editing = false; }
                }
                if (i == 0 && argumentOptions.TryGetValue(code, out var choices) && choices.Length > 0)
                {
                    // 繁中顯示可以重名，選取與儲存都使用原文鍵。
                    string current = parts[i];
                    var options = current.Length == 0 || choices.Contains(current) ? choices : [current, .. choices];
                    var picker = Named(new ComboBox { Width = 195, ItemsSource = options, SelectedItem = current,
                        ItemTemplate = (DataTemplate)FindResource("ArgumentName"), MaxDropDownHeight = 300 }, name);
                    picker.SelectionChanged += (_, _) => { if (picker.SelectedItem is string value) Change(value); };
                    group.Children.Add(picker);
                }
                else
                {
                    var input = Named(new TextBox { Text = parts[i], MinWidth = parts.Length == 1 ? 175 : 120,
                        MaxWidth = 255, ToolTip = label }, name);
                    input.TextChanged += (_, _) =>
                    {
                        if (code != "rolekey" && input.Text.Contains(guide.Separator))
                        {
                            input.Text = parts[index];
                            message.Text = "每欄只填一項，完整格式可在「原始參數」編輯。";
                            return;
                        }
                        Change(input.Text);
                    };
                    group.Children.Add(input);
                }
                fields.Children.Add(group);
            }
        }
        raw.TextChanged += (_, _) => { if (!editing) Draw(); };
        Draw();
        return panel;
    }

    private static FrameworkElement RatioEditor(TextBox raw, string label, string original)
    {
        const NumberStyles format = NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign;
        var culture = CultureInfo.InvariantCulture;
        var group = new StackPanel();
        var percent = Named(new TextBox(), label + "（%）");
        var hint = Caption("");
        var advanced = new Expander { Header = "原始係數", Content = raw };
        bool changing = false;
        void Read()
        {
            string? display = EffectGuide.Percent(raw.Text);
            if (!changing)
            {
                changing = true;
                percent.Text = display ?? "";
                changing = false;
            }
            hint.Text = display != null ? $"目前係數 {raw.Text}　·　10 級基準" : "請輸入半形數字，可含小數點。";
            if (display == null && !changing) advanced.IsExpanded = true;
        }
        Read();
        raw.TextChanged += (_, _) => Read();
        percent.TextChanged += (_, _) =>
        {
            if (changing) return;
            changing = true;
            try
            {
                if (!decimal.TryParse(percent.Text, format, culture, out var value))
                    raw.Text = percent.Text;
                else if (decimal.TryParse(original, format, culture, out var old) && value / 100m == old)
                    raw.Text = original;
                else raw.Text = (value / 100m).ToString("0.############################", culture);
            }
            finally { changing = false; }
        };
        group.Children.Add(percent);
        group.Children.Add(hint);
        group.Children.Add(advanced);
        return group;
    }
}
