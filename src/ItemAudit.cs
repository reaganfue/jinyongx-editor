using System.Globalization;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using System.Xml.Linq;

namespace JinYongX;

internal static class ItemAudit
{
    internal static string Report(string scriptsDir)
    {
        string scripts = Path.GetFullPath(scriptsDir);
        string module = Directory.GetParent(scripts)?.FullName ?? throw new IOException("找不到模組資料夾。");
        var issues = new List<(string Severity, string Location, string Detail)>();
        XElement Load(string path)
        {
            SaveStore.RejectLinks(path);
            var table = GameXml.Load(path);
            return table.Name == "root" ? table : throw new InvalidDataException("缺少 root 根節點。");
        }
        XElement? Optional(string directory, string file)
        {
            try { return Load(Path.Combine(directory, file)); }
            catch (Exception error) when (GameXml.Expected(error))
            {
                issues.Add(("警告", file, $"無法讀取以核對引用。{error.Message}"));
                return null;
            }
        }

        var items = Load(Path.Combine(scripts, "items.xml")).Elements("item").ToArray();
        var names = items.ToLookup(row => row.Attr("name"), StringComparer.Ordinal);
        var resource = Optional(scripts, "resource.xml")?.Elements("resource").ToLookup(row => row.Attr("key"), StringComparer.Ordinal);
        var index = Optional(module, "index.xml")?.Elements("data")
            .ToLookup(row => row.Attr("url").Replace('\\', '/'), StringComparer.OrdinalIgnoreCase);
        var skills = Optional(scripts, "skills.xml")?.Elements("skill").ToLookup(row => row.Attr("name"), StringComparer.Ordinal);
        var internals = Optional(scripts, "internal_skills.xml")?.Elements("internal_skill").ToLookup(row => row.Attr("name"), StringComparer.Ordinal);
        var specials = Optional(scripts, "special_skills.xml")?.Elements("special_skill").ToLookup(row => row.Attr("name"), StringComparer.Ordinal);
        var roles = Optional(scripts, "roles.xml")?.Elements("role").ToLookup(row => row.Attr("key"), StringComparer.Ordinal);
        var images = Array.Empty<string>().ToLookup(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase);
        var folder = Path.Combine(module, "Items");
        if (Directory.Exists(folder))
        {
            try
            {
                SaveStore.RejectLinks(folder);
                images = Directory.EnumerateFiles(folder)
                    .Where(path => Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp")
                    .Where(path => !File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                    .Select(path => Path.GetFileName(path)!).ToLookup(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception error) when (GameXml.Expected(error))
            {
                issues.Add(("警告", "Items", $"無法列出本機圖檔。{error.Message}"));
            }
        }

        if (items.Length == 0) issues.Add(("警告", "items.xml", "表中沒有道具列。"));
        foreach (var group in items.GroupBy(item => item.Attr("name"), StringComparer.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(group.Key) && group.Count() > 1)
                issues.Add(("錯誤", $"「{group.Key}」", "道具名稱重複，位於 XML 第 " +
                    string.Join("、", group.Select(row => ((IXmlLineInfo)row).LineNumber)) + " 行。"));
        }
        int quantityItems = 0;
        foreach (var item in items)
        {
            string name = item.Attr("name");
            string position = $"第 {((IXmlLineInfo)item).LineNumber} 行";
            string label = string.IsNullOrWhiteSpace(name) ? position : $"「{name}」 {position}";
            void Add(string severity, string message) => issues.Add((severity, label, message));
            void Reference(ILookup<string, XElement>? table, string target, string kind, string source)
            {
                if (table == null || string.IsNullOrWhiteSpace(target)) return;
                int count = table[target].Count();
                if (count != 1)
                    Add("警告", $"{source}引用的{kind}「{target}」{(count == 0 ? "查無定義" : "定義重複")}。");
            }
            if (string.IsNullOrWhiteSpace(name)) Add("錯誤", "道具名稱為空。");
            else if (name != name.Trim() || name.Any(char.IsControl) || name.IndexOfAny(['#', ',', '|']) >= 0)
                Add("警告", "道具名稱含前後空白、控制字元或分隔符號。");
            if (!Integer(item.Attr("type"), out int kind) || kind is < 0 or > 14)
                Add("錯誤", $"類別 type 須為 0 至 14 的整數（原值「{item.Attr("type")}」）。");
            foreach (string field in new[] { "level", "cd", "price", "box", "round" })
            {
                string fieldValue = item.Attr(field);
                if (fieldValue.Length == 0 && field is "box" or "round") continue;
                if (!Integer(fieldValue, out _)) Add("錯誤", $"{field} 須為整數（原值「{fieldValue}」）。");
            }
            if (item.Attribute("drop") != null && item.Attr("drop") is not ("true" or "false"))
                Add("警告", $"掉落旗標 drop 須為 true 或 false（原值「{item.Attr("drop")}」）。");
            foreach (string talent in item.Attr("talent").Split('#', StringSplitOptions.RemoveEmptyEntries))
                Reference(resource, "天赋." + talent, "資源鍵", "天賦欄");

            var quantities = new List<(string Target, int Scope, bool Minimum, int Count)>();
            foreach (var effect in ItemDesign.Read(item))
            {
                string row = $"{(effect.Kind == "trigger" ? "效果" : "條件")}第 {effect.SourceIndex + 1} 子列";
                try { ItemDesign.Validate(effect); }
                catch (Exception error) when (GameXml.Expected(error)) { Add("錯誤", $"{row}　{error.Message}"); }
                if (effect.Level != null)
                {
                    try { ItemDesign.ValidateLevel(effect); }
                    catch (InvalidDataException error) { Add("錯誤", $"{row}　{error.Message}原值「{effect.Level}」。"); }
                }
                if (effect.Kind == "require" && effect.Name is "item" or "!item")
                {
                    if (!ItemDesign.TryQuantity(effect.Args, out string target, out int count, out int scope))
                        continue;
                    quantities.Add((target, scope, effect.Name == "item", count));
                    Reference(names, target, "道具", row);
                    if (target != name) Add("提示", $"{row}指向其他道具。{Workshop.EffectSummary(effect, name)}");
                }
                if (effect.Kind == "require" && effect.Name == "rolekey")
                    foreach (string role in effect.Args.Split(',')) Reference(roles, role, "角色鍵", row);
                if (effect.Name is "talent" or "eq_talent" && effect.Args.Length > 0)
                    Reference(resource, "天赋." + effect.Args, "資源鍵", row);
                if (effect.Kind != "trigger") continue;
                string targetSkill = effect.Args.Split(',')[0];
                switch (effect.Name)
                {
                    case "skill" or "powerup_skill": Reference(skills, targetSkill, "外功", row); break;
                    case "internalskill" or "powerup_internalskill": Reference(internals, targetSkill, "內功", row); break;
                    case "specialskill" or "powerup_special": Reference(specials, targetSkill, "特殊技能", row); break;
                    case "getitem": Reference(names, targetSkill, "道具", row); break;
                }
            }
            if (quantities.Count > 0) quantityItems++;
            foreach (var group in quantities.GroupBy(quantity => (quantity.Target, quantity.Scope)))
                if (group.Where(q => q.Minimum).Select(q => q.Count).DefaultIfEmpty(0).Max() >=
                    group.Where(q => !q.Minimum).Select(q => q.Count).DefaultIfEmpty(int.MaxValue).Min()
                    && group.Any(q => !q.Minimum))
                    Add("警告", $"「{group.Key.Target}」在同一統計範圍（{group.Key.Scope}）的數量上下限互相衝突。");

            foreach (var skill in ItemSkillDesign.Read(item))
            {
                string row = $"附帶技能第 {skill.SourceIndex + 1} 列";
                if (string.IsNullOrWhiteSpace(skill.Name)) Add("錯誤", $"{row}名稱為空。");
                Reference(skill.Special ? specials : skills, skill.Name, skill.Special ? "特殊技能" : "外功", row);
                if (skill.Special) continue;
                int? SkillLevel(string value, string field)
                {
                    if (value.Length == 0) return null;
                    if (Integer(value, out int number) && number > 0) return number;
                    Add("錯誤", $"{row}的{field}須為正整數（原值「{value}」）。");
                    return null;
                }
                if (SkillLevel(skill.Level, "等級") > SkillLevel(skill.MaxLevel, "上限"))
                    Add("錯誤", $"{row}的等級超過填寫的上限。");
            }

            string icon = item.Attr("pic");
            if (string.IsNullOrWhiteSpace(icon)) { Add("警告", "未設定圖示資源鍵 pic。"); continue; }
            if (resource == null) continue;
            if (resource[icon].ToArray() is not [var mapping] || string.IsNullOrWhiteSpace(mapping.Attr("value")))
            {
                Add("警告", $"resource.xml 的圖示映射「{icon}」缺少、空白或重複。");
                continue;
            }
            string value = mapping.Attr("value").Replace('\\', '/');
            if (!value.StartsWith("Items/", StringComparison.OrdinalIgnoreCase))
            {
                Add("提示", $"圖示「{icon}」引用其他資源目錄，請核對來源。");
                continue;
            }
            string leaf = value["Items/".Length..];
            if (leaf.Length == 0 || leaf is "." or ".." || leaf.Contains('/'))
            {
                Add("警告", $"圖示「{icon}」的 Items 資源路徑無法核對。");
                continue;
            }
            var files = images[leaf].ToArray();
            if (files.Length == 0) files = images[Path.GetFileNameWithoutExtension(leaf)].Where(file =>
                file.Equals(leaf, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (files.Length == 0)
            {
                Add("提示", $"Items 缺少「{icon}」的本機圖檔，可能使用遊戲內建資源。");
                continue;
            }
            if (index == null) continue;
            int indexed = files.Sum(file => index["Items/" + file].Count());
            if (indexed != 1)
                Add("警告", $"index.xml {(indexed == 0 ? "未登記" : "含多筆登記")}圖示「{icon}」的本機檔案（{string.Join("、", files)}）。");
        }
        string summary = $"共檢查 {items.Length} 筆道具，{quantityItems} 筆含有效數量條件。\n" +
            $"錯誤 {issues.Count(issue => issue.Severity == "錯誤")}　警告 {issues.Count(issue => issue.Severity == "警告")}　" +
            $"提示 {issues.Count(issue => issue.Severity == "提示")}。";
        return summary + (issues.Count == 0 ? "" : "\n\n" + GameXml.Traditional(string.Join("\n",
            issues.Select(issue => $"【{issue.Severity}】{issue.Location}　{issue.Detail}"))));
    }

    private static bool Integer(string value, out int number) =>
        int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number);

    internal static string SelfTest()
    {
        var temp = Directory.CreateTempSubdirectory("JinYongX-ItemAudit-");
        try
        {
            string source = Directory.CreateDirectory(Path.Combine(temp.FullName, "Source", "SSWS")).FullName;
            string scripts = Directory.CreateDirectory(Path.Combine(source, "Scripts")).FullName;
            string saves = Directory.CreateDirectory(Path.Combine(source, "saves")).FullName;
            string art = Directory.CreateDirectory(Path.Combine(source, "Items")).FullName;
            string destination = Directory.CreateDirectory(Path.Combine(temp.FullName, "Output")).FullName;
            string indexPath = Path.Combine(source, "index.xml");
            string itemsPath = Path.Combine(scripts, "items.xml");
            File.WriteAllText(source + ".xml", """<root><mod key="SSWS" version="19"/></root>""");
            File.WriteAllText(Path.Combine(source, "moddata.xml"), "<globalsave/>");
            File.WriteAllText(Path.Combine(saves, "save0"), """<gamesave name="save"><Roles/></gamesave>""");
            File.WriteAllText(indexPath, "<root><!--自檢索引--></root>");
            File.WriteAllText(itemsPath, """
                <root><item name="合成樣本" type="3" level="1" cd="0" price="1" drop="false" pic="物品.樣本">
                  <trigger name="attribute" argvs="悟性,5" lv="2" extra="保留"/>
                  <require name="!item" argvs="合成樣本,2,6"/>
                </item></root>
                """);
            File.WriteAllText(Path.Combine(scripts, "resource.xml"), """
                <root><resource key="物品.樣本" value="Items/sample"/></root>
                """);
            foreach (string file in new[] { "skills.xml", "internal_skills.xml", "special_skills.xml", "roles.xml" })
                File.WriteAllText(Path.Combine(scripts, file), "<root/>");
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null, new byte[16], 8)));
            using (var image = File.Create(Path.Combine(art, "sample.png"))) encoder.Save(image);

            byte[] original = File.ReadAllBytes(itemsPath), indexBefore = File.ReadAllBytes(indexPath);
            var lab = ModLab.Create(scripts, destination, media: true);
            var table = new WorkshopTable(lab.Scripts, WorkshopDefinition.Items);
            var rows = table.Effects("合成樣本");
            Require(rows is [{ Level: "2" }, { Name: "!item" }], "讀取效果等級與數量條件");
            var design = new WorkshopDraft(1, "items.xml", table.SourceSha256, "合成樣本", "合成新品", [],
                [rows[0] with { Level = "3" }, rows[1]]);
            string draftPath = Path.Combine(temp.FullName, "selftest.jxdraft.json");
            table.SaveDraft(draftPath, design);
            var saved = WorkshopTable.ReadDraft(draftPath);
            Require(saved.Effects?.SequenceEqual(design.Effects!) == true, "設計稿讀回");
            string backup = lab.Apply(saved);
            string updatedPath = Path.Combine(lab.Scripts, "items.xml");
            var updated = GameXml.Load(updatedPath).Elements("item").ToArray();
            Require(updated is [_, var added] && added.Attr("name") == "合成新品" &&
                added.Element("trigger")?.Attr("lv") == "3" && added.Element("trigger")?.Attr("extra") == "保留" &&
                added.Element("require")?.Attr("argvs") == "合成新品,2,6", "定義寫入、未知欄位和數量條件");
            Require(File.ReadAllBytes(backup).SequenceEqual(original), "道具表備份");
            lab.Restore(backup);
            Require(File.ReadAllBytes(updatedPath).SequenceEqual(original), "道具表還原");

            Require(Report(lab.Scripts).Contains("未登記圖示", StringComparison.Ordinal), "整表檢查找出圖示未登記");
            var plan = lab.PreviewMissingIcons();
            Require(plan.Count == 1, "補登索引預覽");
            string receipt = lab.RegisterMissingIcons(plan);
            string labIndex = Path.Combine(lab.Module, "index.xml");
            Require(GameXml.Load(labIndex).Elements("data").Single().Attr("url") == "Items/sample.png" &&
                File.ReadAllBytes(Path.ChangeExtension(receipt, ".xml")).SequenceEqual(indexBefore) &&
                Report(lab.Scripts).Contains("錯誤 0　警告 0", StringComparison.Ordinal), "圖示索引登記及備份");
            lab.RestoreIconIndex(receipt);
            Require(File.ReadAllBytes(labIndex).SequenceEqual(indexBefore) && File.ReadAllBytes(indexPath).SequenceEqual(indexBefore) &&
                File.ReadAllBytes(itemsPath).SequenceEqual(original), "圖示索引還原及來源對照");
            return "合成資料自檢通過。已核對效果等級、數量條件、設計稿讀回、道具表及圖示索引的備份、寫入與還原。";
        }
        finally
        {
            SaveStore.RejectLinks(temp.FullName);
            temp.Delete(recursive: true);
        }
    }

    private static void Require(bool pass, string step)
    {
        if (!pass) throw new InvalidDataException($"道具工作室自檢失敗。請核對{step}。");
    }
}
