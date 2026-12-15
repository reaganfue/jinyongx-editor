using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Xml.Linq;

namespace JinYongX;

internal static class SkillRange
{
    // V19 SkillCoverTypeHelper。原表只有 0–5，另三種僅見於組件。
    internal static readonly Dictionary<string, string> Shapes = new()
    {
        ["0"] = "單點", ["1"] = "十字", ["2"] = "米字", ["3"] = "直線", ["4"] = "方形",
        ["5"] = "扇形", ["6"] = "菱形環", ["7"] = "斜十字", ["8"] = "前方三格"
    };

    internal static string ShapeName(string code) => code switch
    {
        "" or "-1" => "遊戲預設",
        _ => Shapes.TryGetValue(code, out var title) ? $"{title}（{code}）" : $"原表代碼 {code}"
    };

    internal static string DefaultShape(string type) => type switch
    {
        "0" or "4" => "0", "1" => "3", "2" => "5", "3" => "1", "5" => "2", _ => ""
    };

    // (0,0) 是落點。方向型以身前一格為起點，朝圖上方延伸。
    internal static bool Hits(string shape, int size, int x, int y)
    {
        int a = Math.Abs(x), b = Math.Abs(y);
        return shape switch
        {
            "0" => a + b == 0,
            "1" => a + b <= size && (x == 0 || y == 0),
            "2" => Math.Max(a, b) <= size && (x == 0 || y == 0 || a == b),
            "3" => x == 0 && y <= 0 && b <= size,
            "4" => Math.Max(a, b) <= size / 2,
            "5" => y <= 0 && b <= size && a <= b,
            "6" => a + b == size,
            "7" => a == b && a < size,
            "8" => y == 0 && a <= 1,
            _ => false
        };
    }
}

internal sealed partial class Workshop
{
    private void BuildRanges()
    {
        rangeBody.Children.Clear();
        rangeScroll.ScrollToHome();
        var groups = fieldRows.Where(r => r.Rule is "range" or "optional-range").GroupBy(r => r.Node).ToList();
        rangeTab.Visibility = groups.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (groups.Count == 0) return;
        var root = XElement.Parse(sourceXml.Text);
        var nodes = root.Elements().ToArray();
        rangeBody.Children.Add(Caption("攻擊距離決定能選多遠的落點，範圍大小決定落點周圍命中哪些格子。天賦與戰鬥狀態可能改變結果。"));
        if (table?.Definition == WorkshopDefinition.Skills)
        {
            rangeBody.Children.Add(Caption("普通招式的距離與大小留空或填 0，依遊戲公式計算。絕技另行設定，距離 0 可用於自身周圍。"));
            if (root.Elements("level").Any())
                rangeBody.Children.Add(Caption("有分級設定時，該級形狀優先。分級距離和大小只有正數才覆蓋普通招式。", true));
        }
        foreach (var group in groups)
        {
            int index = group.Key;
            var node = index < 0 ? root : nodes[index];
            bool basic = node.Name == "skill", level = node.Name == "level";
            string Value(string attr) => fieldRows.FirstOrDefault(r => r.Node == index && r.Attribute == attr)?.Value ?? "";
            string label = basic ? "普通招式" : level ? $"第 {Value("level")} 級" :
                node.Name == "unique" ? $"絕技 · {GameXml.Traditional(Value("name"))}" : "特殊技能";
            var card = new DockPanel();
            var graph = new StackPanel { Width = 122, Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(graph, Dock.Right);
            card.Children.Add(graph);
            var body = new StackPanel();
            card.Children.Add(body);
            rangeBody.Children.Add(new Border { Background = Brush("#F3F8F5"), CornerRadius = new CornerRadius(6),
                Margin = new Thickness(0, 4, 6, 6), Padding = new Thickness(12, 9, 10, 5), Child = card });
            body.Children.Add(Caption(label, true));
            var inputs = new WrapPanel();
            body.Children.Add(inputs);
            var hint = Caption("");
            body.Children.Add(hint);
            var distance = group.Single(r => r.Attribute == "castsize");
            var area = group.Single(r => r.Attribute == "coversize");
            var shape = group.Single(r => r.Attribute == "covertype");
            string fallback = basic ? SkillRange.DefaultShape(root.Attr("type")) : "";
            var choices = SkillRange.Shapes.Keys.ToList();
            if (basic) choices.Insert(0, "");
            if (!choices.Contains(shape.Value)) choices.Add(shape.Value);
            var select = Named(new ComboBox
            {
                ItemsSource = choices.Select(c => new
                {
                    Code = c, Title = c is "" or "-1" && fallback != "" ? $"預設 · {SkillRange.Shapes[fallback]}" :
                        SkillRange.ShapeName(c) + (c is "6" or "7" or "8" ? "　原表未見" : "")
                }).ToArray(), SelectedValuePath = "Code", DisplayMemberPath = "Title", SelectedValue = shape.Value,
                Width = 181
            }, label + " 範圍形狀");
            TextBox Number(FieldRow row, string name) => Named(new TextBox { Width = 106, Text = row.Value,
                ToolTip = row.Rule == "optional-range" ? "留空可移除自訂值" : "請填 0 以上整數" }, label + " " + name);
            var cast = Number(distance, "攻擊距離");
            var size = Number(area, "範圍大小");
            void Add(string caption, Control control)
            {
                var panel = new StackPanel { Margin = new Thickness(0, 0, 12, 5) };
                panel.Children.Add(Caption(caption));
                panel.Children.Add(control);
                inputs.Children.Add(panel);
            }
            Add("攻擊距離（格）", cast);
            Add("範圍形狀", select);
            Add("範圍大小（格）", size);
            string Initial(FieldRow row) => newSkillOnly ? row.Initial : row.Original;
            var reset = Named(MakeButton(newSkillOnly ? "回復草稿值" : basic ? "遊戲預設" : "回復原值"), label + " 重設範圍");
            reset.Padding = new Thickness(9, 5, 9, 5);
            reset.Margin = new Thickness(0, 20, 0, 4);
            reset.Click += (_, _) =>
            {
                bool clear = basic && !newSkillOnly;
                cast.Text = clear ? "" : Initial(distance);
                size.Text = clear ? "" : Initial(area);
                select.SelectedValue = clear ? "" : Initial(shape);
            };
            inputs.Children.Add(reset);
            void Draw()
            {
                string code = shape.Value is "" or "-1" ? fallback : shape.Value;
                bool directional = code is "3" or "5" or "8", fixedArea = code is "0" or "8";
                bool known = int.TryParse(area.Value, out int n) && n >= 0 && (!(basic || level) || n > 0);
                long side = (long)n / 2 * 2 + 1;
                string text = directional ? "只選相鄰方向，距離值不影響選格。 " : "";
                text += code switch
                {
                    "0" => "單點只命中落點，大小不影響結果。",
                    "3" or "5" => "從身前一格向前延伸，示意圖朝上。",
                    "4" when known => $"以落點為中心，覆蓋 {side} × {side} 格。",
                    "4" => "大小 2 或 3 都覆蓋 3 × 3 格。",
                    "6" => "只命中指定距離的外圈。",
                    "7" => "沿對角線延伸，大小 0 時沒有命中格。",
                    "8" => "固定命中身前三格，大小不影響結果。",
                    _ => "以落點為中心，深綠色為命中格。"
                };
                if (group.Any(r => r.Value != Initial(r)))
                    text += $"　原值　距離 {Show(Initial(distance))} · {SkillRange.ShapeName(Initial(shape))} · 大小 {Show(Initial(area))}";
                hint.Text = text;
                graph.Children.Clear();
                if (!SkillRange.Shapes.ContainsKey(code) || !known && !fixedArea)
                {
                    graph.Children.Add(Caption((basic || level) && area.Value is "" or "0" ? "範圍依遊戲計算" : "請核對數值"));
                    return;
                }
                var grid = new UniformGrid { Rows = 9, Columns = 9, Width = 99, Height = 99 };
                for (int y = -4; y <= 4; y++)
                    for (int x = -4; x <= 4; x++)
                    {
                        bool hit = SkillRange.Hits(code, n, x, y);
                        grid.Children.Add(new Border { Margin = new Thickness(0.6), Background = Brush(hit ? "#14715C" : "#DFE9E3"),
                            BorderThickness = new Thickness(x == 0 && y == 0 ? 2 : 0), BorderBrush = Brush("#D99422") });
                    }
                graph.Children.Add(grid);
                graph.Children.Add(Caption("金框落點 · 局部示意"));
            }
            static string Show(string text) => text.Length == 0 ? "自動" : text;
            void Change(FieldRow row, string value)
            {
                row.Value = value;
                Draw();
                if (!updating) InvalidatePreview();
            }
            cast.TextChanged += (_, _) => Change(distance, cast.Text);
            size.TextChanged += (_, _) => Change(area, size.Text);
            select.SelectionChanged += (_, _) => { if (select.SelectedValue is string value) Change(shape, value); };
            Draw();
        }
    }
}
