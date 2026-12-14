using System.IO;
using System.Text;
using System.Xml.Linq;

namespace JinYongX;

internal static class WorkshopChecks
{
    public static void Run(string scriptsDir)
    {
        string root = Directory.CreateTempSubdirectory("JinYongX-Workshop-").FullName;
        try
        {
            string sourceDir = Path.Combine(root, "Game", "gamedata", "modcache", "SSWS", "Scripts");
            string exportDir = Path.Combine(root, "Tests");
            Directory.CreateDirectory(sourceDir);
            Directory.CreateDirectory(exportDir);
            foreach (string file in new[] { "items.xml", "skills.xml", "internal_skills.xml", "resource.xml", "roles.xml", "battles.xml" })
                File.Copy(Path.Combine(scriptsDir, file), Path.Combine(sourceDir, file));

            var items = new WorkshopTable(sourceDir, WorkshopDefinition.Items);
            Ensure(items.Search("小還丹").Contains("小还丹"), "繁中搜尋");
            Ensure(items.Search("银手镯").Contains("银手镯"), "原文搜尋");
            var heal = items.Fields("小还丹").Single(field => field.Label.Contains("AddHp", StringComparison.Ordinal));
            var drug = new WorkshopDraft(1, "items.xml", items.SourceSha256, "小还丹", "回春散",
                new Dictionary<string, string> { [heal.Id] = "1350" });
            Ensure(items.Preview(drug).Any(change => change.Before == "1200" && change.After == "1350"), "藥品效果預覽");
            string path = Path.Combine(exportDir, "herb.jxdraft.json");
            items.SaveDraft(path, drug);
            WorkshopDraft reloaded = WorkshopTable.ReadDraft(path);
            Ensure(items.Preview(reloaded).SequenceEqual(items.Preview(drug)), "設計稿往返");

            string sourceFile = Path.Combine(sourceDir, "items.xml");
            byte[] original = File.ReadAllBytes(sourceFile);
            string drugExport = items.Export(reloaded, exportDir);
            XDocument source = XDocument.Load(sourceFile, LoadOptions.PreserveWhitespace);
            XDocument drugTable = XDocument.Load(Path.Combine(drugExport, "Scripts", "items.xml"), LoadOptions.PreserveWhitespace);
            XElement created = Row(drugTable, "item", "回春散");
            Ensure((string?)created.Attribute("pic") == "物品.小还丹" && (string?)created.Attribute("drop") == "false", "新品圖示和掉落旗標");
            Ensure((string?)created.Elements("trigger").Single(element => (string?)element.Attribute("name") == "RecoverHp")
                .Attribute("argvs") == "5", "保留其他效果");
            Ensure((string?)created.Elements("trigger").Single(element => (string?)element.Attribute("name") == "AddHp")
                .Attribute("argvs") == "1350", "新藥參數");
            created.PreviousNode?.Remove();
            created.Remove();
            Ensure(XNode.DeepEquals(source, drugTable), "原品與未選對象完整保留");
            Ensure(original.SequenceEqual(File.ReadAllBytes(Path.Combine(drugExport, "Original", "Scripts", "items.xml"))),
                "原表備份位元組一致");
            Ensure(items.Preview(WorkshopTable.ReadDraft(Path.Combine(drugExport, "design.jxdraft.json"))).SequenceEqual(items.Preview(drug)),
                "匯出附可重開設計稿");
            Ensure(File.ReadAllText(Path.Combine(drugExport, "README.txt")).Contains("待實測", StringComparison.Ordinal) &&
                !Directory.EnumerateFiles(drugExport, "index.xml", SearchOption.AllDirectories).Any(), "標記實測缺口，無索引");

            var defence = items.Fields("银手镯").Single(field => field.Label.Contains("defence", StringComparison.Ordinal));
            var accessory = new WorkshopDraft(1, "items.xml", items.SourceSha256, "银手镯", "青玉手鐲",
                new Dictionary<string, string> { [defence.Id] = "12,0" });
            string accessoryExport = items.Export(accessory, exportDir);
            XDocument accessoryTable = XDocument.Load(Path.Combine(accessoryExport, "Scripts", "items.xml"));
            XElement bracelet = Row(accessoryTable, "item", "青玉手鐲");
            Ensure((string?)bracelet.Attribute("talent") == "心眼通明" &&
                (string?)bracelet.Elements("trigger").Single(element => (string?)element.Attribute("name") == "defence")
                    .Attribute("argvs") == "12,0", "飾品保留天賦並另用自創效果");
            Reject<InvalidDataException>(() => items.Preview(drug with { NewKey = "小还丹" }), "拒絕重複名稱鍵");
            Reject<InvalidDataException>(() => items.Preview(accessory with { Values = new() { [defence.Id] = "12" } }),
                "拒絕參數個數不符");
            Reject<InvalidDataException>(() => items.Preview(accessory with { Values = new() { ["pic"] = "物品.未建置圖示" } }),
                "拒絕無效圖示鍵");
            Reject<IOException>(() => items.Export(drug, Path.Combine(root, "Game")), "拒絕寫入遊戲目錄");
            Reject<InvalidOperationException>(() => items.Export(drug with { NewKey = null, Values = [] }, exportDir),
                "共用定義無差異時跳過匯出");

            var shared = drug with { NewKey = null, Values = new() { [heal.Id] = "1400" } };
            string sharedExport = items.Export(shared, exportDir);
            XDocument sharedTable = XDocument.Load(Path.Combine(sharedExport, "Scripts", "items.xml"), LoadOptions.PreserveWhitespace);
            XElement drugRow = Row(sharedTable, "item", "小还丹");
            Ensure((string?)drugRow.Elements("trigger").Single(element => (string?)element.Attribute("name") == "AddHp")
                .Attribute("argvs") == "1400", "同款共用定義修改");
            drugRow.ReplaceWith(new XElement(Row(source, "item", "小还丹")));
            Ensure(XNode.DeepEquals(sharedTable, source), "共用修改只變更指定參數");

            var skills = new WorkshopTable(sourceDir, WorkshopDefinition.Skills);
            var skill = new WorkshopDraft(1, "skills.xml", skills.SourceSha256, "武术健身操", null, new() { ["basepower"] = "2.75" });
            Ensure(skills.KnownUsers(skill.Key, out string impact).Any(name => name.Contains("（主角）", StringComparison.Ordinal)) &&
                impact.Contains("敵方", StringComparison.Ordinal), "武學影響範圍");
            string skillExport = skills.Export(skill, exportDir);
            XDocument skillTable = XDocument.Load(Path.Combine(skillExport, "Scripts", "skills.xml"), LoadOptions.PreserveWhitespace);
            XElement skillRow = Row(skillTable, "skill", skill.Key);
            Ensure((string?)skillRow.Attribute("basepower") == "2.75", "外功小數威力");
            skillRow.SetAttributeValue("basepower", "1");
            Ensure(XNode.DeepEquals(skillTable, XDocument.Load(Path.Combine(sourceDir, "skills.xml"), LoadOptions.PreserveWhitespace)),
                "相鄰招式及分級效果保留");

            var inner = new WorkshopTable(sourceDir, WorkshopDefinition.Internals);
            var internalSkill = new WorkshopDraft(1, "internal_skills.xml", inner.SourceSha256, "基本内功", null,
                new() { ["attack"] = "0.27" });
            string internalExport = inner.Export(internalSkill, exportDir);
            XDocument internalTable = XDocument.Load(Path.Combine(internalExport, "Scripts", "internal_skills.xml"));
            Ensure((string?)Row(internalTable, "internal_skill", "基本内功").Attribute("attack") == "0.27", "內功參數");
            Ensure(original.SequenceEqual(File.ReadAllBytes(sourceFile)), "正式來源副本保持原樣");

            int exportCount = Directory.GetDirectories(exportDir).Length;
            File.AppendAllText(sourceFile, "\n<!-- 外部更新 -->", new UTF8Encoding(false));
            Reject<IOException>(() => items.Export(drug, exportDir), "外部來源變更拒絕匯出");
            Ensure(Directory.GetDirectories(exportDir).Length == exportCount, "衝突無新增半成品");
            var updated = new WorkshopTable(sourceDir, WorkshopDefinition.Items);
            Reject<InvalidDataException>(() => updated.Preview(reloaded), "異版不可直接使用舊設計稿");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static XElement Row(XDocument document, string element, string name) => document.Root!.Elements(element)
        .Single(row => (string?)row.Attribute("name") == name);

    private static void Ensure(bool condition, string check)
    {
        if (!condition) throw new InvalidOperationException($"工作室驗證失敗（{check}）。");
    }

    private static void Reject<T>(Action action, string check) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"工作室驗證失敗（{check}）。");
    }
}
