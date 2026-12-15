using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;
using System.Xml.Linq;
using static JinYongX.Rules;

namespace JinYongX;

internal sealed record WorkshopDefinition(string File, string Element, string Title)
{
    public static readonly WorkshopDefinition Items = new("items.xml", "item", "道具");
    public static readonly WorkshopDefinition Skills = new("skills.xml", "skill", "外功");
    public static readonly WorkshopDefinition Internals = new("internal_skills.xml", "internal_skill", "內功");
    public static readonly WorkshopDefinition Specials = new("special_skills.xml", "special_skill", "特殊技能");
    public static readonly WorkshopDefinition[] All = [Items, Skills, Internals, Specials];
    public string? SkillKind => this == Skills ? "sk" : this == Internals ? "i" : this == Specials ? "sp" : null;
}

internal sealed record WorkshopField(string Id, int Node, string Attribute, string Label, string Original,
    string Rule = "", string Hint = "", string? Effect = null, bool Condition = false);

internal sealed record WorkshopDraft(int Schema, string File, string SourceSha256, string Key, string? NewKey,
    Dictionary<string, string> Values,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<WorkshopEffect>? Effects = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<ItemSkill>? Skills = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<SkillBonus>? Bonuses = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int[]? RemovedTriggers = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool FromBlank = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool NewSkillOnly = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MoveSource[]? Creator = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ManualOptions? Manual = null);

internal sealed record WorkshopChange(string Label, string Before, string After);

internal sealed partial class WorkshopTable
{
    private static readonly Dictionary<string, string> ItemFields = new()
    {
        ["desc"] = "說明", ["type"] = "類別代碼", ["level"] = "品級", ["price"] = "基礎表價",
        ["cd"] = "冷卻", ["talent"] = "天賦", ["pic"] = "圖示引用", ["drop"] = "隨機掉落"
    };

    private static readonly Dictionary<string, string> ItemAdvancedFields = new()
    {
        ["buff"] = "附加狀態（buff）", ["parameters"] = "額外參數（parameters）",
        ["box"] = "箱子參數（box）", ["round"] = "回合參數（round）", ["CanzhangSkill"] = "殘章武學（CanzhangSkill）"
    };

    private static readonly Dictionary<string, string> SkillFields = new()
    {
        ["basepower"] = "基礎威力", ["step"] = "威力成長", ["cd"] = "冷卻", ["suit"] = "適性",
        ["tiaohe"] = "調和", ["buff"] = "附加效果", ["hard"] = "難度", ["info"] = "說明"
    };

    private static readonly Dictionary<string, string> InternalFields = new()
    {
        ["attack"] = "攻擊增幅", ["defence"] = "防禦增幅", ["critical"] = "基礎暴擊率增幅",
        ["yang"] = "陽性", ["yin"] = "陰性", ["hard"] = "難度", ["info"] = "說明"
    };

    private static readonly Dictionary<string, string> RangeFields = new()
    {
        ["castsize"] = "攻擊距離", ["coversize"] = "範圍大小", ["covertype"] = "範圍形狀"
    };

    private static readonly Dictionary<string, string> SpecialFields = new()
    {
        ["costball"] = "怒氣消耗", ["costMp"] = "內力消耗", ["cd"] = "冷卻",
        ["hitself"] = "作用自身", ["buff"] = "附加效果", ["info"] = "說明"
    };

    private static readonly Dictionary<string, string> SkillChildFields = new()
    {
        ["lv"] = "觸發等級", ["level"] = "等級", ["requirelv"] = "所需等級", ["costball"] = "怒氣消耗",
        ["cd"] = "冷卻", ["power"] = "威力", ["poweradd"] = "威力加成", ["buff"] = "附加效果",
        ["hard"] = "難度", ["info"] = "說明"
    };

    private readonly byte[] original;
    private readonly XDocument document;
    private readonly Dictionary<string, XElement[]> rows;
    private readonly Lazy<XDocument?> resources;
    private readonly Lazy<XDocument?> roles;
    private readonly Lazy<XDocument?> battles;

    public WorkshopTable(string scriptsDir, WorkshopDefinition definition)
    {
        ScriptsDir = Path.GetFullPath(scriptsDir);
        Definition = definition;
        original = File.ReadAllBytes(Path.Combine(ScriptsDir, definition.File));
        SourceSha256 = Convert.ToHexString(SHA256.HashData(original));
        document = ReadXml(original);
        if (document.Root?.Name != "root") throw new InvalidDataException($"無法辨認 {definition.File} 的根節點。");
        rows = document.Root.Elements(definition.Element)
            .Where(row => !string.IsNullOrEmpty((string?)row.Attribute("name")))
            .GroupBy(row => (string)row.Attribute("name")!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
        if (rows.Count == 0) throw new InvalidDataException($"{definition.File} 沒有可辨認的定義。");
        resources = new(() => OptionalTable("resource.xml"));
        roles = new(() => OptionalTable("roles.xml"));
        battles = new(() => OptionalTable("battles.xml"));
    }

    public string ScriptsDir { get; }
    public WorkshopDefinition Definition { get; }
    public string SourceSha256 { get; }
    internal IEnumerable<XElement> Entries => rows.Values.SelectMany(group => group).Select(row => new XElement(row));

    internal IEnumerable<string> BuffNames => resources.Value?.Root?.Elements("resource")
        .Select(node => node.Attr("key")).Where(key => key.StartsWith("buff.", StringComparison.Ordinal))
        .Select(key => key[5..]) ?? [];

    internal IEnumerable<string> AoyiNames => OptionalTable("aoyis.xml")?.Root?.Elements("aoyi")
        .Select(node => node.Attr("name")) ?? [];

    public List<WorkshopEffect> Effects(string key) =>
        Definition == WorkshopDefinition.Items ? ItemDesign.Read(Row(key)) : [];

    public List<ItemSkill> ItemSkills(string key) =>
        Definition == WorkshopDefinition.Items ? ItemSkillDesign.Read(Row(key)) : [];

    public string[] Search(string query)
    {
        return rows.Keys.Where(key => GameXml.Matches(key, query))
            .Order(StringComparer.CurrentCulture).ToArray();
    }

    public string[] KnownUsers(string key, out string status)
    {
        if (Definition == WorkshopDefinition.Items)
        {
            status = "共用道具定義，可能影響使用相同名稱鍵的各槽道具及新取得的同款道具。";
            return [];
        }

        if (roles.Value?.Root is not XElement root)
        {
            status = "無法讀取角色表。隊友、NPC 及敵方可能使用同一招式。";
            return [];
        }

        string container = Path.GetFileNameWithoutExtension(Definition.File);
        string child = Definition == WorkshopDefinition.Specials ? "skill" : Definition.Element;
        var templates = root.Elements("role")
            .Where(role => role.Element(container)?.Elements(child)
                .Any(skill => (string?)skill.Attribute("name") == key) == true).ToArray();
        var templateKeys = templates.Select(role => (string?)role.Attribute("key")).OfType<string>().ToHashSet();
        var enemies = battles.Value?.Root?.Elements("battle").SelectMany(battle => battle.Elements("roles").Elements("role"))
            .Where(role => (string?)role.Attribute("team") == "2")
            .Select(role => (string?)role.Attribute("key")).OfType<string>().Where(templateKeys.Contains).ToHashSet();
        status = $"角色表找到 {templates.Length} 份同招角色範本。所有使用同招的角色都可能受影響，包含存檔中後來學會的角色及敵方。";
        return templates.Select(role =>
        {
            string? roleKey = (string?)role.Attribute("key");
            string? roleName = (string?)role.Attribute("name");
            return $"{roleName}（{roleKey}）{(roleKey is not null && enemies?.Contains(roleKey) == true ? "　見於戰鬥第 2 隊" : "")}";
        }).ToArray();
    }

    public IReadOnlyList<WorkshopField> Fields(string key, bool fromBlank = false, MoveSource[]? creator = null)
    {
        XElement row = SkillBasis(key, creator);
        if (fromBlank) row = BlankItem(row);
        var fields = new List<WorkshopField>();
        void AddRange(XElement node, int index, string prefix)
        {
            foreach (var (attribute, label) in RangeFields)
            {
                string id = index < 0 ? attribute : $"{index}/{attribute}";
                bool optional = node.Name == "skill" || node.Name == "level" && attribute != "covertype";
                fields.Add(new(id, index, attribute, $"{prefix} · {label}", node.Attr(attribute),
                    optional ? "optional-range" : "range"));
            }
        }
        if (Definition == WorkshopDefinition.Skills || Definition == WorkshopDefinition.Specials)
            AddRange(row, -1, Definition == WorkshopDefinition.Skills ? "普通招式" : "特殊技能");
        var names = Definition == WorkshopDefinition.Items ? ItemFields :
            Definition == WorkshopDefinition.Skills ? SkillFields :
            Definition == WorkshopDefinition.Specials ? SpecialFields : InternalFields;
        foreach ((string attribute, string label) in names)
        {
            if (row.Attribute(attribute) != null || attribute == "drop")
                fields.Add(new(attribute, -1, attribute, label, row.Attr(attribute), RootRule(attribute), RootHint(attribute)));
        }
        if (Definition == WorkshopDefinition.Items)
            foreach ((string attribute, string label) in ItemAdvancedFields)
                fields.Add(new(attribute, -1, attribute, label, row.Attr(attribute),
                    attribute is "box" or "round" ? "optional-integer" : "", RootHint(attribute)));

        foreach (var (node, index) in row.Elements().Select((node, index) => (node, index)))
        {
            string? effect = (string?)node.Attribute("name");
            string display = Workshop.EffectDisplay(effect ?? "");
            string? prefix = node.Name.LocalName switch
            {
                "trigger" => $"效果 {index + 1} · {display}",
                "require" => $"條件 {index + 1} · {display}",
                "level" => $"分級 {index + 1}",
                "unique" => $"絕技 {index + 1} · {effect}",
                _ => null
            };
            if (prefix is null || node.Name.Namespace != XNamespace.None) continue;
            if (Definition != WorkshopDefinition.Items && node.Name.LocalName is "unique" or "level")
                AddRange(node, index, node.Name == "level" ? $"第 {node.Attr("level")} 級" : $"絕技 · {effect}");
            foreach (XAttribute attribute in node.Attributes().Where(attribute => attribute.Name.Namespace == XNamespace.None))
            {
                string attr = attribute.Name.LocalName;
                string id = $"{index}/{attr}";
                if (node.Name == "unique" && attr == "name")
                    fields.Add(new(id, index, attr, $"{prefix} · 名稱", attribute.Value, "unique"));
                else if (attr == "argvs")
                {
                    string rule = ParameterRule(node, effect);
                    string hint = rule switch
                    {
                        "integer" when effect is "AddHp" or "AddMp" => "1 個整數參數（遊戲表原始數值）",
                        "integer" when effect is "RecoverHp" or "RecoverMp" => "1 個整數參數（結算單位待實測）",
                        "pair" => "2 個整數參數，以半形逗號分隔",
                        _ => "沿用原參數格式（結算方式待實測）"
                    };
                    fields.Add(new(id, index, attr, $"{prefix} · 參數", attribute.Value, rule, hint, effect, node.Name == "require"));
                }
                else if (Definition != WorkshopDefinition.Items && SkillChildFields.TryGetValue(attr, out var label))
                {
                    fields.Add(new(id, index, attr, $"{prefix} · {label}", attribute.Value, RootRule(attr)));
                }
            }
        }
        return fields;
    }

    public string SourceXml(string key, MoveSource[]? creator = null) => SkillBasis(key, creator).ToString();

    public IReadOnlyList<WorkshopChange> Preview(WorkshopDraft draft) => Prepare(draft).Changes;

    public string PreviewXml(WorkshopDraft draft) => Prepare(draft).Row.ToString();

    // 此流程只有進度快照與私有圖鑑，不持有 SaveStore 或主視窗的草稿。
    public string Trial(WorkshopDraft draft, byte[] snapshot, int actor, int count)
    {
        if (Definition != WorkshopDefinition.Items || draft.NewKey is not string name)
            throw new InvalidOperationException("請在道具表勾選「複製為新品」並填入新名稱。");
        var (item, _) = Prepare(draft);
        string type = item.Attr("type");
        Check((type == "0" || Catalog.IsGear(item)) && Row(draft.Key).Attr("type") == type,
            "試放限沿用範本類別的消耗品、兵器、防具或飾品。");
        Check(count > 0 && (type == "0" || count == 1), "消耗品數量需為正整數，裝備一次試放一件。");
        CheckSource();
        var book = new Catalog(ScriptsDir, null);
        Check(book.Items.ContainsKey(draft.Key) && book.Items.TryAdd(name, item), "圖鑑範本缺失或名稱重複。");
        var trial = new SaveDraft(snapshot);
        var start = trial.Root;
        var person = Role(start, actor);
        Check(!start.Descendants().Any(node => node.Attr("n") == name),
            "此進度已有同名物品或未辨識的同名引用，請改用其他名稱。");
        var log = new StringBuilder();
        log.AppendLine($"試放對象　{Identity(person)}　｜　原品　{draft.Key}　｜　新品　{name}");
        log.AppendLine(book.Explain(name)).AppendLine();
        void Apply(Change change)
        {
            trial.Apply(change);
            trial = new SaveDraft(trial.Encode());
        }
        int BagRow() => trial.Root.Elements("i").Select((node, i) => (node, i)).Single(p => p.node.Attr("n") == name).i;
        Apply(CharacterEdits.Item(start, book, name, -1, count));
        var added = trial.Root.Elements("i").ElementAt(BagRow());
        Check(Number(added.Attr("c")) == count, "試放數量核對失敗。");
        if (type == "0")
        {
            Apply(CharacterEdits.Item(trial.Root, book, name, BagRow(), count - 1));
            var left = trial.Root.Elements("i").SingleOrDefault(x => x.Attr("n") == name);
            Check(count == 1 ? left == null : left != null && Number(left.Attr("c")) == count - 1, "扣除後數量不符。");
            log.AppendLine($"試放後模擬扣除一件　0 → {count} → {count - 1}。未模擬實際療效或冷卻。");
        }
        else
        {
            var wear = CharacterEdits.Equip(trial.Root, book, actor, BagRow(), true);
            Apply(wear);
            var worn = Role(trial.Root, actor).Elements("e").ToList();
            int index = worn.FindIndex(x => x.Attr("n") == name);
            Check(index >= 0 && trial.Root.Elements("i").All(x => x.Attr("n") != name), "穿戴狀態不符。");
            var remove = CharacterEdits.Equip(trial.Root, book, actor, index, false);
            Apply(remove);
            Check(XNode.DeepEquals(added, trial.Root.Elements("i").ElementAt(BagRow())), "卸下的裝備與試放物品不同。");
            log.AppendLine(wear.Summary).AppendLine(remove.Summary);
        }
        // 換下舊裝備會移動容器，以完整單件資料核對總量與詞綴。
        string[] Inventory(XElement root) => root.Elements("i").Concat(Role(root, actor).Elements("e"))
            .Where(x => x.Attr("n") != name).Select(x => new XElement(x) { Name = "i" }.ToString(SaveOptions.DisableFormatting))
            .Order(StringComparer.Ordinal).ToArray();
        Check(Inventory(start).SequenceEqual(Inventory(trial.Root)), "其他物品或詞綴核對不符。");
        var team = start.Elements("Roles").ToArray();
        for (int i = 0; i < team.Length; i++)
            if (i != actor) Check(XNode.DeepEquals(team[i], Role(trial.Root, i)), "未選隊員的資料不符。");
        CheckSource();
        return log.AppendLine().Append("副本編碼與重讀通過，其他物品、詞綴與隊友已核對。試放結果已丟棄，主畫面草稿與遊戲均未變更。").ToString();
    }

    internal byte[] Candidate(WorkshopDraft draft, bool appendItem = false) => Candidates([draft], appendItem);

    internal byte[] Candidates(IReadOnlyList<WorkshopDraft> drafts, bool appendItem)
    {
        CheckSource();
        var output = new XDocument(document);
        var targets = new HashSet<string>(StringComparer.Ordinal);
        if (drafts.Count == 0) throw new InvalidOperationException("請先暫存道具。");
        foreach (var draft in drafts)
        {
            string name = draft.NewKey ?? draft.Key;
            if (!targets.Add(name)) throw new InvalidDataException($"「{name}」重複出現在同一批。");
            ApplyDraft(output, draft, appendItem);
        }
        return EncodeTable(output);
    }

    private void ApplyDraft(XDocument output, WorkshopDraft draft, bool appendItem)
    {
        var (updated, changes) = Prepare(draft);
        if (changes.Count == 0) throw new InvalidOperationException("沒有可匯出的變更。");
        XElement source = output.Root!.Elements(Definition.Element)
            .Single(row => (string?)row.Attribute("name") == draft.Key);
        if (draft.NewKey is null)
            source.ReplaceWith(updated);
        else if (Definition.SkillKind != null || appendItem)
        {
            // 新武學及直接儲存的新品放在表尾，保留原有排列位置。
            var last = output.Root!.Elements(Definition.Element).Last();
            if (last.PreviousNode is XText indent && string.IsNullOrWhiteSpace(indent.Value))
                last.AddAfterSelf(new XText(indent.Value), updated);
            else last.AddAfterSelf(updated);
        }
        else if (source.PreviousNode is XText whitespace && string.IsNullOrWhiteSpace(whitespace.Value))
            source.AddAfterSelf(new XText(whitespace.Value), updated);
        else
            source.AddAfterSelf(updated);
    }

    internal byte[] RenameOrRemove(string name, string? replacement)
    {
        if (Definition != WorkshopDefinition.Items) throw new InvalidDataException("僅適用道具表。");
        CheckSource();
        var output = new XDocument(document);
        var current = Row(name);
        var target = output.Root!.Elements("item").Single(row => row.Attr("name") == name);
        if (replacement == null) target.Remove();
        else
        {
            var draft = new WorkshopDraft(1, Definition.File, SourceSha256, name, replacement, []);
            var renamed = Prepare(draft).Row;
            renamed.SetAttributeValue("drop", (string?)current.Attribute("drop"));
            target.ReplaceWith(renamed);
        }
        return EncodeTable(output);
    }

    private byte[] EncodeTable(XDocument output)
    {
        using var data = new MemoryStream();
        using (var writer = XmlWriter.Create(data, new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(original.AsSpan().StartsWith(Encoding.UTF8.GetPreamble())),
            OmitXmlDeclaration = document.Declaration is null,
            NewLineChars = Encoding.UTF8.GetString(original).Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n"
        }))
            output.Save(writer);
        var bytes = data.ToArray();
        if (!XNode.DeepEquals(output, ReadXml(bytes))) throw new IOException("測試表重讀結果與預覽不同。");
        return bytes;
    }

    public string Export(WorkshopDraft draft, string parentDir)
    {
        var (updated, changes) = Prepare(draft);
        string parent = RequireExportParent(parentDir);
        byte[] candidate = Candidate(draft);
        string token = Guid.NewGuid().ToString("N");
        string staging = Path.Combine(parent, $".JinYongX-Workshop-{token}.pending");
        string destination = Path.Combine(parent, $"JinYongX-Workshop-{token}");
        Directory.CreateDirectory(staging);
        try
        {
            Directory.CreateDirectory(Path.Combine(staging, "Scripts"));
            Directory.CreateDirectory(Path.Combine(staging, "Original", "Scripts"));
            string candidateFile = Path.Combine(staging, "Scripts", Definition.File);
            string backupFile = Path.Combine(staging, "Original", "Scripts", Definition.File);
            File.WriteAllBytes(backupFile, original);
            if (FileSha256(backupFile) != SourceSha256) throw new IOException("原表副本核對失敗。");

            File.WriteAllBytes(candidateFile, candidate);
            if (!candidate.AsSpan().SequenceEqual(File.ReadAllBytes(candidateFile))) throw new IOException("匯出測試表核對失敗。");

            string receipt = $"""
                金庸群俠傳 X｜SSWS V19 測試表

                範本 {draft.Key}
                目標 {draft.NewKey ?? draft.Key}
                表格 Scripts/{Definition.File}
                來源 SHA-256 {SourceSha256}
                測試表 SHA-256 {FileSha256(candidateFile)}
                圖示依賴 {(string?)updated.Attribute(Definition == WorkshopDefinition.Items ? "pic" : "icon") ?? "沿用範本設定"}

                內容已通過檔案重讀核對。遊戲載入、新鍵辨識、實際效果及進度持有皆待實測。
                此目錄包含一張測試表與設計稿，使用隔離測試安裝前須先核對版本、資源依賴和載入來源。
                若在隔離環境使用過新品或新武功，先在測試進度移除新增項目及其引用並另存重讀，再以 Original/Scripts 內的原表還原該測試環境。
                若只測過共用參數，使用同一原表副本還原後完整重開該測試環境，再核對效果。
                如只做檔案檢查，保留設計稿後即可移除整個匯出目錄。

                變更
                {string.Join(Environment.NewLine, changes.Select(change => $"{change.Label}　{change.Before} → {change.After}"))}
                """;
            File.WriteAllText(Path.Combine(staging, "README.txt"), receipt, new UTF8Encoding(true));
            File.WriteAllText(Path.Combine(staging, "design.jxdraft.json"), Serialize(draft));
            CheckSource();
            Directory.Move(staging, destination);
            return destination;
        }
        catch
        {
            DeleteStaging(staging);
            throw;
        }
    }

    public void SaveDraft(string path, WorkshopDraft draft)
    {
        Prepare(draft);
        path = Path.GetFullPath(path);
        if (!path.EndsWith(".jxdraft.json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("設計稿請使用 .jxdraft.json 副檔名。");
        RequireExportParent(Path.GetDirectoryName(path)!);
        string temporary = Path.Combine(Path.GetDirectoryName(path)!, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream))
                writer.Write(Serialize(draft));
            File.Move(temporary, path, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public static WorkshopDraft ReadDraft(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > 4 * 1024 * 1024) throw new InvalidDataException("設計稿檔案過大。");
        WorkshopDraft? draft = JsonSerializer.Deserialize<WorkshopDraft>(stream);
        if (draft is null || draft.Schema != 1 || draft.Values is null)
            throw new InvalidDataException("無法辨認此設計稿版本。");
        return draft;
    }

    private (XElement Row, List<WorkshopChange> Changes) Prepare(WorkshopDraft draft)
    {
        if (draft.Schema != 1 || draft.File != Definition.File || draft.SourceSha256 != SourceSha256)
            throw new InvalidDataException("設計稿與本次開啟的來源表版本不同，請選用相符的 Scripts。");
        if ((draft.Effects is not null || draft.Skills is not null) && Definition != WorkshopDefinition.Items)
            throw new InvalidDataException("只有道具表支援編輯效果、條件及附帶技能清單。");
        if ((draft.Creator != null && !draft.NewSkillOnly) ||
            (draft.NewSkillOnly && (Definition.SkillKind == null || draft.NewKey is null)))
            throw new InvalidDataException("自創武功須使用獨立的武學名稱，不能取代範本。");
        if (draft.FromBlank && (Definition != WorkshopDefinition.Items || draft.NewKey is null))
            throw new InvalidDataException("從空白建立的設計稿須使用道具表及獨立新品名稱。");

        XElement source = SkillBasis(draft.Key, draft.Creator);
        XElement basis = draft.FromBlank ? BlankItem(source) : source;
        XElement update = new(basis);
        var changes = new List<WorkshopChange>();
        if (draft.NewKey is string newKey)
        {
            bool item = Definition == WorkshopDefinition.Items;
            if (string.IsNullOrWhiteSpace(newKey) || newKey != newKey.Trim() ||
                newKey.Any(char.IsControl) || newKey.IndexOfAny(['#', ',', '|']) >= 0)
                throw new InvalidDataException("請填寫新名稱鍵，避免前後空白、換行及 #、,、|。");
            XmlConvert.VerifyXmlChars(newKey);
            if (!item) CheckSkillName(newKey);
            else if (rows.Keys.Any(key => string.Equals(key, newKey, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException($"「{newKey}」已是來源表的道具名稱鍵。");
            update.SetAttributeValue("name", newKey);
            changes.Add(new(item ? "新品名稱鍵" : "新武功名稱鍵", draft.FromBlank ? "（新增）" : draft.Key, newKey));
            if (item) update.SetAttributeValue("drop", "false");
        }

        var fields = Fields(draft.Key, draft.FromBlank, draft.Creator).ToDictionary(field => field.Id, StringComparer.Ordinal);
        XElement[] children = update.Elements().ToArray();
        foreach ((string id, string value) in draft.Values)
        {
            if (!fields.TryGetValue(id, out WorkshopField? field) || value is null)
                throw new InvalidDataException($"來源範本沒有可編輯欄位「{id}」。");
            if (Definition == WorkshopDefinition.Items && field.Node >= 0 && ItemDesign.IsEffect(children[field.Node]))
            {
                if (draft.Effects is not null)
                    throw new InvalidDataException("同一份道具設計稿不可同時指定舊版子列參數及新版效果清單。");
                continue; // 由 ItemDesign 依原始列號套用舊稿，再處理新品的自身條件。
            }
            if (value == field.Original && field.Rule != "drop") continue;
            Validate(field, value);
            XElement element = field.Node < 0 ? update : children[field.Node];
            element.SetAttributeValue(field.Attribute,
                value.Length == 0 && (field.Rule == "optional-range" ||
                    Definition == WorkshopDefinition.Items && field.Node < 0 && ItemAdvancedFields.ContainsKey(field.Attribute))
                    ? null : value);
            if (Definition == WorkshopDefinition.Internals && id is "attack" or "defence" or "critical")
            {
                static string Describe(string raw) => EffectGuide.Percent(raw) is string percent
                    ? $"{percent}%（係數 {raw}）" : raw;
                changes.Add(new(field.Label, Describe(field.Original), Describe(value)));
            }
            else if (field.Rule is "range" or "optional-range")
            {
                string Display(string text) => text == "" ? "遊戲預設" :
                    field.Attribute == "covertype" ? SkillRange.ShapeName(text) : text + " 格";
                string label = field.Node >= 0 && children[field.Node].Name == "unique"
                    ? $"絕技 · {draft.Values.GetValueOrDefault($"{field.Node}/name", children[field.Node].Attr("name"))} · {RangeFields[field.Attribute]}"
                    : field.Label;
                changes.Add(new(label, Display(field.Original), Display(value)));
            }
            else if (field.Rule != "drop") changes.Add(new(field.Label, field.Original, value));
        }
        if (Definition == WorkshopDefinition.Items)
        {
            if (draft.Bonuses != null || draft.RemovedTriggers != null) throw new InvalidDataException("道具不可使用武學分級效果。");
            string? originalDrop = (string?)basis.Attribute("drop");
            string? drop = (string?)update.Attribute("drop");
            if (drop != null && originalDrop != drop)
                changes.Add(new(draft.NewKey == null ? "隨機掉落" : "新品掉落旗標", originalDrop ?? "（未設定）", drop));
            else if (draft.NewKey != null && drop == "true")
                changes.Add(new("新品掉落旗標", "false（新品預設）", "true"));
            ItemDesign.Apply(update, draft, changes);
            CheckCommunityEffects(basis, update);
            CheckTeachingChanges(basis, update);
            if (draft.Skills is not null)
                ItemSkillDesign.Apply(update, draft.Skills, changes, document.Root!, OptionalTable);
            // 例如交換內容與附加欄位均相同的兩列，實際定義不會改變。
            if ((draft.Effects is not null || draft.Skills is not null) && XNode.DeepEquals(source, update)) changes.Clear();
        }
        else
        {
            ValidateSkill(source, update, draft, changes);
            if (draft.Creator != null) CheckCreatedSkill(update, changes);
        }
        return (update, changes);
    }

    private void Validate(WorkshopField field, string value)
    {
        XmlConvert.VerifyXmlChars(value);
        bool Integer(string input) => int.TryParse(input, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _);
        bool IsDecimal(string input) =>
            decimal.TryParse(input, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _);
        switch (field.Rule)
        {
            case "optional-range" when value.Length == 0:
                break;
            case "range" or "optional-range":
                if (field.Attribute == "covertype")
                {
                    if (!SkillRange.Shapes.ContainsKey(value) && !(value == "-1" && field.Rule == "optional-range"))
                        throw new InvalidDataException($"{field.Label}請選擇支援的形狀。");
                }
                else if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                    throw new InvalidDataException($"{field.Label}請填寫 0 以上的整數格數。");
                break;
            case "unique" when !ValidSkillKey(value):
                throw new InvalidDataException("絕技名稱不可為空或包含分隔符號。");
            case "flag" when value is not ("0" or "1"):
                throw new InvalidDataException($"{field.Label}請輸入 0 或 1。");
            case "integer" when !Integer(value):
                throw new InvalidDataException($"{field.Label}請輸入整數。");
            case "optional-integer" when value.Length != 0 && !Integer(value):
                throw new InvalidDataException($"{field.Label}請留空或輸入整數。");
            case "decimal" when !IsDecimal(value):
                throw new InvalidDataException($"{field.Label}請以半形數字及小數點輸入。");
            case "pair" when value.Split(',') is not { Length: 2 } pair || !pair.All(Integer):
                throw new InvalidDataException($"{field.Label}請輸入兩個以半形逗號分隔的整數。");
            case "type" when !ItemTypes().Contains(value, StringComparer.Ordinal):
                throw new InvalidDataException("類別代碼請使用 0 至 14，或來源道具表已有的代碼。");
            case "drop" when value is not ("true" or "false"):
                throw new InvalidDataException("隨機掉落請填 true 或 false。");
            case "pic" when resources.Value?.Root is null:
                throw new InvalidDataException("無法讀取圖示資源表，可沿用原圖示。");
            case "pic" when !resources.Value!.Root!.Elements("resource")
                .Any(row => (string?)row.Attribute("key") == value && !string.IsNullOrEmpty((string?)row.Attribute("value"))):
                throw new InvalidDataException("新圖示引用須對應來源資源表中的有效鍵。");
        }
    }

    private static string RootRule(string attr) => attr switch
    {
        "type" => "type",
        "drop" => "drop",
        "pic" => "pic",
        "hitself" => "flag",
        "costMp" or "level" or "cd" or "price" or "tiaohe" or "lv" or "requirelv" or "costball" or
            "hard" => "integer",
        "basepower" or "step" or "suit" or "attack" or "defence" or "critical" or "yang" or "yin" or
            "power" or "poweradd" => "decimal",
        _ => ""
    };

    private string RootHint(string attr) => attr switch
    {
        "type" => "支援 0 至 14。選單會標示來源表未見的類別代碼。",
        "hitself" => "沿用原表代碼 0 或 1",
        "buff" when Definition == WorkshopDefinition.Items => "留空可省略。道具欄位格式及作用須在遊戲內確認。",
        "buff" => "名稱.強度.回合.機率，多項用 # 分隔",
        "box" or "round" => "留空可省略，輸入時須為整數。作用須在遊戲內確認。",
        "parameters" or "CanzhangSkill" => "留空可省略。請填寫遊戲所需的原文參數。",
        "price" => "遊戲道具表的基礎價格",
        "drop" => "true 允許隨機掉落，false 關閉。新品預設關閉。",
        "talent" => "多個天賦以 # 分隔",
        "pic" => "填寫 resource.xml 中的資源鍵",
        _ => "遊戲表原始值"
    };

    private static string ParameterRule(XElement node, string? effect) =>
        (node.Name.LocalName, effect) switch
        {
            ("trigger", "AddHp" or "AddMp" or "RecoverHp" or "RecoverMp" or "Balls") => "integer",
            ("trigger", "attack" or "defence") => "pair",
            _ => ""
        };

    private XElement Row(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || !rows.TryGetValue(key, out XElement[]? matches))
            throw new InvalidDataException("來源表找不到這個名稱鍵。");
        if (matches.Length != 1)
            throw new InvalidDataException($"「{key}」在來源表有 {matches.Length} 筆同名定義，請選其他範本。");
        return matches[0];
    }

    private XDocument? OptionalTable(string file)
    {
        try
        {
            return ReadXml(File.ReadAllBytes(Path.Combine(ScriptsDir, file)));
        }
        catch (Exception error) when (GameXml.Expected(error))
        {
            return null;
        }
    }

    private string RequireExportParent(string path)
    {
        string parent = Path.GetFullPath(path);
        if (!Directory.Exists(parent)) throw new DirectoryNotFoundException("請選擇現有的輸出資料夾。");
        DirectoryInfo source = new(ScriptsDir);
        DirectoryInfo sourceRoot = source.Parent ?? source;
        if (source.Name.Equals("Scripts", StringComparison.OrdinalIgnoreCase) &&
            sourceRoot.Parent?.Name.Equals("modcache", StringComparison.OrdinalIgnoreCase) == true &&
            sourceRoot.Parent.Parent?.Name.Equals("gamedata", StringComparison.OrdinalIgnoreCase) == true)
            sourceRoot = sourceRoot.Parent.Parent.Parent ?? sourceRoot;

        for (DirectoryInfo? directory = new(parent); directory is not null; directory = directory.Parent)
        {
            if (directory.FullName.Equals(sourceRoot.FullName, StringComparison.OrdinalIgnoreCase) ||
                directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("請選擇遊戲資料夾以外、未經連結的輸出位置。");
        }
        return parent;
    }

    private void CheckSource()
    {
        string path = Path.Combine(ScriptsDir, Definition.File);
        if (FileSha256(path) != SourceSha256)
            throw new IOException("來源表已在外部變更。請保留設計稿並重新開啟工作室核對來源。");
    }

    private static string Serialize(WorkshopDraft draft) =>
        JsonSerializer.Serialize(draft, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });

    private static string FileSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static XDocument ReadXml(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        return GameXml.Read(stream);
    }

    private static void DeleteStaging(string staging)
    {
        foreach (string name in WorkshopDefinition.All.Select(definition => definition.File).Append("README.txt").Append("design.jxdraft.json"))
        {
            File.Delete(Path.Combine(staging, name));
            if (Directory.Exists(Path.Combine(staging, "Scripts"))) File.Delete(Path.Combine(staging, "Scripts", name));
            if (Directory.Exists(Path.Combine(staging, "Original", "Scripts"))) File.Delete(Path.Combine(staging, "Original", "Scripts", name));
        }
        foreach (string directory in new[] { Path.Combine(staging, "Scripts"), Path.Combine(staging, "Original", "Scripts"),
                     Path.Combine(staging, "Original"), staging })
        {
            if (Directory.Exists(directory)) Directory.Delete(directory);
        }
    }
}
