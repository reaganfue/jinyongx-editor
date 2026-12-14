using System.Globalization;
using System.IO;
using System.Xml.Linq;

namespace JinYongX;

internal sealed record CommunityItemTemplate(string Title, string Code, string Basis, string Hint);

internal sealed partial class WorkshopTable
{
    internal static IReadOnlyList<CommunityItemTemplate> CommunityTemplates { get; } =
    [
        new("空白物品", "0", "小还丹", "從基本欄位開始，可自行加入效果與條件。"),
        new("消耗品", "0", "小还丹", "加入身法 10 的社群預設，適用時機待實測。"),
        new("兵器", "1", "木刀", "社群效果 att_atk 100，需等級 10。本機 V19 原表使用 attack，請核對效果。"),
        new("防具", "2", "粗布道袍", "社群效果 att_def 100，需等級 10。本機 V19 原表使用 defence，請核對效果。"),
        new("飾品", "3", "银手镯", "加入生命上限百分率 5、定力需求 60。百分率參數須在遊戲內確認。"),
        new("心得／秘籍", "12", "天书.神雕侠侣", "以範本內可查到的外功加入威力加成 10，可在效果頁換成其他外功。"),
        new("禮包", "11", "根骨仙丹", "可在效果頁加入 SwitchGameScene 並填入實際劇情參數。V19 原表的類別 11 用於丹藥。"),
        new("暗器", "14", "木刀", "V19 原表未見類別 14。社群動畫參數 anqi 與 V19 的雙參數格式有出入，可在效果頁另填有效參數。"),
        new("武學秘籍", "13", "罗汉拳谱", "V19 原表未見類別 13。可在效果頁加入 NLS2 並填入實際武學。")
    ];

    internal string[] ItemTypes() =>
        Enumerable.Range(0, 15).Select(code => code.ToString(CultureInfo.InvariantCulture))
            .Concat(ObservedItemTypes()).Distinct(StringComparer.Ordinal).ToArray();

    internal HashSet<string> ObservedItemTypes() => rows.Values.SelectMany(group => group)
        .Select(row => row.Attr("type")).Where(code => code.Length != 0).ToHashSet(StringComparer.Ordinal);

    private static XElement BlankItem(XElement basis) => new("item",
        new XAttribute("name", basis.Attr("name")), new XAttribute("type", basis.Attr("type")),
        new XAttribute("level", "1"), new XAttribute("cd", "0"), new XAttribute("talent", ""),
        new XAttribute("price", "0"), new XAttribute("drop", "false"),
        new XAttribute("pic", basis.Attr("pic")), new XAttribute("desc", ""));

    internal WorkshopDraft CreateTemplate(CommunityItemTemplate template)
    {
        if (Definition != WorkshopDefinition.Items || !CommunityTemplates.Contains(template))
            throw new InvalidDataException("請從道具工作室選擇社群範本。");

        var unique = rows.Values.Where(group => group.Length == 1).Select(group => group[0]).ToArray();
        var preferred = unique.FirstOrDefault(row => row.Attr("name") == template.Basis);
        var basis = preferred != null && preferred.Attr("type") == template.Code ? preferred :
            unique.FirstOrDefault(row => row.Attr("type") == template.Code) ?? preferred ?? unique.FirstOrDefault()
            ?? throw new InvalidDataException("來源道具表找不到唯一的範本名稱。");
        string key = basis.Attr("name");
        string prefix = "自訂" + template.Title.Replace("／", "");
        var occupied = rows.Keys.Select(GameXml.Traditional).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string name = prefix;
        for (int n = 2; occupied.Contains(name); n++) name = prefix + n.ToString(CultureInfo.InvariantCulture);

        var values = new Dictionary<string, string> { ["type"] = template.Code };
        var icons = resources.Value?.Root?.Elements("resource")
            .Where(row => row.Attr("key").Length != 0 && row.Attr("value").Length != 0)
            .Select(row => row.Attr("key")).ToArray() ?? [];
        if (icons.Contains("物品.百宝袋", StringComparer.Ordinal))
            values["pic"] = "物品.百宝袋";
        else if (!icons.Contains(basis.Attr("pic"), StringComparer.Ordinal) &&
            icons.FirstOrDefault(icon => icon.StartsWith("物品.", StringComparison.Ordinal)) is string itemIcon)
            values["pic"] = itemIcon;

        List<WorkshopEffect> effects = template.Title switch
        {
            "消耗品" => [new(-1, "trigger", "attribute", "身法,10")],
            "兵器" => [new(-1, "trigger", "att_atk", "100"), new(-1, "require", "level", "10")],
            "防具" => [new(-1, "trigger", "att_def", "100"), new(-1, "require", "level", "10")],
            "飾品" => [new(-1, "trigger", "attribute", "生命上限百分率,5"), new(-1, "require", "dingli", "60")],
            _ => []
        };
        if (template.Code == "12")
        {
            var skills = OptionalTable(WorkshopDefinition.Skills.File)?.Root?.Elements("skill")
                .ToLookup(node => node.Attr("name"), StringComparer.Ordinal);
            string? skill = basis.Elements("trigger").Where(node => node.Attr("name") == "powerup_skill")
                .Select(node => node.Attr("argvs").Split(',')[0]).FirstOrDefault(n => skills?[n].Count() == 1);
            if (!string.IsNullOrEmpty(skill)) effects.Add(new(-1, "trigger", "powerup_skill", skill + ",10"));
        }
        return new(1, Definition.File, SourceSha256, key, name, values, effects, [], FromBlank: true);
    }

    internal string[] ItemTemplateWarnings(WorkshopDraft draft)
    {
        if (Definition != WorkshopDefinition.Items) return [];
        XElement item = Prepare(draft).Row;
        var warnings = new List<string>();
        string code = item.Attr("type");
        if (!ObservedItemTypes().Contains(code))
            warnings.Add($"目前來源道具表未見類別代碼 {code}，遊戲能否識別待實測。");
        var source = rows.Values.SelectMany(value => value).ToArray();
        var seen = source.SelectMany(row => row.Elements().Where(ItemDesign.IsEffect))
            .Select(node => (node.Name, node.Attr("name"))).ToHashSet();
        foreach (var effect in item.Elements().Where(ItemDesign.IsEffect).DistinctBy(node => (node.Name, node.Attr("name"))))
        {
            string effectName = effect.Attr("name");
            if (!seen.Contains((effect.Name, effectName)))
                warnings.Add($"來源表未見{(effect.Name == "trigger" ? "效果" : "條件")}「{effectName}」，須核對參數與遊戲結算。");
        }
        var attributeKeys = source.SelectMany(row => row.Elements("trigger")).Where(node => node.Attr("name") == "attribute")
            .Select(node => node.Attr("argvs").Split(',')[0]).ToHashSet(StringComparer.Ordinal);
        foreach (string key in item.Elements("trigger").Where(node => node.Attr("name") == "attribute")
            .Select(node => node.Attr("argvs").Split(',')[0]).Distinct(StringComparer.Ordinal))
            if (!attributeKeys.Contains(key)) warnings.Add($"來源表未見屬性參數「{key}」，須在遊戲內確認。");
        foreach (string attr in ItemAdvancedFields.Keys)
            if (item.Attr(attr).Length != 0 && source.All(row => row.Attribute(attr) == null))
                warnings.Add($"來源表未見進階欄位 {attr}，須在遊戲內確認格式與作用。");

        string icon = item.Attr("pic");
        if (icon.Length == 0)
            warnings.Add("尚未設定圖示資源鍵。");
        else if (resources.Value?.Root?.Elements("resource")
            .Any(row => row.Attr("key") == icon && row.Attr("value").Length > 0) != true)
            warnings.Add($"尚無法確認圖示資源鍵「{icon}」的映射。");

        if (draft.FromBlank)
        {
            warnings.Add("社群範本及其預設值須在遊戲內確認。");
            (string action, string hint) = code switch
            {
                "11" => ("SwitchGameScene", "禮包尚未設定劇情。若要觸發劇情，請新增 SwitchGameScene 並使用實際劇情參數。"),
                "12" => ("powerup_skill", "尚未設定外功威力加成。可新增 powerup_skill 並填入外功原文名稱與數值。"),
                "13" => ("NLS2", "尚未設定學習效果。若要採用社群效果，請填寫 NLS2 與實際武學。"),
                "14" => ("animation", "尚未設定暗器動畫。社群參數 anqi 不符合 V19 目前所見的雙參數格式。"),
                _ => ("", "")
            };
            if (action.Length != 0 && !item.Elements("trigger").Any(row => row.Attr("name") == action)) warnings.Add(hint);
        }
        return warnings.ToArray();
    }

    private static void CheckCommunityEffects(XElement basis, XElement update)
    {
        var existing = basis.Elements("trigger").Select(node => (node.Attr("name"), node.Attr("argvs"))).ToHashSet();
        foreach (var row in update.Elements("trigger"))
        {
            string name = row.Attr("name"), args = row.Attr("argvs");
            if (name is not ("NLS" or "NLS2" or "SwitchGameScene") || existing.Contains((name, args))) continue;
            if (string.IsNullOrWhiteSpace(args) || args.Contains("示例武學", StringComparison.Ordinal) ||
                args.Contains("示例武学", StringComparison.Ordinal) || args.Contains("示例劇情", StringComparison.Ordinal) ||
                args.Contains("示例剧情", StringComparison.Ordinal))
                throw new InvalidDataException($"請為 {name} 填入實際武學或劇情參數。");
        }
    }
}
