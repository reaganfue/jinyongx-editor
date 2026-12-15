using System.Windows;
using System.Windows.Controls;

namespace JinYongX;

internal sealed partial class Workshop
{
    // Quantity modes and the exclusive !item threshold follow the community editor.
    private static readonly string[] QuantityScopes =
        ["背包", "角色裝備", "儲物箱", "裝備與背包", "背包與儲物箱", "裝備與儲物箱", "裝備、背包與儲物箱"];
    private static readonly string[] CommonTriggers =
        ["attribute", "att_atk", "att_def", "att_atk_pct", "att_def_pct", "att_gedang", "att_poge",
        "att_baoji", "att_anticriticalp", "powerup_skill", "powerup_internalskill", "powerup_special",
        "powerup_jianfa", "powerup_daofa", "powerup_quanzhang", "powerup_qimen", "base_pozhao", "base_chaizhao",
        "anti_debuff", "anti_special_def", "AddHp", "AddMp", "RecoverHp", "RecoverMp", "AddBuff", "AddMaxHp",
        "AddMaxMp", "getitem", "SwitchGameScene", "NLS", "NLS2", "animation", "祛毒", "Balls"];
    private static readonly string[] CommonRequirements =
        ["level", "talent", "item", "!item", "female", "male", "gengu", "wuxing", "shenfa", "dingli", "bili",
        "fuyuan", "wuxue", "jianfa", "daofa", "quanzhang", "qimen", "neigong"];
    private List<WorkshopEffect> originals = [];
    private List<WorkshopEffect> effects = [];
    private TextBlock? effectSummary;
    private readonly WrapPanel itemNumbers = new() { Margin = new Thickness(0, 2, 0, 8) };
    private readonly TextBlock numberHint = Caption("此道具沒有可直接編輯的數字效果。可到「效果與條件」新增效果或編輯原始參數。");

    private void UpdateNumberHint()
    {
        bool hasFields = itemNumbers.Children.OfType<WrapPanel>().Any(group => group.Children.Count > 0);
        if (hasFields) itemNumbers.Children.Remove(numberHint);
        else if (!itemNumbers.Children.Contains(numberHint)) itemNumbers.Children.Add(numberHint);
    }

    // 只拆分已知格式。所有變更經由同一列的原始參數框，讓預覽、設計稿和寫回共用驗證。
    private void AddNumberFields(WrapPanel group, int index, WorkshopEffect effect, Action<string> update)
    {
        var guide = EffectGuide.For(effect.Name, effect.Kind == "require");
        char separator = guide.Separator;
        string[] parts = effect.Args.Split(separator);
        string[] before = originals.Find(e => e.SourceIndex == effect.SourceIndex && e.Name == effect.Name)
            ?.Args.Split(separator) ?? parts.ToArray();
        string title = EffectTitle(effect.Name);
        if (effect.Kind == "require") title = "需求 · " + title;
        void Add(int part, string label)
        {
            string initial = before.ElementAtOrDefault(part) ?? "";
            var panel = new StackPanel { Width = 174, Margin = new Thickness(1, 2, 10, 6) };
            var caption = Caption(label);
            var input = Named(new TextBox { Text = parts[part], ToolTip = $"{label}　原值 {initial}\n效果與條件第 {index + 1} 列　{effect.Name}" },
                $"道具數值 {index + 1} {label}");
            void Describe()
            {
                bool changed = input.Text != initial;
                caption.Text = changed ? $"{label}　原值 {initial}" : label;
                caption.Foreground = Brush(changed ? "#915318" : "#46645B");
            }
            Describe();
            input.TextChanged += (_, _) =>
            {
                if (input.Text.Contains(separator))
                {
                    input.Text = parts[part];
                    message.Text = $"「{label}」只填一個整數。完整參數請到「效果與條件」編輯。";
                    return;
                }
                message.Text = "";
                parts[part] = input.Text;
                Describe();
                update(effect.Name == "AddBuff" && parts.Length == 4 ? guide.Join(effect.Name, parts) : string.Join(separator, parts));
            };
            panel.Children.Add(caption);
            panel.Children.Add(input);
            group.Children.Add(panel);
        }

        switch (effect.Kind, effect.Name, parts.Length)
        {
            case ("trigger", "attack" or "defence" or "解毒", 2):
                Add(0, title);
                Add(1, guide.Labels[1]);
                break;
            case ("trigger", "mingzhong" or "sp", 2) when parts[1] == "":
                Add(0, guide.Labels[0]);
                break;
            case ("trigger", "attribute" or "powerup_uniqueskill" or "powerup_skill" or "powerup_internalskill" or "skill" or "internalskill", 2):
                Add(1, $"{GameXml.Traditional(parts[0])} · {guide.Labels[1]}");
                break;
            case ("trigger", "powerup_aoyi", 3):
            case ("trigger", "AddBuff", 3 or 4):
                for (int n = 1; n < parts.Length; n++)
                    Add(n, $"{GameXml.Traditional(parts[0])} · {guide.Labels[n]}");
                break;
            case ("trigger", "AddHp" or "AddMp" or "RecoverHp" or "RecoverMp" or "AddMaxHp" or "AddMaxMp" or
                "critical" or "criticalp" or "anti_debuff" or "xi" or "Balls" or "att_atk" or "att_def" or
                "AddMaxBili" or "AddMaxDaofa" or "AddMaxDingli" or "AddMaxFuyuan" or "AddMaxGengu" or "AddMaxJianfa" or
                "AddMaxQimen" or "AddMaxQuanzhang" or "AddMaxShenfa" or "AddMaxWuxing" or "powerup_qimen" or "powerup_xianshu" or
                "powerup_daofa" or "powerup_jianfa" or "powerup_quanzhang", 1):
            case ("require", "level" or "bili" or "gengu" or "wuxing" or "shenfa" or "dingli" or "fuyuan" or
                "quanzhang" or "jianfa" or "daofa" or "qimen" or "wuxue" or "neigong", 1):
                Add(0, guide.Labels[0].Contains('%') ? guide.Labels[0] : title);
                break;
        }
    }

    internal static string EffectTitle(string name) => name switch
    {
        "attack" => "攻擊", "defence" => "防禦", "critical" => "暴擊傷害", "criticalp" => "暴擊機率",
        "xi" => "攻擊吸血", "sp" => "戰鬥集氣速度", "15" => "原表數字效果（待查）", "attribute" => "屬性",
        "mingzhong" => "命中", "talent" => "天賦", "skill" => "傳授外功", "internalskill" => "傳授內功",
        "specialskill" => "特殊技能", "powerup_skill" => "外功加成", "powerup_internalskill" => "指定內功攻防加成",
        "powerup_aoyi" => "奧義加成", "powerup_qimen" => "奇門加成", "powerup_xianshu" => "仙術加成",
        "AddHp" => "回復生命", "AddMp" => "回復內力", "AddMaxHp" => "生命上限", "AddMaxMp" => "內力上限",
        "AddMaxBili" => "臂力上限", "AddMaxDaofa" => "刀法上限", "AddMaxDingli" => "定力上限",
        "AddMaxFuyuan" => "福緣上限", "AddMaxGengu" => "根骨上限", "AddMaxJianfa" => "劍法上限",
        "AddMaxQimen" => "奇門上限", "AddMaxQuanzhang" => "拳掌上限", "AddMaxShenfa" => "身法上限",
        "AddMaxWuxing" => "悟性上限",
        "powerup_daofa" => "刀法加成", "powerup_jianfa" => "劍法加成", "powerup_quanzhang" => "拳掌加成",
        "anti_debuff" => "負面狀態抗性", "eq_talent" => "裝備天賦", "powerup_uniqueskill" => "絕技加成",
        "AddBuff" => "附加狀態", "animation" => "動畫", "rolekey" => "指定角色", "story" => "劇情",
        "item" => "持有至少", "!item" => "持有少於", "female" => "女性條件", "male" => "男性條件",
        "att_atk" => "攻擊", "att_def" => "防禦", "att_atk_pct" => "攻擊百分比", "att_def_pct" => "防禦百分比",
        "att_gedang" => "格擋", "att_poge" => "破格", "att_baoji" => "暴擊", "att_anticriticalp" => "抗暴擊",
        "powerup_special" => "武學威力", "base_pozhao" => "破招", "base_chaizhao" => "拆招",
        "anti_special_def" => "特殊效果抗性", "RecoverHp" => "按比例回復生命", "RecoverMp" => "按比例回復內力",
        "getitem" => "獲得道具", "SwitchGameScene" => "使用後觸發劇情", "NLS" => "學習武學", "NLS2" => "學習秘籍",
        "祛毒" or "解毒" => "解毒", "Balls" => "怒氣", "level" => "等級", "wuxue" => "武學", "neigong" => "內功",
        _ => Rules.Fields.GetValueOrDefault(name, name)
    };

    internal static string EffectDisplay(string code)
    {
        var title = EffectTitle(code);
        return code == "解毒" ? code : title == code ? $"自訂代碼（{code}）" : $"{title}（{code}）";
    }

    internal static string EffectSummary(WorkshopEffect effect, string? itemName)
    {
        if (effect.Kind == "require" && effect.Name is "item" or "!item")
        {
            if (!ItemDesign.TryQuantity(effect.Args, out string target, out int count, out int scope))
                return $"數量條件參數不完整（{effect.Args}）";
            string limit = effect.Name == "item" ? $"至少 {count} 件" : $"最多 {count - 1} 件";
            string foreign = itemName != null && target != itemName ? "（指向其他物品）" : "";
            return $"條件 · 「{GameXml.Traditional(target)}」{limit}（{QuantityScopes[scope]}）{foreign}";
        }
        string label = effect.Name == "" ? "待填名稱" : EffectTitle(effect.Name);
        var guide = EffectGuide.For(effect.Name, effect.Kind == "require");
        string args = effect.Args.Length == 0 ? "" : $"　{guide.Describe(effect.Name, effect.Args)}";
        string level = string.IsNullOrEmpty(effect.Level) ? "" : $" · 等級 {effect.Level}";
        return $"{(effect.Kind == "require" ? "條件" : "效果")} · {label}{args}{level}";
    }

    private void LoadEffects(WorkshopDraft? design)
    {
        originals = key == null || table == null ? [] : table.Effects(key);
        effects = design?.Effects?.Select(effect => effect.Level != null || effect.Kind != "trigger" ? effect :
            effect with { Level = originals.Find(row => row.SourceIndex == effect.SourceIndex)?.Level }).ToList() ??
            originals.Select(effect =>
            design?.Values.TryGetValue($"{effect.SourceIndex}/argvs", out string? args) == true
                ? effect with { Args = args } : effect).ToList();
        PaintEffects();
    }

    private List<WorkshopEffect>? EffectChanges() => effects.SequenceEqual(originals) ? null : effects.ToList();

    private void PaintEffects()
    {
        itemNumbers.Children.Clear();
        effectBody.Children.Clear();
        effectSummary = null;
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
        effectSummary = Caption("");
        effectBody.Children.Add(effectSummary);
        RefreshEffectSummary();
        for (int i = 0; i < effects.Count; i++) effectBody.Children.Add(EffectCard(i));
        UpdateNumberHint();
    }

    private void RefreshEffectSummary()
    {
        if (effectSummary == null) return;
        effectSummary.Text = effects.Count == 0 ? "這件物品尚無效果或條件。" :
            string.Join("\n", effects.Select(effect => EffectSummary(effect, key)));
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

        var inputs = new WrapPanel { Margin = new Thickness(0, 8, 0, 6) };
        var common = condition ? CommonRequirements : CommonTriggers;
        var options = suggested.GetValueOrDefault(effect.Kind, []).Concat(common).Distinct(StringComparer.Ordinal)
            .OrderBy(code => !examples.ContainsKey((effect.Kind, code))).ThenBy(EffectTitle, StringComparer.CurrentCulture).ToArray();
        var names = Named(new ComboBox { ItemsSource = options, SelectedItem = effect.Name,
            ItemTemplate = (DataTemplate)FindResource("EffectName"), Width = 320, MaxDropDownHeight = 360,
            Margin = new Thickness(0, 0, 10, 0) }, title + "名稱");
        inputs.Children.Add(names);
        var customCode = Named(new TextBox { Text = effect.Name, Width = 180 }, title + "自訂代碼");
        inputs.Children.Add(new Expander { Header = "自訂代碼", Content = customCode,
            IsExpanded = effect.Name.Length > 0 && !options.Contains(effect.Name) });
        content.Children.Add(inputs);
        var arguments = new StackPanel();
        content.Children.Add(arguments);
        TextBox raw = null!;
        var quantity = new WrapPanel();
        content.Children.Add(quantity);
        TextBox? level = null;
        if (!condition)
        {
            level = Named(new TextBox { Text = effect.Level ?? "", Width = 58 }, title + "等級（lv）");
            var levelRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            levelRow.Children.Add(Caption("等級（lv，可留空，與加成數值分開）"));
            levelRow.Children.Add(level);
            content.Children.Add(levelRow);
        }
        var help = Caption("");
        content.Children.Add(help);

        var numberGroup = new WrapPanel();
        itemNumbers.Children.Add(numberGroup);
        bool editingNumber = false;
        bool isQuantity = false;
        string name = effect.Name;
        void Update(string args)
        {
            effects[index] = effects[index] with { Name = name, Args = args };
            RefreshEffectSummary();
            if (!editingNumber) RefreshNumbers();
            if (!updating) InvalidatePreview();
        }

        void RefreshNumbers()
        {
            numberGroup.Children.Clear();
            AddNumberFields(numberGroup, index, effects[index], args =>
            {
                editingNumber = true;
                try { raw.Text = args; }
                finally { editingNumber = false; }
            });
            UpdateNumberHint();
        }

        void ShowInputs()
        {
            heading.Text = name.Length == 0 ? title : $"{title}　·　{EffectTitle(name)}";
            string args = effects[index].Args;
            bool quantityCondition = condition && name is "item" or "!item";
            isQuantity = quantityCondition && args.Split(',').Length <= 3;
            quantity.Children.Clear();
            arguments.Children.Clear();
            help.Text = "";
            raw = Named(new TextBox { Text = args, ToolTip = "遊戲原始參數" }, title + "參數");
            raw.TextChanged += (_, _) => { if (!isQuantity) Update(raw.Text); };
            if (!isQuantity)
            {
                if (name.Length == 0) help.Text = "請選擇中文名稱，或展開「自訂代碼」輸入原文。";
                else
                {
                    arguments.Children.Add(ArgumentEditor(raw, title, name, condition));
                    if (!examples.ContainsKey((effect.Kind, name)))
                        help.Text = "目前道具表未見此代碼，請先確認模組是否支援。";
                    else if (!condition && name is not ("skill" or "internalskill" or "specialskill") &&
                        fieldRows.Any(row => row.Id == "type" && row.Value == "4"))
                        help.Text = "這是秘籍。額外效果不保證由武功繼承，分級加成請在武功本身設定。";
                }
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
            void Refresh(bool edit, bool rangeEdited = false)
            {
                if (edit)
                {
                    string[] current = effects[index].Args.Split(',');
                    string suffix = rangeEdited ? $",{range.SelectedIndex}" : current.Length == 3 ? "," + current[2] : "";
                    Update($"{item.Text},{threshold.Text}{suffix}");
                }
                help.Text = "複製時，指向原品的同名條件會改用新品名稱。數量條件在 V19 的遊戲內效果待驗證。";
            }
            item.TextChanged += (_, _) => Refresh(true);
            threshold.TextChanged += (_, _) => Refresh(true);
            range.SelectionChanged += (_, _) => Refresh(true, true);
            Refresh(false);
        }
        if (level != null)
        {
            var input = level;
            input.TextChanged += (_, _) =>
            {
                effects[index] = effects[index] with { Level = input.Text };
                RefreshEffectSummary();
                if (!updating) InvalidatePreview();
            };
        }
        // 切換效果時避免把上一項的數值誤當成新參數，切回仍保留輸入。
        var byCode = new Dictionary<string, string>();
        void SelectName(string next)
        {
            if (name == next) return;
            byCode[name] = effects[index].Args;
            name = next;
            Update(byCode.GetValueOrDefault(name, ""));
            ShowInputs();
        }
        customCode.TextChanged += (_, _) =>
        {
            names.SelectedItem = options.Contains(customCode.Text) ? customCode.Text : null;
            SelectName(customCode.Text);
        };
        names.SelectionChanged += (_, _) =>
        {
            if (names.SelectedItem is string value) customCode.Text = value;
        };
        ShowInputs();
        RefreshNumbers();
        return new Border { Background = Brush("#F5F8F5"), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14, 11, 10, 7), Margin = new Thickness(0, 6, 6, 5), Child = content };
    }
}
