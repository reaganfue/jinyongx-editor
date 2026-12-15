using System.Xml.Linq;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static JinYongX.Rules;
using static JinYongX.Program;

namespace JinYongX;

internal static class EffectGuideChecks
{
    public static void Run(string scripts, string? screenshots)
    {
        var studio = new Workshop(scripts);
        T Field<T>(string name) where T : DependencyObject =>
            Controls<T>(studio).Single(c => AutomationProperties.GetName(c) == name);
        void Press(string text) => Controls<Button>(studio).Single(b => Equals(b.Content, text))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        var codes = new HashSet<(bool Condition, string Code)>();
        int parsed = 0, kept = 0;
        foreach (var def in WorkshopDefinition.All)
        {
            var nodes = GameXml.Load(Path.Combine(scripts, def.File)).Elements(def.Element).Elements()
                .Where(e => e.Name == "trigger" || e.Name == "require");
            foreach (var node in nodes)
            {
                string code = node.Attr("name"), args = node.Attr("argvs");
                bool condition = node.Name == "require";
                codes.Add((condition, code));
                var guide = EffectGuide.For(code, condition, def != WorkshopDefinition.Items);
                if (guide.Split(code, args) is not { } parts || guide.Join(code, parts) != args)
                {
                    Check(guide.Labels.Length == 0 || code is "powerup_skill" or "powerup_internalskill",
                        $"未保留 {code} 的格式 {args}");
                    kept++;
                    continue;
                }
                parsed++;
            }
        }
        studio.results.SelectedItem = "龙象般若功精义";
        studio.effectsTab.IsSelected = true;
        foreach ((string id, bool condition) in new[] { ("效果 1名稱", false), ("條件 2名稱", true) })
            foreach (string code in Field<ComboBox>(id).Items)
                codes.Add((condition, code));
        int guided = 0;
        foreach (var (condition, code) in codes)
        {
            var guide = EffectGuide.For(code, condition);
            Check(!Workshop.EffectDisplay(code).Contains("自訂代碼") && !guide.Note.StartsWith("自訂代碼"),
                $"缺少中文對照 {code}");
            if (guide.Labels.Length > 0) guided++;
            Check(guide.Labels.Length > 0 || guide.Note.Length > 0, $"缺少說明 {code}");
        }
        Check(!studio.HasEdits() && Field<ComboBox>("效果 1 內功名稱").SelectedItem as string == "龙象般若功",
            "秘籍載入時誤改參數");
        Field<TextBox>("條件 2 根骨門檻").Text = "80";
        Check(studio.Draft().Effects![1].Args == "80", "需求未同步");
        Press("新增效果");
        var chooser = Field<ComboBox>("效果 5名稱");
        chooser.SelectedItem = "anti_debuff";
        Field<TextBox>("效果 5 負面狀態抵抗（%）").Text = "35";
        Check(studio.Draft().Effects![4].Args == "35", "抗性誤用等級或比例");
        chooser.SelectedItem = "anti_special_def";
        Field<TextBox>("效果 5參數").Text = "自訂,1#2";
        Check(studio.Draft().Effects![4].Args == "自訂,1#2", "進階參數遺失");
        chooser.SelectedItem = "anti_debuff";
        Check(Field<TextBox>("效果 5 負面狀態抵抗（%）").Text == "35", "切換效果遺失輸入");
        chooser.SelectedItem = "powerup_internalskill";
        Field<ComboBox>("效果 5 目標內功").SelectedItem = "九阳神功";
        Field<TextBox>("效果 5 增益（%）").Text = "20";
        Check(studio.Draft().Effects![4].Args == "九阳神功,20", "內功加成名稱或比例錯誤");
        var items = new WorkshopTable(scripts, WorkshopDefinition.Items);
        using (var data = new MemoryStream(items.Candidate(studio.Draft())))
        {
            var manual = GameXml.Read(data).Root!.Elements("item").Single(e => e.Attr("name") == "龙象般若功精义");
            Check(manual.Elements("trigger").Any(e => e.Attr("name") == "powerup_internalskill" && e.Attr("argvs") == "九阳神功,20")
                && manual.Element("trigger")!.Attr("argvs") == "龙象般若功,10", "原教學效果及增益必須分開");
        }
        Render(studio, screenshots, "Guide");
        Field<TextBox>("效果 5參數").Text = "龙象般若功,30";
        Check(Field<TextBox>("效果 5 增益（%）").Text == "30", "原文未同步");
        chooser.SelectedItem = "attack";
        Field<TextBox>("效果 5 攻擊力").Text = "120";
        Field<TextBox>("效果 5 暴擊率加值（百分點）").Text = "7";
        Check(studio.Draft().Effects![4].Args == "120,7", "攻擊力與暴擊率順序錯誤");
        chooser.SelectedItem = "mingzhong";
        Field<TextBox>("效果 5 命中率加成（%）").Text = "22";
        Check(studio.Draft().Effects![4].Args == "22,", "道具命中參數須保留結尾逗號");
        chooser.SelectedItem = "AddBuff";
        Field<TextBox>("效果 5參數").Text = "防御强化.30.2";
        var chance = Field<TextBox>("效果 5 機率（%，可留空）");
        chance.Text = "75";
        Check(studio.Draft().Effects![4].Args == "防御强化.30.2.75", "四段狀態");
        chance.Clear();
        Check(studio.Draft().Effects![4].Args == "防御强化.30.2", "三段狀態");

        studio = new Workshop(scripts);
        studio.tableSelector.SelectedItem = WorkshopDefinition.Internals;
        studio.results.SelectedItem = "龙象般若功";
        var attack = Field<TextBox>("攻擊增幅（%）");
        Check(!studio.HasEdits() && attack.Text == "65" && Field<TextBox>("防禦增幅（%）").Text == "75"
            && Field<TextBox>("基礎暴擊率增幅（%）").Text == "50", "原始係數換算錯誤");
        attack.Text = "82.5";
        Field<TextBox>("效果 9 · 負面狀態抗性（anti_debuff） · 參數 負面狀態抵抗（%）").Text = "45";
        var inners = new WorkshopTable(scripts, WorkshopDefinition.Internals);
        Check(inners.Preview(studio.Draft()).Any(c => c.After.StartsWith("82.5%")), "預覽須使用百分比");
        using var bytes = new MemoryStream(inners.Candidate(studio.Draft()));
        var changed = GameXml.Read(bytes).Root!.Elements("internal_skill").Single(e => e.Attr("name") == "龙象般若功");
        Check(changed.Attr("attack") == "0.825" && changed.Attr("critical") == "0.5" && changed.Attr("defence") == "0.75"
            && changed.Elements("trigger").Any(e => e.Attr("name") == "anti_debuff" && e.Attr("argvs") == "45"
                && e.Attr("lv") == "20"), "寫回比例或連帶修改錯誤");
        Render(studio, screenshots, "Ratios");
        attack.Text = "80%";
        try { inners.Preview(studio.Draft()); throw new Exception("非法比例未阻擋"); }
        catch (InvalidDataException) { }
        attack.Text = "65";
        studio.bonusTab.IsSelected = true;
        var templates = Field<ComboBox>("武學效果範本");
        templates.SelectedItem = templates.Items.Cast<string>().First(t => t.StartsWith("指定內功攻防加成"));
        Press("加入效果");
        Field<ComboBox>("新增效果 1 目標內功").SelectedItem = "龙象般若功";
        Field<TextBox>("新增效果 1 增益（%）").Text = "25";
        Check(studio.Draft().Bonuses!.Single().Args == "龙象般若功,25", "新增分級效果格式錯誤");
        inners.Preview(studio.Draft());
        Console.WriteLine($"工作室中文對照 {codes.Count} 組，有欄位 {guided} 組，{parsed} 列參數往返，{kept} 列保留原文。秘籍、分級效果與內功增幅通過。");
    }
}
