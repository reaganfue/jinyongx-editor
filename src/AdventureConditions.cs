using System.Globalization;
using System.IO;
using System.Xml.Linq;

namespace JinYongX;

internal enum AdventureStatus { Met, Insufficient, Unknown, Information }

internal sealed record AdventurePreparation(string Kind, string Name, int Value, string Preview);
internal sealed record AdventureCondition(string Label, string Detail, AdventureStatus Status, AdventurePreparation? Preparation = null);
internal sealed record AdventureGroup(string Title, string Caption, IReadOnlyList<AdventureCondition> Conditions);
internal sealed record AdventureEntry(string Name, string Search, Func<IReadOnlyList<AdventureGroup>> ReadGroups);

internal sealed class AdventureConditions
{
    private readonly XElement save;
    private readonly XElement? role;
    private readonly XElement? hero;
    private readonly Dictionary<string, XElement[]> definitions = new(StringComparer.Ordinal);

    public AdventureConditions(string scriptsDir, XElement save, int roleIndex)
    {
        this.save = new XElement(save);
        var team = this.save.Elements("Roles").ToArray();
        role = roleIndex >= 0 && roleIndex < team.Length ? team[roleIndex] : null;
        var heroes = team.Where(member => Get(member, "key") == "主角").ToArray();
        hero = heroes.Length == 1 ? heroes[0] : null;

        definitions["sk"] = Read(scriptsDir, "skills.xml", "skill");
        definitions["i"] = Read(scriptsDir, "internal_skills.xml", "internal_skill");
        definitions["sp"] = Read(scriptsDir, "special_skills.xml", "special_skill");
        definitions["item"] = Read(scriptsDir, "items.xml", "item");

        Aoyis = Read(scriptsDir, "aoyis.xml", "aoyi")
            .Where(element => Get(element, "name").Length > 0)
            .GroupBy(element => Get(element, "name"), StringComparer.Ordinal)
            .Select(group => Entry(group.Key, group, () => group.Select(ReadAoyi).ToArray()))
            .OrderBy(entry => entry.Name, StringComparer.CurrentCulture)
            .ToArray();

        var visibleStories = Read(scriptsDir, "storys.xml", "story")
            .Where(element => Get(element, "name").Length > 0)
            .ToLookup(element => Get(element, "name"));
        var triggers = Read(scriptsDir, "globaltrigger.xml", "trigger")
            .Where(element => Get(element, "story").Length > 0)
            .ToLookup(element => Get(element, "story"));
        var stories = visibleStories.Select(entry => entry.Key)
            .Concat(triggers.Select(entry => entry.Key))
            .Distinct(StringComparer.Ordinal)
            .Select(name =>
            {
                var sources = visibleStories[name].Concat(triggers[name]).ToArray();
                return Entry(name, sources, () => ReadStory(name, visibleStories[name], triggers[name]));
            });
        var tasks = Read(scriptsDir, "newbie.xml", "task")
            .Where(element => Get(element, "name").Length > 0)
            .Select(element => Entry(Get(element, "name"), [element], () => ReadTask(element)));
        Stories = tasks.Concat(stories).OrderBy(entry => entry.Name, StringComparer.CurrentCulture).ToArray();
    }

    public IReadOnlyList<AdventureEntry> Aoyis { get; }
    public IReadOnlyList<AdventureEntry> Stories { get; }
    public List<string> Warnings { get; } = [];
    public string RoleName => role is null ? "未選取隊員" : $"{Get(role, "name")}（{Get(role, "key")}）";
    public string CurrentLocation => SaveValue("currentBigMap") ?? "未見";

    internal static string Traditional(string value) => value.Length == 0 ? value : GameXml.Traditional(value);

    private static string Get(XElement? element, string name) => (string?)element?.Attribute(name) ?? "";

    private static int? Number(string value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) ? number : null;

    private XElement[] Read(string dir, string file, string tag)
    {
        try
        {
            var path = Path.Combine(dir, file);
            var root = GameXml.Load(path);
            if (root.Name != "root")
            {
                throw new InvalidDataException("XML 根節點不符。");
            }
            return root.Elements(tag).ToArray();
        }
        catch (Exception error) when (GameXml.Expected(error))
        {
            Warnings.Add($"{file} 無法載入（{error.Message}）");
            return [];
        }
    }

    private static AdventureEntry Entry(string name, IEnumerable<XElement> sources,
        Func<IReadOnlyList<AdventureGroup>> readGroups)
    {
        var searchValues = sources.SelectMany(element =>
            new[] { Get(element, "start"), Get(element, "description") }
                .Concat(element.Descendants().Where(child => child.Name.LocalName is "result" or "condition" ||
                    (child.Name.LocalName == "action" && Get(child, "type") is "JOIN" or "FOLLOW" or "JOIN_TEMP" or "TEMP_JOIN"))
                    .Select(child => Get(child, "value"))));
        string search = string.Join(" ", searchValues.Prepend(name));
        return new AdventureEntry(name, search + " " + Traditional(search), readGroups);
    }

    private AdventureGroup ReadAoyi(XElement element)
    {
        string start = Get(element, "start");
        int? level = Number(Get(element, "level"));
        var labels = new List<AdventureCondition> { ReadStarter(start, level) };
        labels.AddRange(element.Elements("condition").Select(condition =>
        {
            string name = Get(condition, "value");
            int? required = Number(Get(condition, "level"));
            return Get(condition, "type") switch
            {
                "skill" => CheckSkill(role, "sk", name, required),
                "internalskill" => CheckSkill(role, "i", name, required),
                "specialskill" => CheckSkill(role, "sp", name, required),
                "roletalent" => CheckTalent(name, false),
                "talent" => CheckTalent(name, true),
                "equippmentitem" => CheckEquipment(name),
                _ => Unknown(condition)
            };
        }));
        string probability = Get(element, "probability");
        return new AdventureGroup($"起手・{start}",
            $"此路線各條件分開比對。表列觸發機率 {probability}，實際觸發由遊戲判定。", labels);
    }

    private AdventureCondition ReadStarter(string start, int? level)
    {
        if (!start.Contains('.'))
        {
            return CheckSkill(role, "sk", start, level, start: true);
        }

        var parts = start.Split('.', 2);
        foreach (string kind in new[] { "sk", "i" })
        {
            if (definitions[kind].Any(entry => Get(entry, "name") == parts[0] &&
                entry.Elements("unique").Any(unique => Get(unique, "name") == parts[1])))
            {
                var condition = CheckSkill(role, kind, parts[0], level, start: true, allowPreparation: false);
                return new AdventureCondition($"起手絕技・{parts[1]}",
                    $"母武學：{condition.Label}。{condition.Detail}。絕技可用性待遊戲確認。", AdventureStatus.Unknown);
            }
        }
        return new AdventureCondition($"起手絕技・{start}", "未辨識這項絕技的母武學。", AdventureStatus.Unknown);
    }

    private AdventureCondition CheckSkill(XElement? owner, string kind, string name, int? required, bool start = false,
        bool allowPreparation = true)
    {
        string category = kind switch { "sk" => "外功", "i" => "內功", _ => "特殊技能" };
        string label = $"{(start ? "起手" : category)}・{name}，{required?.ToString() ?? "未知"} 級";
        if (owner is null || required is < 0 or null || name.Length == 0)
        {
            return new AdventureCondition(label, "未能辨識角色或等級條件。", AdventureStatus.Unknown);
        }
        var entries = owner.Elements(kind).Where(element => Get(element, "name") == name).ToArray();
        if (entries.Length > 1)
        {
            return new AdventureCondition(label, "此人存有同名武學多筆。", AdventureStatus.Unknown);
        }
        var entry = entries.SingleOrDefault();
        int? actual = Number(Get(entry, "level"));
        if (entry is not null && actual is < 0 or null)
        {
            return new AdventureCondition(label, "無法判讀此人的武學等級。", AdventureStatus.Unknown);
        }
        string current = entry is null ? "未學" : $"{actual} 級";
        if (entry is not null)
        {
            string equipped = Get(entry, "equipped");
            current += equipped switch
            {
                "0" => "，啟用欄為 0（未啟用候選）",
                "" => "，啟用狀態未知",
                _ => $"，啟用欄為 {equipped}"
            };
        }
        string detail = current + SkillDefinitionDetail(kind, name);
        if (actual >= required)
        {
            return new AdventureCondition(label, detail, AdventureStatus.Met);
        }

        var candidates = definitions[kind].Where(element => Get(element, "name") == name).ToArray();
        AdventurePreparation? operation = null;
        if (allowPreparation && (kind is "sk" or "i") && required > 0 && candidates.Length == 1)
        {
            string preview = $"{Get(owner, "name")}的{name}從{(entry is null ? "未學" : $"{actual} 級")}調至 {required} 級";
            if (entry is null)
            {
                preview += "，新增時維持未啟用";
            }
            operation = new AdventurePreparation(kind, name, required.Value, preview);
        }
        if (operation is null && allowPreparation && (kind is "sk" or "i") && candidates.Length != 1)
        {
            detail += "。圖鑑缺少唯一的武學定義";
        }
        return new AdventureCondition(label, detail, AdventureStatus.Insufficient, operation);
    }

    private string SkillDefinitionDetail(string kind, string name)
    {
        var data = definitions[kind].FirstOrDefault(element => Get(element, "name") == name);
        return kind switch
        {
            "sk" when Get(data, "suit").Length > 0 => $"。外功適性代碼 {Get(data, "suit")}",
            "i" when data is not null => $"。內功表陰 {Get(data, "yin")}／陽 {Get(data, "yang")}",
            _ => ""
        };
    }

    private AdventureCondition CheckTalent(string name, bool includeExternal)
    {
        string label = $"天賦・{name}";
        if (role is null || name.Length == 0)
        {
            return new AdventureCondition(label, "未能辨識隊員或天賦。", AdventureStatus.Unknown);
        }
        if (Get(role, "talent").Split('#').Contains(name, StringComparer.Ordinal))
        {
            return new AdventureCondition(label, "角色自身天賦有此記錄。", AdventureStatus.Met);
        }
        if (!includeExternal)
        {
            return new AdventureCondition(label, "角色自身天賦未見此記錄。", AdventureStatus.Insufficient);
        }
        var equipped = role.Elements("e").ToArray();
        var itemSources = definitions["item"].Where(item => equipped.Any(entry => Get(entry, "n") == Get(item, "name")) &&
            (Get(item, "talent").Split('#').Contains(name, StringComparer.Ordinal) ||
             item.Elements("trigger").Any(trigger => GrantsTalent(trigger, name))))
            .Select(item => Get(item, "name"));
        var bonusSources = equipped.Where(item => item.Elements("t").Any(trigger => GrantsTalent(trigger, name)))
            .Select(item => $"{Get(item, "n")}附加詞綴");
        var innerSources = definitions["i"].Where(skill => role.Elements("i").Any(entry => Get(entry, "name") == Get(skill, "name")) &&
            skill.Elements("trigger").Any(trigger => GrantsTalent(trigger, name)))
            .Select(skill => $"{Get(skill, "name")}內功");
        string[] candidates = itemSources.Concat(bonusSources).Concat(innerSources).ToArray();
        string detail = candidates.Length > 0
            ? $"可能來源：{string.Join("、", candidates)}。啟用與觸發門檻待確認。"
            : "自身天賦未見。裝備、內功及其他遊戲效果仍待確認。";
        return new AdventureCondition(label, detail, AdventureStatus.Unknown);
    }

    private static bool GrantsTalent(XElement trigger, string talent) =>
        Get(trigger, "name") == "talent" && Get(trigger, "argvs").Split(',')[0] == talent;

    private AdventureCondition CheckEquipment(string name)
    {
        string label = $"穿戴・{name}";
        if (role is null || name.Length == 0)
        {
            return new AdventureCondition(label, "未能辨識隊員或裝備。", AdventureStatus.Unknown);
        }
        bool seen = role.Elements("e").Any(item => Get(item, "n") == name);
        return new AdventureCondition(label, seen ? "該隊員的穿戴欄有此記錄。" : "該隊員的穿戴欄未見此物。",
            seen ? AdventureStatus.Met : AdventureStatus.Insufficient);
    }

    private IReadOnlyList<AdventureGroup> ReadStory(string name, IEnumerable<XElement> stories, IEnumerable<XElement> triggers)
    {
        var groups = new List<AdventureGroup>();
        foreach (var story in stories)
        {
            var actions = story.Elements("action").ToArray();
            string[] effects = actions
                .Where(action => Get(action, "type") is "BATTLE" or "ITEM" or "GET_MONEY" or "COST_MONEY" or
                    "COST_ITEM" or "JOIN" or "FOLLOW" or "LEAVE" or "TEMP_JOIN" or "JOIN_TEMP" or "LEAVE_FOLLOW" or
                    "LEAVE_TEMP" or "NEWBIE" or "SET_TIME_KEY")
                .Select(action => $"{Get(action, "type")}・{Get(action, "value")}")
                .ToArray();
            var evidence = new List<AdventureCondition>
            {
                new($"劇情節點・{name}", $"存檔節點值 {SaveValue(name) ?? "未見"}。", AdventureStatus.Information)
            };
            foreach (string battle in actions.Where(action => Get(action, "type") == "BATTLE")
                .Select(action => Get(action, "value")).Distinct(StringComparer.Ordinal))
            {
                var records = save.Elements("b").Where(element => Get(element, "k") == battle).ToArray();
                string detail = records.Length == 1 ? $"存檔戰鬥欄 {Get(records[0], "v")}。" : "未見可唯一比對的存檔戰鬥欄。";
                evidence.Add(new AdventureCondition($"戰鬥紀錄・{battle}", detail, AdventureStatus.Information));
            }
            if (effects.Length > 0)
            {
                evidence.Add(new AdventureCondition("腳本內的動作",
                    string.Join(" ／ ", effects), AdventureStatus.Information));
            }
            groups.Add(new AdventureGroup("此劇情的紀錄", "腳本動作要在遊戲中執行，僅憑清單無法確認是否領獎或招募成功。", evidence));
            var results = story.Elements("result").ToArray();
            for (int index = 0; index < results.Length; index++)
            {
                var result = results[index];
                string key = Get(result, "ret");
                string target = Get(result, "value");
                string caption = key switch
                {
                    "win" => "需由遊戲判定戰鬥勝利。",
                    "lose" => "需由遊戲判定戰鬥落敗。",
                    _ => $"腳本結果鍵為 {key}，由遊戲決定是否採用這條路線。"
                };
                if (results.Count(branch => Get(branch, "ret") == key) > 1)
                {
                    caption += " 此結果鍵含多條路線，優先順序待確認。";
                }
                groups.Add(new AdventureGroup($"分支 {index + 1}・{target}",
                    caption, result.Elements("condition").Select(ReadStoryCondition).ToArray()));
            }
        }
        foreach (var trigger in triggers)
        {
            groups.Add(new AdventureGroup("全域觸發", "此組條件來自 globaltrigger.xml。",
                trigger.Elements("condition").Select(ReadStoryCondition).ToArray()));
        }
        return groups;
    }

    private IReadOnlyList<AdventureGroup> ReadTask(XElement task)
    {
        string route = string.Join(" → ", task.Elements("location").Select(element => Get(element, "name")));
        var finish = task.Elements("finish").SelectMany(element => element.Elements("condition"))
            .Select(ReadStoryCondition).ToArray();
        var groups = new List<AdventureGroup>
        {
            new("任務完成條件", $"{Get(task, "description")}。指引地點：{route}。", finish)
        };
        if (Get(task, "name") == "购买物品")
        {
            groups.Add(new AdventureGroup("參考備品", "遊戲檢查上方劇情節點。此處可檢查庫存，供玩家自行決定是否補足。",
                [CheckItem("小还丹", 5, false)]));
        }
        return groups;
    }

    private AdventureCondition ReadStoryCondition(XElement condition)
    {
        string type = Get(condition, "type");
        string value = Get(condition, "value");
        if (type.Contains('|') || value.Contains('|'))
        {
            return Unknown(condition, "複合關係待確認，請依原始條件查閱。");
        }
        switch (type)
        {
            case "have_item":
            case "not_have_item":
                var parts = value.Split('#');
                int? count = parts.Length == 1 ? 1 : parts.Length == 2 ? Number(parts[1]) : null;
                if (count is > 0 && parts[0].Length > 0)
                {
                    return CheckItem(parts[0], count.Value, type == "not_have_item");
                }
                break;
            case "have_money":
                return CheckMoney(value);
            case "should_finish":
            case "should_not_finish":
                return value.Contains('#')
                    ? Unknown(condition, "含分支參數，完成狀態待確認。")
                    : StoryRecord(value, type == "should_not_finish", type == "should_finish" ? "需有節點紀錄" : "需未完成節點");
            case "in_team":
            case "key_in_team":
            case "!in_team":
            case "not_in_team":
                return CheckTeam(value, type == "key_in_team", type is "!in_team" or "not_in_team");
            case "in_menpai":
                return CompareSaveText("門派", "menpai", value);
            case "game_mode":
                return CompareSaveText("遊戲模式", "mode", value);
            case "in_round":
                return CompareSaveText("周目", "round", value);
            case "exceed_day":
                string threshold = TimeGuide.DayBoundary(value)?.ToString(Rules.DateFormat, CultureInfo.InvariantCulture)
                    ?? "無法推算";
                return new AdventureCondition($"期限・{value} 日",
                    $"草稿日期 {SaveValue("date") ?? "未知"}。內建條件推算於 {threshold} 跨界。可在「時間與江湖」查詢。", AdventureStatus.Unknown);
            case "in_time":
            case "not_has_time_key":
                return new AdventureCondition($"時段或計時鍵・{value}",
                    $"草稿日期 {SaveValue("date") ?? "未知"}。原始條件 {type}。", AdventureStatus.Unknown);
            case "haogan_more_than":
            case "haogan_less_than":
                if (!value.Contains('#'))
                    return Unknown(condition, "此條件沒有列出好感對象，不能僅靠數字配對人物。");
                string subject = value.Split('#')[0];
                return Unknown(condition, $"候選好感鍵 HAOGAN{subject} 為 {SaveValue("HAOGAN" + subject) ?? "未見"}，適用對象與邊界待確認。");
            case "daode_more_than":
            case "daode_less_than":
                return Unknown(condition, $"草稿道德欄 {SaveValue("daode") ?? "未見"}，適用對象與邊界待確認。");
            case "zhoumu_greater_than":
                return Unknown(condition, $"草稿周目欄 {SaveValue("round") ?? "未見"}，邊界待確認。");
            case "skill_more_than":
            case "skill_less_than":
                return CheckStorySkill(condition);
            case "probability":
                return new AdventureCondition($"隨機條件・{value}", "實際結果由遊戲判定。", AdventureStatus.Unknown);
        }
        return Unknown(condition);
    }

    private AdventureCondition CheckStorySkill(XElement condition)
    {
        string[] parts = Get(condition, "value").Split('#');
        if (parts.Length != 3 || Number(parts[2]) is not int threshold)
        {
            return Unknown(condition);
        }
        var actors = save.Elements("Roles")
            .Where(element => Get(element, "key") == parts[0] || Get(element, "name") == parts[0]).ToArray();
        var actor = parts[0] == "主角" ? hero : actors.Length == 1 ? actors[0] : null;
        if (actor is null)
        {
            return Unknown(condition, "未能定位腳本指定的隊員。");
        }
        var skills = actor.Elements().Where(skill => (skill.Name.LocalName is "sk" or "i") && Get(skill, "name") == parts[1]).ToArray();
        string actorLabel = Get(actor, "name");
        string label = $"{actorLabel}・{parts[1]}（腳本門檻 {threshold} 級）";
        bool greater = Get(condition, "type") == "skill_more_than";
        int? current = skills.Length switch
        {
            0 => 0,
            1 => Number(Get(skills[0], "level")),
            _ => null
        };
        if (current is null || current < 0 || current == threshold || (skills.Length == 0 && !greater))
        {
            return new AdventureCondition(label,
                $"目前{(skills.Length == 0 ? "未學" : $"{current?.ToString() ?? "未知"} 級")}。原始條件 {Get(condition, "type")}。缺學或恰達門檻時的規則待確認。",
                AdventureStatus.Unknown);
        }
        if (greater ? current > threshold : current < threshold)
        {
            return new AdventureCondition(label, $"目前 {current} 級。", AdventureStatus.Met);
        }
        return new AdventureCondition(label,
            $"目前{(skills.Length == 0 ? "未學" : $"{current} 級")}。臨界值待確認，可回主介面查看此人的武學。",
            AdventureStatus.Insufficient);
    }

    private AdventureCondition CheckMoney(string raw)
    {
        if (Number(raw) is not int required || required < 0)
        {
            return new AdventureCondition("銀兩門檻", $"原始條件 {raw} 未辨識。", AdventureStatus.Unknown);
        }
        string label = $"銀兩至少 {required:N0}";
        if (Number(SaveValue("money") ?? "") is not int count || count < 0)
        {
            return new AdventureCondition(label, "草稿銀兩欄未能判讀。", AdventureStatus.Unknown);
        }
        return count >= required
            ? new AdventureCondition(label, $"草稿有 {count:N0} 兩。", AdventureStatus.Met)
            : new AdventureCondition(label, $"草稿有 {count:N0} 兩。", AdventureStatus.Insufficient,
                new AdventurePreparation("money", "", required, $"銀兩從 {count:N0} 兩補至 {required:N0} 兩"));
    }

    private AdventureCondition CheckItem(string name, int required, bool negative)
    {
        string label = negative ? $"背包少於 {required} 件・{name}" : $"背包至少 {required} 件・{name}";
        long count = 0;
        var items = save.Elements("i").Where(item => Get(item, "n") == name).ToArray();
        foreach (var item in items)
        {
            if (Number(Get(item, "c")) is not int amount || amount < 0)
            {
                return new AdventureCondition(label, "背包有同名紀錄無法判讀件數。", AdventureStatus.Unknown);
            }
            count += amount;
        }
        string detail = $"草稿背包有 {count:N0} 件。";
        if (negative ? count < required : count >= required)
        {
            return new AdventureCondition(label, detail, AdventureStatus.Met);
        }
        var candidates = definitions["item"].Where(element => Get(element, "name") == name).ToArray();
        bool canAdd = candidates.Length == 1 && Catalog.MayAdd(candidates[0]);
        bool canStack = candidates.Length == 1 && (Catalog.IsGear(candidates[0])
            ? required - count == 1
            : items.Length <= 1 && items.All(item => !item.HasElements && Number(Get(item, "c")) is > 0));
        var operation = !negative && canAdd && canStack
            ? new AdventurePreparation("item", name, required, $"背包的{name}從 {count:N0} 件補到 {required:N0} 件")
            : null;
        if (!negative && operation is null)
        {
            detail += " 目前圖鑑或背包列無法安全補足。";
        }
        return new AdventureCondition(label, detail, AdventureStatus.Insufficient, operation);
    }

    private AdventureCondition CheckTeam(string value, bool byKey, bool inverted)
    {
        string field = byKey ? "key" : "name";
        string label = $"{(inverted ? "需未入隊" : "需有隊友")}・{value}";
        if (value.Length == 0)
        {
            return new AdventureCondition(label, "缺少隊友識別資料。", AdventureStatus.Unknown);
        }
        int members = save.Elements("Roles").Count(element => Get(element, field) == value);
        bool follows = save.Elements("Follows").Any(element => Get(element, field) == value);
        bool temporary = save.Elements("Temps").Any(element => Get(element, field) == value);
        string detail = $"正式隊員 {members} 人，跟隨者{(follows ? "有" : "未見")}，暫存人物{(temporary ? "有" : "未見")}。";
        AdventureStatus status = !byKey && members > 1 ? AdventureStatus.Unknown
            : (members == 0) == inverted ? AdventureStatus.Met : AdventureStatus.Insufficient;
        return new AdventureCondition(label, detail, status);
    }

    private AdventureCondition StoryRecord(string value, bool inverted, string label)
    {
        string? raw = value.Length > 0 ? SaveValue(value) : null;
        return raw is null
            ? new AdventureCondition($"{label}・{value}", "草稿未見可判讀的節點紀錄。", AdventureStatus.Unknown)
            : new AdventureCondition($"{label}・{value}", $"存檔節點值 {raw}。", inverted ? AdventureStatus.Insufficient : AdventureStatus.Met);
    }

    private AdventureCondition CompareSaveText(string label, string key, string value)
    {
        string? actual = SaveValue(key);
        return new AdventureCondition($"{label}・{value}", $"草稿值 {actual ?? "未見"}。",
            actual is null || value.Length == 0 ? AdventureStatus.Unknown
                : actual == value ? AdventureStatus.Met : AdventureStatus.Insufficient);
    }

    private string? SaveValue(string key)
    {
        var matches = save.Elements("k").Where(element => Get(element, "k") == key).Take(2).ToArray();
        return matches.Length == 1 && Get(matches[0], "v").Length > 0 ? Get(matches[0], "v") : null;
    }

    private static AdventureCondition Unknown(XElement condition, string detail = "判定方式仍待確認。") =>
        new($"原始條件・{Get(condition, "type")} = {Get(condition, "value")}", detail, AdventureStatus.Unknown);
}
