using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Xml.Linq;

namespace JinYongX;

internal enum RelationKind { Person, Sect, Morality, Other }

internal sealed record RelationRow(string Key, string Name, RelationKind Kind, bool Present, string? Raw, string? Problem)
{
    internal bool Writable => Problem == null;
    internal string Category => Kind switch
    {
        RelationKind.Person => "人物好感",
        RelationKind.Sect => "門派關係",
        RelationKind.Morality => "本槽道德",
        _ => "其他紀錄"
    };

    public override string ToString() =>
        $"{Category}　{GameXml.Traditional(Name)}　〔{Key}〕　{(Raw is null or "" ? "—" : Raw)}"
        + (Problem == null ? "" : $"　｜　唯讀・{Problem}");
}

internal sealed class Relations
{
    private const string Prefix = "HAOGAN";
    private const string MoralityKey = "daode";
    private const string SectName = "神水宫";
    private const string SectId = SectName + "道德";
    internal const string PersonGroup = "人物好感";
    internal const string SectGroup = "門派關係";

    // 部分計數在 V19 也有佔位角色模板，角色表與劇情引用合併仍須排除。
    private static readonly HashSet<string> Counters = new(StringComparer.OrdinalIgnoreCase)
        { "ntr", "淫邪", "淫乱", "女性化", "后宫" };

    private readonly Dictionary<string, (string Name, RelationKind Kind)> known = new(StringComparer.Ordinal)
        { [MoralityKey] = ("道德", RelationKind.Morality) };
    private readonly Dictionary<string, byte[]> sources = new(StringComparer.Ordinal);
    private readonly List<string> issues = [];
    internal string Issues => string.Join("、", issues);

    internal Relations(string scripts)
    {
        var ids = Read(scripts, "storys.xml").Concat(Read(scripts, "globaltrigger.xml"))
            .SelectMany(node => node.DescendantsAndSelf())
            .Where(node => (node.Name == "action" && node.Attr("type") == "HAOGAN")
                || (node.Name == "condition" && node.Attr("type") is "haogan_less_than" or "haogan_more_than"))
            .Select(node => node.Attr("value").Split('#'))
            .Where(parts => parts.Length == 2 && parts[0].Length > 0 && TryInteger(parts[1], out _))
            .Select(parts => parts[0]).ToHashSet(StringComparer.Ordinal);

        var roles = Read(scripts, "roles.xml").Where(node => node.Name == "role");
        foreach (var group in roles.GroupBy(node => node.Attr("key"), StringComparer.Ordinal))
        {
            if (!ids.Contains(group.Key) || Counters.Contains(group.Key) || group.Count() != 1) continue;
            string name = group.Single().Attr("name");
            if (name.Length > 0) known.Add(Prefix + group.Key, (name, RelationKind.Person));
        }

        var sects = Read(scripts, "menpai.xml");
        if (ids.Contains(SectId) && sects.Count(node => node.Name == "menpai" && node.Attr("name") == SectName) == 1)
            known[Prefix + SectId] = (SectId, RelationKind.Sect);
    }

    private XElement[] Read(string scripts, string file)
    {
        string path = Path.Combine(scripts, file);
        try
        {
            using var stream = File.OpenRead(path);
            var root = GameXml.Read(stream).Root!;
            if (root.Name != "root") throw new InvalidDataException();
            stream.Position = 0;
            sources.Add(path, SHA256.HashData(stream));
            return root.Elements().ToArray();
        }
        catch (Exception ex) when (GameXml.Expected(ex))
        {
            issues.Add($"無法讀取 {file}");
            return [];
        }
    }

    internal void VerifySources(bool person, bool sect)
    {
        foreach (var (path, fingerprint) in sources)
        {
            string file = Path.GetFileName(path);
            if ((file == "roles.xml" && !person) || (file == "menpai.xml" && !sect)) continue;
            using var stream = File.OpenRead(path);
            Rules.Check(SHA256.HashData(stream).AsSpan().SequenceEqual(fingerprint),
                $"{file} 已變更，請先另存草稿，再重新載入核對關係資料。");
        }
    }

    internal RelationRow[] Rows(XElement save)
    {
        var rows = save.Elements("k").Where(node => node.Attr("k").StartsWith(Prefix, StringComparison.Ordinal)
                || node.Attr("k") == MoralityKey)
            .ToLookup(node => node.Attr("k"), StringComparer.Ordinal);
        return known.Keys.Concat(rows.Select(group => group.Key)).Distinct(StringComparer.Ordinal)
            .Select(key => Row(key, rows[key].Take(2).ToArray()))
            .OrderBy(row => row.Kind).ThenBy(row => row.Name, StringComparer.CurrentCulture).ToArray();
    }

    private RelationRow Row(string key, XElement[] entries)
    {
        var (name, kind) = known.GetValueOrDefault(key, (key, RelationKind.Other));
        string? raw = entries is [var single] ? (string?)single.Attribute("v") : null;
        string? problem = entries.Length switch
        {
            0 => "本槽未記錄",
            > 1 => "鍵重複",
            _ when raw == null => "缺少數值",
            _ when kind == RelationKind.Other => Counters.Contains(key[Prefix.Length..]) ? "其他計數" : "用途未確認",
            _ when !TryInteger(raw!, out int value) || (kind != RelationKind.Morality && value < 0) => "原值格式或意義未確認",
            _ => null
        };
        return new(key, name, kind, entries.Length > 0, raw, problem);
    }

    private static bool TryInteger(string text, out int value) =>
        int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);

    internal Change Edit(XElement save, string key, string input, int mode)
    {
        Rules.Check(known.ContainsKey(key), "這筆關係用途未確認，保留原文。");
        var row = Row(key, save.Elements("k").Where(node => node.Attr("k") == key).Take(2).ToArray());
        Rules.Check(row.Writable, $"「{row.Name}」{row.Problem}，保留原文。");
        string before = row.Raw!;
        int current = int.Parse(before, CultureInfo.InvariantCulture);
        Rules.Check(mode is >= 0 and <= 2, "請選擇設為、增加或減少。");
        Rules.Check(TryInteger(input.Trim(), out int amount) && (mode == 0 || amount >= 0),
            mode == 0 ? "請輸入 32 位元整數。" : "請輸入 32 位元非負整數作為增減量。");
        long target = mode switch { 1 => (long)current + amount, 2 => (long)current - amount, _ => amount };
        Rules.Check(target is >= int.MinValue and <= int.MaxValue, "結果超出 32 位元整數範圍。");
        Rules.Check(row.Kind == RelationKind.Morality || target >= 0, "關係數值不可低於 0。");
        Rules.Check(target != current, "數值沒有變化。");

        return new(row.Category, $"{GameXml.Traditional(row.Name)}　{before} → {target}", root =>
        {
            var entry = Rules.Key(root, key);
            Rules.Check(entry.Attr("v") == before, "此數值已變更，請重新選擇。");
            entry.SetAttributeValue("v", target);
        });
    }
}

public partial class MainWindow
{
    private Catalog? relationBooks;
    private Relations? relations;
    private string relationQuery = "", relationSelection = "";

    private void VerifyRelationSources()
    {
        bool person = draft!.Changes.Any(change => change.Group == Relations.PersonGroup);
        bool sect = draft.Changes.Any(change => change.Group == Relations.SectGroup);
        if (person || sect) relations!.VerifySources(person, sect);
    }

    private void ShowRelations()
    {
        if (relationBooks != Books)
        {
            relationBooks = Books;
            relations = new Relations(Books.Scripts);
            relationQuery = relationSelection = "";
        }
        var data = relations!;
        var rows = data.Rows(Save);
        var morality = rows.Single(row => row.Kind == RelationKind.Morality);
        var moralMode = Choices("道德調整方式", ["設為", "增加", "減少"], 96);
        var moralInput = Input("道德目標值", morality.Raw ?? "", 120);
        var moralPreview = Warning("");
        AutomationProperties.SetName(moralPreview, "道德預覽");
        Change MoralChange() => data.Edit(Save, morality.Key, moralInput.Text, moralMode.SelectedIndex);
        var applyMoral = ActionButton("加入道德草稿", () => Stage(MoralChange()), true);
        moralInput.IsEnabled = moralMode.IsEnabled = morality.Writable;
        moralMode.SelectionChanged += (_, _) => moralInput.Text = moralMode.SelectedIndex == 0 ? morality.Raw ?? "" : "0";
        Watch(moralPreview, () => Preview(morality, MoralChange, applyMoral), moralInput, moralMode);
        Card("本槽道德", Hint($"目前道德　{morality.Raw ?? "—"}"), Row(moralMode, moralInput, applyMoral), moralPreview);

        var candidates = rows.Where(row => row.Kind != RelationKind.Morality).ToArray();
        var search = Input("搜尋關係", relationQuery, 208);
        var list = List("關係清單", 120);
        var mode = Choices("關係調整方式", ["設為", "增加", "減少"], 96);
        var input = Input("關係目標值", "", 120);
        var preview = Warning("");
        AutomationProperties.SetName(preview, "關係預覽");
        RelationRow? Selection() => list.SelectedItem as RelationRow;
        Change RelationChange() => data.Edit(Save, Selection()?.Key ?? "", input.Text, mode.SelectedIndex);
        var applyRelation = ActionButton("加入關係草稿", () =>
        {
            var change = RelationChange();
            data.VerifySources(change.Group == Relations.PersonGroup, change.Group == Relations.SectGroup);
            Stage(change);
        }, true);

        void Select()
        {
            var row = Selection();
            relationSelection = row?.Key ?? "";
            input.IsEnabled = mode.IsEnabled = row?.Writable == true;
            mode.SelectedIndex = 0;
            input.Text = row?.Raw ?? "";
        }

        void Filter()
        {
            relationQuery = search.Text;
            string previous = relationSelection;
            var matches = candidates.Where(row => (row.Present || !string.IsNullOrWhiteSpace(relationQuery))
                && GameXml.Matches($"{row.Name} {row.Key} {row.Category}", relationQuery)).ToArray();
            list.ItemsSource = matches;
            list.SelectedItem = matches.FirstOrDefault(row => row.Key == previous);
            if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem);
            Select();
        }

        list.SelectionChanged += (_, _) => Select();
        mode.SelectionChanged += (_, _) => input.Text = mode.SelectedIndex == 0 ? Selection()?.Raw ?? "" : "0";
        search.TextChanged += (_, _) => Filter();
        Filter();
        Watch(preview, () => Preview(Selection(), RelationChange, applyRelation), list, input, mode);
        Card("人物好感與門派關係", Row(Label("名稱或鍵"), search), list,
            Row(mode, input, applyRelation), preview,
            Hint("加入草稿後可在「變更與復原」撤銷。寫回後在遊戲重讀本槽，再確認劇情條件。"));
        if (data.Issues != "") Body.Children.Add(Warning($"{data.Issues}。無法核對的關係仍可查閱。"));
    }

    private static string Preview(RelationRow? row, Func<Change> change, Button apply)
    {
        apply.IsEnabled = false;
        if (row == null) return "請搜尋並選取一筆關係。清空搜尋可查看本槽原有的紀錄。";
        if (!row.Writable) return $"{GameXml.Traditional(row.Name)}　｜　{row.Problem}";
        string result = change().Summary;
        apply.IsEnabled = true;
        return result;
    }
}
