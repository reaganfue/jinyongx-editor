using System.IO;
using System.Text.Json;
using static JinYongX.Rules;

namespace JinYongX;

internal static class ItemAuditChecks
{
    public static void Run(string module)
    {
        string scripts = Path.Combine(module, "Scripts");
        string sourceItems = Path.Combine(scripts, "items.xml");
        byte[] source = File.ReadAllBytes(sourceItems);
        Check(ItemAudit.Report(scripts).Contains("共檢查") && File.ReadAllBytes(sourceItems).SequenceEqual(source),
            "掃描正式格式的樣本後應保留來源道具表。");
        Check(ItemAudit.SelfTest().Contains("合成資料自檢通過"), "無遊戲資料的道具自檢。");

        var temp = Directory.CreateTempSubdirectory("JinYongX-ItemAuditChecks-");
        try
        {
            string auditScripts = Directory.CreateDirectory(Path.Combine(temp.FullName, "Scripts")).FullName;
            string file = Path.Combine(auditScripts, "items.xml");
            const string xml = """
                <root>
                  <item name="已用" type="3" level="1" cd="0" price="10" pic="物品.甲">
                    <trigger name="AddHp" argvs="4" lv="7" extra="保留"/>
                    <require name="item" argvs="已用,2"/>
                    <require name="!item" argvs="已用,2,0"/>
                  </item>
                  <item name="重名" type="3" level="1" cd="0" price="10"/>
                  <item name="重名" type="3" level="x" cd="0" price="10" box="x" pic="物品.乙">
                    <trigger name="AddHp" argvs="x" lv="2147483648"/>
                    <require name="item" argvs="缺少,1,6"/>
                    <require name="!item" argvs="重名,0,9"/>
                    <skills><skill name="查不到" level="11" maxlevel="10"/></skills>
                  </item>
                  <item type="15" level="1" cd="0" price="10"/>
                </root>
                """;
            File.WriteAllText(file, xml);
            foreach (string table in new[] { "skills.xml", "internal_skills.xml", "special_skills.xml", "roles.xml" })
                File.WriteAllText(Path.Combine(auditScripts, table), "<root/>");
            File.WriteAllText(Path.Combine(auditScripts, "resource.xml"),
                """<root><resource key="物品.甲" value="Items/one"/></root>""");
            File.WriteAllText(Path.Combine(temp.FullName, "index.xml"), "<root/>");
            string images = Directory.CreateDirectory(Path.Combine(temp.FullName, "Items")).FullName;
            File.WriteAllBytes(Path.Combine(images, "one.png"), [1, 2, 3]);
            string report = ItemAudit.Report(auditScripts);
            foreach (string finding in new[] { "共檢查 4 筆道具", "道具名稱重複", "道具名稱為空", "type 須為 0 至 14",
                "box 須為整數", "2147483648", "數量上下限互相衝突", "指向其他道具", "查無定義",
                "等級超過填寫的上限", "未登記圖示", "圖示映射「物品.乙」缺少" })
                Check(report.Contains(finding), $"找出整表問題「{finding}」。");
            var tableUnderTest = new WorkshopTable(auditScripts, WorkshopDefinition.Items);
            var effect = tableUnderTest.Effects("已用")[0];
            var legacy = JsonSerializer.Deserialize<WorkshopEffect>(
                """{"SourceIndex":0,"Kind":"trigger","Name":"AddHp","Args":"5"}""")!;
            var design = new WorkshopDraft(1, "items.xml", tableUnderTest.SourceSha256, "已用", null, [],
                [legacy, .. tableUnderTest.Effects("已用").Skip(1)]);
            string? ReadLevel(WorkshopDraft draft)
            {
                using var data = new MemoryStream(tableUnderTest.Candidate(draft));
                return (string?)GameXml.Read(data).Root!.Elements("item").First().Element("trigger")!.Attribute("lv");
            }
            Check(legacy.Level == null && ReadLevel(design) == "7", "缺少等級的舊稿應保留原等級。");
            Check(ReadLevel(design with { Effects = [effect with { Level = "" }, .. design.Effects!.Skip(1)] }) == null,
                "清空等級應移除 lv，和其他道具的稽核警告無關。");
            Check(File.ReadAllText(file) == xml, "全表檢查和產生候選都應保留來源。");
            Console.WriteLine("道具整表檢查、舊稿相容與合成自檢通過");
        }
        finally
        {
            SaveStore.RejectLinks(temp.FullName);
            temp.Delete(recursive: true);
        }
    }
}
