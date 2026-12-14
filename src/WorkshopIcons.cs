using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using System.Xml.Linq;

namespace JinYongX;

internal sealed record WorkshopIcon(string Key, string? Path, string Status)
{
    public override string ToString() => Key;

    public BitmapSource? Preview()
    {
        if (Path == null) return null;
        SaveStore.RejectLinks(Path);
        return Decode(SaveStore.ReadFile(Path, "道具圖示"), false);
    }

    internal static BitmapSource Decode(byte[] bytes, bool png)
    {
        if (png && (!bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
            !bytes.AsSpan().EndsWith(new byte[] { 0, 0, 0, 0, 73, 69, 78, 68, 174, 66, 96, 130 })))
            throw new InvalidDataException("請選擇完整的 PNG 圖檔。");
        try
        {
            using var stream = new MemoryStream(bytes);
            // V19 有副檔名與內容不同的圖檔，預覽時以實際編碼為準。
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            if (png ? decoder is not PngBitmapDecoder : decoder is not (JpegBitmapDecoder or PngBitmapDecoder))
                throw new InvalidDataException("無法辨識道具圖示格式。");
            return ReadFrame(decoder);
        }
        catch (Exception error) when (error is FormatException or NotSupportedException or ArgumentException
            or System.Runtime.InteropServices.COMException)
        {
            throw new InvalidDataException("圖示無法解碼，請檢查圖片是否完整。", error);
        }
    }

    internal static (byte[] Png, BitmapSource Frame) ReadImport(string file, byte[] source)
    {
        string extension = System.IO.Path.GetExtension(file).ToLowerInvariant();
        if (extension == ".png") return (source, Decode(source, true));
        var bytes = source.AsSpan();
        bool validHeader = extension switch
        {
            ".jpg" or ".jpeg" => bytes.StartsWith(new byte[] { 0xff, 0xd8, 0xff }),
            ".gif" => bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8),
            ".webp" => bytes.Length >= 12 && bytes.StartsWith("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8),
            _ => throw new InvalidDataException("請選擇 PNG、JPEG、GIF 或 WebP 圖檔。")
        };
        if (!validHeader) throw new InvalidDataException("圖片內容與副檔名不符，請選擇有效的圖檔。");
        try
        {
            using var input = new MemoryStream(source);
            var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            var frame = ReadFrame(decoder);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(frame));
            using var output = new MemoryStream();
            encoder.Save(output);
            return (output.ToArray(), frame);
        }
        catch (Exception error) when (error is FormatException or NotSupportedException or ArgumentException
            or System.Runtime.InteropServices.COMException)
        {
            string message = extension == ".webp"
                ? "WebP 無法解碼。請確認圖片完整且 Windows 已安裝 WebP 影像延伸模組，或先將圖片轉成 PNG。"
                : "圖示無法解碼，請檢查圖片是否完整。";
            throw new InvalidDataException(message, error);
        }
    }

    private static BitmapSource ReadFrame(BitmapDecoder decoder)
    {
        if (decoder.Frames.Count == 0) throw new InvalidDataException("圖示沒有可讀取的影格。");
        var frame = decoder.Frames[0];
        int width = frame.PixelWidth, height = frame.PixelHeight;
        if (width < 1 || height < 1 || (long)width * height > 8 * 1024 * 1024)
            throw new InvalidDataException("圖示超出工具的解碼範圍，請選擇 8,388,608 像素以內的圖片。");
        var pixels = new byte[width * height * 4];
        new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, width * 4, 0);
        var preview = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        preview.Freeze();
        return preview;
    }
}

internal sealed partial class ModLab
{
    public string IconHistory => Path.Combine(Root, "IconBackups");
    public string IconScope => IsInstalled ? "此原遊戲安裝的各個存檔槽" : "目前的隔離副本";
    private string IconPendingPath => Path.Combine(IconHistory, "pending-icon.json");
    private string IconFolder => Path.Combine(Module, "Items");
    private string ResourcePath => Path.Combine(Scripts, "resource.xml");
    private string IndexPath => Path.Combine(Module, "index.xml");
    private string ItemsPath => Path.Combine(Scripts, "items.xml");

    private static byte[] IconBytes(string path)
    {
        Unlinked(path);
        return SaveStore.ReadFile(path, Path.GetFileName(path));
    }

    private static XDocument IconXml(byte[] data, string element)
    {
        using var stream = new MemoryStream(data);
        var document = GameXml.Read(stream);
        if (document.Root?.Name != "root" || !document.Root.Elements(element).Any())
            throw new InvalidDataException($"無法辨識含有 {element} 的資料表。");
        return document;
    }

    public static WorkshopIcon[] Icons(string scripts)
    {
        var module = Directory.GetParent(Path.GetFullPath(scripts)) ?? throw new IOException("找不到模組資料夾。");
        var resources = IconXml(IconBytes(Path.Combine(module.FullName, "Scripts", "resource.xml")), "resource");
        string index = Path.Combine(module.FullName, "index.xml");
        string folder = Path.Combine(module.FullName, "Items");
        var urls = File.Exists(index)
            ? IconXml(IconBytes(index), "data").Root!.Elements("data").ToLookup(x => x.Attr("url"), StringComparer.OrdinalIgnoreCase)
            : null;
        // 只在 Items 實際列出的檔案中比對，絕不把 XML 的 value 當成本機路徑。
        string[] files = [];
        if (Directory.Exists(folder))
        {
            Unlinked(folder);
            files = Directory.GetFiles(folder).Where(p => Path.GetExtension(p).ToLowerInvariant()
                is ".png" or ".jpg" or ".jpeg").ToArray();
        }
        var images = files.ToLookup(p => "Items/" + Path.GetFileNameWithoutExtension(p), StringComparer.OrdinalIgnoreCase);
        WorkshopIcon Describe(XElement row)
        {
            string key = row.Attr("key"), value = row.Attr("value").Replace('\\', '/');
            var matches = images[value].Where(p => !File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint)).ToArray();
            if (matches.Length == 0)
                return new(key, null, "找不到此資源鍵對應的圖檔。");
            var registered = matches.Where(path => urls?.Contains("Items/" + Path.GetFileName(path)) == true).ToArray();
            var choices = registered.Length == 0 ? matches : registered;
            if (choices.Length != 1) return new(key, null, "找到多個同名圖檔，請核對圖示索引。");
            string url = "Items/" + Path.GetFileName(choices[0]);
            if (urls?[url].ToArray() is not [var entry])
                return new(key, choices[0], $"{url}　index.xml 未登記或重複。");
            return new(key, choices[0], $"{url}　索引尺寸 {entry.Attr("w")} × {entry.Attr("h")}");
        }
        return resources.Root!.Elements("resource").Where(x => x.Attr("key").StartsWith("物品.", StringComparison.Ordinal))
            .GroupBy(x => x.Attr("key"), StringComparer.Ordinal).Where(group => group.Count() == 1)
            .Select(group => Describe(group.Single())).OrderBy(x => x.Key, StringComparer.CurrentCulture).ToArray();
    }

    private static HashSet<string> IconReferences(byte[] items) =>
        IconXml(items, "item").Root!.Elements("item").Select(item => item.Attr("pic"))
            .Where(key => key.Length != 0).ToHashSet(StringComparer.Ordinal);

    // 還原舊道具定義時，可能已先撤回當時新增的圖示。
    private void CheckNewIconReferences(byte[] before, byte[] candidate)
    {
        var introduced = IconReferences(candidate);
        introduced.ExceptWith(IconReferences(before));
        if (introduced.Count == 0) return;
        var resources = IconXml(IconBytes(ResourcePath), "resource").Root!.Elements("resource");
        foreach (string key in introduced)
            if (resources.Count(r => r.Attr("key") == key && r.Attr("value") != "") != 1)
                throw new InvalidDataException($"道具將引用未登記或重複的圖示「{key}」，請先核對資源表。");
    }

    internal sealed record IconReceipt(string Lab, string Id, string Key, int Width, int Height,
        string Image, string Resource, string Index, string? Replaces = null)
    {
        public string Value => $"Items/custom_{Id}";
        public string Url => Value + ".png";
    }

    internal sealed record IconImportPlan(string File, IconReceipt Receipt, string ItemsHash, string SourceHash, string Scope)
    {
        public string Key => Receipt.Key;
        public int Width => Receipt.Width;
        public int Height => Receipt.Height;
        public string Summary => $"匯入「{Key}」　{Width} × {Height}\n{File}\n→ {Receipt.Url}\n" +
            (Receipt.Replaces is string original
                ? $"將既有資源鍵的映射從 {original} 改為 {Receipt.Value}。已引用此鍵的道具會換圖，原圖檔會保留。\n"
                : "新增獨立的資源鍵。道具定義仍須另行套用才會使用新圖示。\n") +
            (Same(Path.GetExtension(File), ".png") ? "" : "以圖片首個影格轉成 PNG。\n") +
            $"立即備份並更新 Scripts/resource.xml、index.xml 與圖檔，影響{Scope}。";
    }

    internal sealed record IconRestorePlan(string File, IconReceipt Receipt, int Applied, string ItemsHash, string Scope)
    {
        public string Key => Receipt.Key;
        public string Summary => $"撤回「{Key}」與 {Receipt.Url}\n" +
            (Applied == 3 ? "" : "偵測到先前操作未完成，僅復原已寫入的檔案。\n") +
            (Receipt.Replaces is string original ? $"將既有資源鍵的映射還原為 {original}。\n" : "") +
            $"還原資源表和索引，影響{Scope}。圖檔備份會留在 IconBackups。";
    }

    private sealed record PendingIcon(string Lab, string Id);

    private static string IconMd5(byte[] bytes) => Convert.ToHexString(MD5.HashData(bytes)).ToLowerInvariant();

    private static byte[] AppendIcon(XDocument document, byte[] original, XElement entry)
    {
        var root = document.Root!;
        if (root.LastNode is XText end && string.IsNullOrWhiteSpace(end.Value))
            end.AddBeforeSelf(new XText("\n  "), entry);
        else root.Add(new XText("\n  "), entry, new XText("\n"));
        return WriteIconXml(document, original, entry.Name.LocalName);
    }

    private static byte[] WriteIconXml(XDocument document, byte[] original, string element)
    {
        string newline = Encoding.UTF8.GetString(original).Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        using var output = new MemoryStream();
        using (var writer = XmlWriter.Create(output, new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(original.AsSpan().StartsWith(Encoding.UTF8.GetPreamble())),
            OmitXmlDeclaration = document.Declaration == null, NewLineChars = newline
        })) document.Save(writer);
        byte[] result = output.ToArray();
        if (!XNode.DeepEquals(document, IconXml(result, element)))
            throw new InvalidDataException("圖示登記表重讀核對失敗。");
        return result;
    }

    // 正向依序放入圖檔、更新索引、發布資源鍵。還原時反向處理。
    private sealed record IconFile(string Path, byte[]? Before, byte[]? After)
    {
        public IconFile Reverse() => new(Path, After, Before);
    }

    private IconFile[] IconFiles(IconReceipt receipt, byte[] image, byte[] resource, byte[] index)
    {
        if (receipt.Lab != identity.Id || !Guid.TryParseExact(receipt.Id, "N", out _) ||
            string.IsNullOrWhiteSpace(receipt.Key) || !receipt.Key.StartsWith("物品.", StringComparison.Ordinal) ||
            receipt.Key.Any(char.IsControl) || Hash(image) != receipt.Image ||
            Hash(resource) != receipt.Resource || Hash(index) != receipt.Index)
            throw new IOException("圖示來源或備份與預覽不符，請重新核對。");
        var bitmap = WorkshopIcon.Decode(image, true);
        if (bitmap.PixelWidth != receipt.Width || bitmap.PixelHeight != receipt.Height)
            throw new InvalidDataException("圖示尺寸與預覽不符。");
        var resources = IconXml(resource, "resource");
        var entries = IconXml(index, "data");
        if (resources.Root!.Elements("resource").Any(row => Same(row.Attr("value"), receipt.Value)) ||
            entries.Root!.Elements("data").Any(row => Same(row.Attr("url"), receipt.Url)))
            throw new InvalidDataException("新圖示鍵或檔名已占用，請重新選取圖片。");
        byte[] newResource;
        var matching = resources.Root.Elements("resource").Where(row => Same(row.Attr("key"), receipt.Key)).ToArray();
        if (receipt.Replaces == null)
        {
            if (matching.Length != 0) throw new InvalidDataException("新圖示鍵已占用，請重新預覽。");
            var mapping = new XElement("resource", new XAttribute("key", receipt.Key), new XAttribute("value", receipt.Value));
            newResource = AppendIcon(resources, resource, mapping);
        }
        else
        {
            if (matching is not [var mapping] || mapping.Attr("key") != receipt.Key || mapping.Attr("value") != receipt.Replaces)
                throw new InvalidDataException("現有鍵的圖示映射已變動或重複，請重新預覽。");
            mapping.SetAttributeValue("value", receipt.Value);
            newResource = WriteIconXml(resources, resource, "resource");
        }
        var script = entries.Root.Elements("data").SingleOrDefault(row => Same(row.Attr("url"), "Scripts/resource.xml"));
        if (script?.Attribute("hash") is XAttribute hash)
        {
            if (!Same(hash.Value, IconMd5(resource))) throw new IOException("資源表與 index.xml 中的雜湊不符，請先核對來源。");
            hash.Value = IconMd5(newResource);
        }
        var row = new XElement("data", new XAttribute("url", receipt.Url), new XAttribute("hash", IconMd5(image)),
            new XAttribute("w", receipt.Width), new XAttribute("h", receipt.Height));
        return [new(Path.Combine(Module, receipt.Url), null, image),
            new(IndexPath, index, AppendIcon(entries, index, row)), new(ResourcePath, resource, newResource)];
    }

    public IconImportPlan PreviewIconImport(string file, string name) => PreviewIcon(file, name, false);

    public IconImportPlan PreviewIconReplacement(string file, string key) => PreviewIcon(file, key, true);

    private IconImportPlan PreviewIcon(string file, string name, bool replace)
    {
        using var gate = Lock();
        CheckPendingIcon();
        CheckIconManifest();
        file = Path.GetFullPath(file);
        if (string.IsNullOrWhiteSpace(name) || name.Any(char.IsControl))
            throw new InvalidDataException("請先選擇圖示鍵或填寫道具名稱，避免換行或控制字元。");
        string key = replace ? name : "物品." + XmlConvert.VerifyXmlChars(name.Trim());
        byte[] source = IconBytes(file), resource = IconBytes(ResourcePath), index = IconBytes(IndexPath);
        byte[] items = IconBytes(ItemsPath);
        var mappings = IconXml(resource, "resource").Root!.Elements("resource");
        string? replaces = null;
        if (replace)
        {
            var matching = mappings.Where(row => Same(row.Attr("key"), key)).ToArray();
            if (matching is not [var mapping] || mapping.Attr("key") != key || mapping.Attr("value").Length == 0)
                throw new InvalidDataException("找不到可替換的唯一圖示映射，請重新選擇圖示。");
            replaces = mapping.Attr("value");
        }
        else
        {
            var keys = mappings.Select(row => row.Attr("key")).Concat(IconReferences(items)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            string basis = key;
            for (int n = 2; keys.Contains(key); n++) key = $"{basis}_{n}";
        }
        var (image, bitmap) = WorkshopIcon.ReadImport(file, source);
        var receipt = new IconReceipt(identity.Id, Guid.NewGuid().ToString("N"), key, bitmap.PixelWidth, bitmap.PixelHeight,
            Hash(image), Hash(resource), Hash(index), replaces);
        _ = IconFiles(receipt, image, resource, index);
        if (Directory.Exists(IconFolder)) Unlinked(IconFolder);
        return new(file, receipt, Hash(items), Hash(source), IconScope);
    }

    private IconFile[] ReadIconBackup(string file, out IconReceipt receipt)
    {
        string path = Path.GetFullPath(file);
        if (!Same(Path.GetDirectoryName(path)!, IconHistory) || !path.EndsWith(".icon.json", StringComparison.OrdinalIgnoreCase))
            throw new IOException("請選擇目前來源下 IconBackups 中的圖示收據。");
        receipt = Read<IconReceipt>(path);
        if (!Guid.TryParseExact(receipt.Id, "N", out _) || !Same(Path.GetFileName(path), receipt.Id + ".icon.json"))
            throw new InvalidDataException("圖示收據識別資料不符。");
        string prefix = Path.Combine(IconHistory, receipt.Id);
        return IconFiles(receipt, IconBytes(prefix + ".png"), IconBytes(prefix + ".resource.xml"), IconBytes(prefix + ".index.xml"));
    }

    private static bool MatchesIconFile(string path, byte[]? data)
    {
        if (data == null) return !File.Exists(path) && !Directory.Exists(path);
        if (!File.Exists(path)) return false;
        Unlinked(path);
        return Fingerprint(path) == Hash(data);
    }

    // 中斷後只接受已知的寫入順序，任何第三種內容都保留給玩家核對。
    private int AppliedIconFiles(IconFile[] files)
    {
        if (Directory.Exists(IconFolder)) Unlinked(IconFolder);
        int count = 0;
        for (int i = 0; i < files.Length; i++)
        {
            var file = files[i];
            if (count == i && MatchesIconFile(file.Path, file.After)) count++;
            else if (!MatchesIconFile(file.Path, file.Before))
                throw new IOException($"圖示、索引或資源表與收據不符，請按相反順序還原或先核對外部變更。{file.Path}");
        }
        return count;
    }

    public string ImportIcon(IconImportPlan plan)
    {
        using var gate = Lock();
        CheckOffline();
        CheckPendingIcon(clearCompleted: true);
        var receipt = plan.Receipt;
        if (!Guid.TryParseExact(receipt.Id, "N", out _)) throw new InvalidDataException("無效的圖示識別碼。");
        string prefix = Path.Combine(IconHistory, receipt.Id);
        string backup = prefix + ".icon.json";
        if (File.Exists(backup))
        {
            var stored = ReadIconBackup(backup, out var previous);
            if (previous != receipt) throw new IOException("已存在另一份圖示收據。");
            if (AppliedIconFiles(stored) == stored.Length) return backup;
        }
        using var manifest = File.OpenRead(Module + ".xml");
        using var items = File.OpenRead(ItemsPath);
        CheckIconTarget(plan.ItemsHash, receipt);
        byte[] source = IconBytes(plan.File), resource = IconBytes(ResourcePath), index = IconBytes(IndexPath);
        if (Hash(source) != plan.SourceHash) throw new IOException("來源圖檔已變動，請重新預覽。");
        var (image, _) = WorkshopIcon.ReadImport(plan.File, source);
        var files = IconFiles(receipt, image, resource, index);
        if (AppliedIconFiles(files) != 0) throw new IOException($"請先核對並還原未完成的圖示操作。{backup}");
        Directory.CreateDirectory(IconFolder);
        Unlinked(IconFolder);
        Directory.CreateDirectory(IconHistory);
        Unlinked(IconHistory);
        if (!File.Exists(backup))
        {
            WriteNew(prefix + ".png", image);
            WriteNew(prefix + ".resource.xml", resource);
            WriteNew(prefix + ".index.xml", index);
            WriteNew(backup, JsonSerializer.SerializeToUtf8Bytes(receipt));
        }
        CommitTrackedIcon(files, backup, receipt);
        return backup;
    }

    private void CheckIconManifest()
    {
        byte[] manifest = IconBytes(Module + ".xml");
        SaveStore.ValidateManifest(manifest);
        if (Hash(manifest) != identity.Manifest) throw new IOException("SSWS 版本檔已變動。");
    }

    private void CheckIconTarget(string itemsHash, IconReceipt receipt)
    {
        CheckIconManifest();
        var items = IconBytes(ItemsPath);
        if (Hash(items) != itemsHash) throw new IOException("道具表已變動，請重新核對圖示引用。");
        if (receipt.Replaces == null && IconReferences(items).Contains(receipt.Key))
            throw new IOException($"道具表仍引用「{receipt.Key}」，請先還原或更換相關道具的圖示。");
    }

    public IconRestorePlan PreviewIconRestore(string file)
    {
        using var gate = Lock();
        file = Path.GetFullPath(file);
        CheckPendingIcon(restoring: file);
        var files = ReadIconBackup(file, out var receipt);
        int applied = AppliedIconFiles(files);
        if (applied == 0) throw new IOException("這筆圖示匯入尚未生效或已經還原。");
        string itemsHash = Hash(IconBytes(ItemsPath));
        CheckIconTarget(itemsHash, receipt);
        return new(file, receipt, applied, itemsHash, IconScope);
    }

    public void RestoreIcon(IconRestorePlan plan)
    {
        using var gate = Lock();
        CheckOffline();
        CheckPendingIcon(clearCompleted: true, restoring: plan.File);
        using var manifest = File.OpenRead(Module + ".xml");
        using var items = File.OpenRead(ItemsPath);
        var files = ReadIconBackup(plan.File, out var receipt);
        if (receipt != plan.Receipt || plan.Applied < 1 || AppliedIconFiles(files) != plan.Applied)
            throw new IOException("圖示或備份與還原預覽不符，請重新核對。");
        CheckIconTarget(plan.ItemsHash, receipt);
        CommitTrackedIcon(files, plan.File, receipt, plan.Applied);
    }

    private void CheckPendingIcon(bool clearCompleted = false, string? restoring = null)
    {
        if (!Directory.Exists(IconHistory)) return;
        Unlinked(IconHistory);
        if (Directory.Exists(IconPendingPath)) throw new IOException("無法辨識圖示中斷紀錄。");
        if (!File.Exists(IconPendingPath)) return;
        var pending = Read<PendingIcon>(IconPendingPath);
        if (pending.Lab != identity.Id || !Guid.TryParseExact(pending.Id, "N", out _))
            throw new IOException("圖示中斷紀錄與目前來源不符。");
        string backup = Path.Combine(IconHistory, pending.Id + ".icon.json");
        if (restoring != null && Same(backup, restoring)) return;
        var files = ReadIconBackup(backup, out _);
        int applied = AppliedIconFiles(files);
        if (applied != 0 && applied != files.Length)
            throw new IOException($"先前圖示操作尚未完成，請先選擇這份收據還原。{backup}");
        if (clearCompleted) File.Delete(IconPendingPath);
    }

    private void CommitTrackedIcon(IconFile[] files, string backup, IconReceipt receipt, int restoring = 0)
    {
        string stage = SaveStore.StagePath(IconHistory);
        try
        {
            CheckOffline();
            WriteNew(stage, JsonSerializer.SerializeToUtf8Bytes(new PendingIcon(identity.Id, receipt.Id)));
            File.Move(stage, IconPendingPath, true);
            var changes = restoring == 0 ? files : files.Take(restoring).Reverse().Select(file => file.Reverse()).ToArray();
            CommitIcon(changes, backup);
            SaveStore.TryDelete(IconPendingPath);
        }
        catch (Exception error) when (GameXml.Expected(error))
        {
            // 單一檔案被占用但已成功回復，允許玩家直接重試。
            try { CheckPendingIcon(clearCompleted: true); }
            catch (Exception recovery) when (GameXml.Expected(recovery)) { /* 保留中斷紀錄供重開後還原。 */ }
            throw;
        }
        finally { SaveStore.TryDelete(stage); }
    }

    private void CommitIcon(IconFile[] files, string backup)
    {
        var completed = new Stack<IconFile>();
        try
        {
            foreach (var file in files) WriteIconFile(file, completed);
            foreach (var file in files)
                if (!MatchesIconFile(file.Path, file.After)) throw new IOException($"圖示寫入後核對失敗。{file.Path}");
        }
        catch (Exception error) when (GameXml.Expected(error))
        {
            try
            {
                while (completed.TryPop(out var written)) WriteIconFile(written.Reverse(), null);
            }
            catch (Exception rollback) when (GameXml.Expected(rollback))
            {
                throw new IOException($"圖示變更中斷，未能完整復原，請保留並核對收據 {backup}。{error.Message} {rollback.Message}",
                    new AggregateException(error, rollback));
            }
            throw new IOException($"圖示操作失敗，請核對來源及收據 {backup}。{error.Message}", error);
        }
    }

    private void WriteIconFile(IconFile file, Stack<IconFile>? completed)
    {
        string folder = Path.GetDirectoryName(file.Path)!;
        Unlinked(folder);
        string stage = SaveStore.StagePath(folder);
        string displaced = SaveStore.StagePath(folder);
        try
        {
            if (file.After != null) WriteNew(stage, file.After);
            using var held = file.Before == null ? null :
                SaveStore.OpenLock(file.Path, "圖示或登記表", FileShare.Read | FileShare.Delete);
            if (!MatchesIconFile(file.Path, file.Before)) throw new IOException($"外部已變更，停止寫入。{file.Path}");
            CheckOffline();
            if (file.Before == null) File.Move(stage, file.Path);
            else if (file.After == null) File.Move(file.Path, displaced);
            else File.Replace(stage, file.Path, displaced);
            if (file.Before != null && !MatchesIconFile(displaced, file.Before))
                throw new IOException($"換出的檔案與預期不符，已保留於 {displaced}。");
            completed?.Push(file);
            if (!MatchesIconFile(file.Path, file.After)) throw new IOException($"寫入內容核對失敗。{file.Path}");
            if (file.Before != null) SaveStore.TryDelete(displaced);
        }
        finally { SaveStore.TryDelete(stage); }
    }
}
