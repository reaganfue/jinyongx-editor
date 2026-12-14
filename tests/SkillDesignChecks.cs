using System.IO;
using System.Xml.Linq;
using static JinYongX.Rules;
using static JinYongX.WorkshopDefinition;

namespace JinYongX;

internal static class SkillDesignChecks
{
    public static void Run(string scripts)
    {
        var table = new WorkshopTable(scripts, Skills);
        var copy = new WorkshopDraft(1, Skills.File, table.SourceSha256, "猴抓", "雲山手",
            new() { ["3/name"] = "浮雲", ["3/poweradd"] = "2.5", ["basepower"] = "3.2" },
            Bonuses: [new("12", "attribute", "臂力,5")], RemovedTriggers: [0]);
        var temp = Directory.CreateTempSubdirectory("JinYongX-Design-");
        try
        {
            string file = Path.Combine(temp.FullName, "skill.jxdraft.json");
            table.SaveDraft(file, copy);
            var loaded = WorkshopTable.ReadDraft(file);
            using var data = new MemoryStream(table.Candidate(loaded));
            var result = GameXml.Read(data).Root!;
            var move = result.Elements("skill").Last();
            Check(move.Attr("name") == copy.NewKey && move.Attribute("drop") == null &&
                move.Element("unique")!.Attr("name") == "浮雲" && move.Element("unique")!.Attr("poweradd") == "2.5" &&
                move.Elements("trigger").Count() == 3 && move.Elements("trigger").Last().Attr("lv") == "12" &&
                result.Elements("skill").TakeWhile(r => r != move).Select(r => r.Attr("name"))
                    .SequenceEqual(GameXml.Load(Path.Combine(scripts, Skills.File)).Elements("skill").Select(r => r.Attr("name"))),
                "設計稿未保留原武學順序、絕技與分級效果");
            foreach (string key in new[] { " 基本", "重.名", "基本內功", "凌波微步", "猴抓" })
                Reject(() => table.Preview(copy with { NewKey = key }));
            Reject(() => table.Preview(copy with { RemovedTriggers = [3] }));
            Reject(() => table.Preview(copy with { RemovedTriggers = [0, 0] }));
            Reject(() => table.Preview(copy with { Bonuses = [new("0", "attribute", "臂力,1")] }));
            Reject(() => table.Preview(copy with { Bonuses = [new("1", "attribute", "臂力,abc")] }));
            Reject(() => table.Preview(copy with { Values = new() { ["buff"] = "定身.0.X.100" } }));
            var special = new WorkshopTable(scripts, Specials);
            var step = new WorkshopDraft(1, Specials.File, special.SourceSha256, "凌波微步", "青嵐步",
                new() { ["cd"] = "2", ["costMp"] = "15", ["buff"] = "定身.1.2.100" });
            Check(special.Preview(step).Count == 4, "特殊技能數值與狀態");
            Reject(() => special.Preview(step with { Values = new() { ["hitself"] = "2" } }));
            var books = new WorkshopTable(scripts, Items);
            foreach (var (type, name, code, args) in new[] {
                (Skills,"南山刀法","skill","南山刀法,10"), (Internals,"基本内功","internalskill","基本内功,10"),
                (Specials,"凌波微步","specialskill","凌波微步") })
            {
                var design = books.Manual(type, name);
                using var xml = new MemoryStream(books.Candidate(design));
                var manual = GameXml.Read(xml).Root!.Elements("item").Single(r => r.Attr("name") == design.NewKey);
                var effect = manual.Elements().Single();
                Check(effect.Attr("name") == code && effect.Attr("argvs") == args && manual.Attr("drop") == "false" &&
                    manual.Attr("type") == (type == Specials ? "6" : "4"), "秘籍出現錯誤教學效果");
                Reject(() => books.Preview(design with { Effects = [new(0, "trigger", code, type == Specials ? "不存在的武功" : "不存在的武功,1")] }));
            }
            Reject(() => books.Manual(Skills, "未套用的武功"));
            Console.WriteLine("設計稿往返、三類秘籍、分級效果、絕技和名稱衝突檢查通過");
        }
        finally { temp.Delete(true); }
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("不正確的武學設計未被攔截。");
    }
}
