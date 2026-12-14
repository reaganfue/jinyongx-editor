using System.Globalization;
using System.IO;
using System.Text.Json.Serialization;
using System.Xml;
using System.Xml.Linq;

namespace JinYongX;

// 以兩種容器內的 skill 文件順序編號，獨立於道具的 trigger / require 索引。
internal sealed record ItemSkill([property: JsonRequired] int SourceIndex, bool Special, string Name,
    string Level, string MaxLevel, string Formula);

internal static class ItemSkillDesign
{
    private static IEnumerable<XElement> Nodes(XElement item) =>
        item.Elements().Where(e => e.Name == "skills" || e.Name == "special_skills").Elements("skill");

    public static List<ItemSkill> Read(XElement item) => Nodes(item).Select((node, index) =>
        node.Parent!.Name == "special_skills"
            ? new ItemSkill(index, true, node.Attr("name"), "", "", "")
            : new ItemSkill(index, false, node.Attr("name"), node.Attr("level"), node.Attr("maxlevel"),
                node.Attr("levelformula"))).ToList();

    public static void Apply(XElement item, List<ItemSkill> skills, List<WorkshopChange> changes, XElement source,
        Func<string, XDocument?> load)
    {
        var original = Read(item);
        if (original.SequenceEqual(skills)) return;
        var nodes = Nodes(item).ToArray();
        var retained = new HashSet<int>();
        // 每次預覽和產出重查所需的引用表；只刪除或保留原值不依賴其他表。
        var normal = new Lazy<XDocument?>(() => load("skills.xml"));
        var special = new Lazy<XDocument?>(() => load("special_skills.xml"));
        foreach (var skill in skills)
        {
            if (skill is null) throw new InvalidDataException("設計稿含空白的附帶技能列。");
            int index = skill.SourceIndex;
            if (index != -1 && (index < 0 || index >= original.Count || !retained.Add(index) ||
                original[index].Special != skill.Special))
                throw new InvalidDataException("附帶技能的原始列號超出範圍、種類不符或重複。");
            var before = index == -1 ? null : original[index];
            if (skill == before) continue;
            if (string.IsNullOrWhiteSpace(skill.Name) || skill.Level is null || skill.MaxLevel is null || skill.Formula is null)
                throw new InvalidDataException("附帶技能缺少名稱或欄位。");
            string label = skill.Special ? "附帶特殊技能" : "附帶外功";
            var table = skill.Special ? special.Value : normal.Value;
            string element = skill.Special ? "special_skill" : "skill";
            if (table?.Root is not XElement root || root.Name != "root" ||
                root.Elements(element).Count(row => row.Attr("name") == skill.Name) != 1)
                throw new InvalidDataException($"{label}「{skill.Name}」須對應 {element}s.xml 中唯一的原文名稱。");
            Validate(skill, before, source);

            var node = index == -1 ? new XElement("skill") : nodes[index];
            node.SetAttributeValue("name", skill.Name);
            if (!skill.Special)
            {
                if (skill.Level != before?.Level) node.SetAttributeValue("level", Optional(skill.Level));
                if (skill.MaxLevel != before?.MaxLevel) node.SetAttributeValue("maxlevel", Optional(skill.MaxLevel));
                if (skill.Formula != before?.Formula) node.SetAttributeValue("levelformula", Optional(skill.Formula));
            }
            if (index == -1)
            {
                string container = skill.Special ? "special_skills" : "skills";
                var parent = item.Element(container);
                if (parent == null)
                {
                    parent = new XElement(container);
                    if (!skill.Special && item.Element("special_skills") is XElement next) next.AddBeforeSelf(parent);
                    else item.Add(parent);
                }
                parent.Add(node);
            }
            changes.Add(new(label, before == null ? "（新增）" : Describe(before), Describe(skill)));
        }

        foreach (var old in original.Where(skill => !retained.Contains(skill.SourceIndex)))
        {
            var node = nodes[old.SourceIndex];
            var parent = node.Parent!;
            node.Remove();
            if (!parent.HasAttributes && parent.Nodes().All(n =>
                n is XText { NodeType: XmlNodeType.Text } t && string.IsNullOrWhiteSpace(t.Value)))
                parent.Remove();
            changes.Add(new(old.Special ? "附帶特殊技能" : "附帶外功", Describe(old), "（移除）"));
        }
    }

    private static string? Optional(string value) => value.Length == 0 ? null : value;

    private static string Describe(ItemSkill skill) => skill.Special ? skill.Name :
        $"{skill.Name}　等級 {Optional(skill.Level) ?? "未設定"}　上限 {Optional(skill.MaxLevel) ?? "未設定"}　公式 {Optional(skill.Formula) ?? "無"}";

    private static void Validate(ItemSkill skill, ItemSkill? before, XElement source)
    {
        if (skill.Special && (skill.Level != "" || skill.MaxLevel != "" || skill.Formula != ""))
            throw new InvalidDataException("附帶特殊技能只支援名稱。");
        static int? Level(string text)
        {
            if (text.Length == 0) return null;
            if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int level) && level > 0) return level;
            throw new InvalidDataException("附帶外功等級與上限請留空或填正整數。");
        }
        if ((skill.Level != before?.Level || skill.MaxLevel != before?.MaxLevel) && Level(skill.Level) > Level(skill.MaxLevel))
            throw new InvalidDataException("附帶外功等級不可超過填寫的上限。");
        if (skill.Formula != "" && skill.Formula != before?.Formula &&
            !source.Elements("item").Elements("skills").Elements("skill").Any(s => s.Attr("levelformula") == skill.Formula))
            throw new InvalidDataException("等級公式僅可清空、保留原值或選用來源道具表中的既有公式。");
    }
}
