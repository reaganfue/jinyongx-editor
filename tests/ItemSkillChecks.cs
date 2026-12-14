using System.IO;
using System.Xml.Linq;
using static JinYongX.Rules;

namespace JinYongX;

internal static class ItemSkillChecks
{
    public static void Run(string module)
    {
        var temp = Directory.CreateTempSubdirectory("JinYongX-ItemSkills-");
        try
        {
            string scripts = Directory.CreateDirectory(Path.Combine(temp.FullName, "SSWS", "Scripts")).FullName;
            foreach (string file in new[] { "items.xml", "skills.xml", "special_skills.xml" })
                File.Copy(Path.Combine(module, "Scripts", file), Path.Combine(scripts, file));
            const string key = "真.沥泉神枪";
            var table = new WorkshopTable(scripts, WorkshopDefinition.Items);
            var original = table.ItemSkills(key);
            Check(original.Count == 2 && original[0] == new ItemSkill(0, false, "岳家枪法", "10", "12", "$ROUND$*0.9+10") &&
                original[1] == new ItemSkill(1, true, "武穆兵法", "", "", ""), "附帶外功與特殊技能應分開讀取。");
            var draft = new WorkshopDraft(1, "items.xml", table.SourceSha256, key, null, [], Skills: original);
            Check(table.Preview(draft).Count == 0, "原有附帶技能清單不應產生差異。");
            var normal = new ItemSkill(-1, false, "武神", "20", "20", "$ROUND$*0.9+15");
            var special = new ItemSkill(-1, true, "扳手腕", "", "", "");
            var edited = draft with
            {
                NewKey = "神槍副本", Effects = [new(-1, "trigger", "attack", "88,1")],
                Skills = [original[0] with { Level = "11", Formula = "" }, normal, original[1] with { Name = "扳手腕" }]
            };
            string path = Path.Combine(temp.FullName, "skills.jxdraft.json");
            table.SaveDraft(path, edited);
            var loaded = WorkshopTable.ReadDraft(path);
            Check(loaded.Skills!.SequenceEqual(edited.Skills!) && loaded.Effects!.SequenceEqual(edited.Effects!),
                "包含效果及附帶技能的設計稿須能重開。");
            var result = Candidate(table, loaded);
            var first = result.Element("skills")!.Elements("skill").First();
            Check(first.Attr("level") == "11" && first.Attr("maxlevel") == "12" && first.Attribute("levelformula") == null &&
                result.Element("skills")!.Elements("skill").Last().Attr("levelformula") == normal.Formula &&
                result.Element("special_skills")!.Element("skill")!.Attr("name") == "扳手腕" &&
                result.Elements("trigger").Single().Attr("argvs") == "88,1", "技能與效果同時編輯、保留上限並套用表內公式。");
            var empty = Candidate(table, draft with { Skills = [] });
            Check(empty.Element("skills") == null && empty.Element("special_skills") == null,
                "應移除已清空且無其他資料的容器。");
            var created = Candidate(table, draft with { Key = "木刀", Skills = [special, normal] });
            Check(created.Element("skills")!.Element("skill")!.Attr("name") == "武神" &&
                created.Element("special_skills")!.Element("skill")!.Attributes().Single().Value == special.Name,
                "可新增兩種技能容器，特殊技能只寫名稱。");
            foreach (var bad in new[] { normal with { Formula = "$ROUND$*123" }, normal with { Name = "不存在的外功" },
                normal with { Level = "21" }, normal with { MaxLevel = "-1" }, special with { Level = "1" },
                special with { Name = "武神" }, special with { SourceIndex = 0 }, normal with { SourceIndex = 8 } })
                Reject(() => table.Preview(draft with { Skills = [bad] }));
            Reject(() => table.Preview(draft with { Skills = [original[0], original[0]] }));

            string items = Path.Combine(scripts, "items.xml");
            File.WriteAllText(items, """
                <root><item name="範例"><skills extra="甲"><skill name="武神" level="20" other="乙"><ext/></skill>
                <unknown/></skills><special_skills><!--保留--><skill name="武穆兵法"/></special_skills></item></root>
                """);
            table = new WorkshopTable(scripts, WorkshopDefinition.Items);
            var update = new WorkshopDraft(1, "items.xml", table.SourceSha256, "範例", null, [],
                Skills: [table.ItemSkills("範例")[0] with { Name = "岳家枪法" }]);
            var sample = Candidate(table, update);
            var skills = sample.Element("skills")!;
            Check(skills.Attr("extra") == "甲" && skills.Element("skill")?.Attr("other") == "乙" &&
                skills.Element("skill")?.Element("ext") != null && skills.Element("unknown") != null &&
                sample.Element("special_skills")!.Nodes().OfType<XComment>().Single().Value == "保留",
                "保留容器和技能的未知欄位、子元素與註解。");
            File.WriteAllText(Path.Combine(scripts, "skills.xml"), "<root/>");
            Reject(() => table.Candidate(update));
            Check(table.Preview(update with { Skills = null }).Count == 0, "缺少參考表時仍可保留原技能。");
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    private static XElement Candidate(WorkshopTable table, WorkshopDraft draft)
    {
        using var stream = new MemoryStream(table.Candidate(draft));
        var root = GameXml.Read(stream).Root!;
        var result = root.Elements("item").Single(e => e.Attr("name") == (draft.NewKey ?? draft.Key));
        if (draft.NewKey != null)
            Check(root.Elements("item").Except([result]).SequenceEqual(table.Entries, XNode.EqualityComparer),
                "新增技能不可改動原有道具。");
        return result;
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("應拒絕無效的附帶技能。");
    }
}
