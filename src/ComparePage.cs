using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Controls;
using System.Xml.Linq;
using Microsoft.Win32;

namespace JinYongX;

public partial class MainWindow
{
    private sealed record CompareSource(string Title, string? Path)
    {
        public override string ToString() => Title;
    }

    private void ShowCompare()
    {
        var comparisonSources = new[] { new CompareSource("本槽開啟時的原檔", null) }
            .Concat(SlotBox.Items.OfType<Slot>().Where(slot => slot.Error is null
                && !slot.Path.Equals(store!.Source, StringComparison.OrdinalIgnoreCase))
                .Select(slot => new CompareSource(GameXml.Traditional(slot.Title), slot.Path))).ToList();
        var sourceBox = Choices("比較基準", [], 360);
        sourceBox.ItemsSource = comparisonSources;
        sourceBox.SelectedIndex = 0;
        var categories = Choices("比較差異類別", ["全部差異", .. SaveComparison.Categories], 145);
        var search = Input("搜尋名稱、原始鍵或值", "", 300);
        var differences = List("進度差異", 390);
        var count = Hint("");
        var direction = Hint("");
        var selectionDetails = Label("");
        IReadOnlyList<CompareDifference> all = [];
        CompareSource current = comparisonSources[0];
        sourceBox.ToolTip = current.Title;

        void Filter()
        {
            string term = search.Text.Trim();
            string? category = categories.SelectedIndex > 0 ? categories.SelectedItem as string : null;
            var rows = all.Where(row => (category is null || row.Category == category) &&
                GameXml.Matches(row.Search, term)).ToArray();
            differences.ItemsSource = rows;
            count.Text = all.Count == 0
                ? "可比對的存檔內容相同。這兩份進度仍保有各自的槽位。"
                : rows.Length == 0 ? "沒有符合篩選的差異。" : $"顯示 {rows.Length:N0} 筆，合計 {all.Count:N0} 筆差異";
        }

        void Apply(CompareSource source, XElement baseline)
        {
            all = SaveComparison.Compare(baseline, Save);
            direction.Text = $"{source.Title} → 目前草稿（{Path.GetFileName(store!.Source)}）";
            sourceBox.ToolTip = source.Path ?? source.Title;
            current = source;
            Filter();
        }

        void BrowseBaseline()
        {
            var dialog = new OpenFileDialog { Title = "選擇比較檔案", Filter = "存檔與副本|save*;*.xml|所有檔案|*.*" };
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }
            var baseline = SaveComparison.Read(dialog.FileName);
            var source = comparisonSources.FirstOrDefault(entry =>
                dialog.FileName.Equals(entry.Path, StringComparison.OrdinalIgnoreCase));
            if (source is null)
            {
                string folder = Path.GetFileName(Path.GetDirectoryName(dialog.FileName)) ?? "";
                source = new CompareSource($"檔案　{Path.GetFileName(dialog.FileName)}（{folder}）", dialog.FileName);
                comparisonSources.Add(source);
            }
            Apply(source, baseline);
            sourceBox.Items.Refresh();
            sourceBox.SelectedItem = source;
        }

        sourceBox.SelectionChanged += (_, _) =>
        {
            if (sourceBox.SelectedItem is not CompareSource source || source == current)
            {
                return;
            }
            try
            {
                Apply(source, source.Path is null ? new SaveDraft(store!.Original).Root : SaveComparison.Read(source.Path));
            }
            catch (Exception error) when (GameXml.Expected(error))
            {
                sourceBox.SelectedItem = current;
                Status($"無法讀取比較基準。{error.Message}", true);
            }
        };
        categories.SelectionChanged += (_, _) => Filter();
        search.TextChanged += (_, _) => Filter();
        differences.SelectionChanged += (_, _) => selectionDetails.Text = differences.SelectedItem is CompareDifference row
            ? $"{row.Category}　{row.Subject}　〔{row.Key}〕\n基準　{row.Before}\n草稿　{row.After}" : "";

        Card("比較基準", Row(Label("基準"), sourceBox, ActionButton("開啟比較檔案", BrowseBaseline)),
            direction, Hint("這一頁只查看差異。未識別欄位顯示鍵及變動狀態，個人識別資料與日誌內容省略。"));
        Card("差異", Row(categories, search), count, differences, selectionDetails);
        Apply(current, new SaveDraft(store!.Original).Root);
    }
}

internal sealed record CompareDifference(
    string Category, string Subject, string Key, string Before, string After)
{
    public string Search => $"{Category} {Subject} {Key} {Before} {After}";
    public override string ToString() => $"{Category}　{Subject}　{Before} → {After}";
}

internal static partial class SaveComparison
{
    public static readonly string[] Categories = ["角色", "武學", "物品", "進度", "時間"];

    private static readonly Dictionary<string, string> RoleContainers = new()
        { ["Roles"] = "正式隊員", ["Follows"] = "跟隨者", ["Temps"] = "暫存人物" };
    private static readonly Dictionary<string, string> KnownProgress = new()
    {
        ["money"] = "本槽銀兩", ["yuanbao"] = "元寶紀錄", ["menpai"] = "門派", ["currentBigMap"] = "當前地圖",
        ["location.大地图"] = "大地圖位置紀錄", ["prevStory"] = "上次劇情", ["round"] = "周目",
        ["mode"] = "難度", ["currentNick"] = "目前稱號", ["rank"] = "級別", ["daode"] = "道德",
        ["date"] = "江湖日期與時分"
    };

    public static XElement Read(string path)
    {
        XElement root = GameXml.Load(path);
        if (root.Name != "gamesave" || root.Attr("name") != "save" || !root.Elements("Roles").Any())
        {
            throw new InvalidDataException("請選擇含隊員的金庸群俠傳 X 明文進度。");
        }
        return root;
    }

    public static IReadOnlyList<CompareDifference> Compare(XElement baseline, XElement draft)
    {
        var rows = new List<CompareDifference>();
        void Add(string category, string subject, string key, string? before, string? after, bool showValue = true)
        {
            if (string.Equals(before, after, StringComparison.Ordinal))
            {
                return;
            }
            rows.Add(new CompareDifference(category, GameXml.Traditional(PublicKey(subject)), PublicKey(key),
                Display(before, showValue), Display(after, showValue, changed: before is not null)));
        }

        foreach ((string tag, string container) in RoleContainers)
        {
            foreach (var group in Match(baseline.Elements(tag), draft.Elements(tag), "key"))
            {
                if (Same(group.Before, group.After))
                {
                    continue;
                }
                var prior = group.Before.FirstOrDefault();
                var later = group.After.FirstOrDefault();
                string name = PublicKey((later ?? prior)!.Attr("name"));
                string role = $"{name}〔{PublicKey(group.Key)}〕／{container}";
                if (group.Key.Length == 0 || group.Before.Length > 1 || group.After.Length > 1)
                {
                    rows.Add(new CompareDifference("角色", GameXml.Traditional(role), PublicKey(group.Key),
                        $"{group.Before.Length} 筆未能逐一辨識", $"{group.After.Length} 筆，資料有差異"));
                    continue;
                }
                if (prior is null || later is null)
                {
                    Add("角色", role, group.Key, prior is null ? null : "在列", later is null ? null : "在列");
                }
                foreach (XName field in AttrNames(prior, later).Where(key => key != "key"))
                {
                    string label = Rules.Fields.GetValueOrDefault(field.LocalName) ?? (field.LocalName switch
                    {
                        "name" => "姓名", "talent" => "自身天賦", "grow_template" => "成長範本",
                        "currentSkillName" => "目前招式", _ => PublicKey(field.ToString())
                    });
                    bool visible = field.Namespace == XNamespace.None && (Rules.Fields.ContainsKey(field.LocalName) ||
                        field.LocalName is "name" or "talent" or "grow_template" or "currentSkillName");
                    Add("角色", $"{role}・{label}", field.ToString(),
                        (string?)prior?.Attribute(field), (string?)later?.Attribute(field), visible);
                }
                foreach ((string kind, string category) in Catalog.SkillTypes)
                {
                    foreach (var skill in Match(prior?.Elements(kind) ?? [], later?.Elements(kind) ?? [], "name"))
                    {
                        if (Same(skill.Before, skill.After))
                        {
                            continue;
                        }
                        string title = $"{role}・{category}・{PublicKey(skill.Key)}";
                        var oldSkill = skill.Before.SingleOrDefaultIfUnique();
                        var newSkill = skill.After.SingleOrDefaultIfUnique();
                        if (skill.Key.Length == 0 || skill.Before.Length > 1 || skill.After.Length > 1)
                        {
                            rows.Add(new CompareDifference("武學", GameXml.Traditional(title), PublicKey(skill.Key),
                                $"{skill.Before.Length} 筆未能逐一辨識", $"{skill.After.Length} 筆，資料有差異"));
                        }
                        else
                        {
                            rows.Add(new CompareDifference("武學", GameXml.Traditional(title), PublicKey(skill.Key),
                                DescribeSkill(oldSkill), DescribeSkill(newSkill,
                                    oldSkill is not null && KnownSkillData(oldSkill) == KnownSkillData(newSkill))));
                        }
                    }
                }
                CompareItems($"{role}・穿戴", prior?.Elements("e") ?? [], later?.Elements("e") ?? []);
                CompareOtherElements("角色", role, prior, later, ["sk", "i", "sp", "e"]);
            }
        }
        CompareItems("背包", baseline.Elements("i"), draft.Elements("i"));

        foreach (XName tag in new XName[] { "k", "kv", "b" })
        {
            foreach (var group in Match(baseline.Elements(tag), draft.Elements(tag), "k"))
            {
                if (Same(group.Before, group.After) || IsPrivateKey(group.Key))
                {
                    continue;
                }
                string label = KnownProgress.TryGetValue(group.Key, out string? known)
                    ? known : tag == "b" ? $"戰鬥・{PublicKey(group.Key)}" : $"進度鍵・{PublicKey(group.Key)}";
                var before = (string?)group.Before.SingleOrDefaultIfUnique()?.Attribute("v");
                var after = (string?)group.After.SingleOrDefaultIfUnique()?.Attribute("v");
                var category = tag == "k" && group.Key == "date" ? "時間" : "進度";
                if (group.Before.Length > 1 || group.After.Length > 1 || before == after)
                {
                    rows.Add(new CompareDifference(category, GameXml.Traditional(label), PublicKey(group.Key),
                        $"{group.Before.Length} 筆", $"{group.After.Length} 筆，欄位有差異"));
                }
                else
                {
                    bool visible = known is not null || IsCompactProgress(before) && IsCompactProgress(after);
                    Add(category, label, group.Key, before, after, visible);
                }
            }
        }

        foreach (XName attribute in AttrNames(baseline, draft).Where(name => !IsPrivateKey(name.LocalName)))
        {
            string label = attribute == "newbieTask" ? "新手任務" : PublicKey(attribute.ToString());
            Add("進度", label, attribute.ToString(), (string?)baseline.Attribute(attribute),
                (string?)draft.Attribute(attribute), attribute == "newbieTask");
        }
        var handled = new HashSet<XName>(RoleContainers.Keys.Select(name => (XName)name)) { "i", "k", "kv", "b" };
        CompareOtherElements("進度", "其他存檔區段", baseline, draft, handled);

        return rows.OrderBy(row => Array.IndexOf(Categories, row.Category))
            .ThenBy(row => row.Subject, StringComparer.CurrentCulture)
            .ThenBy(row => row.Key, StringComparer.Ordinal).ToArray();

        void CompareItems(string location, IEnumerable<XElement> before, IEnumerable<XElement> after)
        {
            foreach (var match in Match(before, after, "n"))
            {
                if (Same(match.Before, match.After))
                {
                    continue;
                }
                string oldAmount = DescribeItems(match.Before);
                string newAmount = DescribeItems(match.After);
                if (oldAmount == newAmount)
                {
                    newAmount += "，實例或詞綴有差異";
                }
                Add("物品", $"{location}・{PublicKey(match.Key)}", match.Key, oldAmount, newAmount);
            }
        }

        void CompareOtherElements(string category, string container, XElement? left, XElement? right, HashSet<XName> handled)
        {
            var leftElements = left?.Elements() ?? [];
            var rightElements = right?.Elements() ?? [];
            foreach (XName tag in leftElements.Concat(rightElements).Select(element => element.Name)
                .Distinct().Where(tag => !handled.Contains(tag) && !IsPrivateKey(tag.LocalName)))
            {
                var before = left?.Elements(tag).ToArray() ?? [];
                var after = right?.Elements(tag).ToArray() ?? [];
                if (!Same(before, after))
                {
                    rows.Add(new CompareDifference(category, GameXml.Traditional($"{container}・{PublicKey(tag.ToString())}"),
                        PublicKey(tag.ToString()), $"{before.Length} 筆", $"{after.Length} 筆，內容有差異"));
                }
            }
        }
    }

    private static string DescribeSkill(XElement? node, bool detailChanged = false)
    {
        if (node is null)
        {
            return "未學";
        }
        var values = KnownSkillData(node);
        return $"等級 {Display(values.Level)} ／ 經驗 {Display(values.Experience)} ／ 啟用值 {Display(values.Equipped)}"
            + (detailChanged ? "，其他欄位有差異" : "");
    }

    private static (string? Level, string? Experience, string? Equipped) KnownSkillData(XElement? node) =>
        ((string?)node?.Attribute("level"), (string?)node?.Attribute("exp"), (string?)node?.Attribute("equipped"));

    private static string DescribeItems(IEnumerable<XElement> entries)
    {
        var items = entries.ToArray();
        var totals = items.Select(item => long.TryParse(item.Attr("c"), NumberStyles.None, CultureInfo.InvariantCulture,
            out long count) && count <= int.MaxValue ? count : (long?)null).ToArray();
        string quantity = totals.Contains(null) ? "數量未知" : $"{totals.Sum():N0} 件";
        return $"{quantity}（{items.Length} 筆，{items.Sum(item => item.Elements("t").Count())} 條詞綴）";
    }

    private static bool Same(XElement[] before, XElement[] after) =>
        before.Length == after.Length && before.OrderBy(Signature, StringComparer.Ordinal)
            .Zip(after.OrderBy(Signature, StringComparer.Ordinal)).All(pair => XNode.DeepEquals(pair.First, pair.Second));

    private static string Signature(XElement node) => node.ToString(SaveOptions.DisableFormatting);

    private static XElement? SingleOrDefaultIfUnique(this XElement[] nodes) => nodes.Length == 1 ? nodes[0] : null;

    private static IEnumerable<XName> AttrNames(XElement? left, XElement? right) =>
        (left?.Attributes() ?? []).Concat(right?.Attributes() ?? []).Select(attribute => attribute.Name).Distinct();

    private static IEnumerable<(string Key, XElement[] Before, XElement[] After)> Match(
        IEnumerable<XElement> before, IEnumerable<XElement> after, string key)
    {
        var left = before.ToLookup(node => node.Attr(key), StringComparer.Ordinal);
        var right = after.ToLookup(node => node.Attr(key), StringComparer.Ordinal);
        return left.Select(group => group.Key).Union(right.Select(group => group.Key), StringComparer.Ordinal)
            .Select(name => (name, left[name].ToArray(), right[name].ToArray()));
    }

    private static bool IsPrivateKey(string key) => key.Equals("information", StringComparison.OrdinalIgnoreCase)
        || key.Contains("uuid", StringComparison.OrdinalIgnoreCase)
        || key.Equals("log", StringComparison.OrdinalIgnoreCase)
        || key.Contains("password", StringComparison.OrdinalIgnoreCase)
        || key.Contains("token", StringComparison.OrdinalIgnoreCase)
        || key.Contains("secret", StringComparison.OrdinalIgnoreCase);

    private static string PublicKey(string key) => key.Length == 0 ? "無識別鍵" :
        key.Length > 190 || key.Any(char.IsControl) || Guid.TryParse(key, out _) || EmbeddedIdentifier().IsMatch(key)
            ? "識別值省略" : key;

    private static string Display(string? value, bool showValue = true, bool changed = false) => value switch
    {
        null => "缺少",
        _ when !showValue || value.Length > 190 || value.Any(char.IsControl) || Guid.TryParse(value, out _) || EmbeddedIdentifier().IsMatch(value)
            => changed ? "內容有差異" : "有資料",
        "" => "空白",
        _ => GameXml.Traditional(value)
    };

    private static bool IsCompactProgress(string? value) => value is null || value.Length <= 45 && CompactProgress().IsMatch(value);

    [GeneratedRegex(@"\A(?:-?[0-9]+|win|lose|true|false)(?:#[0-9]+)*\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CompactProgress();

    [GeneratedRegex(@"[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EmbeddedIdentifier();
}
