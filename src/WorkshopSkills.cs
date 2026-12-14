using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;

namespace JinYongX;

internal sealed partial class Workshop
{
    private List<SkillBonus> bonuses = [];
    private HashSet<int> removed = [];

    private void CreateManual()
    {
        if (table == null || key == null || table.Definition.SkillKind == null) return;
        Rules.Check(!HasEdits() && custom.IsChecked != true, "請先套用武功變更，再以已儲存的武功製作秘籍。");
        var items = GetTable(WorkshopDefinition.Items);
        var design = items.Manual(table.Definition, key);
        items.Preview(design);
        table = items;
        UpdateControls(() => tableSelector.SelectedItem = items.Definition);
        ResetFilters();
        SetSubject(design.Key);
        var baseline = cleanDraft;
        SetSubject(design.Key, design);
        cleanDraft = baseline;
        RefreshResults();
        results.ScrollIntoView(design.Key);
        details.SelectedItem = effectsTab;
        message.Text = "已填入教學效果。請核對書名、學習參數和圖示，再按「直接儲存」或使用隔離套用。";
    }

    private void LoadBonuses(WorkshopDraft? draft)
    {
        bonuses = draft?.Bonuses?.ToList() ?? [];
        removed = draft?.RemovedTriggers?.ToHashSet() ?? [];
        bonusBody.Children.Clear();
        if (key == null || table == null || bonusTab.Visibility != Visibility.Visible) return;
        var templates = table.BonusTemplates();
        var source = XElement.Parse(table.SourceXml(key));
        bonusBody.Children.Add(Caption("範本效果", true));
        bonusBody.Children.Add(Caption("等級和參數可在「編輯參數」調整。取消勾選後，該列不會寫入新定義。"));
        foreach (var (node, i) in source.Elements().Select((e, i) => (e, i)).Where(p => p.e.Name == "trigger"))
        {
            var toggle = new CheckBox
            {
                IsChecked = !removed.Contains(i), Margin = new Thickness(0, 3, 0, 5),
                Content = $"保留第 {i + 1} 列　{node.Attr("lv")} 級　{EffectTitle(node.Attr("name"))}　{GameXml.Traditional(node.Attr("argvs"))}"
            };
            toggle.Checked += (_, _) => { removed.Remove(i); InvalidatePreview(); };
            toggle.Unchecked += (_, _) => { removed.Add(i); InvalidatePreview(); };
            bonusBody.Children.Add(toggle);
        }
        bonusBody.Children.Add(Caption("新增分級效果", true));
        var options = Named(new ComboBox { Width = 270, SelectedIndex = 0, ItemsSource = templates.Select(b =>
            $"{EffectTitle(b.Name)}　{GameXml.Traditional(b.Args)}").ToArray() }, "武學效果範本");
        var add = MakeButton("加入效果");
        var bar = new WrapPanel();
        bar.Children.Add(options);
        bar.Children.Add(add);
        bonusBody.Children.Add(bar);
        bonusBody.Children.Add(Caption("選一個本表效果作為起點，再調整等級和參數。名稱請用遊戲原文。"));
        var panel = new StackPanel();
        bonusBody.Children.Add(panel);
        add.Click += (_, _) =>
        {
            if (options.SelectedIndex < 0) return;
            bonuses.Add(templates[options.SelectedIndex]);
            Draw();
        };
        void Draw()
        {
            panel.Children.Clear();
            InvalidatePreview();
            for (int j = 0; j < bonuses.Count; j++)
            {
                int index = j;
                var b = bonuses[index];
                string id = $"新增效果 {index + 1}";
                var line = new WrapPanel { Margin = new Thickness(0, 4, 0, 6) };
                line.Children.Add(Caption(EffectTitle(b.Name) + "　等級"));
                var level = Named(new TextBox { Width = 70, Text = b.Level, Margin = new Thickness(0, 0, 14, 0) }, id + "等級");
                var args = Named(new TextBox { Width = 225, Text = b.Args }, id + "參數");
                level.TextChanged += (_, _) => { bonuses[index] = bonuses[index] with { Level = level.Text }; InvalidatePreview(); };
                args.TextChanged += (_, _) => { bonuses[index] = bonuses[index] with { Args = args.Text }; InvalidatePreview(); };
                var delete = MakeButton("移除");
                delete.Click += (_, _) => { bonuses.RemoveAt(index); Draw(); };
                line.Children.Add(level);
                line.Children.Add(Caption("參數"));
                line.Children.Add(args);
                line.Children.Add(delete);
                panel.Children.Add(line);
            }
        }
        Draw();
    }
}
