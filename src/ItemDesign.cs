using System.Globalization;
using System.IO;
using System.Text.Json.Serialization;
using System.Xml;
using System.Xml.Linq;

namespace JinYongX;

// 索引與 WorkshopField.Node 相同，包含 skills 等非效果子元素。-1 表示新增。
internal sealed record WorkshopEffect([property: JsonRequired] int SourceIndex, string Kind, string Name, string Args,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Level = null);

internal static class ItemDesign
{
    public static bool IsEffect(XElement node) => node.Name == "trigger" || node.Name == "require";

    public static List<WorkshopEffect> Read(XElement item) =>
        item.Elements().Select((node, i) => (node, i)).Where(p => IsEffect(p.node))
            .Select(p => new WorkshopEffect(p.i, p.node.Name.LocalName, p.node.Attr("name"), p.node.Attr("argvs"),
                p.node.Name == "trigger" ? (string?)p.node.Attribute("lv") : null)).ToList();

    public static void Apply(XElement item, WorkshopDraft draft, List<WorkshopChange> changes)
    {
        var source = Read(item);
        var proposed = draft.Effects ?? source.Select(e =>
            e with { Args = draft.Values.GetValueOrDefault($"{e.SourceIndex}/argvs", e.Args) }).ToList();
        var original = source.ToDictionary(e => e.SourceIndex);
        var used = new HashSet<int>();
        var ordered = new List<WorkshopEffect>();
        foreach (var entry in proposed)
        {
            if (entry is null || entry.Kind is not ("trigger" or "require") || entry.Name is null || entry.Args is null)
                throw new InvalidDataException("設計稿有無法辨識的效果或條件列。");
            WorkshopEffect? previous = null;
            if (entry.SourceIndex != -1 && (!original.TryGetValue(entry.SourceIndex, out previous) ||
                previous.Kind != entry.Kind || !used.Add(entry.SourceIndex)))
                throw new InvalidDataException("效果或條件的原始列號超出範圍、種類不符或重複。");

            // 舊版清單沒有 lv。未指定時保留來源，明確填空時才移除。
            var effect = entry with { Level = entry.Level ?? previous?.Level };
            if (effect.Level != previous?.Level) ValidateLevel(effect);
            if (draft.NewKey is string newKey && entry.Kind == "require" && entry.Name is "item" or "!item")
            {
                int comma = entry.Args.IndexOf(',');
                if (comma >= 0 && entry.Args[..comma] == draft.Key)
                    effect = effect with { Args = newKey + entry.Args[comma..] };
            }
            if (previous == null || effect.Name != previous.Name || effect.Args != previous.Args) Validate(effect);
            ordered.Add(effect);
        }
        if (source.SequenceEqual(ordered)) return;

        // 刪除未保留的列，只在剩下的效果位置重排，不重建未知節點、註解及武學清單。
        var nodes = item.Elements().ToArray();
        var slots = new Queue<XElement>();
        foreach (var old in source)
        {
            var node = nodes[old.SourceIndex];
            if (used.Contains(old.SourceIndex))
            {
                slots.Enqueue(node);
                continue;
            }
            changes.Add(new($"移除範本第 {old.SourceIndex + 1} 列", Describe(old), "（移除）"));
            if (node.PreviousNode is XText { NodeType: XmlNodeType.Text } indent && string.IsNullOrWhiteSpace(indent.Value))
                indent.Remove();
            node.Remove();
        }

        XElement? last = null;
        foreach (var (effect, index) in ordered.Select((effect, index) => (effect, index)))
        {
            string label = $"{(effect.Kind == "trigger" ? "效果" : "條件")} {index + 1}";
            if (effect.SourceIndex == -1)
            {
                var created = new XElement(effect.Kind, new XAttribute("name", effect.Name), new XAttribute("argvs", effect.Args));
                if (!string.IsNullOrEmpty(effect.Level)) created.SetAttributeValue("lv", effect.Level);
                if (slots.TryPeek(out var next)) next.AddBeforeSelf(created, Indent(next));
                else if (last != null) last.AddAfterSelf(Indent(last), created);
                else item.Add(created);
                last = created;
                changes.Add(new($"新增{label}", "（新增）", Describe(effect)));
                continue;
            }
            var before = original[effect.SourceIndex];
            var replacement = new XElement(nodes[effect.SourceIndex]);
            if (effect.Name != before.Name)
            {
                replacement.SetAttributeValue("name", effect.Name);
                changes.Add(new(label, Describe(before), Describe(effect)));
            }
            else if (effect.Args != before.Args)
                changes.Add(new($"{label} · {Workshop.EffectDisplay(effect.Name)} · 參數", before.Args, effect.Args));
            if (effect.Args != before.Args) replacement.SetAttributeValue("argvs", effect.Args);
            if (effect.Level != before.Level)
            {
                replacement.SetAttributeValue("lv", effect.Level == "" ? null : effect.Level);
                if (effect.Name == before.Name)
                    changes.Add(new($"{label} · {Workshop.EffectDisplay(effect.Name)} · 等級（lv）", before.Level ?? "", effect.Level ?? ""));
            }
            slots.Dequeue().ReplaceWith(replacement);
            last = replacement;
        }

        static string Order(IEnumerable<WorkshopEffect> rows) =>
            string.Join("、", rows.Select(e => $"第 {e.SourceIndex + 1} 列 {Workshop.EffectDisplay(e.Name)}"));
        var oldOrder = source.Where(e => used.Contains(e.SourceIndex)).ToArray();
        var newOrder = ordered.Where(e => e.SourceIndex >= 0).ToArray();
        if (!oldOrder.Select(e => e.SourceIndex).SequenceEqual(newOrder.Select(e => e.SourceIndex)))
            changes.Add(new("效果與條件順序（範本列號）", Order(oldOrder), Order(newOrder)));
    }

    private static XText? Indent(XElement node) =>
        node.PreviousNode is XText { NodeType: XmlNodeType.Text } text && string.IsNullOrWhiteSpace(text.Value)
            ? new XText(text.Value) : null;

    private static string Describe(WorkshopEffect effect) =>
        $"{(effect.Kind == "trigger" ? "效果" : "條件")} {Workshop.EffectDisplay(effect.Name)}（{effect.Args}）" +
        (string.IsNullOrEmpty(effect.Level) ? "" : $" · 等級 {effect.Level}");

    internal static void ValidateLevel(WorkshopEffect effect)
    {
        if (effect.Kind != "trigger") throw new InvalidDataException("只有道具效果可設定等級（lv）。");
        if (effect.Level is { Length: > 0 } && !Integer(effect.Level))
            throw new InvalidDataException($"「{Workshop.EffectDisplay(effect.Name)}」的等級（lv）請留空或填整數。");
    }

    private static bool Integer(string value) =>
        int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _);

    private static bool Name(string value) => !string.IsNullOrWhiteSpace(value) && value == value.Trim() &&
        !value.Any(char.IsControl) && value.IndexOfAny(['#', ',', '|']) < 0;

    internal static bool TryQuantity(string args, out string name, out int count, out int scope)
    {
        string[] parts = args.Split(',');
        name = parts[0];
        count = scope = 0;
        return parts.Length is 2 or 3 && Name(name) &&
            int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out count) && count > 0 &&
            (parts.Length == 2 || (int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out scope) &&
                scope is >= 0 and <= 6));
    }

    internal static void Validate(WorkshopEffect effect)
    {
        if (!Name(effect.Name)) throw new InvalidDataException("請填寫效果或條件名稱，避免前後空白、換行及 #、,、|。");
        XmlConvert.VerifyXmlChars(effect.Name);
        XmlConvert.VerifyXmlChars(effect.Args);
        if (effect.Args.Any(char.IsControl)) throw new InvalidDataException($"「{effect.Name}」參數不可含換行或控制字元。");

        string[] parts = effect.Args.Split(',');
        string? error = (effect.Kind, effect.Name) switch
        {
            ("require", "item" or "!item") =>
                TryQuantity(effect.Args, out _, out _, out _) ? null : "物品名稱,正整數數量，可再加 ,0 至 ,6 指定範圍",
            ("require", "rolekey") => parts.All(Name) ? null : "角色鍵，多筆用半形逗號分隔",
            ("require", "story") =>
                parts.Length == 2 && parts.All(Name) ? null : "兩個名稱，用半形逗號分隔",
            ("trigger", "animation") =>
                parts.Length is 1 or 2 && parts.All(Name) ? null : "動畫代碼，或以半形逗號分隔的角色名稱與動畫代碼",
            ("require", "talent") or ("trigger", "talent" or "specialskill") =>
                Name(effect.Args) ? null : "一個名稱",
            ("require", "female" or "male") => effect.Args is "0" or "1" ? null : "0 或 1",
            ("require", "level" or "bili" or "gengu" or "shenfa" or "wuxing" or "fuyuan" or "dingli" or
                 "quanzhang" or "jianfa" or "daofa" or "qimen" or "wuxue" or "neigong") or
            ("trigger", "AddHp" or "AddMp" or "RecoverHp" or "RecoverMp" or "Balls" or "AddMaxHp" or "AddMaxMp" or
                 "AddMaxBili" or "AddMaxDaofa" or "AddMaxDingli" or "AddMaxFuyuan" or "AddMaxGengu" or "AddMaxJianfa" or
                 "AddMaxQimen" or "AddMaxQuanzhang" or "AddMaxShenfa" or "AddMaxWuxing" or "anti_debuff" or
                 "critical" or "criticalp" or "att_atk" or "att_def" or "powerup_qimen" or "powerup_xianshu" or "powerup_jianfa" or "powerup_quanzhang" or "powerup_daofa" or "xi") =>
                Integer(effect.Args) ? null : "一個整數",
            ("trigger", "attack" or "defence" or "解毒") =>
                parts.Length == 2 && parts.All(Integer) ? null : "兩個以半形逗號分隔的整數",
            ("trigger", "attribute" or "skill" or "internalskill" or "powerup_uniqueskill" or "powerup_skill" or "powerup_internalskill") =>
                parts.Length == 2 && Name(parts[0]) && Integer(parts[1]) ? null : "名稱,整數",
            ("trigger", "powerup_aoyi") =>
                parts.Length == 3 && Name(parts[0]) && Integer(parts[1]) && Integer(parts[2]) ? null : "名稱,整數,整數",
            ("trigger", "AddBuff") => effect.Args.Split('.') is { Length: 3 or 4 } buff &&
                Name(buff[0]) && buff.Skip(1).All(Integer) ? null : "名稱.整數.整數，第四段整數可省略",
            ("trigger", "mingzhong" or "sp") =>
                parts.Length == 2 && Integer(parts[0]) && parts[1] == "" ? null : "一個整數及結尾的半形逗號",
            _ => null // 未知模組參數只檢查 XML 與控制字元，不改寫格式。
        };
        if (error != null) throw new InvalidDataException($"「{effect.Name}」請輸入{error}。");
    }
}
