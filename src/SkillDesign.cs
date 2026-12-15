using System.Globalization;
using System.IO;
using System.Xml.Linq;
using static JinYongX.WorkshopDefinition;

namespace JinYongX;

internal sealed record SkillBonus(string Level, string Name, string Args);

internal sealed partial class WorkshopTable
{
    private static bool ValidSkillKey(string name) => !string.IsNullOrWhiteSpace(name) && name == name.Trim() &&
        !name.Any(char.IsControl) && name.IndexOfAny(['#', ',', '|', '.', ':', ';']) < 0;

    private void CheckSkillName(string name)
    {
        if (!ValidSkillKey(name)) throw new InvalidDataException("武學名稱不可含有分隔符號 # , | . : ;。");
        string display = GameXml.Traditional(name);
        foreach (var def in All.Where(t => t.SkillKind != null))
        {
            var root = GameXml.Load(Path.Combine(ScriptsDir, def.File));
            if (root.Name != "root" || !root.Elements(def.Element).Any())
                throw new InvalidDataException($"無法核對 {def.File} 內的名稱。");
            if (root.Elements(def.Element).Any(e => GameXml.Traditional(e.Attr("name")).Equals(display, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException($"「{name}」與{def.Title}現有名稱相同，請另取新名。");
        }
    }

    private static bool Whole(string text) => int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _);
    private static bool Positive(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > 0;

    private void RequireSkill(WorkshopDefinition def, string name)
    {
        var root = GameXml.Load(Path.Combine(ScriptsDir, def.File));
        if (root.Elements(def.Element).Count(e => e.Attr("name") == name) != 1)
            throw new InvalidDataException($"找不到唯一的{def.Title}「{name}」。請先儲存武功定義，並核對原文名稱。");
    }

    private void CheckTeachingChanges(XElement source, XElement update)
    {
        var old = source.Elements("trigger").Select(e => (e.Attr("name"), e.Attr("argvs"))).ToList();
        foreach (var e in update.Elements("trigger"))
        {
            string name = e.Attr("name"), args = e.Attr("argvs");
            if (old.Remove((name, args))) continue;
            if (name == "specialskill") RequireSkill(Specials, args);
            if (name is not ("skill" or "internalskill" or "powerup_skill" or "powerup_internalskill")) continue;
            var fields = args.Split(',');
            if (fields.Length != 2 || (name is "skill" or "internalskill" && !Positive(fields[1])))
                throw new InvalidDataException("請使用武學原文名稱及正整數學習等級。");
            RequireSkill(name is "skill" or "powerup_skill" ? Skills : Internals, fields[0]);
        }
    }

    public WorkshopDraft Manual(WorkshopDefinition skill, string name)
    {
        if (Definition != Items || skill.SkillKind == null) throw new InvalidDataException("請從武學選擇要製作的秘籍。");
        RequireSkill(skill, name);
        string action = skill == Skills ? "skill" : skill == Internals ? "internalskill" : "specialskill";
        bool special = skill == Specials;
        var template = document.Root!.Elements("item").FirstOrDefault(e =>
            e.Attr("type") == (special ? "6" : "4") && e.Elements().Count() == 1 &&
            e.Element("trigger")?.Attr("name") == action && e.Attribute("desc") != null &&
            e.Attr("talent") == "" && (special || e.Element("trigger")!.Attr("argvs").EndsWith(",10", StringComparison.Ordinal)))
            ?? throw new InvalidDataException("本表找不到單一教學效果的秘籍範本。");
        string key = name + (special ? "圖譜" : "秘籍");
        for (int n = 2; rows.ContainsKey(key); n++) key = name + (special ? "圖譜" : "秘籍") + n;
        return new(1, Items.File, SourceSha256, template.Attr("name"), key,
            new() { ["desc"] = $"研習《{name}》", ["drop"] = "false" },
            [new(0, "trigger", action, special ? name : name + ",10")]);
    }

    public SkillBonus[] BonusTemplates() => document.Root!.Elements(Definition.Element).Elements("trigger")
        .Select(e => new SkillBonus(e.Attr("lv"), e.Attr("name"), e.Attr("argvs")))
        .Where(b => Positive(b.Level) && b.Name is "attribute" or "attack" or "defence" or "critical" or "anti_debuff" or
            "xi" or "mingzhong" or "powerup_skill" or "powerup_internalskill" or "powerup_jianfa" or "powerup_quanzhang" or
            "powerup_daofa" or "powerup_qimen" or "sp" or "talent" or "eq_talent")
        .DistinctBy(b => b.Name == "attribute" ? b.Name + b.Args.Split(',')[0] : b.Name)
        .OrderBy(b => b.Name).ToArray();

    private void ValidateBonus(SkillBonus b)
    {
        if (!Positive(b.Level) || string.IsNullOrWhiteSpace(b.Args) || b.Args.Any(char.IsControl))
            throw new InvalidDataException("武學效果需要正整數觸發等級及有效參數。");
        var p = b.Args.Split(',');
        bool ok = b.Name switch
        {
            "attribute" or "powerup_skill" or "powerup_internalskill" => p.Length == 2 && ValidSkillKey(p[0]) && Whole(p[1]),
            "attack" or "defence" => p.Length == 2 && p.All(Whole),
            "sp" => decimal.TryParse(b.Args, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out _),
            "talent" or "eq_talent" => ValidSkillKey(b.Args),
            "critical" or "anti_debuff" or "xi" or "mingzhong" or "powerup_jianfa" or "powerup_quanzhang" or
                "powerup_daofa" or "powerup_qimen" => Whole(b.Args),
            _ => true
        };
        if (!ok) throw new InvalidDataException($"請核對「{Workshop.EffectDisplay(b.Name)}」的參數格式，使用範本中的原文名稱及半形數字。");
        if (b.Name is "powerup_skill" or "powerup_internalskill") RequireSkill(b.Name == "powerup_skill" ? Skills : Internals, p[0]);
    }

    private void ValidateSkill(XElement source, XElement update, WorkshopDraft draft, List<WorkshopChange> changes)
    {
        var original = source.Elements().ToArray();
        var children = update.Elements().ToArray();
        foreach (var i in draft.RemovedTriggers ?? [])
        {
            if ((uint)i >= children.Length || children[i].Name != "trigger" || children[i].Parent == null ||
                !XNode.DeepEquals(original[i], children[i]))
                throw new InvalidDataException("移除的效果列無效、重複或同時被修改。");
            changes.Add(new($"移除效果 {i + 1}", $"{children[i].Attr("lv")} 級 {Workshop.EffectDisplay(children[i].Attr("name"))} {children[i].Attr("argvs")}", "（移除）"));
            children[i].Remove();
        }
        foreach (var (node, i) in children.Select((e, i) => (e, i)))
            if (node.Name == "trigger" && node.Parent != null && !XNode.DeepEquals(original[i], node))
                ValidateBonus(new(node.Attr("lv"), node.Attr("name"), node.Attr("argvs")));
        if (draft.Bonuses is { Count: > 0 } bonuses)
        {
            var options = BonusTemplates().Select(b => b.Name).ToHashSet();
            foreach (var b in bonuses)
            {
                if (b == null || !options.Contains(b.Name)) throw new InvalidDataException("此表不支援新增這項武學效果。");
                ValidateBonus(b);
                System.Xml.XmlConvert.VerifyXmlChars(b.Args);
                var node = new XElement("trigger", new XAttribute("lv", b.Level), new XAttribute("name", b.Name), new XAttribute("argvs", b.Args));
                if (update.Elements("trigger").LastOrDefault() is { } last) last.AddAfterSelf(node);
                else update.Add(node);
                changes.Add(new($"新增 {b.Level} 級效果", "（新增）", $"{Workshop.EffectDisplay(b.Name)}　{b.Args}"));
            }
        }
        foreach (var (node, old) in update.DescendantsAndSelf().Where(e => e == update || e.Name == "unique")
            .Zip(source.DescendantsAndSelf().Where(e => e == source || e.Name == "unique")))
        {
            string buff = node.Attr("buff");
            if (buff == old.Attr("buff") || buff.Length == 0) continue;
            foreach (var part in buff.Split('#'))
            {
                var fields = part.Split('.');
                if (fields.Length > 4 || !ValidSkillKey(fields[0]) || !fields.Skip(1).All(Whole))
                    throw new InvalidDataException("請核對附加效果的名稱及數值，格式如 定身.1.2.100。多項以 # 分隔。");
            }
        }
    }
}
