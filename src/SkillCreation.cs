using System.IO;
using System.Xml.Linq;
using static JinYongX.WorkshopDefinition;

namespace JinYongX;

// 只儲存來源表中可核對的絕技位置，不接受設計稿夾帶的 XML。
internal sealed record MoveSource(string Key, int Ordinal);
internal sealed record ManualOptions(string Name, string Limit);
internal sealed record SkillStyle(string Label, WorkshopDefinition Definition, string Basis, string? Type = null)
{
    internal static readonly SkillStyle[] All =
    [
        new("外功 · 拳掌", Skills, "太极拳", "0"), new("外功 · 劍法", Skills, "松风剑法", "1"),
        new("外功 · 刀法", Skills, "狂风刀法", "2"), new("外功 · 奇門", Skills, "袖箭", "3"),
        new("外功 · 仙術", Skills, "御剑术", "5"), new("內功", Internals, "基本内功"),
        new("特殊技能", Specials, "凌波微步")
    ];
}

internal sealed partial class WorkshopTable
{
    internal WorkshopDraft CreateSkill(SkillStyle style)
    {
        if (style.Definition != Definition || Definition.SkillKind == null)
            throw new InvalidDataException("自創類型與武學表不符。");
        var source = SkillBasis(style.Basis, []);
        int[] removed = Enumerable.Range(0, source.Elements("trigger").Count()).ToArray();
        var values = new Dictionary<string, string> { ["info"] = "" };
        if (Definition != Internals) values["buff"] = "";
        return new(1, Definition.File, SourceSha256, style.Basis, "", values, NewSkillOnly: true, Creator: [],
            RemovedTriggers: removed.Length == 0 ? null : removed);
    }

    private XElement SkillBasis(string key, MoveSource[]? creator)
    {
        var source = Row(key);
        if (creator == null) return source;
        var style = SkillStyle.All.SingleOrDefault(s => s.Definition == Definition && s.Basis == key);
        if (style == null || style.Type != null && source.Attr("type") != style.Type)
            throw new InvalidDataException("找不到同類型的武學素材，請確認目前的模組版本。");
        if (Definition == Specials && creator.Length != 0)
            throw new InvalidDataException("特殊技能不支援附帶絕技。");
        var basis = new XElement(source.Name, source.Attributes(), source.Elements("trigger"));
        foreach (var move in creator)
        {
            if (move == null || move.Ordinal < 0 ||
                Row(move.Key).Elements("unique").ElementAtOrDefault(move.Ordinal) is not { } original)
                throw new InvalidDataException("找不到指定的絕技素材，請重新選擇。");
            var node = new XElement(original);
            node.SetAttributeValue("name", "");
            node.SetAttributeValue("info", "");
            node.SetAttributeValue("buff", "");
            basis.Add(node);
        }
        return basis;
    }

    private void CheckCreatedSkill(XElement result, List<WorkshopChange> changes)
    {
        static void CheckNumbers(XElement row)
        {
            foreach (string field in new[] { "cd", "costball", "costMp", "hard", "requirelv" })
                if (row.Attribute(field) != null && (!Whole(row.Attr(field)) || row.Attr(field).StartsWith('-')))
                    throw new InvalidDataException("冷卻、消耗、難度及解鎖等級須為非負整數。");
        }
        CheckNumbers(result);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int count = 0;
        foreach (var node in result.Elements("unique"))
        {
            CheckNumbers(node);
            var name = node.Attr("name");
            if (!ValidSkillKey(name) || !names.Add(GameXml.Traditional(name)))
                throw new InvalidDataException("請替每招專屬絕技填寫不同的名稱，勿使用分隔符號。");
            if (!Positive(node.Attr("requirelv")))
                throw new InvalidDataException($"「{name}」的解鎖等級須為正整數。");
            count++;
        }
        changes.Insert(1, new("武學類型", "（新增）", SkillStyle.All.Single(s =>
            s.Definition == Definition && (s.Type == null || s.Type == result.Attr("type"))).Label));
        if (count > 0) changes.Insert(2, new("專屬絕技", "（新增）", string.Join("、", result.Elements("unique").Select(n => n.Attr("name")))));
    }
}
