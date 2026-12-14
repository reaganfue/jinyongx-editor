using System.IO;
using System.Xml.Linq;

namespace JinYongX;

internal static class CompareChecks
{
    public static void Run(string savesDir)
    {
        string slot0 = Path.Combine(savesDir, "save0");
        string slot1 = Path.Combine(savesDir, "save1");
        string slot2 = Path.Combine(savesDir, "save2");
        byte[] original = File.ReadAllBytes(slot0);
        XElement baseline = SaveComparison.Read(slot0);
        XElement duplicate = SaveComparison.Read(slot1);
        XElement different = SaveComparison.Read(slot2);

        Expect(SaveComparison.Compare(baseline, duplicate).Count == 0, "相同內容的不同槽位沒有差異");
        var acrossSlots = SaveComparison.Compare(baseline, different);
        Expect(SaveComparison.Categories.All(category => acrossSlots.Any(row => row.Category == category)),
            "save0 與 save2 顯示角色、武學、物品、進度與時間差異");
        Expect(acrossSlots.Any(row => row.Category == "物品" && GameXml.Matches(row.Search, "小还丹")),
            "簡中關鍵字可搜尋繁中道具差異");
        Expect(acrossSlots.All(row => row.Key != "UUID" && row.Key != "log"), "UUID 與日誌省略");

        var edited = new XElement(baseline);
        var roles = edited.Elements("Roles").ToArray();
        roles[1].SetAttributeValue("shenfa", "47");
        var skill = roles[0].Elements("sk").Single(entry => entry.Attr("name") == "黑沙掌");
        skill.SetAttributeValue("exp", "226");
        edited.Elements("i").Single(entry => entry.Attr("n") == "小还丹").SetAttributeValue("c", "9");
        edited.Elements("i").Single(entry => entry.Attr("n") == "银手镯")
            .Elements("t").First().SetAttributeValue("argvs", "奇门兵器,4");
        edited.Elements("k").Single(entry => entry.Attr("k") == "date").SetAttributeValue("v", "0001-02-20 14:00:00");
        edited.Elements("k").Single(entry => entry.Attr("k") == "UUID").SetAttributeValue("v", "private-guid");
        edited.Elements("k").Single(entry => entry.Attr("k") == "log").SetAttributeValue("v", "private-log");
        edited.Add(new XElement("k", new XAttribute("k", "未知鍵"), new XAttribute("v", "private-value")));
        var beforeCompare = new XElement(edited);
        var delta = SaveComparison.Compare(baseline, edited);
        Expect(delta.Count == 6, $"草稿只列出六筆可顯示差異，實際為 {delta.Count}");
        Expect(delta.Any(row => row.Key == "shenfa" && row.Subject.Contains("田青文") && row.Before == "46" && row.After == "47"),
            "只比較指定隊員的身法");
        Expect(delta.Any(row => row.Category == "武學" && row.Subject.Contains("黑沙掌") && row.After.Contains("226")),
            "武功經驗按角色歸屬");
        Expect(delta.Any(row => row.Category == "物品" && row.Subject.Contains("銀手鐲") && row.After.Contains("詞綴有差異")),
            "同件數的詞綴變更仍可見");
        Expect(delta.Any(row => row.Key == "未知鍵") && delta.All(row => !row.Search.Contains("private-")),
            "保留未知鍵並省略內容，且不顯示敏感欄位值");
        Expect(XNode.DeepEquals(beforeCompare, edited) && XNode.DeepEquals(duplicate, baseline) &&
            File.ReadAllBytes(slot0).AsSpan().SequenceEqual(original), "比較不改變任一份進度或原始檔");

        var ambiguous = new XElement(baseline);
        var member = ambiguous.Elements("Roles").Single(role => role.Attr("key") == "田青文");
        ambiguous.Add(new XElement(member));
        var ambiguousDiff = SaveComparison.Compare(baseline, ambiguous).Single();
        Expect(ambiguousDiff.Subject.Contains("田青文") && ambiguousDiff.After.Contains("2 筆") &&
            ambiguousDiff.Category == "角色", "同容器同鍵多筆不猜測哪一筆是原角色");
        Console.WriteLine("比較進度檢查通過");
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
