using System.Xml.Linq;
using static JinYongX.Rules;

namespace JinYongX;

internal static class BatchEdits
{
    internal static readonly string[] SixAttributes = ["wuxing", "shenfa", "bili", "gengu", "fuyuan", "dingli"];
    internal const string SelectedRole = "目前隊員";

    internal sealed record Preview(Change? Change, IReadOnlyList<string> Lines);

    internal static Preview Plan(XElement root, Catalog catalog, int actor, string text)
    {
        var candidate = new XElement(root);
        var roles = candidate.Elements("Roles").ToArray();
        var roster = Roster(candidate);
        var edits = new List<Change>();
        var lines = new List<string>();
        var attributes = new HashSet<(int Role, string Field)>();
        var items = new HashSet<string>(StringComparer.Ordinal);
        var commands = text.ReplaceLineEndings("\n").Split('\n');
        bool usesRoles = false;

        void Add(Change change)
        {
            change.Edit(candidate);
            edits.Add(change);
            lines.Add(change.ToString());
        }

        void SetAttribute(int index, string field, int target)
        {
            usesRoles = true;
            Check(attributes.Add((index, field)), $"{Identity(roles[index])} 的{Fields[field]}重複設定。");
            var change = Attribute(candidate, index, field, target);
            if (Number(roles[index].Attr(field)) != target) Add(change);
        }

        for (int index = 0; index < commands.Length; index++)
        {
            string line = commands[index].Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            string[] parts = line.Split('|', StringSplitOptions.TrimEntries);
            try
            {
                switch (parts[0])
                {
                    case "主角六維" or "主角四系" when parts.Length == 2:
                        int hero = ResolveRole(roles, actor, "ID=主角");
                        int value = Number(parts[1]);
                        IEnumerable<string> fields = parts[0] == "主角六維" ? SixAttributes : Growth.Proficiencies.Keys;
                        foreach (string field in fields) SetAttribute(hero, field, value);
                        break;
                    case "全隊等級" when parts.Length == 2:
                        Check(roles.Length != 0, "此進度沒有隊員。");
                        int level = Number(parts[1], 1);
                        for (int role = 0; role < roles.Length; role++) SetAttribute(role, "level", level);
                        break;
                    case "角色" when parts.Length == 4:
                        string fieldKey = ResolveName(Fields.Keys, parts[2], "角色欄位", key => key, key => Fields[key]);
                        SetAttribute(ResolveRole(roles, actor, parts[1]), fieldKey, Number(parts[3]));
                        break;
                    case "學習" when parts.Length is 4 or 5:
                        usesRoles = true;
                        int recipient = ResolveRole(roles, actor, parts[1]);
                        string kind = ResolveName(Catalog.SkillTypes.Keys, parts[2], "武學類別", key => key, key => Catalog.SkillTypes[key]);
                        Check(kind == "sp" ? parts.Length == 4 : parts.Length == 5,
                            "外功、內功須指定初始等級，特殊技能請省略等級。");
                        int skillLevel = kind == "sp" ? 0 : Number(parts[4], 1);
                        string skill = ResolveName(catalog.Skills[kind].Keys, parts[3], "武學", name => name);
                        int known = roles[recipient].Elements(kind).Count(row => row.Attr("name") == skill);
                        Check(known <= 1, $"{Identity(roles[recipient])} 有多筆「{skill}」，請先核對武學。");
                        if (known == 0) Add(CharacterEdits.Skill(candidate, catalog, recipient, kind, skill, skillLevel, 0));
                        else lines.Add($"{Identity(roles[recipient])}　已學習「{skill}」，略過。");
                        break;
                    case "道具" when parts.Length == 3:
                        string item = ResolveName(catalog.Items.Keys, parts[1], "道具", name => name);
                        int count = Number(parts[2]);
                        Check(items.Add(item), $"「{item}」重複設定數量。");
                        var rows = candidate.Elements("i").ToArray();
                        var matches = Enumerable.Range(0, rows.Length).Where(row => rows[row].Attr("n") == item).ToArray();
                        Check(matches.Length <= 1, $"背包有多筆「{item}」，請到背包頁選擇確切項目。");
                        int position = matches.Length == 0 ? -1 : matches[0];
                        var definition = catalog.Items[item];
                        Check(Catalog.MayAdd(definition) && !Catalog.IsGear(definition),
                            "批次數量只適用於可編輯的非裝備道具。");
                        if (position == -1 && count == 0) break;
                        // Item 的變更會參考原背包順序。保留獨立的當步快照供套用與撤銷重播。
                        var inventory = new XElement(candidate.Name, rows);
                        var itemEdit = CharacterEdits.Item(inventory, catalog, item, position, count);
                        if (position == -1 || Number(rows[position].Attr("c"), 1) != count) Add(itemEdit);
                        break;
                    default:
                        throw new InvalidOperationException("無法識別這行指令或欄數有誤，請查看「指令格式」。");
                }
            }
            catch (Exception ex) when (GameXml.Expected(ex))
            {
                throw new InvalidOperationException($"第 {index + 1} 行：{ex.Message}", ex);
            }
        }

        Change? batch = edits.Count == 0 ? null : new("批次修改", $"{edits.Count} 項變更", save =>
        {
            if (usesRoles)
                Check(Roster(save).SequenceEqual(roster), "隊伍順序或角色已變更，請重新預覽批次。");
            foreach (var edit in edits) edit.Edit(save);
        });
        return new(batch, lines);
    }

    private static (string Key, string Name)[] Roster(XElement root) =>
        root.Elements("Roles").Select(role => (role.Attr("key"), role.Attr("name"))).ToArray();

    private static int ResolveRole(XElement[] roles, int actor, string term)
    {
        if (term == SelectedRole)
        {
            Check(actor >= 0 && actor < roles.Length, "請先選擇隊員。");
            return actor;
        }
        if (term.StartsWith("ID=", StringComparison.OrdinalIgnoreCase))
        {
            string key = term[3..].Trim();
            var matches = Enumerable.Range(0, roles.Length).Where(i => key.Length > 0 && roles[i].Attr("key") == key).ToArray();
            Check(matches.Length == 1, $"角色 ID「{key}」不存在或在隊伍中重複，請直接選取隊員。");
            return matches[0];
        }
        return ResolveName(Enumerable.Range(0, roles.Length), term, "隊員",
            i => roles[i].Attr("name"), i => roles[i].Attr("key"));
    }

    private static T ResolveName<T>(IEnumerable<T> options, string term, string type, params Func<T, string>[] labels)
    {
        Check(term.Length > 0, $"請指定{type}。");
        var candidates = options.Select(value => (Value: value, Labels: labels.Select(label => label(value)).ToArray())).ToArray();
        var matches = candidates.Where(entry => entry.Labels.Any(
            name => name.Equals(term, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (matches.Length == 0)
        {
            string traditional = GameXml.Traditional(term);
            matches = candidates.Where(entry => entry.Labels.Any(
                name => GameXml.Traditional(name).Equals(traditional, StringComparison.OrdinalIgnoreCase))).ToArray();
        }
        if (matches.Length == 0)
            matches = candidates.Where(entry => entry.Labels.Any(name => GameXml.Matches(name, term))).ToArray();
        Check(matches.Length > 0, $"查無{type}「{term}」。");
        Check(matches.Length == 1, $"{type}「{term}」符合 {matches.Length} 筆，請輸入完整名稱或使用精確角色 ID。");
        return matches[0].Value;
    }
}
