using System.IO;
using System.Xml.Linq;
using static JinYongX.Rules;

namespace JinYongX;

internal static class TimeGuideChecks
{
    public static void Run(string scripts, XElement save)
    {
        var original = new XElement(save);
        var data = TimeGuide.Read(scripts, save);
        Check(data.Issues.Count == 0 && data.Entries.Count(e => !e.Relative) == 53
            && data.Entries.Count(e => e.Relative) == 7, "V19 計時資料筆數不符");
        var temple = data.Entries.Where(e => e.Source == "门派大轮寺_新的一天").OrderBy(e => e.Days).ToArray();
        Check(temple.Length == 2 && temple[0].Days == "40" && temple[0].Other.Contains("门派大轮寺_大理高手1")
            && temple[1].Days == "60" && temple[1].Other.Length == 0, "同一事件的條件不可合併");
        var at = ParseDate("0001-02-11 10:00:00");
        Check(temple[0].At == at && temple[1].At == ParseDate("0001-03-03 10:00:00"), "完整天數須大於門檻");
        var e = temple[0];
        Check(e.Crossed(at.AddSeconds(-1), at) && e.Crossed(at, at.AddSeconds(-1))
            && !e.Crossed(at, at.AddSeconds(1)) && !e.Crossed(at.AddSeconds(-1), at.AddSeconds(-1)), "跨界判斷錯誤");
        Check(data.Entries.Single(x => x.Key == "长安一梦").At == null, "不能用開局時間代替缺少的計時鍵");
        var row = new XElement("k", new XAttribute("k", "TIMEKEY_长安一梦"),
            new XAttribute("v", "0001-02-18 23:59:59#15#original_长安一梦.半个月"));
        var sample = new XElement(save);
        sample.Add(row);
        var entry = TimeGuide.Timer(sample, "original_长安一梦开始", "长安一梦#15#original_长安一梦.半个月");
        Check(entry.At == ParseDate("0001-03-06 00:00:00") && entry.Relative, "相對計時嚴格超過 15 日才跨界");
        Check(TimeGuide.Timer(sample, "甲", "长安一梦#14#original_长安一梦.半个月").At == null
            && TimeGuide.Timer(sample, "甲", "长安一梦#15#乙").At == null, "計時與腳本不一致不可定位");
        var duplicate = new XElement(sample);
        duplicate.Add(new XElement(row));
        Check(TimeGuide.Timer(duplicate, "甲", "长安一梦#15#original_长安一梦.半个月").At == null, "計時鍵重複不可定位");
        row.SetAttributeValue("v", "0001/2/18 下午 11:59:59#15#");
        Check(TimeGuide.Timer(sample, "甲", "长安一梦#15").At == entry.At, "年在前的中文計時格式解析失敗");
        foreach (string value in new[] { "9999-12-31 23:59:59#15#", "01/02/0001 05:00:00#15#", "壞資料#15#", "0001-01-01 10:00:00#-1#" })
        {
            row.SetAttributeValue("v", value);
            Check(TimeGuide.Timer(sample, "甲", "长安一梦#15").At == null, "無法辨識的計時不可定位");
        }
        Check(TimeGuide.DayBoundary("2147483647") == null && TimeGuide.DayBoundary("-1") == null
            && TimeGuide.DayBoundary("0") == ParseDate("0001-01-02 10:00:00"), "天數範圍檢查");
        Check(TimeGuide.Read(Path.Combine(scripts, "missing"), save).Issues.Count == 2, "缺表需逐項說明");
        Check(XNode.DeepEquals(original, save), "期限預覽不可變更進度");
        Console.WriteLine("日數門檻、相對計時與未知條件檢查通過");
    }
}
