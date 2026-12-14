using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Xml.Linq;

namespace JinYongX;

internal enum RelationKind { Person, Sect, Morality, Other }

internal sealed record RelationRow(string Key, string Name, RelationKind Kind, bool Present, string? Raw, string? Problem)
{
    public string Title => GameXml.Traditional(Name);
    public string ValueText => !Present ? "未記錄" : Writable ? Raw! : $"{Raw ?? "—"} · {Problem}";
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

    // SSWS V19 兩份進度均有這些人物鍵，但劇情表未以 HAOGAN 動作或條件引用。
    private static readonly string[] ObservedPeople =
        ["郭襄", "阿朱", "周芷若", "赵敏", "阿碧", "赵灵儿", "林月如", "李筱筠", "林青儿", "阿奴", "盖罗娇", "北丑"];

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

        var roles = Read(scripts, "roles.xml").Where(node => node.Name == "role").ToArray();
        var byKey = roles.ToLookup(node => node.Attr("key"), StringComparer.Ordinal);
        var byName = roles.ToLookup(node => node.Attr("name"), StringComparer.Ordinal);
        foreach (string id in ids.Concat(ObservedPeople).Distinct(StringComparer.Ordinal))
        {
            if (Counters.Contains(id) || id == SectId) continue;
            var matches = byKey[id].ToArray();
            // 例如「黃衫女子」的劇情以「楊念昔」記錄好感。保留劇情原鍵，不另建模板鍵。
            if (matches.Length == 0 && ids.Contains(id)) matches = byName[id].ToArray();
            if (matches is not [var role] || byKey[role.Attr("key")].Count() != 1) continue;
            string key = role.Attr("key"), name = role.Attr("name");
            if (name.Length == 0 || key.Length == 0 || Counters.Contains(key) || (!ids.Contains(id) && name != id)) continue;
            known.Add(Prefix + id, (id == key ? name : $"{name}（{key}）", RelationKind.Person));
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
            .OrderBy(row => row.Kind).ThenByDescending(row => row.Present).ThenBy(row => row.Name, StringComparer.CurrentCulture).ToArray();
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

    private static int Target(RelationRow row, string input, int mode)
    {
        Rules.Check(row.Present || mode == 0, "未記錄的人物只能直接設為指定值，無法推算增減。");
        Rules.Check(mode is >= 0 and <= 2, "請選擇設為、增加或減少。");
        Rules.Check(TryInteger(input.Trim(), out int amount) && (mode == 0 || amount >= 0),
            mode == 0 ? "請輸入 32 位元整數。" : "請輸入 32 位元非負整數作為增減量。");
        long target = amount;
        if (mode != 0)
        {
            long current = int.Parse(row.Raw!, CultureInfo.InvariantCulture);
            target = mode == 1 ? current + amount : current - amount;
        }
        Rules.Check(target is >= int.MinValue and <= int.MaxValue, $"「{row.Title}」結果超出 32 位元整數範圍。");
        Rules.Check(row.Kind == RelationKind.Morality || target >= 0, $"「{row.Title}」關係數值不可低於 0。");
        return (int)target;
    }

    internal Change EditPeople(XElement save, string[] keys, string input, int mode, bool includeMissing,
        List<string>? details = null)
    {
        Rules.Check(keys.Length > 0 && keys.Distinct(StringComparer.Ordinal).Count() == keys.Length,
            "請選取人物，同一人物只能選取一次。");
        var rows = Rows(save).ToDictionary(row => row.Key, StringComparer.Ordinal);
        var edits = new List<(RelationRow Row, int Value)>();
        foreach (string key in keys)
        {
            if (!rows.TryGetValue(key, out var row) || row.Kind != RelationKind.Person)
                throw new InvalidOperationException("批次只能調整已核對的人物好感。");
            Rules.Check(row.Present || includeMissing, $"「{row.Title}」尚未記錄，請先勾選「允許新增未記錄人物」。");
            Rules.Check(!row.Present || row.Writable, $"「{row.Title}」{row.Problem}，已停止整批修改。");
            int target = Target(row, input, mode);
            if (row.Present && int.Parse(row.Raw!, CultureInfo.InvariantCulture) == target) continue;
            edits.Add((row, target));
        }
        Rules.Check(edits.Count != 0, "數值沒有變化。");
        string Describe((RelationRow Row, int Value) edit) =>
            $"{edit.Row.Title}　{edit.Row.Raw ?? "未記錄"} → {edit.Value}";
        details?.AddRange(edits.Select(Describe));
        int added = edits.Count(edit => !edit.Row.Present);
        string operation = mode switch { 1 => "增加", 2 => "減少", _ => "設為" };
        string summary = keys.Length == 1 ? Describe(edits[0])
            : $"{operation} {input.Trim()}　更新 {edits.Count - added} 人、新增 {added} 人、同值略過 {keys.Length - edits.Count} 人";
        return new(PersonGroup, summary, root =>
        {
            var entries = root.Elements("k").ToLookup(node => node.Attr("k"), StringComparer.Ordinal);
            foreach (var (row, _) in edits)
            {
                var current = entries[row.Key].ToArray();
                Rules.Check(row.Present ? current is [var one] && (string?)one.Attribute("v") == row.Raw
                    : current.Length == 0, $"「{row.Title}」的紀錄已變更，請重新選取。");
            }
            var last = root.Elements("k").LastOrDefault();
            foreach (var (row, target) in edits)
            {
                if (row.Present) entries[row.Key].Single().SetAttributeValue("v", target);
                else
                {
                    var node = new XElement("k", new XAttribute("k", row.Key), new XAttribute("v", target));
                    if (last == null) root.Add(node);
                    else last.AddAfterSelf(node);
                    last = node;
                }
            }
        });
    }

    internal Change Edit(XElement save, string key, string input, int mode)
    {
        Rules.Check(known.ContainsKey(key), "這筆關係用途未確認，保留原文。");
        var row = Row(key, save.Elements("k").Where(node => node.Attr("k") == key).Take(2).ToArray());
        Rules.Check(row.Writable, $"「{row.Name}」{row.Problem}，保留原文。");
        string before = row.Raw!;
        int current = int.Parse(before, CultureInfo.InvariantCulture);
        int target = Target(row, input, mode);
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

        var candidates = rows.Where(row => row.Kind != RelationKind.Morality).ToArray();
        var people = candidates.Where(row => row.Kind == RelationKind.Person).ToArray();
        var search = Input("搜尋關係", relationQuery, 162);
        var filter = Choices("關係篩選", ["全部關係", "已記錄人物", "未記錄人物", "門派與其他"], 145);
        var list = List("關係清單", 248);
        list.ItemTemplate = (DataTemplate)FindResource("RelationTemplate");
        list.SelectionMode = SelectionMode.Extended;
        var include = new CheckBox { Content = "允許新增未記錄人物", VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(include, "允許新增未記錄人物");
        var count = Label("", 15, "#145548", true);
        var mode = Choices("關係調整方式", ["設為", "增加", "減少"], 90);
        var input = Input("關係目標值", "", 90);
        var preview = Warning("");
        var details = List("人物好感差異", 128);
        AutomationProperties.SetName(preview, "關係預覽");
        AutomationProperties.SetName(count, "關係選取統計");
        RelationRow[] Selected() => list.SelectedItems.Cast<RelationRow>().ToArray();
        bool Eligible(RelationRow row) => row.Kind == RelationKind.Person &&
            (row.Writable || (!row.Present && include.IsChecked == true));
        Change RelationChange(List<string>? changes = null)
        {
            var selected = Selected();
            if (selected is [{ Kind: RelationKind.Sect } sect])
                return data.Edit(Save, sect.Key, input.Text, mode.SelectedIndex);
            return data.EditPeople(Save, selected.Select(r => r.Key).ToArray(), input.Text, mode.SelectedIndex,
                include.IsChecked == true, changes);
        }
        var applyRelation = ActionButton("加入關係草稿", () =>
        {
            var change = RelationChange();
            data.VerifySources(change.Group == Relations.PersonGroup, change.Group == Relations.SectGroup);
            Stage(change);
        }, true);
        bool updating = false;
        bool allSelected = false;
        var selectAll = new Button { Content = "全選可改人物" };
        var clear = ActionButton("取消選取", () => list.UnselectAll());

        void RefreshPreview()
        {
            if (updating) return;
            applyRelation.IsEnabled = false;
            details.ItemsSource = null;
            details.Visibility = Visibility.Collapsed;
            var selected = Selected();
            try
            {
                if (selected.Length == 0)
                    preview.Text = list.Items.Count == 0 ? "找不到符合的關係，請更換篩選或搜尋。" :
                        "點選一人，或按住 Ctrl、Shift 多選。全選只包含篩選內可調整的人物。";
                else if (selected is [var row] && !row.Writable && (row.Kind != RelationKind.Person || row.Present))
                    preview.Text = $"{row.Title}　｜　{row.Problem}";
                else if (input.IsEnabled && string.IsNullOrWhiteSpace(input.Text))
                    preview.Text = selected.Any(r => !r.Present) ? "請填入好感值。未記錄的人物會新增紀錄。" : "請填入好感值或增減量。";
                else
                {
                    var changes = new List<string>();
                    var change = RelationChange(changes);
                    preview.Text = change.Summary;
                    if (selected.Length > 1)
                    {
                        details.ItemsSource = changes;
                        details.Visibility = Visibility.Visible;
                    }
                    applyRelation.IsEnabled = true;
                }
            }
            catch (Exception e) when (GameXml.Expected(e)) { preview.Text = e.Message; }
        }

        void Select(bool keepInput = false)
        {
            updating = true;
            var selected = Selected();
            relationSelection = selected.Length == 1 ? selected[0].Key : "";
            int available = list.Items.Cast<RelationRow>().Count(Eligible);
            selectAll.IsEnabled = available > 0;
            clear.IsEnabled = selected.Length > 0;
            count.Text = $"可全選 {available} 人　｜　已選 {selected.Length} 筆";
            input.IsEnabled = selected is [{ Kind: RelationKind.Sect, Writable: true }]
                || (selected.Length > 0 && selected.All(Eligible));
            mode.IsEnabled = input.IsEnabled && selected.All(r => r.Present);
            if (!mode.IsEnabled && mode.SelectedIndex != 0) keepInput = false;
            if (!keepInput)
            {
                mode.SelectedIndex = 0;
                input.Text = selected.Length == 1 ? selected[0].Raw ?? "" : "";
            }
            updating = false;
            RefreshPreview();
        }

        void SelectAllPeople(bool reset)
        {
            updating = true;
            list.UnselectAll();
            foreach (var row in list.Items.Cast<RelationRow>().Where(Eligible))
                list.SelectedItems.Add(row);
            allSelected = true;
            Select(!reset);
        }

        void Filter()
        {
            updating = true;
            allSelected = false;
            relationQuery = search.Text;
            var matches = candidates.Where(row => (filter.SelectedIndex switch
            {
                1 => row.Kind == RelationKind.Person && row.Present,
                2 => row.Kind == RelationKind.Person && !row.Present,
                3 => row.Kind != RelationKind.Person,
                _ => true
            }) && GameXml.Matches($"{row.Name} {row.Key} {row.Category}", relationQuery)).ToArray();
            list.ItemsSource = matches;
            list.SelectedItem = matches.FirstOrDefault(row => row.Key == relationSelection);
            if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem);
            Select();
        }

        void ToggleMissing(object sender, RoutedEventArgs args)
        {
            if (allSelected) SelectAllPeople(false);
            else Select(true);
        }
        selectAll.Click += (_, _) => Run(() => SelectAllPeople(true));
        include.Checked += ToggleMissing;
        include.Unchecked += ToggleMissing;
        list.SelectionChanged += (_, _) =>
        {
            if (updating) return;
            allSelected = false;
            Select();
        };
        mode.SelectionChanged += (_, _) =>
        {
            if (updating) return;
            input.Text = mode.SelectedIndex == 0 ? (Selected() is [var single] ? single.Raw ?? "" : "") : "0";
            RefreshPreview();
        };
        input.TextChanged += (_, _) => RefreshPreview();
        search.TextChanged += (_, _) => Filter();
        filter.SelectionChanged += (_, _) => Filter();
        Filter();
        var editor = Stack(count, Row(mode, input, applyRelation), preview, details);
        editor.Margin = new Thickness(12, 0, 0, 0);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(list);
        Grid.SetColumn(editor, 1);
        grid.Children.Add(editor);
        Card($"人物好感　{people.Length} 人　／　已記錄 {people.Count(r => r.Present)} 人　／　未記錄 {people.Count(r => !r.Present)} 人",
            Row(Label("搜尋"), search, filter, selectAll, clear, include), grid,
            Hint("未記錄者只能「設為」，提前新增可能影響劇情。批次可整筆撤銷。備份並寫回後，請先在遊戲重讀本槽。"));
        Card("本槽道德", Hint($"目前道德　{morality.Raw ?? "—"}"), Row(moralMode, moralInput, applyMoral), moralPreview);
        if (data.Issues != "") Body.Children.Add(Warning($"{data.Issues}。無法核對的關係仍可查閱。"));
    }

    private static string Preview(RelationRow row, Func<Change> change, Button apply)
    {
        apply.IsEnabled = false;
        if (!row.Writable) return $"{GameXml.Traditional(row.Name)}　｜　{row.Problem}";
        string result = change().Summary;
        apply.IsEnabled = true;
        return result;
    }
}
