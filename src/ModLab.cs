using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;

namespace JinYongX;

// 隔離副本由標記驗證，原安裝則由工作室明確綁定選取的 SSWS 槽位。
internal sealed partial class ModLab
{
    private const string Prefix = "JinYongX-Lab-";
    private const string Marker = "JinYongX-Lab.json";
    private sealed record Identity(string Id, string Root, string Source, string Manifest, string? InitialItems = null);
    private sealed record Receipt(string Id, string File, string Before, string After, string? Design, string[]? Batch = null);
    internal sealed record RestorePlan(string File, string Before, string After, string Summary);
    private readonly Identity identity;
    public string Root => identity.Root;
    public string Source => identity.Source;
    public string Module => Path.Combine(Root, "gamedata", "modcache", "SSWS");
    public string Scripts => Path.Combine(Module, "Scripts");
    public string History => Path.Combine(Root, "DefinitionBackups");
    private ModLab(Identity identity) => this.identity = identity;

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static string Fingerprint(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void Unlinked(string path)
    {
        for (string? p = path; p != null; p = Path.GetDirectoryName(p))
            if (File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException($"無法使用經過連結的路徑。{path}");
    }

    private static T Read<T>(string path) where T : class
    {
        Unlinked(path);
        using var file = File.OpenRead(path);
        if (file.Length > 1024 * 1024) throw new InvalidDataException("副本收據過大。");
        try { return JsonSerializer.Deserialize<T>(file) ?? throw new InvalidDataException("副本收據沒有資料。"); }
        catch (JsonException ex) { throw new InvalidDataException("無法辨識副本收據。", ex); }
    }

    private static void WriteNew(string path, byte[] data)
    {
        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write(data);
            stream.Flush(true);
        }
        if (Fingerprint(path) != Hash(data)) throw new IOException($"檔案核對失敗。{path}");
    }

    public static ModLab? FromScripts(string scripts)
    {
        var directory = new DirectoryInfo(scripts);
        var root = directory.Parent?.Parent?.Parent?.Parent;
        if (root == null || !root.Name.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var info = Read<Identity>(Path.Combine(root.FullName, Marker));
        var lab = new ModLab(info);
        if (!Guid.TryParseExact(info.Id, "N", out _) || root.Name != Prefix + info.Id ||
            !Same(info.Root, root.FullName) || !Same(lab.Scripts, directory.FullName) ||
            string.IsNullOrEmpty(info.Source) || !Path.IsPathFullyQualified(info.Source) ||
            !Same(Path.GetFileName(info.Source), "SSWS") || Same(info.Source, lab.Module) ||
            Same(root.FullName, MainWindow.DesktopGame))
            throw new InvalidDataException("隔離副本已移動或識別資料不符，已停止套用。");
        Unlinked(directory.FullName);
        Unlinked(lab.Module + ".xml");
        if (Fingerprint(lab.Module + ".xml") != info.Manifest) throw new IOException("隔離副本的模組版本檔已變動。");
        return lab;
    }

    public static ModLab Create(string scripts, string destination, bool media = false)
    {
        var source = Directory.GetParent(Path.GetFullPath(scripts)) ?? throw new InvalidDataException("找不到模組。");
        if (!Same(source.Name, "SSWS") || !Same(Path.GetFullPath(scripts), Path.Combine(source.FullName, "Scripts")))
            throw new InvalidDataException("請選擇 SSWS V19 的 Scripts 資料夾。");
        string parent = Path.GetFullPath(destination);
        Unlinked(parent);
        Unlinked(scripts);
        Unlinked(source.FullName + ".xml");
        var originalRoot = source.Parent?.Name.Equals("modcache", StringComparison.OrdinalIgnoreCase) == true
            ? source.Parent.Parent?.Parent ?? source : source;
        for (var p = new DirectoryInfo(parent); p != null; p = p.Parent)
            if (Same(p.FullName, originalRoot.FullName) || Same(p.FullName, MainWindow.DesktopGame)
                || File.Exists(Path.Combine(p.FullName, Marker)))
                throw new IOException("請選擇遊戲和其他副本以外的位置。");

        string id = Guid.NewGuid().ToString("N");
        var lab = new ModLab(new(id, Path.Combine(parent, Prefix + id), source.FullName, Fingerprint(source.FullName + ".xml")));
        string pending = Path.Combine(parent, $".{Prefix}{id}.pending");
        string module = Path.Combine(pending, "gamedata", "modcache", "SSWS");
        if (Directory.Exists(pending) || Directory.Exists(lab.Root)) throw new IOException("副本位置已有資料。");
        Directory.CreateDirectory(pending);
        try
        {
            Directory.CreateDirectory(module);
            var essential = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            void Copy(string sourceFile, string target, bool verify)
            {
                Unlinked(sourceFile);
                using var input = File.OpenRead(sourceFile);
                using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    input.CopyTo(output);
                input.Position = 0;
                string hash = Convert.ToHexString(SHA256.HashData(input));
                if (Fingerprint(target) != hash) throw new IOException($"副本內容不符。{sourceFile}");
                if (verify) essential.Add(sourceFile, hash);
            }
            void CopyDirectory(string from, string to, bool verify)
            {
                Unlinked(from);
                Directory.CreateDirectory(to);
                foreach (string file in Directory.EnumerateFileSystemEntries(from))
                {
                    Unlinked(file);
                    string path = Path.Combine(to, Path.GetFileName(file));
                    if (Directory.Exists(file)) CopyDirectory(file, path, verify);
                    else if (Path.GetExtension(file).ToLowerInvariant() is ".xml" or ".lua" or ".ogg" or ".jpg" or ".png" or ".gif")
                        Copy(file, path, verify);
                }
            }
            Copy(source.FullName + ".xml", module + ".xml", true);
            CopyDirectory(scripts, Path.Combine(module, "Scripts"), true);
            foreach (string name in new[] { "moddata.xml", "Mod.xml", "index.xml", "poster.jpg", "修改协议（20181223）.txt" })
            {
                string path = Path.Combine(source.FullName, name);
                if (name == "moddata.xml" || File.Exists(path)) Copy(path, Path.Combine(module, name), true);
            }
            var folders = media ? new[] { "lua","Ani","Animations","Audios","BattleBg","CGs","Heads","Icons","Items","Maps","Videos" }
                : ["lua"];
            foreach (string name in folders)
            {
                string path = Path.Combine(source.FullName, name);
                if (Directory.Exists(path)) CopyDirectory(path, Path.Combine(module, name), name == "lua");
            }
            var slots = MainWindow.FindSlots(source.FullName);
            Directory.CreateDirectory(Path.Combine(module, "saves"));
            foreach (string file in slots)
            {
                string copied = Path.Combine(module, "saves", Path.GetFileName(file));
                Copy(file, copied, true);
                var slot = new SaveStore(copied);
                if (slot.WriteBlock != null) throw new InvalidDataException(slot.WriteBlock);
                _ = new SaveDraft(slot.Original);
            }
            if (!slots.SequenceEqual(MainWindow.FindSlots(source.FullName)) ||
                essential.Any(pair => Fingerprint(pair.Key) != pair.Value) || Fingerprint(module + ".xml") != lab.identity.Manifest)
                throw new IOException("複製期間資料有變動，請重新載入。");
            string itemFile = Path.Combine(module, "Scripts", "items.xml");
            if (File.Exists(itemFile)) lab = new ModLab(lab.identity with { InitialItems = Fingerprint(itemFile) });
            WriteNew(Path.Combine(pending, Marker), JsonSerializer.SerializeToUtf8Bytes(lab.identity));
            Directory.Move(pending, lab.Root);
            return lab;
        }
        catch
        {
            // 只清理由本次 GUID 建立、尚未發佈的工作目錄。
            if (Directory.Exists(pending))
            {
                Unlinked(pending);
                Directory.Delete(pending, true);
            }
            throw;
        }
    }

    private static WorkshopDefinition Definition(string name) =>
        WorkshopDefinition.All.SingleOrDefault(t => t.File == name) ?? throw new InvalidDataException("不支援此定義表。");

    internal IDisposable Lock()
    {
        if (installedSlot != null) return LockInstalled(installedSlot);
        if (FromScripts(Scripts)?.identity != identity) throw new IOException("隔離副本已變更。");
        // 整個操作期間鎖住副本識別，並阻止同時透過修改器重複套用。
        return new FileStream(Path.Combine(Root, Marker), FileMode.Open, FileAccess.Read, FileShare.None);
    }

    public string Apply(WorkshopDraft draft)
    {
        using var gate = Lock();
        return ApplyDesigns(Definition(draft.File), [draft], null);
    }

    internal string ApplyItems(WorkshopDraft[] drafts)
    {
        using var gate = Lock();
        if (!IsInstalled || drafts.Length == 0 || drafts.Any(d => d.File != WorkshopDefinition.Items.File))
            throw new InvalidOperationException("整批儲存僅適用原遊戲道具表。");
        return ApplyDesigns(WorkshopDefinition.Items, drafts, drafts.Select(d => d.NewKey ?? d.Key).ToArray());
    }

    private string ApplyDesigns(WorkshopDefinition def, WorkshopDraft[] drafts, string[]? batch)
    {
        var draft = drafts[0];
        string path = Path.Combine(Scripts, def.File);
        Unlinked(path);
        byte[] design = batch == null ? JsonSerializer.SerializeToUtf8Bytes(draft) : JsonSerializer.SerializeToUtf8Bytes(drafts);
        string current = Fingerprint(path);
        if (current != draft.SourceSha256 && Directory.Exists(History))
        {
            Unlinked(History);
            foreach (var file in Directory.EnumerateFiles(History, "*.receipt.json"))
            {
                var info = Read<Receipt>(file);
                if (info.Id != identity.Id || info.File != def.File || info.Design != Hash(design) || info.After != current) continue;
                var previous = file[..^".receipt.json".Length] + ".xml";
                Unlinked(previous);
                if (Fingerprint(previous) == info.Before) return previous;
            }
        }
        var table = new WorkshopTable(Scripts, def);
        byte[] updated = table.Candidates(drafts, appendItem: IsInstalled);
        return Replace(def, table.SourceSha256, updated, design, batch);
    }

    private (Receipt Receipt, byte[] Data) Backup(string file)
    {
        var path = Path.GetFullPath(file);
        if (!Same(Path.GetDirectoryName(path)!, History) || !Same(Path.GetExtension(path), ".xml"))
            throw new IOException("請選擇目前目錄的 DefinitionBackups 中的原表。");
        Unlinked(path);
        var info = Read<Receipt>(Path.ChangeExtension(path, ".receipt.json"));
        var def = Definition(info.File);
        byte[] original = SaveStore.ReadFile(path, "定義備份");
        string target = Path.Combine(Scripts, def.File);
        Unlinked(target);
        if (info.Id != identity.Id || Hash(original) != info.Before || Fingerprint(target) != info.After)
            throw new IOException("目標位置、備份或目前表格與收據不符，已停止還原。");
        return (info, original);
    }

    public RestorePlan PreviewRestore(string file)
    {
        using var gate = Lock();
        var (info, original) = Backup(file);
        var definition = Definition(info.File);
        static Dictionary<string, XElement[]> Rows(byte[] bytes, XName element)
        {
            using var stream = new MemoryStream(bytes);
            return GameXml.Read(stream).Root!.Elements(element).GroupBy(e => e.Attr("name"))
                .ToDictionary(group => group.Key, group => group.ToArray());
        }
        var active = SaveStore.ReadFile(Path.Combine(Scripts, info.File), "目前資料表");
        if (Hash(active) != info.After) throw new IOException("資料表已變動，請重新核對。");
        var now = Rows(active, definition.Element);
        var old = Rows(original, definition.Element);
        var changedKeys = now.Keys.Union(old.Keys).Where(key => !now.ContainsKey(key) || !old.ContainsKey(key)
            || !now[key].SequenceEqual(old[key], XNode.EqualityComparer)).ToArray();
        if (info.Batch != null)
        {
            if (definition != WorkshopDefinition.Items || changedKeys.Length != info.Batch.Length ||
                !changedKeys.ToHashSet(StringComparer.Ordinal).SetEquals(info.Batch))
                throw new IOException("整批備份與收據內的道具不符。");
            return new(info.File, info.Before, info.After, $"還原整批 {changedKeys.Length} 件道具（" +
                string.Join("、", changedKeys.Take(8)) + (changedKeys.Length > 8 ? "等）" : "）"));
        }
        var differences = changedKeys.Select(key =>
        {
            if (!now.ContainsKey(key)) return $"恢復「{key}」";
            if (!old.ContainsKey(key)) return $"撤回「{key}」";
            return $"還原「{key}」的參數";
        }).ToArray();
        if (definition == WorkshopDefinition.Items && differences.Length == 2 &&
            now.Keys.Except(old.Keys).Count() == 1 && old.Keys.Except(now.Keys).Count() == 1)
            return new(info.File, info.Before, info.After, string.Join("，", differences));
        if (differences.Length != 1) throw new IOException("定義備份無法對應單筆變更，已停止還原。");
        return new(info.File, info.Before, info.After, differences[0]);
    }

    public string Restore(string file, RestorePlan? preview = null)
    {
        preview ??= PreviewRestore(file);
        using var gate = Lock();
        var (info, bytes) = Backup(file);
        if (info.File != preview.File || info.Before != preview.Before || info.After != preview.After)
            throw new IOException("備份與還原預覽不符。");
        return Replace(Definition(info.File), info.After, bytes, null, info.Batch);
    }

    internal bool SupportsItemManagement => identity.InitialItems != null;

    internal string ManageItem(string name, string? replacement, string expected)
    {
        using var gate = Lock();
        var items = new WorkshopTable(Scripts, WorkshopDefinition.Items);
        if (items.SourceSha256 != expected) throw new IOException("道具表已變動，請重開工作室。");
        if (IsInstalled) return Replace(WorkshopDefinition.Items, expected, items.RenameOrRemove(name, replacement), null);
        // The earliest verified table is the baseline for this lab. Never remove
        // a built-in key: the game may also use it in story and Lua resources.
        if (!Directory.Exists(History)) throw new IOException("本副本還沒有可管理的新品。");
        Unlinked(History);
        var first = Directory.EnumerateFiles(History, "*-items-*.receipt.json")
            .FirstOrDefault(file => identity.InitialItems != null && Read<Receipt>(file).Before == identity.InitialItems)
            ?? throw new IOException("找不到此副本的初始道具表收據。");
        var info = Read<Receipt>(first);
        var original = first[..^".receipt.json".Length] + ".xml";
        Unlinked(original);
        byte[] baseline = SaveStore.ReadFile(original, "初始道具表");
        if (info.Id != identity.Id || info.File != "items.xml" || info.Before != Hash(baseline))
            throw new IOException("初始道具表與備份收據不符。");
        using var stream = new MemoryStream(baseline);
        if (GameXml.Read(stream).Root!.Elements("item").Any(item => item.Attr("name") == name))
            throw new IOException("保留原有道具的名稱鍵。只有此副本新增的道具可以改名或移除。");
        return Replace(WorkshopDefinition.Items, expected, items.RenameOrRemove(name, replacement), null);
    }

    private string Replace(WorkshopDefinition def, string expected, byte[] candidate, byte[]? design, string[]? batch = null)
    {
        string path = Path.Combine(Scripts, def.File);
        Unlinked(path);
        if (IsInstalled) RequireFinishedIcon(Root);
        using var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var manifest = File.OpenRead(Module + ".xml");
        if (Convert.ToHexString(SHA256.HashData(manifest)) != identity.Manifest)
            throw new IOException("模組版本檔已變動。");
        byte[] before = SaveStore.ReadFile(path, "目前資料表");
        if (Hash(before) != expected) throw new IOException("資料表已變動，請重新開啟工作室。");
        static XElement Table(byte[] bytes, WorkshopDefinition definition)
        {
            using var stream = new MemoryStream(bytes);
            var root = GameXml.Read(stream).Root!;
            if (root.Name != "root" || !root.Elements(definition.Element).Any()) throw new InvalidDataException("備份表格結構不符。");
            return root;
        }
        var current = Table(before, def);
        var next = Table(candidate, def);
        var oldKeys = current.Elements(def.Element).Select(e => e.Attr("name")).ToHashSet(StringComparer.Ordinal);
        var newKeys = next.Elements(def.Element).Select(e => e.Attr("name")).ToHashSet(StringComparer.Ordinal);
        var changed = oldKeys.Except(newKeys).Concat(newKeys.Except(oldKeys)).ToArray();
        if (def == WorkshopDefinition.Items)
        {
            if (!IsInstalled) CheckNewIconReferences(before, candidate);
            foreach (string removed in oldKeys.Except(newKeys))
                if (next.Descendants("require").Any(r => r.Attr("name") is "item" or "!item" &&
                    r.Attr("argvs").Split(',')[0].Trim() == removed))
                    throw new IOException($"其他道具仍以「{removed}」作為數量條件，請先解除引用。");
        }
        else if (changed.Length != 0)
        {
            if (changed.Length != 1) throw new InvalidDataException("每次只能新增或撤回一門武功。");
            bool adding = newKeys.Contains(changed[0]);
            if (design == null)
                VerifySkillOrigin(def, changed[0], adding ? expected : Hash(candidate), adding ? Hash(candidate) : expected);
            else if (!adding) throw new InvalidDataException("套用設計稿不可移除原有武功。");
        }
        var slots = MainWindow.FindSlots(Module);
        var locks = new List<FileStream>();
        try
        {
            foreach (var slot in slots)
            {
                Unlinked(slot);
                locks.Add(File.OpenRead(slot));
            }
            if (IsInstalled && def == WorkshopDefinition.Items)
            {
                string resource = Path.Combine(Scripts, "resource.xml");
                Unlinked(resource);
                locks.Add(File.OpenRead(resource));
                CheckNewIconReferences(before, candidate);
                GuardInstalledItems(current, next, locks);
            }
            CheckSkillReferences(def, current, next, def.SkillKind == null ? null : changed.SingleOrDefault(), slots, locks);
            foreach (var name in def == WorkshopDefinition.Items ? changed : Array.Empty<string>())
            {
                var report = ItemReferences.Scan(Module, name);
                if (report.Issues.Count > 0 || report.Files.Count(x => !x.IsBackup) != slots.Length ||
                    report.Files.Any(x => !x.Read || x.Issues.Count != 0))
                    throw new IOException($"「{name}」引用掃描不完整，請先在影響範圍核對。");
                var found = report.Files.FirstOrDefault(x => !x.IsBackup && x.Matches.Count > 0);
                if (found != null) throw new IOException($"「{name}」仍由 {found.Path} 引用。請先處理該槽，保留定義。");
            }
            Directory.CreateDirectory(History);
            Unlinked(History);
            string id = $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Path.GetFileNameWithoutExtension(def.File)}-{Guid.NewGuid():N}";
            string backup = Path.Combine(History, id + ".xml");
            var receipt = new Receipt(identity.Id, def.File, expected, Hash(candidate), design == null ? null : Hash(design), batch);
            WriteNew(backup, before);
            if (design != null) WriteNew(Path.ChangeExtension(backup, batch == null ? ".jxdraft.json" : ".batch.json"), design);
            WriteNew(Path.ChangeExtension(backup, ".receipt.json"), JsonSerializer.SerializeToUtf8Bytes(receipt));
            string stage = Path.Combine(Scripts, "." + id + ".tmp");
            string displaced = Path.ChangeExtension(backup, ".displaced");
            try
            {
                WriteNew(stage, candidate);
                Unlinked(path);
                if (Fingerprint(path) != expected || !slots.SequenceEqual(MainWindow.FindSlots(Module)))
                    throw new IOException("表格或槽位已變動，請重新核對。");
                try
                {
                    CheckOffline();
                    File.Replace(stage, path, displaced);
                    if (Fingerprint(displaced) != expected || Fingerprint(path) != receipt.After ||
                        !slots.SequenceEqual(MainWindow.FindSlots(Module)))
                        throw new IOException("替換內容核對失敗。");
                    File.Delete(displaced);
                }
                catch (Exception error) when (GameXml.Expected(error))
                {
                    string previous = File.Exists(displaced) ? $"換出的檔案另存於 {displaced}，請保留並比對。" : "";
                    throw new IOException($"請先重開工作室核對替換結果。備份位於 {backup}。{previous}{error.Message}", error);
                }
            }
            finally { if (File.Exists(stage)) File.Delete(stage); }
            return backup;
        }
        finally { foreach (var file in locks) file.Dispose(); }
    }
}
