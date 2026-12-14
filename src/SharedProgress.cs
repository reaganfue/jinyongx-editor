using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using static JinYongX.SaveStore;

namespace JinYongX;

internal sealed class SharedProgress
{
    internal sealed record Field(string? Skill, string Kind, int? Record)
    {
        public int Value => Skill == null ? Record!.Value : Math.Max(10, Record ?? 0);
        public string Title => Skill == null ? Kind : $"{Kind}・{GameXml.Traditional(Skill)}";
        public override string ToString() => $"{Title}　{Value}" + (Record == null ? "（未記錄）" : "");
    }

    internal sealed record Edit(Field Item, int? Target)
    {
        public override string ToString()
        {
            int value = Item.Skill == null ? Target!.Value : Math.Max(10, Target ?? 0);
            int delta = value - Item.Value;
            string before = Item.Record?.ToString() ?? "未記錄";
            string after = Target?.ToString() ?? "未記錄";
            return $"{Item.Title}　{before} → {after}　" +
                (Item.Skill == null ? "" : $"解鎖 {Item.Value} → {value} ") + $"({delta:+0;-0;0})";
        }
    }

    internal sealed record RestorePlan(string Path, string Digest, Edit[] Changes);
    private sealed record Fingerprint(string Name, string Digest);
    private sealed record Receipt(int Version, string Source, string Manifest, Fingerprint[] Slots,
        Fingerprint[] SkillTables, string Before, string After);

    private const FileShare ReplaceShare = FileShare.Read | FileShare.Delete;
    private readonly string module;
    private readonly string manifest;
    private readonly string saves;
    private readonly byte[] original;
    private readonly XDocument document;
    private readonly string versionHash;
    private readonly Fingerprint[] slots;
    private readonly List<Fingerprint> tables = [];
    private readonly Dictionary<Field, int> draft = [];
    public string Source { get; }
    public string BackupFolder { get; }
    public string SlotNames => string.Join("、", slots.Select(x => x.Name));
    public IReadOnlyList<Field> Fields { get; }
    public List<string> Issues { get; } = [];
    public Edit[] Changes => draft.Select(pair => new Edit(pair.Key, pair.Value)).ToArray();
    public bool Dirty => draft.Count > 0;
    public bool Changed { get; private set; }

    public SharedProgress(string module)
    {
        this.module = Path.TrimEndingDirectorySeparator(Path.GetFullPath(module));
        if (!Path.GetFileName(this.module).Equals("SSWS", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("只能開啟 SSWS 模組下的共用進度。");
        manifest = this.module + ".xml";
        saves = Path.Combine(this.module, "saves");
        Source = Path.Combine(this.module, "moddata.xml");
        BackupFolder = Path.Combine(this.module, "SharedBackups");
        RejectLinks(manifest);
        RejectLinks(Source);
        byte[] descriptor = ReadFile(manifest, "SSWS.xml");
        ValidateManifest(descriptor);
        versionHash = Hash(descriptor);
        original = ReadFile(Source, "共用進度");
        document = Parse(original);
        slots = SlotPaths().Select(path =>
        {
            RejectLinks(path);
            using var file = OpenLock(path, Path.GetFileName(path), FileShare.Read);
            return new Fingerprint(Path.GetFileName(path), Hash(file));
        }).ToArray();
        if (slots.Length == 0) throw new InvalidDataException("SSWS 沒有可核對的 save 加數字進度。");
        Fields = LoadFields();
    }

    private static XDocument Parse(byte[] bytes)
    {
        _ = new UTF8Encoding(false, true).GetCharCount(bytes);
        using var input = new MemoryStream(bytes, false);
        var doc = GameXml.Read(input);
        if (doc.Root?.Name != "globalsave" || (doc.Declaration?.Encoding is string encoding &&
            !encoding.Equals("utf-8", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("共用進度必須是 UTF-8 的 globalsave 文件。");
        return doc;
    }

    private string[] SlotPaths()
    {
        RejectLinks(saves);
        return Directory.EnumerateFiles(saves).Where(p => IsSlotName(Path.GetFileName(p)))
            .OrderBy(p => p.Length).ThenBy(p => p, StringComparer.Ordinal).ToArray();
    }

    private static IEnumerable<XElement> Rows(XDocument doc, string? skill) =>
        doc.Root!.Elements(skill == null ? "kv" : "s").Where(e => e.Attr("k") == (skill ?? "yuanbao"));

    private static bool TryValue(XElement row, out int value) =>
        int.TryParse(row.Attr("v"), NumberStyles.None, CultureInfo.InvariantCulture, out value);

    internal static Field? Yuanbao(XElement? root) =>
        root?.Elements("kv").Where(e => e.Attr("k") == "yuanbao").Take(2).ToArray() is [var row]
            && TryValue(row, out int amount) ? new(null, "金元寶", amount) : null;

    private List<Field> LoadFields()
    {
        var fields = new List<Field>();
        if (Yuanbao(document.Root) is { } currency) fields.Add(currency);
        else Issues.Add("金元寶缺漏、重複或格式不明，只保留原文。");

        var keys = new List<(string Key, string Kind)>();
        foreach (var (file, element, kind) in new[] { ("skills.xml", "skill", "外功"),
            ("internal_skills.xml", "internal_skill", "內功") })
        {
            string path = Path.Combine(module, "Scripts", file);
            try
            {
                RejectLinks(path);
                byte[] bytes = ReadFile(path, file);
                using var input = new MemoryStream(bytes, false);
                var root = GameXml.Read(input).Root!;
                if (root.Name != "root" || !root.Elements(element).Any())
                    throw new InvalidDataException("武學表格式無法辨識。");
                tables.Add(new(file, Hash(bytes)));
                keys.AddRange(root.Elements(element).Select(e => (e.Attr("name"), kind)));
            }
            catch (Exception e) when (GameXml.Expected(e)) { Issues.Add($"{file} 無法辨識或被占用。"); }
        }
        if (tables.Count != 2)
        {
            Issues.Add("內外功共用名稱鍵，兩表都可讀才能排除同名衝突。暫停修改與還原武學解鎖。");
            return fields;
        }
        foreach (var group in keys.GroupBy(t => t.Key))
        {
            if (group.Count() != 1 || string.IsNullOrWhiteSpace(group.Key)) continue;
            var rows = Rows(document, group.Key).ToArray();
            if (rows.Length == 0) fields.Add(new(group.Key, group.Single().Kind, null));
            else if (rows is [var row] && TryValue(row, out int value))
                fields.Add(new(group.Key, group.Single().Kind, value));
        }
        int excluded = document.Root!.Elements("s").Count() - fields.Count(f => f.Skill != null && f.Record != null);
        if (excluded > 0) Issues.Add($"保留 {excluded} 筆無法唯一辨識或格式不明的武學紀錄。");
        return fields.OrderBy(f => f.Skill == null ? 0 : f.Record == null ? 2 : 1).ToList();
    }

    public int Current(Field field) => draft.GetValueOrDefault(field, field.Value);

    public void Stage(Field field, string text, int mode)
    {
        Rules.Check(Fields.Contains(field) && mode is >= 0 and <= 2, "請重新選擇共用項目與操作。");
        int target = Rules.Target(Current(field).ToString(CultureInfo.InvariantCulture), text, mode,
            field.Skill == null ? 0 : 10);
        if (target == field.Value) draft.Remove(field);
        else draft[field] = target;
    }

    public void Undo(Field field) => draft.Remove(field);
    public void Reset() => draft.Clear();

    private byte[] Encode()
    {
        var next = new XDocument(document);
        foreach (var (field, target) in draft)
        {
            var row = Rows(next, field.Skill).SingleOrDefault();
            if (row != null) row.SetAttributeValue("v", target);
            else next.Root!.Add(new XElement("s", new XAttribute("k", field.Skill!), new XAttribute("v", target)));
        }
        using var output = new MemoryStream();
        using (var writer = XmlWriter.Create(output, new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(original.AsSpan().StartsWith(Encoding.UTF8.Preamble)),
            OmitXmlDeclaration = document.Declaration == null, NewLineHandling = NewLineHandling.Entitize
        })) next.Save(writer);
        var candidate = output.ToArray();
        if (candidate.Length > 32 * 1024 * 1024 || !XNode.DeepEquals(next, Parse(candidate)))
            throw new InvalidDataException("共用進度超出 32 MiB 或重讀結果不符，已停止寫入。");
        return candidate;
    }

    public string? Save()
    {
        if (!Dirty) return null;
        byte[] candidate = Encode();
        bool skills = draft.Keys.Any(f => f.Skill != null);
        return WithLocks(skills, current =>
        {
            if (current.AsSpan().SequenceEqual(candidate)) return null;
            RequireOriginal(current);
            return Commit(candidate, skills);
        });
    }

    private void RequireOriginal(byte[] current)
    {
        if (!original.AsSpan().SequenceEqual(current))
            throw new IOException("共用進度已變更，請重新載入並核對草稿。");
    }

    private void VerifySlots()
    {
        if (!SlotPaths().Select(Path.GetFileName).SequenceEqual(slots.Select(s => s.Name)))
            throw new IOException("存檔清單已變更，請重新載入並核對。");
    }

    // 與單槽寫回互鎖。共用檔准許替換，模組清單、各槽及用到的武學表禁止寫入或替換。
    private T WithLocks<T>(bool verifyTables, Func<byte[], T> operation) => WithMutex(Source, () =>
    {
        var locks = new List<FileStream>();
        void Hold(string path, string expected)
        {
            RejectLinks(path);
            var file = OpenLock(path, Path.GetFileName(path), FileShare.Read);
            locks.Add(file);
            if (Hash(file) != expected)
                throw new IOException($"{Path.GetFileName(path)} 已變更，請重新載入並核對。");
        }
        try
        {
            Hold(manifest, versionHash);
            RejectLinks(Source);
            using var shared = OpenLock(Source, "共用進度", ReplaceShare);
            DirectItemStore.RequireComplete(module);
            VerifySlots();
            foreach (var slot in slots) Hold(Path.Combine(saves, slot.Name), slot.Digest);
            if (verifyTables)
                foreach (var table in tables) Hold(Path.Combine(module, "Scripts", table.Name), table.Digest);
            return operation(ReadFile(Source, "共用進度", ReplaceShare));
        }
        finally
        {
            foreach (var handle in locks) handle.Dispose();
        }
    });

    private string CreateBackup(byte[] candidate, bool skills)
    {
        try
        {
            Directory.CreateDirectory(BackupFolder);
            RejectLinks(BackupFolder);
            string backup = Path.Combine(BackupFolder, $"{DateTime.UtcNow:yyyyMMdd'T'HHmmss'Z'}-{Guid.NewGuid():N}.xml");
            string receipt = Path.ChangeExtension(backup, ".json");
            byte[] info = JsonSerializer.SerializeToUtf8Bytes(new Receipt(1, Source, versionHash, slots,
                skills ? tables.ToArray() : [], Hash(original), Hash(candidate)));
            WriteNew(receipt, info);
            WriteNew(backup, original);
            VerifyFile(receipt, info, "共用備份收據");
            VerifyFile(backup, original, "共用備份");
            return backup;
        }
        catch (Exception e) when (GameXml.Expected(e))
        {
            throw new IOException($"共用備份建立或核對失敗，已停止寫回。{e.Message}", e);
        }
    }

    private string Commit(byte[] candidate, bool skills)
    {
        string backup = CreateBackup(candidate, skills);
        string stage = StagePath(module);
        string displaced = Path.ChangeExtension(backup, ".displaced");
        try
        {
            WriteNew(stage, candidate);
            VerifyFile(stage, candidate, "共用暫存檔");
            RejectLinks(BackupFolder);
            RejectLinks(Source);
            VerifySlots();
            RequireOriginal(ReadFile(Source, "共用進度", ReplaceShare));
            try
            {
                File.Replace(stage, Source, displaced);
                Changed = true;
                VerifyFile(displaced, original, "換出的共用進度", ReplaceShare);
                VerifyFile(Source, candidate, "寫入後的共用進度", ReplaceShare);
                VerifySlots();
            }
            catch (Exception e) when (GameXml.Expected(e))
            {
                bool found = File.Exists(displaced);
                Changed |= found;
                string saved = found ? $"換出的檔案保留於 {displaced}。" : $"未找到預定換出檔 {displaced}。";
                throw new IOException($"無法確認替換結果，請先重新載入核對。備份位於 {backup}。{saved}{e.Message}", e);
            }
            TryDelete(displaced);
            return backup;
        }
        finally { TryDelete(stage); }
    }

    public RestorePlan PreviewRestore(string path)
    {
        path = Path.GetFullPath(path);
        byte[] backup = ReadBackup(path, out var edits);
        return WithLocks(edits.Any(e => e.Item.Skill != null), current =>
        {
            RequireOriginal(current);
            return new RestorePlan(path, Hash(backup), edits);
        });
    }

    public string Restore(RestorePlan preview) => WithLocks(preview.Changes.Any(e => e.Item.Skill != null), current =>
    {
        RequireOriginal(current);
        byte[] backup = ReadBackup(preview.Path, out var edits);
        if (Hash(backup) != preview.Digest || !preview.Changes.SequenceEqual(edits))
            throw new IOException("備份與預覽結果不符，請重新選擇。");
        return Commit(backup, edits.Any(e => e.Item.Skill != null));
    });

    private byte[] ReadBackup(string path, out Edit[] edits)
    {
        Rules.Check(!Dirty, "請先寫回或撤銷共用草稿。");
        if (!string.Equals(Path.GetDirectoryName(path), BackupFolder, StringComparison.OrdinalIgnoreCase)
            || !Path.GetExtension(path).Equals(".xml", StringComparison.OrdinalIgnoreCase))
            throw new IOException("請選擇此 SSWS 的 SharedBackups 資料夾內的 XML 備份。");
        string receipt = Path.ChangeExtension(path, ".json");
        RejectLinks(path);
        RejectLinks(receipt);
        Receipt? info;
        try { info = JsonSerializer.Deserialize<Receipt>(ReadFile(receipt, "共用備份收據")); }
        catch (JsonException e) { throw new InvalidDataException("共用備份收據格式無法辨識。", e); }
        if (info is not { Version: 1, Slots: not null, SkillTables: not null } || !string.Equals(info.Source, Source, StringComparison.OrdinalIgnoreCase)
            || info.Manifest != versionHash || !info.Slots.SequenceEqual(slots))
            throw new IOException("備份收據的來源、模組版本或各槽進度與目前不同，已停止還原。");
        if (info.After != Hash(original))
            throw new IOException("共用進度與備份記錄的寫入結果不同，已停止還原。");
        byte[] backup = ReadFile(path, "共用備份");
        if (info.Before != Hash(backup)) throw new IOException("共用備份內容與收據不符。");
        edits = RestoreChanges(Parse(backup));
        if (edits.Any(e => e.Item.Skill != null) ? !info.SkillTables.SequenceEqual(tables) : info.SkillTables.Length != 0)
            throw new IOException("武學表與備份收據不符，已停止還原。");
        return backup;
    }

    // 逐筆消除允許的差異，確認備份沒有混入稱號、索引或其他未授權的改動。
    private Edit[] RestoreChanges(XDocument backup)
    {
        var copy = new XDocument(document);
        var edits = new List<Edit>();
        foreach (var field in Fields)
        {
            var current = Rows(copy, field.Skill).SingleOrDefault();
            var rows = Rows(backup, field.Skill).Take(2).ToArray();
            if (rows.Length > 1 || (rows.Length == 1 && !TryValue(rows[0], out _))) continue;
            var prior = rows.SingleOrDefault();
            if (prior?.Attr("v") == current?.Attr("v")) continue;
            if (prior != null && current != null) current.SetAttributeValue("v", prior.Attr("v"));
            else
            {
                var added = (prior ?? current)!;
                if (field.Skill == null || added.Attributes().Count() != 2 || !added.IsEmpty) continue;
                added.Remove();
            }
            edits.Add(new Edit(field, prior == null ? null : Rules.Number(prior.Attr("v"))));
        }
        if (edits.Count == 0 || !XNode.DeepEquals(copy, backup))
            throw new IOException("備份含未辨識的差異，無法只還原元寶和共用武學。");
        return edits.ToArray();
    }
}
