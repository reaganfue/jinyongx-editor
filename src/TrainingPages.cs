using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Xml.Linq;
using static JinYongX.Rules;
using static JinYongX.CharacterEdits;

namespace JinYongX;

public partial class MainWindow
{
    private int fieldIndex, skillKind;
    private string skillName = "", itemQuery = "", talentQuery = "", skillQuery = "";
    private int itemRow = -1, gearRow = -1;
    private bool wornSelected;
    private string itemName = "";

    private void ClearSelectionState()
    {
        ResetBatch();
        skillName = itemQuery = talentQuery = skillQuery = itemName = "";
        itemRow = gearRow = -1;
        wornSelected = false;
    }

    private static ComboBox Mode() => Choices("調整方式", ["設為", "增加", "減少"], 88);

    private static void Watch(TextBlock text, Func<string> read, params Control[] fields)
    {
        void Update()
        {
            try { text.Text = read(); }
            catch (Exception e) when (GameXml.Expected(e)) { text.Text = e.Message; }
        }
        foreach (var field in fields)
        {
            if (field is TextBox input) input.TextChanged += (_, _) => Update();
            if (field is Selector select) select.SelectionChanged += (_, _) => Update();
        }
        Update();
    }

    private void ShowRoles(int? suggestedLevel)
    {
        bool vanilla = IsVanilla;
        var fields = Fields.Keys.ToArray();
        var attributes = new UniformGrid { Columns = 5, Margin = new Thickness(0,6,0,6) };
        for (int i = 0; i < fields.Length; i++)
        {
            int index = i;
            var key = fields[i];
            string value = Person.Attr(key);
            var button = ActionButton($"{Fields[key]}\n{(value.Length > 0 ? value : "未記錄")}", () =>
            {
                fieldIndex = index;
                ShowPage(0);
            }, fieldIndex == i);
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            button.FontSize = 16;
            button.Padding = new Thickness(12,5,12,5);
            button.ToolTip = $"編輯 {Identity(Person)} 的{Fields[key]}（{key}）";
            attributes.Children.Add(button);
        }
        string field = fields[fieldIndex], old = Person.Attr(field);
        var mode = Mode();
        var input = Input("角色目標值", suggestedLevel?.ToString() ?? old, 134);
        var diff = Warning("");
        int NewValue()
        {
            int target = Target(old, input.Text, mode.SelectedIndex, field is "level" or "maxhp" or "maxmp" ? 1 : 0);
            return vanilla ? target : HeroAttributes.Validate(Person, field, target);
        }
        Watch(diff, () => $"{old} → {NewValue()}", input, mode);
        var edit = Row(Label(Fields[field], 16, "#15584D", true), mode, input);
        bool heroField = !vanilla && HeroAttributes.IsHeroField(Person, field);
        if (heroField) edit.Children.Add(ActionButton("填入 900", () =>
        {
            mode.SelectedIndex = 0;
            input.Text = HeroLimitPatch.Maximum.ToString();
        }));
        edit.Children.Add(ActionButton("加入草稿", () => Stage(Attribute(Save, actor, field, NewValue(), applyModLimit: !vanilla)), true));
        edit.Children.Add(diff);
        Card($"{Identity(Person)}　｜　成長模板　{Person.Attr("grow_template")}", attributes, edit,
            vanilla ? Hint("編輯原版進度的基礎值。遊戲讀檔後可能依原版規則調整數值。")
                : heroField ? Row(ActionButton("檢查主角突破", () => ShowPage(8)), HeroStatus())
                : field is "level" or "exp" or "leftpoint" ? Hint("剩餘點數在遊戲內分配到六維。自然升級發放 2 點，直接改等級只寫入等級。")
                : Hint("點選上方數值編輯存檔基值。保留既有高值，遊戲載入後可能依本版設定調整。"));

        if (!vanilla)
        {
            if (Person.Attr("key") == "主角") ShowHeroCombat();
            ShowGrowth();
        }

        string silver = Save.ValueOf("money");
        var moneyMode = Mode();
        var money = Input("銀兩目標值", silver, 145);
        var moneyDiff = Warning("");
        int Total() => Target(silver, money.Text, moneyMode.SelectedIndex);
        Watch(moneyDiff, () => $"{silver} → {Total()}", money, moneyMode);
        var silverLabel = Label("銀兩", 16, "#15584D", true);
        silverLabel.MinWidth = 48;
        var silverButton = ActionButton("調整銀兩", () => Stage(Money(Save, Total())), true);
        silverButton.MinWidth = 105;
        var silverRow = Row(silverLabel, moneyMode, money, silverButton, moneyDiff, Hint("本槽草稿"));
        if (vanilla)
        {
            Card("全隊銀兩", silverRow);
            return;
        }
        const string title = "全隊銀兩與金元寶";
        if (SharedProgress.Yuanbao(Books.Shared) is not { } currency)
        {
            Card(title, silverRow, Hint("金元寶無法辨識。請開啟包含有效共用進度的 SSWS V19 遊戲資料夾。"));
            return;
        }
        var goldMode = Choices("金元寶調整方式", ["設為", "增加", "減少"], 88);
        string balance = currency.Value.ToString();
        var gold = Input("金元寶目標值", balance, 145);
        var goldDiff = Warning("");
        int GoldTarget() => Target(balance, gold.Text, goldMode.SelectedIndex);
        var adjust = ActionButton("調整金元寶", () => WriteYuanbao(currency, GoldTarget()), true);
        Watch(goldDiff, () =>
        {
            adjust.IsEnabled = false;
            int target = GoldTarget();
            adjust.IsEnabled = !draft!.Dirty && target != currency.Value;
            return $"{balance} → {target}";
        }, gold, goldMode);
        Card(title, silverRow, Row(Label("金元寶", 16, "#96651A", true), goldMode, gold, adjust, goldDiff,
            Hint(lab == null ? "全槽共用" : "副本各槽共用")),
            Hint(draft!.Dirty ? "請先寫回或撤銷本槽草稿，再調整金元寶。" :
                "金元寶由所有槽位與周目共用。確認後立即備份並寫回，可從「共用進度」還原。"));
    }

    private string YuanbaoBalance => SharedProgress.Yuanbao(Books.Shared)?.Value.ToString() ?? "未辨識";

    private void WriteYuanbao(SharedProgress.Field expected, int target)
    {
        Check(!draft!.Dirty && store is { WriteBlock: null }, "請先處理本槽草稿並開啟可寫入的進度。");
        Check(target != expected.Value, "金元寶數量沒有變動。");
        string module = Path.GetDirectoryName(Books.Scripts)!;
        if (lab == null) HeroLimitStore.RequireGameClosed(module);
        var shared = new SharedProgress(module);
        Check(shared.Fields.SingleOrDefault(f => f.Skill == null) == expected, "金元寶已變動，請重載後核對餘額。");
        shared.Stage(expected, target.ToString(), 0);
        if (!SharedWindow.Confirm(this, shared, lab != null, "寫回共用進度", shared.Changes)) return;
        if (lab == null) HeroLimitStore.RequireGameClosed(module);
        string? backup = shared.Save();
        string path = store!.Source;
        string result = backup == null ? "磁碟餘額已相同，略過寫入。" : $"備份　{backup}";
        try
        {
            Open(DirectoryMode ? WorkingFolder : path, path, true);
            Check(SharedProgress.Yuanbao(Books.Shared)?.Value == target, "重讀餘額與目標不符。");
            Status($"金元寶　{expected.Value} → {target}。" +
                (lab == null ? "請重啟遊戲核對各槽。" : "只影響隔離副本。") + "\n" + result);
        }
        catch (Exception error) when (GameXml.Expected(error))
        {
            Status($"共用檔已處理，請重載核對，勿重複增減。{error.Message}\n{result}", true);
        }
    }

    private void ShowGrowth()
    {
        int.TryParse(Person.Attr("level"), out int level);
        var threshold = Growth.ExperienceThreshold(level);
        string exp = Person.Attr("exp");
        string progress = threshold is int limit && int.TryParse(exp, out int experience)
            ? $"　｜　距超過門檻還差 {Growth.ExperienceNeeded(limit, experience)}"
            : "";
        var perLevel = Growth.TemplateWuxue(Books, Person);
        var wuxue = perLevel is int factor ? Growth.Wuxue(level, factor) : null;
        var calculator = Stack();
        if (wuxue.HasValue && perLevel is > 0)
        {
            var target = Input("武學常識目標值", wuxue.ToString()!, 113);
            var result = Warning("");
            int RequiredLevel() => Growth.LevelForWuxue(Number(target.Text), perLevel.Value);
            var fill = ActionButton("填入角色等級", () =>
            {
                Check(Growth.TemplateWuxue(Books, Person) == perLevel, "成長模板已變更，請先重載。");
                int desired = RequiredLevel();
                fieldIndex = Array.IndexOf(Fields.Keys.ToArray(), "level");
                ShowPage(0, desired);
                Status("已填入上方的等級。請核對後按「加入草稿」，經驗與點數會維持原值。");
            });
            Watch(result, () =>
            {
                fill.IsEnabled = false;
                int desired = RequiredLevel();
                fill.IsEnabled = desired != level;
                return desired == level ? "與目前等級相同。" : $"等級 {level} → {desired}，填入後仍需按「加入草稿」。";
            }, target);
            calculator.Children.Add(Row(Label("目標武學常識"), target, fill, result));
        }
        Card("升級與武學常識",
            Hint($"角色經驗 {Recorded(exp)}　｜　目前等級的升級門檻 {threshold?.ToString() ?? "無法推算"}{progress}"),
            Hint(wuxue.HasValue
                ? $"武學常識 {wuxue}　＝　100 ＋ 等級 {level} × 模板成長 {perLevel}"
                : "武學常識無法推算。需要有效等級及對應成長模板數值。"),
            calculator, Hint("武學常識由遊戲換算。這裡只能調整角色等級，實際升級仍受模組與場景約束。"));

        ShowHeroAttributes();
    }

    private static string Recorded(string value) => value.Length == 0 ? "未記錄" : value;

    private void ShowSkills()
    {
        var kinds = Catalog.SkillTypes.Keys.ToArray();
        string kind = kinds[skillKind];
        var known = Person.Elements(kind).ToArray();
        var type = Choices("武學類別", Catalog.SkillTypes.Values, 132, skillKind);
        type.SelectionChanged += (_, _) =>
        {
            if (type.SelectedIndex < 0) return;
            skillKind = type.SelectedIndex;
            skillName = skillQuery = "";
            ShowPage(1);
        };
        var list = List("已學武學", 130);
        list.ItemsSource = known.Select(s => $"{s.Attr("name")}　{(kind == "sp" ? "" : $"等級 {s.Attr("level")}　經驗 {s.Attr("exp")}　")}啟用值 {s.Attr("equipped")}").ToArray();
        list.SelectedIndex = Math.Max(0, Array.FindIndex(known, s => s.Attr("name") == skillName));
        list.Loaded += (_, _) => { if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem); };
        var editor = Stack();
        void RefreshSkill()
        {
            editor.Children.Clear();
            if (list.SelectedIndex < 0) { editor.Children.Add(Hint("目前未學此類武學，可從下方圖鑑選擇。")); return; }
            var skill = known[list.SelectedIndex];
            string name = skillName = skill.Attr("name");
            var level = Input("武學等級", skill.Attr("level"), 78);
            var exp = Input("修練經驗", skill.Attr("exp"), 105);
            var status = Choices("武學啟用", kind == "i" ? ["保留啟用值", "改為主修"] : ["保留啟用值","啟用","停用"], 137);
            Change Edit(bool remove = false) => Skill(Save, Books, actor, kind, name,
                kind == "sp" ? 0 : Number(level.Text, 1), kind == "sp" ? 0 : Number(exp.Text),
                remove ? null : status.SelectedIndex switch { 1 => true, 2 => false, _ => null }, remove);
            var preview = Warning("");
            Watch(preview, () => Edit().Summary, level, exp, status);
            var controls = Row();
            if (kind != "sp")
            {
                controls.Children.Add(Label("等級")); controls.Children.Add(level);
                controls.Children.Add(Label("經驗")); controls.Children.Add(exp);
            }
            controls.Children.Add(status);
            controls.Children.Add(ActionButton("加入草稿", () => Stage(Edit()), true));
            controls.Children.Add(ActionButton("遺忘", () => Stage(Edit(true))));
            editor.Children.Add(controls);
            editor.Children.Add(preview);
            if (kind == "sp")
                editor.Children.Add(Hint("特殊技能載入時只確認名稱與啟用值，保留等級和經驗原文。"));
            else
            {
                var limit = Growth.Limit(Books, name, skill.Attr("level"));
                string record = limit.SharedRecord ?? (Books.Shared == null ? "無法取得" : "未記錄");
                editor.Children.Add(Hint($"個人草稿等級 {Recorded(skill.Attr("level"))}　｜　共用紀錄 {record}　｜　共用解鎖 {limit.Unlocked?.ToString() ?? "無法推算"}"));
                if (limit.BeforeSettings is int cap)
                    editor.Children.Add(Hint($"按個人等級與共用解鎖推算的練功上限為 {cap}，遊戲另套用模組的 Lua 上限。"));
                editor.Children.Add(Hint("可至「共用進度」另行調整解鎖。讀檔時等級仍受模組設定約束。啟用值大於 0 代表啟用。"));
            }
        }
        list.SelectionChanged += (_, _) => RefreshSkill();
        RefreshSkill();
        Card($"{Identity(Person)}　｜　已學武學", Row(type, Hint($"共 {known.Length} 門　目前招式　{Person.Attr("currentSkillName")}")), list, editor);

        var search = Input("搜尋武學", skillQuery, 160);
        var results = Choices("可學武學", [], 210);
        var newLevel = Input("初始等級", "1", 65);
        var detail = Hint("");
        void Filter()
        {
            skillQuery = search.Text;
            results.ItemsSource = Books.Skills[kind].Keys.Where(n => !known.Any(s => s.Attr("name") == n)
                && GameXml.Matches(n, search.Text)).ToArray();
            results.SelectedIndex = results.Items.Contains(skillQuery) ? results.Items.IndexOf(skillQuery) : 0;
            if (results.Items.Count == 0) detail.Text = "沒有可選項目，請調整搜尋或確認圖鑑。";
        }
        results.SelectionChanged += (_, _) =>
        {
            if (results.SelectedItem is string n)
            {
                var s = Books.Skills[kind][n];
                detail.Text = $"{n}　{s.Attr("info")}　{s.Attr("desc")}　{string.Join("　", s.Elements("trigger").Take(5).Select(t => $"{t.Attr("lv")} 級 {t.Attr("argvs")}"))}";
            }
        };
        search.TextChanged += (_, _) => Filter();
        Filter();
        var learn = Row(Label("搜尋"),search,results);
        if (kind != "sp") { learn.Children.Add(Label("等級")); learn.Children.Add(newLevel); }
        learn.Children.Add(ActionButton("學習", () =>
        {
            var name = results.SelectedItem as string ?? throw new InvalidOperationException("請選擇武學。");
            var change = Skill(Save, Books, actor, kind, name, kind == "sp" ? 0 : Number(newLevel.Text, 1), 0);
            skillName = name;
            Stage(change);
        }, true));
        Card($"學習{Catalog.SkillTypes[kind]}", learn, detail, Warning("新增時預設未啟用。格數與可用等級須由本版遊戲確認，不改共用上限。"));

        var talentSearch = Input("搜尋天賦", talentQuery, 172);
        var talents = Choices("選擇天賦", [], 216);
        var desc = Hint("");
        var names = Person.Attr("talent").Split('#', StringSplitOptions.RemoveEmptyEntries);
        void FilterTalents()
        {
            talentQuery = talentSearch.Text;
            talents.ItemsSource = Books.Talents.Keys.Where(n => GameXml.Matches(n, talentQuery)).OrderByDescending(names.Contains).ToArray();
            talents.SelectedIndex = 0;
            if (talents.Items.Count == 0) desc.Text = "查無對應的天賦說明。";
        }
        talents.SelectionChanged += (_, _) =>
        {
            if (talents.SelectedItem is string n)
            {
                string text = Books.Talents[n];
                int separator = text.IndexOf('#');
                string description = separator < 0 ? text : text[(separator + 1)..];
                desc.Text = $"{(names.Contains(n) ? "自身已有　" : "")}武學常識成本 {Growth.TalentCost(Books, n)?.ToString() ?? "未知"}　{description}";
            }
        };
        talentSearch.TextChanged += (_, _) => FilterTalents();
        FilterTalents();
        void Adjust(bool add) => Stage(Talent(Save, Books, actor, talents.SelectedItem as string ?? "", add));
        var source = Person.Elements("e").Select(e =>
            $"{e.Attr("n")}　{Books.Items.GetValueOrDefault(e.Attr("n"))?.Attr("talent")} " +
            string.Join("、", e.Elements("t").Where(t => t.Attr("name") == "talent").Select(t => t.Attr("argvs"))));
        var inner = Person.Elements("i").Where(k => int.TryParse(k.Attr("equipped"), out var v) && v > 0)
            .Select(s => $"{s.Attr("name")}　" + string.Join("、", Books.Skills["i"].GetValueOrDefault(s.Attr("name"))
                ?.Elements("trigger").Where(t => t.Attr("name") == "talent").Select(t => $"{t.Attr("lv")} 級 {t.Attr("argvs")}") ?? []));
        int.TryParse(Person.Attr("level"), out int roleLevel);
        var totalWuxue = Growth.TemplateWuxue(Books, Person) is int growth ? Growth.Wuxue(roleLevel, growth) : null;
        var usedWuxue = Growth.OwnTalentCost(Books, Person);
        var remaining = totalWuxue is int total && usedWuxue is int used ? ((long)total - used).ToString() : "無法推算";
        Card("自身天賦", Label(string.Join("、",names)),
            Hint($"武學常識 {totalWuxue?.ToString() ?? "未知"}　｜　自身天賦成本 {usedWuxue?.ToString() ?? "部分成本未知"}　｜　可用 {remaining}（依草稿推算）"),
            Row(talentSearch,talents,ActionButton("加入", () => Adjust(true)),
            ActionButton("移除", () => Adjust(false))), desc,
            Hint("裝備與內功來源候選　" + string.Join("　｜　", source.Concat(inner))),
            Hint("編輯作用於自身天賦。裝備與內功提供的天賦由遊戲判定。"));
    }
}
