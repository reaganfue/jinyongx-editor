using System.IO;
using System.Text.Json;
using System.Xml.Linq;

namespace JinYongX;

internal sealed partial class ModLab
{
    internal sealed record IconIndexPlan(string Lab, string Index, string Resource, string Images, int Count, string Summary);
    private sealed record IndexReceipt(string Lab, string Id, string Before, string After);

    public IconIndexPlan PreviewMissingIcons()
    {
        using var gate = Lock();
        CheckPendingIcon();
        return ScanIconIndex(null).Plan;
    }

    private (IconIndexPlan Plan, byte[] Before, byte[] After) ScanIconIndex(List<FileStream>? held)
    {
        CheckIconManifest();
        byte[] index = IconBytes(IndexPath), resource = IconBytes(ResourcePath);
        using var stream = new MemoryStream(index);
        var document = GameXml.Read(stream);
        if (document.Root?.Name != "root") throw new InvalidDataException("無法辨識圖示索引。");
        var root = document.Root;
        var known = root.Elements("data").Select(x => x.Attr("url").Replace('\\', '/'))
            .Select(url => Path.ChangeExtension(url, null)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var mappings = IconXml(resource, "resource").Root!.Elements("resource")
            .Where(x => x.Attr("key").StartsWith("物品.", StringComparison.Ordinal))
            .GroupBy(x => x.Attr("key"), StringComparer.OrdinalIgnoreCase).Where(group => group.Count() == 1)
            .Select(group => group.Single().Attr("value").Replace('\\', '/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var entries = new List<XElement>();
        var images = new List<string>();
        if (Directory.Exists(IconFolder))
        {
            Unlinked(IconFolder);
            // 不同資源鍵可共用一張圖。若同一檔名有多種格式，保留現況。
            var paths = Directory.EnumerateFiles(IconFolder)
                .Where(path => Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg")
                .GroupBy(path => "Items/" + Path.GetFileNameWithoutExtension(path), StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() == 1 && mappings.Contains(group.Key) && !known.Contains(group.Key))
                .Select(group => group.Single()).Order(StringComparer.Ordinal);
            foreach (string path in paths)
            {
                if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) continue;
                if (held != null) held.Add(File.OpenRead(path));
                string url = "Items/" + Path.GetFileName(path);
                try
                {
                    byte[] bytes = IconBytes(path);
                    var image = WorkshopIcon.Decode(bytes, false);
                    entries.Add(new XElement("data", new XAttribute("url", url), new XAttribute("hash", IconMd5(bytes)),
                        new XAttribute("w", image.PixelWidth), new XAttribute("h", image.PixelHeight)));
                    images.Add(url + "\n" + Hash(bytes));
                }
                catch (Exception error) when (GameXml.Expected(error))
                {
                    // 略過無法解碼的單張圖，不影響其餘可辨識的圖檔。
                }
            }
        }
        var lines = entries.Take(10).Select(x => $"{x.Attr("url")}　{x.Attr("w")} × {x.Attr("h")}");
        string summary = entries.Count == 0 ? "沒有可補登的圖示。已檢查目前來源可辨識的道具圖檔。"
            : $"將備份並在 index.xml 補登 {entries.Count} 張圖示，影響{IconScope}，保留既有登記。\n" +
              string.Join("\n", lines) + (entries.Count > 10 ? $"\n另有 {entries.Count - 10} 張。" : "");
        var plan = new IconIndexPlan(identity.Id, Hash(index), Hash(resource), Hash(JsonSerializer.SerializeToUtf8Bytes(images)),
            entries.Count, summary);
        if (entries.Count == 0) return (plan, index, index);
        foreach (var entry in entries.SkipLast(1))
        {
            if (root.LastNode is XText end && string.IsNullOrWhiteSpace(end.Value)) end.AddBeforeSelf(new XText("\n  "), entry);
            else root.Add(new XText("\n  "), entry);
        }
        return (plan, index, AppendIcon(document, index, entries[^1]));
    }

    public string RegisterMissingIcons(IconIndexPlan plan)
    {
        using var gate = Lock();
        CheckOffline();
        CheckPendingIcon(clearCompleted: true);
        using var manifest = File.OpenRead(Module + ".xml");
        using var resources = File.OpenRead(ResourcePath);
        var held = new List<FileStream>();
        try
        {
            var scan = ScanIconIndex(held);
            if (scan.Plan != plan) throw new IOException("圖示、資源表或索引已變動，請重新預覽補登清單。");
            if (plan.Count == 0) return "";
            Directory.CreateDirectory(IconHistory);
            Unlinked(IconHistory);
            string id = Guid.NewGuid().ToString("N");
            string prefix = Path.Combine(IconHistory, id + ".index");
            string receipt = prefix + ".json";
            WriteNew(prefix + ".xml", scan.Before);
            WriteNew(receipt, JsonSerializer.SerializeToUtf8Bytes(new IndexReceipt(identity.Id, id, plan.Index, Hash(scan.After))));
            CommitIcon([new(IndexPath, scan.Before, scan.After)], receipt);
            return receipt;
        }
        finally { foreach (var file in held) file.Dispose(); }
    }

    public void RestoreIconIndex(string receipt)
    {
        using var gate = Lock();
        CheckOffline();
        CheckPendingIcon(clearCompleted: true);
        using var manifest = File.OpenRead(Module + ".xml");
        CheckIconManifest();
        string path = Path.GetFullPath(receipt);
        if (!Same(Path.GetDirectoryName(path)!, IconHistory) || !path.EndsWith(".index.json", StringComparison.OrdinalIgnoreCase))
            throw new IOException("請選擇目前來源下 IconBackups 中的補登收據。");
        var info = Read<IndexReceipt>(path);
        if (info.Lab != identity.Id || !Guid.TryParseExact(info.Id, "N", out _) || !Same(Path.GetFileName(path), info.Id + ".index.json"))
            throw new IOException("補登收據不屬於目前來源或識別資料有誤。");
        byte[] original = IconBytes(Path.ChangeExtension(path, ".xml")), current = IconBytes(IndexPath);
        if (Hash(original) != info.Before || Hash(current) != info.After)
            throw new IOException("原索引備份或目前的索引已變動，請依相反順序還原。");
        CommitIcon([new(IndexPath, current, original)], path);
    }
}
