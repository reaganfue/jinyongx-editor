using System.Globalization;
using System.IO;
using System.Xml;
using System.Xml.Linq;

namespace JinYongX;

internal enum ItemReferenceKind { Bag, Equipment, Chest, Possible }

internal sealed record ItemReference(ItemReferenceKind Kind, string Location, int? Count = null,
    string? Owner = null, string? OwnerKey = null);

internal sealed record ItemReferenceFile(string Path, bool IsBackup, bool Read,
    IReadOnlyList<ItemReference> Matches, IReadOnlyList<string> Issues);

internal sealed record ItemReferenceReport(string Key, IReadOnlyList<ItemReferenceFile> Files,
    IReadOnlyList<string> Issues);

internal static class ItemReferences
{
    private static readonly Dictionary<XName, string> Holders = new()
    {
        ["Roles"] = "正式隊員", ["Follows"] = "跟隨者", ["Temps"] = "暫存人物"
    };

    public static ItemReferenceReport Scan(string moduleDirectory, string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("請指定要查詢的道具名稱鍵。", nameof(key));

        moduleDirectory = Path.GetFullPath(moduleDirectory);
        var files = new List<ItemReferenceFile>();
        var issues = new List<string>();
        if (!string.Equals(Path.GetFileName(moduleDirectory), "SSWS", StringComparison.OrdinalIgnoreCase))
            return new(key, files, ["此資料表不在 SSWS 模組下，無法辨認各槽與備份的來源。"]);

        try
        {
            for (string? directory = moduleDirectory; directory is not null; directory = Path.GetDirectoryName(directory))
                CheckLink(directory);
        }
        catch (Exception error) when (GameXml.Expected(error))
        {
            return new(key, files, ["無法存取 SSWS 模組資料夾。" + Reason(error)]);
        }

        string saves = Path.Combine(moduleDirectory, "saves");
        foreach (string path in Entries(saves, optional: false))
        {
            string name = Path.GetFileName(path);
            if (name.Length > 4 && name.StartsWith("save", StringComparison.OrdinalIgnoreCase)
                && name[4..].All(char.IsAsciiDigit))
                ReadFile(path, isBackup: false);
        }
        if (files.Count == 0 && issues.Count == 0)
            issues.Add("saves 資料夾內未找到 save 加數字的目前進度。");

        var backups = new Stack<string>();
        string backupRoot = Path.Combine(moduleDirectory, "EditorBackups");
        backups.Push(backupRoot);
        while (backups.TryPop(out string? folder))
        {
            string[] entries = Entries(folder, optional: folder == backupRoot);
            var names = entries.ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (string path in entries)
            {
                string relative = Path.GetRelativePath(moduleDirectory, path);
                try
                {
                    FileAttributes attributes = CheckLink(path);
                    string extension = Path.GetExtension(path);
                    if ((attributes & FileAttributes.Directory) != 0)
                        backups.Push(path);
                    else if (extension.Equals(".xml", StringComparison.OrdinalIgnoreCase)
                        || extension.Equals(".displaced", StringComparison.OrdinalIgnoreCase))
                        ReadFile(path, isBackup: true);
                    else if (!extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
                        issues.Add($"{relative} 的備份格式未辨認。");
                    else if (!names.Contains(Path.ChangeExtension(path, ".xml")))
                        issues.Add($"{relative} 的收據缺少對應的 XML 備份。");
                }
                catch (Exception error) when (GameXml.Expected(error))
                {
                    issues.Add($"無法掃描 {relative}。{Reason(error)}");
                }
            }
        }
        return new(key, files, issues);

        string[] Entries(string folder, bool optional)
        {
            try
            {
                CheckLink(folder);
                return Directory.EnumerateFileSystemEntries(folder).Order(StringComparer.OrdinalIgnoreCase).ToArray();
            }
            catch (Exception error) when (optional && error is (FileNotFoundException or DirectoryNotFoundException))
            {
                return [];
            }
            catch (Exception error) when (GameXml.Expected(error))
            {
                issues.Add($"無法列出 {Path.GetRelativePath(moduleDirectory, folder)}。{Reason(error)}");
                return [];
            }
        }

        void ReadFile(string path, bool isBackup)
        {
            string relative = Path.GetRelativePath(moduleDirectory, path);
            try
            {
                CheckLink(path);
                using var stream = File.OpenRead(path);
                if (stream.Length > 32 * 1024 * 1024)
                    throw new InvalidDataException("檔案超出 32 MiB 的讀取範圍。");
                XElement root = GameXml.Read(stream).Root!;
                if (root.Name != "gamesave")
                    throw new InvalidDataException("缺少 gamesave 根節點。");
                files.Add(Inspect(relative, isBackup, root, key));
            }
            catch (Exception error) when (GameXml.Expected(error))
            {
                files.Add(new(relative, isBackup, false, [], [Reason(error)]));
            }
        }
    }

    private static ItemReferenceFile Inspect(string path, bool isBackup, XElement root, string key)
    {
        var matches = new List<ItemReference>();
        var issues = new List<string>();
        var unknownRoots = root.Elements().Select(node => node.Name).Distinct()
            .Where(name => !Holders.ContainsKey(name) && name != "i" && name != "XiangziItems"
                && name != "k" && name != "kv" && name != "b")
            .Select(name => name.ToString()).ToArray();
        if (unknownRoots.Length > 0)
            issues.Add($"未確認的存檔區段 {string.Join("、", unknownRoots)}，只比對其中的完整名稱鍵。");

        foreach (XElement node in root.DescendantsAndSelf())
        {
            XElement? holder = node.Parent;
            bool isBag = node.Name == "i" && holder == root;
            bool isChest = node.Name == "XiangziItems" && holder == root;
            string? holderType = null;
            bool isEquipment = node.Name == "e" && holder?.Parent == root && Holders.TryGetValue(holder.Name, out holderType);
            XAttribute? itemKey = null;
            if (isBag || isChest || isEquipment)
            {
                itemKey = node.Attribute("n");
                int? count = int.TryParse(node.Attr("c"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                    && value >= 0 ? value : null;
                string? ownerKey = isEquipment ? (string?)holder!.Attribute("key") : null;
                string? ownerName = isEquipment ? (string?)holder!.Attribute("name") : null;
                if (string.IsNullOrEmpty(itemKey?.Value) || count is null)
                    issues.Add($"{Location(node)} 缺少可辨認的道具名稱鍵或數量。");
                if (itemKey?.Value == key)
                    matches.Add(new(isBag ? ItemReferenceKind.Bag : isChest ? ItemReferenceKind.Chest : ItemReferenceKind.Equipment,
                        Location(node), count, isEquipment ? $"{holderType}・{ownerName ?? ownerKey ?? "持有人未辨認"}" : null, ownerKey));
            }

            // A value outside a known item key can be metadata or an undocumented reference.
            foreach (XAttribute attribute in node.Attributes())
            {
                if (attribute != itemKey && !attribute.IsNamespaceDeclaration && attribute.Value == key)
                    matches.Add(new(ItemReferenceKind.Possible, $"{Location(node)}/@{attribute.Name}"));
            }
            if (node.Nodes().OfType<XText>().Any(text => text.Value == key))
                matches.Add(new(ItemReferenceKind.Possible, $"{Location(node)}/text()"));
        }
        return new(path, isBackup, true, matches, issues);
    }

    private static string Location(XElement node) => string.Join("/", node.AncestorsAndSelf().Reverse().Select(part =>
        part.Parent is null ? part.Name.ToString() : $"{part.Name}[{part.ElementsBeforeSelf(part.Name).Count() + 1}]"));

    private static FileAttributes CheckLink(string path)
    {
        FileAttributes attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("路徑包含連結或重新導向位置。");
        return attributes;
    }

    private static string Reason(Exception error) => error switch
    {
        InvalidDataException => error.Message,
        XmlException xml => $"XML 格式無法讀取（第 {xml.LineNumber} 行）。",
        FileNotFoundException or DirectoryNotFoundException => "路徑不存在。",
        _ => "無法讀取，請確認檔案權限與占用狀態。"
    };
}
