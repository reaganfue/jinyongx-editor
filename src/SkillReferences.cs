using System.IO;
using System.Xml.Linq;

namespace JinYongX;

internal static class SkillReferences
{
    // 存檔的 i 也可以是背包物品。武功用 name，物品則是 n。
    internal static IEnumerable<(string Kind, string Name)> Read(XElement root)
    {
        foreach (var row in root.Descendants())
        {
            if (row.Attr("currentSkillName") is { Length: > 0 } current) yield return ("*", current.Split('.')[0]);
            string tag = row.Name.LocalName;
            string name = row.Attr("name");
            if (tag is "sk" or "i" or "sp" && name.Length != 0)
                yield return (tag, name);
            if (tag is "skill" or "internal_skill" or "special_skill" && row.Parent != root)
            {
                string kind = row.Parent?.Name.LocalName switch
                {
                    "special_skills" => "sp",
                    "internal_skills" => "i",
                    _ => "sk"
                };
                yield return (kind, name);
            }
            if (tag is not ("trigger" or "require" or "t")) continue;
            string? target = name switch
            {
                "skill" or "powerup_skill" => "sk",
                "internalskill" or "powerup_internalskill" => "i",
                "specialskill" => "sp",
                "powerup_uniqueskill" => "*",
                _ => null
            };
            if (target == null) continue;
            string key = row.Attr("argvs").Split(',')[0].Trim();
            // 僅有絕招名稱時無法反推母招，保留原文。
            if (target == "*" && !key.Contains('.')) continue;
            yield return (target, target == "*" ? key.Split('.')[0] : key);
        }
    }

    internal static void CheckRestore(XElement current, XElement backup, Catalog books)
    {
        foreach (var (kind, name) in Read(backup).Except(Read(current)))
        {
            bool found = kind == "*" ? books.Skills.Values.Any(table => table.ContainsKey(name))
                : books.Skills[kind].ContainsKey(name);
            Rules.Check(found, $"缺少武學「{name}」的定義，請先在工作室還原相符的武學表。");
        }
    }

    internal static bool StoryUses(XElement root, string name)
    {
        foreach (var row in root.Descendants())
        {
            if (row.Name == "aoyi" && row.Attr("start").Split('.')[0] == name) return true;
            if (row.Name != "action" && row.Name != "condition") continue;
            string type = row.Attr("type");
            if (!type.Contains("skill", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (string value in row.Attr("value").Split('|'))
            {
                // 奧義直接記名稱，劇情則是「人物#武學#等級」，勿把同名人物當成武功。
                string[] fields = value.Split('#');
                if (fields[fields.Length > 1 ? 1 : 0] == name) return true;
            }
        }
        return false;
    }
}

internal sealed partial class ModLab
{
    // 只有本副本實際新增過的名稱才能撤回。反向還原沿用同一對表格雜湊。
    private void VerifySkillOrigin(WorkshopDefinition def, string name, string without, string withSkill)
    {
        Unlinked(History);
        foreach (string file in Directory.EnumerateFiles(History, $"*-{Path.GetFileNameWithoutExtension(def.File)}-*.receipt.json"))
        {
            var receipt = Read<Receipt>(file);
            if (receipt.Id != identity.Id || receipt.File != def.File || receipt.Before != without ||
                receipt.After != withSkill || receipt.Design == null) continue;
            string design = file[..^".receipt.json".Length] + ".jxdraft.json";
            Unlinked(design);
            if (Fingerprint(design) != receipt.Design) throw new IOException("自創武功的設計稿與收據不符。");
            var draft = WorkshopTable.ReadDraft(design);
            if (draft.File == def.File && draft.SourceSha256 == without && draft.NewKey == name) return;
        }
        throw new IOException($"找不到「{name}」在此副本的新增紀錄，已保留原有武功。");
    }

    private void CheckSkillReferences(WorkshopDefinition def, XElement current, XElement next, string? changed,
        string[] slots, List<FileStream> locks)
    {
        XElement Open(string path, string element)
        {
            Unlinked(path);
            var stream = SaveStore.OpenLock(path, Path.GetFileName(path), FileShare.Read);
            locks.Add(stream);
            var root = GameXml.Read(stream).Root!;
            if (root.Name != "root" || !root.Elements(element).Any())
                throw new InvalidDataException($"{Path.GetFileName(path)} 無法辨認，請先核對武學引用。");
            return root;
        }

        var tables = new Dictionary<WorkshopDefinition, XElement> { [def] = next };
        XElement Table(WorkshopDefinition table)
        {
            if (!tables.TryGetValue(table, out var root))
                tables[table] = root = Open(Path.Combine(Scripts, table.File), table.Element);
            return root;
        }

        // 也檢查反向還原的道具表。只驗新增的引用，保留舊表未辨識的資料。
        foreach (var (kind, name) in SkillReferences.Read(next).Except(SkillReferences.Read(current)))
        {
            int count = WorkshopDefinition.All.Where(t => t.SkillKind != null && (kind == "*" || t.SkillKind == kind))
                .Sum(t => Table(t).Elements(t.Element).Count(e => e.Attr("name") == name));
            if (count != 1) throw new IOException($"武學「{name}」缺少唯一對應的定義，請先還原相符的武學表。");
        }
        if (changed == null) return;

        void CheckUse(XElement root, string source)
        {
            // 社群擴充欄位未必標明武學類別，撤回時用完整名稱核對參數。
            bool community = root.Descendants("item").Any(item =>
                item.Attr("CanzhangSkill").Split([',', '#', '|'], StringSplitOptions.TrimEntries).Contains(changed) ||
                item.Elements("trigger").Any(t => t.Attr("name") is "NLS" or "NLS2" or "powerup_special" &&
                    t.Attr("argvs").Split([',', '#', '|'], StringSplitOptions.TrimEntries).Contains(changed)));
            if (community || SkillReferences.Read(root).Any(r => r.Name == changed) || SkillReferences.StoryUses(root, changed))
                throw new IOException($"「{changed}」仍由 {source} 引用，請先解除引用。");
        }
        foreach (string slot in slots)
            CheckUse(new SaveDraft(SaveStore.ReadFile(slot, "副本存檔")).Root, Path.GetFileName(slot));

        string shared = Path.Combine(Module, "moddata.xml");
        Unlinked(shared);
        var progress = SaveStore.OpenLock(shared, "模組共用進度", FileShare.Read);
        locks.Add(progress);
        var global = GameXml.Read(progress).Root!;
        if (global.Name != "globalsave") throw new InvalidDataException("無法核對共用武學紀錄。");
        if (global.Elements("s").Any(e => e.Attr("k") == changed))
            throw new IOException($"「{changed}」仍由共用解鎖引用，請先還原共用進度。");

        bool adding = current.Elements(def.Element).All(e => e.Attr("name") != changed);
        string display = GameXml.Traditional(changed);
        foreach (var table in WorkshopDefinition.All)
        {
            // 排除新增或撤回的那一列自身，其餘同表武功仍須檢查。
            var root = table == def && adding ? current : Table(table);
            if (adding && table.SkillKind != null && root.Elements(table.Element).Any(e =>
                string.Equals(GameXml.Traditional(e.Attr("name")), display, StringComparison.OrdinalIgnoreCase)))
                throw new IOException($"「{changed}」與 {table.File} 的武學名稱重複。");
            CheckUse(root, table.File);
        }
        foreach (var (file, element) in new[] { ("roles.xml", "role"), ("aoyis.xml", "aoyi"),
            ("battles.xml", "battle"), ("globaltrigger.xml", "trigger"), ("newbie.xml", "task"),
            ("storys.xml", "story") })
            CheckUse(Open(Path.Combine(Scripts, file), element), file);
    }
}
