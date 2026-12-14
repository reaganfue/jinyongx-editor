using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Xml.Linq;
using static JinYongX.Rules;

namespace JinYongX;

internal sealed record TimeEntry(string Source, string Target, string Days, string Other,
    DateTime? At, string Key = "")
{
    public bool Relative => Key.Length > 0;
    public string Name => Relative ? Key : Target;
    public bool Crossed(DateTime from, DateTime to) => At is DateTime point && (from < point) != (to < point);
    public string Display => At is { } point ? point.ToString(DateFormat, CultureInfo.InvariantCulture) : "無法推算";
}

internal sealed class TimeGuide
{
    // SSWS V19 內建判斷。Lua 或其他劇情條件仍可能改變實際結果。
    private static readonly DateTime Origin = new(1, 1, 1, 10, 0, 0);
    private static readonly DateTimeFormatInfo ChineseClock = new() { AMDesignator = "上午", PMDesignator = "下午" };
    public List<TimeEntry> Entries { get; } = [];
    public List<string> Issues { get; } = [];
    private readonly Dictionary<string, byte[]> sources = [];

    public void VerifySources()
    {
        foreach (var (path, hash) in sources)
        {
            using var stream = File.OpenRead(path);
            if (!SHA256.HashData(stream).AsSpan().SequenceEqual(hash))
                throw new IOException($"{Path.GetFileName(path)} 已變更，請切換頁面重新核對時間條件。");
        }
    }

    private static int? DaysOf(string input) =>
        int.TryParse(input, NumberStyles.None, CultureInfo.InvariantCulture, out int days) ? days : null;

    public static DateTime? DayBoundary(string input)
    {
        // TriggerLogic.judgeCondition 以 TimeSpan.Days > N 判斷，滿 N 天仍在界線前。
        if (DaysOf(input) is not int days || days >= (DateTime.MaxValue - Origin).Days) return null;
        return Origin.AddDays(days + 1);
    }

    public static TimeEntry Timer(XElement save, string source, string setting)
    {
        var parts = setting.Split('#');
        string key = parts[0], target = parts.ElementAtOrDefault(2) ?? "";
        string count = parts.ElementAtOrDefault(1) ?? "";
        TimeEntry Unknown(string reason) => new(source, target, count, reason, null,
            key.Length > 0 ? key : "缺計時鍵");
        if (parts.Length is < 2 or > 3 || key.Length == 0 || DaysOf(count) is not int days)
            return Unknown("腳本的計時格式不明。");
        var rows = save.Elements("k").Where(r => r.Attr("k") == "TIMEKEY_" + key).ToArray();
        if (rows.Length == 0) return Unknown("此槽未見起算紀錄，無法確認是否開始或已結束。");
        if (rows.Length != 1) return Unknown("此槽計時鍵重複。");
        var stored = rows[0].Attr("v").Split('#');
        if (stored.Length is < 2 or > 3 || DaysOf(stored[1]) != days ||
            (stored.ElementAtOrDefault(2) ?? "") != target)
            return Unknown("進度的時限或後續事件與腳本不同。");
        if (!DateTime.TryParseExact(stored[0], [DateFormat, "yyyy/M/d H:mm:ss", "yyyy-M-d H:mm:ss", "yyyy/M/d tt h:mm:ss"],
            ChineseClock, DateTimeStyles.None, out var start))
            return Unknown("無法唯一判讀起算日期。");
        // RuntimeData.CheckTimeFlags 比較 TotalDays > N。存檔時間精度為秒。
        if (days > (DateTime.MaxValue.AddSeconds(-1) - start).TotalDays) return Unknown("日期超出可表示範圍。");
        return new(source, target, count, $"起算 {stored[0]}，超過 {days} 天。", start.AddDays(days).AddSeconds(1), key);
    }

    public static TimeGuide Read(string scripts, XElement save)
    {
        var guide = new TimeGuide();
        IEnumerable<XElement> Load(string file, string tag)
        {
            try
            {
                string path = Path.Combine(scripts, file);
                using var stream = File.OpenRead(path);
                var root = GameXml.Read(stream).Root!;
                if (root.Name != "root" || !root.Elements(tag).Any()) throw new InvalidDataException("資料表格式不符。");
                stream.Position = 0;
                guide.sources.Add(path, SHA256.HashData(stream));
                return root.Elements(tag);
            }
            catch (Exception error) when (GameXml.Expected(error))
            {
                guide.Issues.Add($"{file} 無法讀取，相關事件未列入。");
                return [];
            }
        }
        void AddDays(string source, string target, XElement branch)
        {
            var conditions = branch.Elements("condition").ToArray();
            foreach (var item in conditions.Where(c => c.Attr("type") == "exceed_day"))
            {
                string days = item.Attr("value");
                var others = conditions.Where(c => c != item).Select(c =>
                {
                    string label = c.Attr("type") switch
                    {
                        "in_menpai" => "門派", "in_team" => "在隊", "should_not_finish" => "需未完成",
                        "should_finish" => "需完成", _ => c.Attr("type")
                    };
                    return $"{label}・{c.Attr("value")}";
                });
                guide.Entries.Add(new(source, target, days, string.Join("　", others),
                    source.Length == 0 || target.Length == 0 ? null : DayBoundary(days)));
            }
        }
        foreach (var trigger in Load("globaltrigger.xml", "trigger"))
            AddDays(trigger.Attr("story"), trigger.Attr("story"), trigger);
        foreach (var story in Load("storys.xml", "story"))
        {
            string source = story.Attr("name");
            foreach (var result in story.Elements("result")) AddDays(source, result.Attr("value"), result);
            foreach (var action in story.Elements("action").Where(a => a.Attr("type") == "SET_TIME_KEY"))
                guide.Entries.Add(Timer(save, source, action.Attr("value")));
        }
        return guide;
    }
}
