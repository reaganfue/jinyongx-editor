using System.Globalization;
using System.IO;
using System.Xml.Linq;

namespace JinYongX;

internal static class Growth
{
    internal static readonly IReadOnlyDictionary<string, string> Proficiencies = new Dictionary<string, string>
    {
        ["quanzhang"] = "搏击格斗",
        ["jianfa"] = "使剑技巧",
        ["daofa"] = "耍刀技巧",
        ["qimen"] = "奇门兵器"
    };

    internal sealed record Bonus(string Field, string Source, int Amount, int? RequiredLevel);
    internal sealed record Bonuses(IReadOnlyList<Bonus> Sources, IReadOnlyList<string> Issues);
    internal sealed record BonusIssue(string? Field, bool IsSkill, string Message);
    internal sealed record BonusBreakdown(IReadOnlyList<Bonus> Sources, IReadOnlyList<BonusIssue> Issues);
    internal sealed record SkillLimit(string? SharedRecord, int? Unlocked, int? BeforeSettings);

    private static int? ReadInt(string? value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : null;

    internal static int? ExperienceThreshold(int level)
    {
        if (level < 1) return null;
        int previous = 0;
        for (int current = 1; current <= level; current++)
        {
            // CommonSettings.LevelupExp truncates after each level.
            double next = 20d * current + 1.1d * previous;
            if (next >= int.MaxValue + 1d) return null;
            previous = (int)next;
        }
        return previous;
    }

    internal static long ExperienceNeeded(int threshold, int experience) => Math.Max(0L, (long)threshold + 1 - experience);

    internal static int? TemplateWuxue(Catalog catalog, XElement role)
    {
        string name = role.Attr("grow_template");
        if (name.Length == 0) return null;
        try
        {
            var rows = GameXml.Load(Path.Combine(catalog.Scripts, "grow_templates.xml"))
                .Elements("grow_template").Where(row => row.Attr("name") == name).Take(2).ToArray();
            return rows.Length == 1 ? ReadInt(rows[0].Attr("wuxue")) : null;
        }
        catch (Exception error) when (GameXml.Expected(error)) { return null; }
    }

    internal static int? Wuxue(int level, int templateWuxue)
    {
        long total = 100L + (long)level * templateWuxue;
        return level > 0 && total is >= int.MinValue and <= int.MaxValue ? (int)total : null;
    }

    internal static int LevelForWuxue(int target, int perLevel)
    {
        Rules.Check(perLevel > 0, "無法依此模板換算等級。");
        long points = (long)target - 100;
        Rules.Check(points >= perLevel && points % perLevel == 0,
            $"無法精確達成。此模板從 {100L + perLevel} 起，每升一級增加 {perLevel}。");
        return (int)(points / perLevel);
    }

    internal static int? TalentCost(Catalog catalog, string name)
    {
        if (!catalog.Talents.TryGetValue(name, out var entry)) return null;
        int separator = entry.IndexOf('#');
        return ReadInt(separator < 0 ? entry : entry[..separator]);
    }

    internal static int? OwnTalentCost(Catalog catalog, XElement role)
    {
        if (role.Attribute("talent") == null) return null;
        long total = 0;
        foreach (string name in role.Attr("talent").Split('#', StringSplitOptions.RemoveEmptyEntries))
        {
            if (TalentCost(catalog, name) is not int cost) return null;
            total += cost;
        }
        return total is >= int.MinValue and <= int.MaxValue ? (int)total : null;
    }

    internal static SkillLimit Limit(Catalog catalog, string name, string personalLevel)
    {
        if (catalog.Shared == null) return new(null, null, null);
        var rows = catalog.Shared.Elements("s").Where(row => row.Attr("k") == name).Take(2).ToArray();
        if (rows.Length > 1) return new("紀錄重複", null, null);
        string? record = rows.FirstOrDefault()?.Attr("v");
        int? shared = record == null ? 0 : ReadInt(record);
        int? unlocked = shared.HasValue ? Math.Max(10, shared.Value) : null;
        int? beforeSettings = unlocked.HasValue && ReadInt(personalLevel) is int level
            ? Math.Max(unlocked.Value, level) : null;
        return new(record is "" ? "數值缺漏" : record, unlocked, beforeSettings);
    }

    internal static Bonuses ProficiencyBonuses(Catalog catalog, XElement role)
    {
        var bonuses = CollectBonuses(catalog, role, Proficiencies, "熟練度");
        return new(bonuses.Sources, bonuses.Issues.Select(issue => issue.Message).Distinct().ToArray());
    }

    internal static BonusBreakdown CollectBonuses(Catalog catalog, XElement role,
        IReadOnlyDictionary<string, string> fieldNames, string effectLabel)
    {
        var sources = new List<Bonus>();
        var issues = new List<BonusIssue>();

        void Add(IEnumerable<XElement> triggers, string source, int? skillLevel)
        {
            foreach (var trigger in triggers.Where(row => row.Attr("name") == "attribute"))
            {
                string[] args = trigger.Attr("argvs").Split(',');
                string? field = fieldNames.FirstOrDefault(pair => pair.Value == args[0]).Key;
                if (field == null) continue;
                string rawLevel = trigger.Attr("lv");
                int? requiredLevel = skillLevel.HasValue ? ReadInt(rawLevel.Length == 0 ? "-1" : rawLevel) : null;
                if (skillLevel.HasValue && requiredLevel > skillLevel) continue;
                if ((skillLevel.HasValue && !requiredLevel.HasValue) || args.Length < 2 || ReadInt(args[1]) is not int amount)
                    issues.Add(new(field, skillLevel.HasValue, $"{source}的{effectLabel}效果資料不完整"));
                else
                    sources.Add(new(field, source, amount, requiredLevel));
            }
        }

        foreach (var item in role.Elements("e"))
        {
            string name = item.Attr("n");
            if (catalog.Items.TryGetValue(name, out var definition))
                Add(definition.Elements("trigger"), $"裝備・{name}", null);
            else
                issues.Add(new(null, false, $"裝備「{name}」圖鑑未收錄"));
            Add(item.Elements("t"), $"詞綴・{name}", null);
        }

        foreach (var skill in role.Elements().Where(row => row.Name == "sk" || row.Name == "i"))
        {
            string kind = skill.Name.LocalName;
            string name = skill.Attr("name");
            if (catalog.Skills[kind].TryGetValue(name, out var definition) && ReadInt(skill.Attr("level")) is int level)
                Add(definition.Elements("trigger"), $"{Catalog.SkillTypes[kind]}・{name}", level);
            else
                issues.Add(new(null, true, $"{Catalog.SkillTypes[kind]}「{name}」的圖鑑或等級缺漏"));
        }
        return new(sources, issues.Distinct().ToArray());
    }
}
