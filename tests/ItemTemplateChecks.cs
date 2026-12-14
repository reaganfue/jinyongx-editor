using System.IO;
using System.Xml.Linq;

namespace JinYongX;

internal static class ItemTemplateChecks
{
    public static void Run(string module)
    {
        string scripts = Path.Combine(module, "Scripts");
        var items = new WorkshopTable(scripts, WorkshopDefinition.Items);
        string path = Path.Combine(scripts, "items.xml");
        byte[] original = File.ReadAllBytes(path);
        var originalTable = XDocument.Load(path, LoadOptions.PreserveWhitespace);
        string[] codes = ["0", "0", "1", "2", "3", "12", "11", "14", "13"];
        string?[] firstEffects = [null, "attribute", "att_atk", "att_def", "attribute", "powerup_skill", null, null, null];
        Ensure(WorkshopTable.CommunityTemplates.Count == codes.Length, "共有九種社群範本");
        for (int index = 0; index < codes.Length; index++)
        {
            WorkshopDraft design = items.CreateTemplate(WorkshopTable.CommunityTemplates[index]);
            XElement preview = XElement.Parse(items.PreviewXml(design));
            Ensure(design.FromBlank && preview.Attr("type") == codes[index] && preview.Attr("drop") == "false"
                && preview.Attr("talent") == "" && preview.Attr("level") == "1" && preview.Attr("cd") == "0"
                && preview.Attr("price") == "0" && preview.Attr("desc") == "" && preview.Attr("pic").Length > 0,
                "各範本基本欄位");
            Ensure(preview.Element("trigger")?.Attr("name") == firstEffects[index] &&
                !preview.Elements("skills").Any() && !preview.Elements("special_skills").Any(), "只帶入指定效果及條件");
            Ensure(!preview.Descendants().Any(e => e.Attr("argvs").Contains("示例", StringComparison.Ordinal)),
                "不含未替換的示例武學或劇情");
            Ensure(items.ItemTemplateWarnings(design).Any(w => w.Contains("社群範本", StringComparison.Ordinal)),
                "社群預設明確標示待實測");
            if (codes[index] is "13" or "14")
                Ensure(items.ItemTemplateWarnings(design).Any(w => w.Contains($"類別代碼 {codes[index]}", StringComparison.Ordinal)),
                    "V19 未見類別提示");
            if (codes[index] is "0" or "1" or "2" or "3" or "11" or "12")
                Ensure(XElement.Parse(items.SourceXml(design.Key)).Attr("type") == codes[index], "優先使用同類原品作定位基底");
            using var stream = new MemoryStream(items.Candidate(design, appendItem: true));
            XDocument candidate = GameXml.Read(stream);
            XElement added = candidate.Root!.Elements("item").Last();
            Ensure(XNode.DeepEquals(added, preview), "新增列的 XML 預覽與寫入一致");
            added.PreviousNode?.Remove();
            added.Remove();
            Ensure(XNode.DeepEquals(candidate, originalTable), "其他定義、註解及表次序完整保留");
        }

        string temp = Directory.CreateTempSubdirectory("JinYongX-ItemTemplates-").FullName;
        try
        {
            var first = items.CreateTemplate(WorkshopTable.CommunityTemplates[0]);
            var values = new Dictionary<string, string>()
            {
                ["type"] = "10", ["buff"] = "範例 & 5", ["parameters"] = "a,b", ["box"] = "0",
                ["round"] = "-1", ["CanzhangSkill"] = "武術健身操"
            };
            var advanced = first with { Values = values };
            string draftFile = Path.Combine(temp, "advanced.jxdraft.json");
            items.SaveDraft(draftFile, advanced);
            WorkshopDraft restored = WorkshopTable.ReadDraft(draftFile);
            XElement element = XElement.Parse(items.PreviewXml(restored));
            Ensure(restored.FromBlank && values.All(entry => element.Attr(entry.Key) == entry.Value), "進階欄位設計稿往返及 XML escaping");
            Ensure(items.ItemTemplateWarnings(restored).Any(w => w.Contains("CanzhangSkill", StringComparison.Ordinal)),
                "來源表未見進階欄位提示");
            Reject(() => items.PreviewXml(advanced with { Values = new() { ["type"] = "15" } }), "拒絕未出現的類別 15");
            foreach (string field in new[] { "box", "round" })
                Reject(() => items.PreviewXml(advanced with { Values = new() { [field] = "1.5" } }), "拒絕非整數進階欄位");
            Reject(() => items.PreviewXml(first with { NewKey = null }), "空白設計不可蓋掉原品");
            Reject(() => items.PreviewXml(first with { Effects = [new(-1, "trigger", "SwitchGameScene", "story#示例剧情@打开礼包")] }),
                "拒絕未替換的示例劇情");

            File.WriteAllText(Path.Combine(temp, "items.xml"), """
                <root><item name="小还丹" type="0" box="5" custom="keep"><unknown key="outside"/><trigger name="AddHp" argvs="2"/></item></root>
                """);
            var fixture = new WorkshopTable(temp, WorkshopDefinition.Items);
            var clone = new WorkshopDraft(1, WorkshopDefinition.Items.File, fixture.SourceSha256, "小还丹", "複製品",
                new() { ["box"] = "" });
            XElement copied = XElement.Parse(fixture.PreviewXml(clone));
            Ensure(copied.Attr("custom") == "keep" && copied.Element("unknown") != null && copied.Attribute("box") == null &&
                copied.Element("trigger")?.Attr("argvs") == "2", "一般複製只清除已選進階欄位並保留未知資料");
            XElement blank = XElement.Parse(fixture.PreviewXml(fixture.CreateTemplate(WorkshopTable.CommunityTemplates[0])));
            Ensure(blank.Attribute("custom") == null && !blank.HasElements && blank.Attribute("box") == null,
                "空白建立無範本的未知語意");
        }
        finally
        {
            foreach (string file in Directory.EnumerateFiles(temp)) File.Delete(file);
            Directory.Delete(temp);
        }
        Ensure(original.SequenceEqual(File.ReadAllBytes(path)), "來源安裝保持原樣");
    }

    private static void Ensure(bool condition, string check)
    {
        if (!condition) throw new InvalidOperationException($"社群物品範本驗證失敗（{check}）。");
    }

    private static void Reject(Action action, string check)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException($"社群物品範本驗證失敗（{check}）。");
    }
}
