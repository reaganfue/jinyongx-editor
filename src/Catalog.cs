using System.IO;
using System.Xml;
using System.Xml.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace JinYongX;

internal static class GameXml
{
    public static XElement Load(string path)
    {
        using var stream = File.OpenRead(path);
        return Read(stream).Root!;
    }

    public static XDocument Read(Stream stream)
    {
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
            MaxCharactersInDocument = 32 * 1024 * 1024
        });
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo);
    }

    public static bool Expected(Exception ex) => ex is IOException or UnauthorizedAccessException
        or InvalidDataException or InvalidOperationException or FormatException or OverflowException
        or ArgumentException or XmlException or NotSupportedException;

    public static string Attr(this XElement node, string key) => (string?)node.Attribute(key) ?? "";
    public static string ValueOf(this XElement save, string key) =>
        save.Elements("k").FirstOrDefault(e => e.Attr("k") == key)?.Attr("v") ?? "";

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int LCMapStringEx(string locale, uint flags, string source, int length,
        [Out] char[] destination, int capacity, IntPtr version, IntPtr reserved, IntPtr sortHandle);

    public static string Traditional(string text)
    {
        if (text.Length == 0) return text;
        var buffer = new char[text.Length * 2];
        int length = LCMapStringEx("", 0x04000000, text, text.Length, buffer, buffer.Length,
            IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        return length > 0 ? new string(buffer, 0, length) : text;
    }

    public static bool Matches(string text, string term) => string.IsNullOrWhiteSpace(term)
        || text.Contains(term.Trim(), StringComparison.OrdinalIgnoreCase)
        || Traditional(text).Contains(Traditional(term.Trim()), StringComparison.OrdinalIgnoreCase);
}

internal sealed class Catalog
{
    internal static readonly Dictionary<string, string> SkillTypes = new()
        { ["sk"] = "外功", ["i"] = "內功", ["sp"] = "特殊技能" };

    private static readonly string[] Types = ["消耗品", "兵器", "防具", "飾品", "秘籍", "任務物品",
        "特殊技能書", "天賦書", "強化", "特殊", "殘章", "場景", "秘籍二", "場景二"];

    public string Scripts { get; }
    public List<string> Issues { get; } = [];
    public Dictionary<string, XElement> Items { get; }
    public Dictionary<string, Dictionary<string, XElement>> Skills { get; }
    public Dictionary<string, string> Talents { get; }
    public string[] Attributes { get; }
    public XElement? Shared { get; }
    private readonly Dictionary<string, byte[]> fingerprints = [];

    public void VerifySources()
    {
        foreach (var (file, fingerprint) in fingerprints)
        {
            using var stream = File.OpenRead(file);
            if (!SHA256.HashData(stream).AsSpan().SequenceEqual(fingerprint))
                throw new IOException($"{Path.GetFileName(file)} 已變更。請先另存草稿副本，重新載入核對圖鑑。");
        }
    }

    public Catalog(string scripts, string? sharedPath)
    {
        Scripts = scripts;
        Items = Table("items", "item");
        Skills = new()
        {
            ["sk"] = Table("skills", "skill"),
            ["i"] = Table("internal_skills", "internal_skill"),
            ["sp"] = Table("special_skills", "special_skill")
        };
        Attributes = Items.Values.Concat(Skills.Values.SelectMany(table => table.Values))
            .SelectMany(v => v.Elements("trigger")).Where(t => t.Attr("name") == "attribute")
            .Select(t => t.Attr("argvs").Split(',')[0]).Where(name => name.Length > 0).Distinct().ToArray();
        Talents = Table("resource", "resource", "key")
            .Where(p => p.Key.StartsWith("天赋.", StringComparison.Ordinal) && p.Key.Length > 3)
            .ToDictionary(p => p.Key[3..], p => p.Value.Attr("value"));
        if (sharedPath != null)
        {
            try
            {
                var shared = GameXml.Load(sharedPath);
                if (shared.Name == "globalsave") Shared = shared;
                else Issues.Add("共用進度格式不符");
            }
            catch (Exception e) when (GameXml.Expected(e)) { Issues.Add("無法讀取共用進度"); }
        }
    }

    private Dictionary<string, XElement> Table(string file, string element, string key = "name")
    {
        try
        {
            string source = Path.Combine(Scripts, file + ".xml");
            using var stream = File.OpenRead(source);
            var root = GameXml.Read(stream).Root!;
            stream.Position = 0;
            fingerprints[source] = SHA256.HashData(stream);
            var groups = root.Elements(element).Where(e => e.Attr(key) != "").GroupBy(e => e.Attr(key)).ToArray();
            if (groups.Length == 0 || groups.Any(g => g.Count() > 1))
                Issues.Add($"{file} 有缺漏或重複鍵，已略過不明項目");
            return groups.Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single());
        }
        catch (Exception e) when (GameXml.Expected(e))
        {
            Issues.Add($"無法讀取 {file}.xml");
            return [];
        }
    }

    public static string Category(XElement item) => int.TryParse(item.Attr("type"), out int code)
        && code >= 0 && code < Types.Length ? Types[code] : "未知";
    public static bool IsGear(XElement? item) => item?.Attr("type") is "1" or "2" or "3";
    public static bool MayAdd(XElement? item) => item?.Attr("type") is "0" or "1" or "2" or "3"
        or "4" or "6" or "7" or "8" or "10" or "12";

    public string Explain(string name)
    {
        if (!Items.TryGetValue(name, out var def)) return "圖鑑找不到此物品，保留存檔原文。";
        var effects = def.Elements().Select(t =>
            $"{(t.Name == "require" ? "需求" : "效果")} {t.Attr("name")} {t.Attr("argvs")}");
        return $"{Category(def)}　{def.Attr("desc")}　天賦 {def.Attr("talent")}　表價 {def.Attr("price")}\n"
            + string.Join("　", effects);
    }
}
