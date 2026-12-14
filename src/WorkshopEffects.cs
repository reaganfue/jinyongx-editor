using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace JinYongX;

internal sealed partial class Workshop
{
    // Quantity modes and the exclusive !item threshold follow the community editor.
    private static readonly string[] QuantityScopes =
        ["背包", "角色裝備", "儲物箱", "裝備與背包", "背包與儲物箱", "裝備與儲物箱", "裝備、背包與儲物箱"];
    private List<WorkshopEffect> originals = [];
    private List<WorkshopEffect> effects = [];

    internal static string EffectTitle(string name) => name switch
    {
        "attack" => "攻擊", "defence" => "防禦", "critical" => "暴擊", "attribute" => "屬性",
        "mingzhong" => "命中", "talent" => "天賦", "skill" => "外功", "internalskill" => "內功",
        "specialskill" => "特殊技能", "powerup_skill" => "外功加成", "powerup_internalskill" => "內功加成",
        "powerup_aoyi" => "奧義加成", "powerup_qimen" => "奇門加成", "powerup_xianshu" => "仙術加成",
        "AddHp" => "回復生命", "AddMp" => "回復內力", "AddMaxHp" => "生命上限", "AddMaxMp" => "內力上限",
        "powerup_daofa" => "刀法加成", "powerup_jianfa" => "劍法加成", "powerup_quanzhang" => "拳掌加成",
        "anti_debuff" => "負面狀態抗性", "eq_talent" => "裝備天賦", "powerup_uniqueskill" => "絕技加成",
        "AddBuff" => "附加狀態", "animation" => "動畫", "rolekey" => "指定角色", "story" => "劇情",
        "item" => "持有至少", "!item" => "持有少於", "female" => "女性條件", "male" => "男性條件",
        _ => Rules.Fields.GetValueOrDefault(name, name)
    };

    private void LoadEffects(WorkshopDraft? design)
    {
        originals = key == null || table == null ? [] : table.Effects(key);
        effects = design?.Effects?.ToList() ?? originals.Select(effect =>
            design?.Values.TryGetValue($"{effect.SourceIndex}/argvs", out string? args) == true
                ? effect with { Args = args } : effect).ToList();
        PaintEffects();
    }

    private List<WorkshopEffect>? EffectChanges() => effects.SequenceEqual(originals) ? null : effects.ToList();

    private void PaintEffects()
    {
        effectBody.Children.Clear();
        if (table?.Definition != WorkshopDefinition.Items || key == null) return;
        var actions = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        void Add(string text, string kind, string name, string args)
        {
            var button = MakeButton(text);
            button.Click += (_, _) =>
            {
                effects.Add(new(-1, kind, name, args));
                Reorder(effects.Count - 1);
            };
            actions.Children.Add(button);
        }
        Add("新增效果", "trigger", "", "");
        Add("新增條件", "require", "", "");
        Add("新增數量條件", "require", "!item", key + ",2,0");
        effectBody.Children.Add(actions);
        effectBody.Children.Add(Caption("名稱可選用本表已有的代碼。上下移動可調整順序，刪除只影響這份設計。"));
        if (effects.Count == 0) effectBody.Children.Add(Caption("這件物品尚無效果或條件。"));
        for (int i = 0; i < effects.Count; i++) effectBody.Children.Add(EffectCard(i));
    }

    private void Reorder(int focus)
    {
        InvalidatePreview();
        PaintEffects();
        if (focus >= 0 && focus < effects.Count)
        {
            var card = (FrameworkElement)effectBody.Children[2 + focus];
            card.Loaded += (_, _) => card.BringIntoView();
        }
    }

    private FrameworkElement EffectCard(int index)
    {
        var effect = effects[index];
        bool condition = effect.Kind == "require";
        string title = (condition ? "條件 " : "效果 ") + (index + 1);
        var content = new StackPanel();
        var header = new DockPanel();
        var tools = new StackPanel { Orientation = Orientation.Horizontal };
        void Action(string label, bool enabled, Action click)
        {
            var b = Named(MakeButton(label), title + label);
            b.IsEnabled = enabled;
            b.Padding = new Thickness(9, 3, 9, 3);
            b.Click += (_, _) => click();
            tools.Children.Add(b);
        }
        void Move(int other)
        {
            (effects[other], effects[index]) = (effects[index], effects[other]);
            Reorder(other);
        }
        Action("上移", index > 0, () => Move(index - 1));
        Action("下移", index + 1 < effects.Count, () => Move(index + 1));
        Action("刪除", true, () => { effects.RemoveAt(index); Reorder(index); });
        DockPanel.SetDock(tools, Dock.Right);
        header.Children.Add(tools);
        var heading = Caption(title, true);
        header.Children.Add(heading);
        content.Children.Add(header);

        var inputs = new DockPanel { Margin = new Thickness(0, 8, 0, 6) };
        var names = Named(new ComboBox { ItemsSource = suggested[effect.Kind], IsEditable = true, Text = effect.Name,
            ItemTemplate = (DataTemplate)FindResource("EffectName"), Width = 215,
            Margin = new Thickness(0, 0, 10, 0), IsTextSearchEnabled = false }, title + "名稱");
        inputs.Children.Add(names);
        var raw = Named(new TextBox { Text = effect.Args, ToolTip = "效果或條件參數，請沿用遊戲格式" }, title + "參數");
        inputs.Children.Add(raw);
        content.Children.Add(inputs);
        var quantity = new WrapPanel();
        content.Children.Add(quantity);
        var help = Caption("");
        content.Children.Add(help);

        bool isQuantity = false;
        string name = effect.Name;
        void Update(string args)
        {
            effects[index] = effect with { Name = name, Args = args };
            if (!updating) InvalidatePreview();
        }

        void ShowInputs()
        {
            heading.Text = name.Length == 0 ? title : $"{title}　·　{EffectTitle(name)}";
            isQuantity = condition && name is "item" or "!item";
            quantity.Children.Clear();
            raw.Visibility = isQuantity ? Visibility.Collapsed : Visibility.Visible;
            string args = effects[index].Args;
            if (!isQuantity)
            {
                raw.Text = args;
                help.Text = (condition, name) switch
                {
                    (_, "") => "請選擇或輸入名稱，並填寫對應的參數。",
                    (true, "wuxing" or "bili" or "shenfa" or "gengu" or "fuyuan" or "dingli") => "請填寫所需的屬性數值。",
                    (false, "attack" or "defence" or "解毒") => "兩個整數，以半形逗號分隔，例如 10,1。",
                    (false, "attribute") => "屬性原文名稱與整數，例如 悟性,5。",
                    (false, "AddHp" or "AddMp") => "填寫一個整數，作為回復量。",
                    (false, "skill" or "internalskill" or "powerup_skill" or "powerup_internalskill") => "填寫武學原文名稱與整數，以半形逗號分隔。",
                    (_, "talent") => "填寫一個天賦的原文名稱。",
                    (false, "AddBuff") => "以半形句點分隔狀態名稱與兩個或三個整數。",
                    _ => "沿用原表參數格式。自訂代碼須由遊戲支援。"
                };
                return;
            }
            string[] parts = args.Split(',');
            var item = Named(new TextBox { Text = parts[0], Width = 140 }, title + "物品");
            var threshold = Named(new TextBox { Text = parts.ElementAtOrDefault(1) ?? "", Width = 68 }, title + "門檻");
            int mode = parts.Length <= 2 ? 0 : int.TryParse(parts[2], out int parsed) && parsed is >= 0 and <= 6 ? parsed : -1;
            var range = Named(new ComboBox { ItemsSource = QuantityScopes, SelectedIndex = mode, Width = 166 }, title + "範圍");
            foreach (var control in new FrameworkElement[] { Caption("物品"), item, Caption(name == "item" ? "至少" : "少於"),
                threshold, Caption("統計範圍"), range })
            {
                control.Margin = new Thickness(0, 0, 8, 6);
                quantity.Children.Add(control);
            }
            void Refresh(bool edit)
            {
                if (edit) Update($"{item.Text},{threshold.Text},{range.SelectedIndex}");
                string summary = int.TryParse(threshold.Text, out int count) && count > 0
                    ? name == "item" ? $"至少 {count} 件" : $"最多 {count - 1} 件" : "請輸入正整數門檻";
                help.Text = $"{summary}。複製時指向原品的同名條件會改用新品名稱。社群格式，V19 遊戲內待驗證。";
            }
            item.TextChanged += (_, _) => Refresh(true);
            threshold.TextChanged += (_, _) => Refresh(true);
            range.SelectionChanged += (_, _) => Refresh(true);
            Refresh(false);
        }
        raw.TextChanged += (_, _) => { if (!isQuantity) Update(raw.Text); };
        void SelectName(string next)
        {
            if (name == next) return;
            name = next;
            Update(effects[index].Args);
            ShowInputs();
        }
        names.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, e) =>
        {
            if (e.OriginalSource is TextBox entry) SelectName(entry.Text);
        }));
        names.SelectionChanged += (_, _) => { if (names.SelectedItem is string value) SelectName(value); };
        ShowInputs();
        return new Border { Background = Brush("#F5F8F5"), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14, 11, 10, 7), Margin = new Thickness(0, 6, 6, 5), Child = content };
    }
}
