using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace JinYongX;

internal sealed partial class Workshop
{
    private List<ItemSkill> originalSkills = [];
    private List<ItemSkill> itemSkills = [];
    private string[] formulas = [];
    private string[] externalNames = [];
    private string[] specialNames = [];

    private void LoadAttachedSkills(WorkshopDraft? design)
    {
        originalSkills = key != null && table?.Definition == WorkshopDefinition.Items ? table!.ItemSkills(key) : [];
        itemSkills = (design?.Skills ?? originalSkills).ToList();
        DrawAttachedSkills();
    }

    private void DrawAttachedSkills()
    {
        attached.Children.Clear();
        if (key == null || table?.Definition != WorkshopDefinition.Items) return;
        var actions = new WrapPanel { Margin = new Thickness(0, 3, 0, 10) };
        attached.Children.Add(actions);
        attached.Children.Add(Caption("這些技能附在物品定義上。選擇原文名稱後，外功可設定等級與已有的周目公式。"));
        foreach (bool special in new[] { false, true })
        {
            var add = MakeButton(special ? "附加特殊技能" : "附加外功");
            add.Click += (_, _) =>
            {
                itemSkills.Add(new(-1, special, "", special ? "" : "1", special ? "" : "10", ""));
                InvalidatePreview();
                DrawAttachedSkills();
            };
            actions.Children.Add(add);
        }
        for (int index = 0; index < itemSkills.Count; index++) DisplaySkill(index);
    }

    private void DisplaySkill(int index)
    {
        var skill = itemSkills[index];
        string title = (skill.Special ? "特殊技能 " : "外功 ") + (index + 1);
        var row = new StackPanel();
        var top = new DockPanel();
        var remove = Named(MakeButton("移除"), title + "移除");
        remove.Click += (_, _) =>
        {
            itemSkills.RemoveAt(index);
            InvalidatePreview();
            DrawAttachedSkills();
        };
        DockPanel.SetDock(remove, Dock.Right);
        top.Children.Add(remove);
        top.Children.Add(Caption(title, true));
        row.Children.Add(top);
        var options = skill.Special ? specialNames : externalNames;
        var select = Named(new ComboBox { ItemsSource = options, IsEditable = true, Text = skill.Name,
            Margin = new Thickness(0, 6, 8, 8), MaxDropDownHeight = 230 }, title + "名稱");
        row.Children.Add(select);
        var level = Named(new TextBox { Text = skill.Level, Width = 75 }, title + "等級");
        var maximum = Named(new TextBox { Text = skill.MaxLevel, Width = 75 }, title + "上限");
        var formula = Named(new ComboBox { ItemsSource = formulas, SelectedItem = skill.Formula, Width = 190 }, title + "公式");
        if (!skill.Special)
        {
            var properties = new WrapPanel();
            foreach (var part in new FrameworkElement[] { Caption("等級"), level, Caption("上限"), maximum,
                Caption("周目公式"), formula })
            {
                part.Margin = new Thickness(0, 0, 10, 5);
                properties.Children.Add(part);
            }
            row.Children.Add(properties);
            row.Children.Add(Caption("公式留空使用固定等級。特殊規則仍需在遊戲內核對。"));
        }
        string name = skill.Name;
        void Sync()
        {
            itemSkills[index] = skill with { Name = name, Level = level.Text, MaxLevel = maximum.Text,
                Formula = formula.SelectedItem as string ?? "" };
            InvalidatePreview();
        }
        select.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, args) =>
        {
            if (args.OriginalSource is TextBox box && box.Text != name) { name = box.Text; Sync(); }
        }));
        select.SelectionChanged += (_, _) => { if (select.SelectedItem is string selected) { name = selected; Sync(); } };
        level.TextChanged += (_, _) => Sync();
        maximum.TextChanged += (_, _) => Sync();
        formula.SelectionChanged += (_, _) => Sync();
        attached.Children.Add(new Border { Background = Brush("#F5F8F5"), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14, 10, 8, 8), Margin = new Thickness(0, 6, 6, 5), Child = row });
    }
}
