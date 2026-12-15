using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace JinYongX;

internal sealed record Change(string Group, string Summary, Action<XElement> Edit)
{
    public override string ToString() => $"{Group}　{Summary}";
}

internal sealed class SaveDraft
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly byte[] original;
    private readonly XDocument document;
    private readonly List<Change> changes = [];
    public IReadOnlyList<Change> Changes => changes;
    public XElement Root { get; private set; }
    public bool Dirty => changes.Count != 0;

    public SaveDraft(byte[] bytes)
    {
        original = bytes;
        _ = Utf8.GetCharCount(bytes);
        using var stream = new MemoryStream(bytes, false);
        document = GameXml.Read(stream);
        if (document.Declaration?.Encoding is string encoding &&
            !encoding.Equals("utf-8", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("只支援 UTF-8 明文進度。");
        var root = document.Root!;
        if (root.Name != "gamesave" || root.Attr("name") != "save" || !root.Elements("Roles").Any())
            throw new InvalidDataException("請選擇含隊員的金庸群俠傳 X 明文進度。");
        Root = new XElement(root);
    }

    public void Apply(Change change)
    {
        var next = new XElement(Root);
        change.Edit(next);
        if (XNode.DeepEquals(next, Root)) throw new InvalidOperationException("內容沒有變化。");
        changes.Add(change);
        Root = next;
        if (XNode.DeepEquals(Root, document.Root)) changes.Clear();
    }

    public void Remove(int index)
    {
        if (index < 0 || index >= changes.Count) throw new InvalidOperationException("請先選擇要撤銷的變更。");
        var next = new XElement(document.Root!);
        try
        {
            for (var i = 0; i < changes.Count; i++)
                if (i != index) changes[i].Edit(next);
        }
        catch (Exception e) when (GameXml.Expected(e))
        {
            throw new InvalidOperationException("後續操作依賴此變更。請先撤銷後續的相關項目。", e);
        }
        changes.RemoveAt(index);
        Root = next;
        if (XNode.DeepEquals(Root, document.Root)) changes.Clear();
    }

    public void Reset()
    {
        changes.Clear();
        Root = new XElement(document.Root!);
    }

    public byte[] Encode()
    {
        if (!Dirty) return original;
        bool bom = original.AsSpan().StartsWith(Encoding.UTF8.Preamble);
        var result = PatchAttributes(bom);
        if (result == null || !XNode.DeepEquals(Root, new SaveDraft(result).Root))
        {
            var output = new XDocument(document);
            output.Root!.ReplaceWith(new XElement(Root));
            using var stream = new MemoryStream();
            using (var writer = XmlWriter.Create(stream, new XmlWriterSettings {
                OmitXmlDeclaration = document.Declaration == null, Encoding = new UTF8Encoding(bom),
                NewLineHandling = NewLineHandling.Entitize, Indent = false
            })) output.Save(writer);
            result = stream.ToArray();
        }
        var verified = new SaveDraft(result);
        if (!XNode.DeepEquals(Root, verified.Root))
            throw new InvalidDataException("重新解析結果與草稿不同，已停止儲存。");
        return result;
    }

    // 只動既有屬性時依 XML 行列定位，保留未編輯區段的原始編碼和跳脫字元。
    private byte[]? PatchAttributes(bool bom)
    {
        var left = document.Root!.DescendantsAndSelf().ToArray();
        var right = Root.DescendantsAndSelf().ToArray();
        if (left.Length != right.Length) return null;
        var text = Utf8.GetString(original, bom ? 3 : 0, original.Length - (bom ? 3 : 0));
        var lines = new List<int> { 0 };
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] is not ('\n' or '\r')) continue;
            if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
            lines.Add(i + 1);
        }
        var patches = new List<(int Start, int Count, string Value)>();
        for (int i = 0; i < left.Length; i++)
        {
            var a = left[i];
            var b = right[i];
            if (a.Name != b.Name || !a.Attributes().Select(x => x.Name).SequenceEqual(b.Attributes().Select(x => x.Name)))
                return null;
            foreach (var old in a.Attributes())
            {
                var value = b.Attribute(old.Name)!.Value;
                if (value == old.Value) continue;
                var pos = (IXmlLineInfo)old;
                if (!pos.HasLineInfo() || old.Name.Namespace != XNamespace.None) return null;
                int offset = lines[pos.LineNumber - 1] + pos.LinePosition - 1;
                var prefix = new Regex(@"\G" + Regex.Escape(old.Name.LocalName) + """\s*=\s*(['"])""").Match(text, offset);
                if (!prefix.Success) return null;
                int start = offset + prefix.Length;
                int end = text.IndexOf(prefix.Groups[1].Value[0], start);
                if (end < 0) return null;
                string escaped = value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")
                    .Replace("\"", "&quot;").Replace("'", "&apos;").Replace("\n", "&#xA;")
                    .Replace("\r", "&#xD;").Replace("\t", "&#x9;");
                patches.Add((start, end - start, escaped));
            }
        }
        var sb = new StringBuilder(text);
        foreach (var p in patches.OrderByDescending(p => p.Start)) sb.Remove(p.Start, p.Count).Insert(p.Start, p.Value);
        var bytes = Utf8.GetBytes(sb.ToString());
        return bom ? [.. Encoding.UTF8.Preamble, .. bytes] : bytes;
    }
}

internal static class Rules
{
    public static readonly Dictionary<string, string> Fields = new()
    {
        ["level"]="等級", ["exp"]="角色經驗", ["leftpoint"]="剩餘點數",
        ["maxhp"]="生命上限", ["maxmp"]="內力上限", ["wuxing"]="悟性", ["shenfa"]="身法",
        ["bili"]="臂力", ["gengu"]="根骨", ["fuyuan"]="福緣", ["dingli"]="定力",
        ["quanzhang"]="拳掌", ["jianfa"]="劍法", ["daofa"]="刀法", ["qimen"]="奇門"
    };

    public static int Number(string text, int minimum = 0)
    {
        if (!int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            || value < minimum || !text.Trim().All(char.IsAsciiDigit))
            throw new InvalidOperationException($"請輸入 {minimum} 以上的整數，檔案欄位只支援 32 位元整數。");
        return value;
    }

    public static int Target(string old, string input, int mode, int min = 0)
    {
        var value = Number(input);
        long result = mode switch { 1 => (long)Number(old) + value, 2 => (long)Number(old) - value, _ => value };
        if (result < min || result > int.MaxValue) throw new InvalidOperationException($"結果必須至少為 {min} 且符合整數範圍。");
        return (int)result;
    }

    public static XElement Role(XElement root, int index) => root.Elements("Roles").ElementAtOrDefault(index)
        ?? throw new InvalidOperationException("找不到該隊員。");
    public static string Identity(XElement role) => $"{role.Attr("name")}〔{role.Attr("key")}〕";
    public static XElement Key(XElement root, string key)
    {
        var rows = root.Elements("k").Where(x => x.Attr("k") == key).ToArray();
        if (rows.Length != 1 || rows[0].Attribute("v") == null)
            throw new InvalidOperationException($"缺少或重複的進度鍵 {key}，保留原文。");
        return rows[0];
    }

    public static void Check(bool valid, string error = "所選資料已變動，請重新選擇。")
    {
        if (!valid) throw new InvalidOperationException(error);
    }

    public static Change Attribute(XElement root, int index, string field, int target, bool applyModLimit = true)
    {
        var role = Role(root, index);
        Check(Fields.ContainsKey(field), "無法識別此項屬性。");
        if (applyModLimit) HeroAttributes.Validate(role, field, target);
        string before = role.Attr(field);
        Number(before);
        Check(target >= (field is "level" or "maxhp" or "maxmp" ? 1 : 0), "數值過低。");
        string key = role.Attr("key");
        return new(Identity(role), $"{Fields[field]}　{before} → {target}", x =>
        {
            var person = Role(x, index);
            Check(person.Attr("key") == key && person.Attr(field) == before);
            person.SetAttributeValue(field, target);
        });
    }

    public static Change Money(XElement root, int target)
    {
        var old = Key(root, "money").Attr("v");
        Number(old);
        Check(target >= 0, "銀兩不可為負數。");
        return new("本局", $"銀兩　{old} → {target}", x =>
        {
            var field = Key(x, "money");
            Check(field.Attr("v") == old);
            field.SetAttributeValue("v", target);
        });
    }

    public const string DateFormat = "yyyy-MM-dd HH:mm:ss";
    public static DateTime ParseDate(string input)
    {
        if (!DateTime.TryParseExact(input.Trim(), DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            throw new InvalidOperationException("日期無效，請依 0001-02-19 14:00:00 格式輸入。");
        return date;
    }

    public static Change Clock(XElement save, DateTime value)
    {
        var before = Key(save, "date").Attr("v");
        ParseDate(before);
        var after = value.ToString(DateFormat, CultureInfo.InvariantCulture);
        var info = save.Attr("information").Split('#');
        Check(info.Length == 8 && info[2] == before, "日期與選單摘要不一致，暫停設時。");
        return new("江湖時間", $"{before} → {after}（含選單摘要）", root =>
        {
            var date = Key(root, "date");
            var parts = root.Attr("information").Split('#');
            Check(date.Attr("v") == before && parts.Length == 8 && parts[2] == before);
            parts[2] = after;
            date.SetAttributeValue("v", after);
            root.SetAttributeValue("information", string.Join('#', parts));
        });
    }
}
