using System.IO;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using static JinYongX.SaveStore;

namespace JinYongX;

internal static class DirectItemStore
{
    private const FileShare ReplaceShare = FileShare.Read | FileShare.Delete;
    private sealed record Pair(string Table, string Slot);
    private sealed record Contents(byte[] Table, byte[] Slot)
    {
        public Pair Fingerprint { get; } = new(Hash(Table), Hash(Slot));
    }

    private sealed record Receipt(int Version, string Folder, string Source, string Slot, string Name,
        string Support, Pair Before, Pair After, string Design, string? UndoOf);
    private sealed record Entry(string Folder, Receipt Info, bool Pending);
    private sealed record Session(SaveStore Store, string Module, string TablePath, string Support,
        string[] Slots, Contents Current)
    {
        public string Root => Path.Combine(Module, "DirectItemBackups");
        public string Slot => Path.GetFileName(Store.Source);
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    internal static string Commit(SaveStore slot, byte[] beforeTable, byte[] afterTable, byte[] afterSlot, WorkshopDraft design)
    {
        HeroLimitStore.RequireGameClosed(ModuleOf(slot));
        if (design.Schema != 1 || design.File != "items.xml" || string.IsNullOrWhiteSpace(design.NewKey)
            || design.SourceSha256 != Hash(beforeTable))
            throw new InvalidDataException("直接儲存僅接受目前道具表的新名稱設計稿。");
        var before = new Contents((byte[])beforeTable.Clone(), slot.Original);
        var after = new Contents((byte[])afterTable.Clone(), (byte[])afterSlot.Clone());
        byte[] draft = JsonSerializer.SerializeToUtf8Bytes(design);
        CheckAddition(before, after, design.NewKey, design.Key);
        return Locked(slot, session =>
        {
            var pending = Pending(session);
            if (pending != null || session.Current.Fingerprint == after.Fingerprint)
            {
                var prior = pending ?? Active(Entries(session.Root, session.Slot).ToArray())
                    .FirstOrDefault(e => e.Info.After == after.Fingerprint);
                if (prior == null || prior.Info.UndoOf != null || prior.Info.Before != before.Fingerprint
                    || prior.Info.After != after.Fingerprint || prior.Info.Design != Hash(draft))
                    throw new IOException("上次操作或目前檔案與預覽不同，請先從新品還原入口核對。");
                VerifyBackup(session, prior);
                return prior.Pending ? Apply(session, prior, before, after) : prior.Folder;
            }
            slot.RequireOriginal(session.Current.Slot);
            if (session.Current.Fingerprint != before.Fingerprint)
                throw new IOException("道具表已變更，請重開工作室並核對設計稿。");
            var table = new WorkshopTable(Path.GetDirectoryName(session.TablePath)!, WorkshopDefinition.Items);
            if (!table.Candidate(design, appendItem: true).AsSpan().SequenceEqual(after.Table))
                throw new InvalidDataException("新品設計稿與預覽道具表不符。");
            CheckReferences(session, design.NewKey, false);
            var entry = Backup(session, before, after, design.NewKey, draft, null);
            return Apply(session, entry, before, after);
        });
    }

    internal static string[] Backups(SaveStore slot)
    {
        slot.RequireWritable();
        string root = Path.Combine(ModuleOf(slot), "DirectItemBackups");
        var entries = Entries(root, Path.GetFileName(slot.Source)).ToArray();
        return Active(entries).Select(e => e.Folder).ToArray();
    }

    internal static string PreviewRestore(SaveStore slot, string backupFolder) =>
        Locked(slot, session => RestoreCore(session, backupFolder, true));

    internal static string Restore(SaveStore slot, string backupFolder)
    {
        HeroLimitStore.RequireGameClosed(ModuleOf(slot));
        return Locked(slot, session => RestoreCore(session, backupFolder, false));
    }

    private static string RestoreCore(Session session, string folder, bool preview)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var entries = Entries(session.Root, session.Slot).ToArray();
        var selected = entries.SingleOrDefault(e => Same(e.Folder, folder))
            ?? throw new IOException("請選擇目前槽位的新品備份目錄。");
        var pending = Pending(session);
        if (pending != null && pending != selected && pending.Info.UndoOf != selected.Info.Folder)
            throw new IOException("另有尚未完成的新品操作，請先核對最上方的中斷紀錄。");
        if (pending != null) selected = pending;

        var info = selected.Info;
        var (saved, draft) = VerifyBackup(session, selected);
        string title = $"「{info.Name}」　{info.Slot}";
        var current = session.Current.Fingerprint;
        if (info.UndoOf != null)
        {
            var original = entries.SingleOrDefault(e => e.Info.Folder == info.UndoOf && e.Info.UndoOf == null && !e.Pending)
                ?? throw new IOException("找不到中斷前的新品備份。");
            var (target, _) = VerifyBackup(session, original);
            if (!selected.Pending || info.Before != original.Info.After || info.After != original.Info.Before
                || info.Design != original.Info.Design || info.Name != original.Info.Name)
                throw new IOException("還原收據與原始備份不符。");
            session.Store.RequireOriginal(session.Current.Slot);
            CheckAddition(target, saved, info.Name);
            CheckState(info, current);
            CheckReferences(session, info.Name, current == info.Before);
            if (preview) return $"{title}\n上次還原中斷。將核對兩檔，完成原槽與道具表的還原。";
            return Apply(session, selected, saved, target);
        }
        var reversed = entries.SingleOrDefault(e => !e.Pending && e.Info.UndoOf == info.Folder);
        if (reversed != null)
        {
            if (current != info.Before) throw new IOException("此筆已還原，之後的進度或道具表已有變動。");
            VerifyBackup(session, reversed);
            return preview ? $"{title}\n已完成還原，兩檔不會重複寫入。" : reversed.Folder;
        }
        session.Store.RequireOriginal(session.Current.Slot);
        if (selected.Pending && current != info.After)
        {
            CheckState(info, current);
            CheckReferences(session, info.Name, false);
            if (preview) return $"{title}\n上次儲存中斷，尚未入袋。將取消這次儲存，若已新增定義則一併撤回。";
            RollBack(session, selected, saved);
            return selected.Folder;
        }
        if (current != info.After)
            throw new IOException($"「{info.Name}」寫入後，進度或道具表已有變動。請先依相反順序復原後續修改。");
        CheckAddition(saved, session.Current, info.Name);
        CheckReferences(session, info.Name, true);
        if (preview) return $"{title}\n兩檔已核對。將備份現況，先還原整個 {info.Slot}，再撤回各槽共用的新品定義。";
        if (selected.Pending) Finish(selected, "complete");
        var undo = Backup(session, session.Current, saved, info.Name, draft, info.Folder);
        return Apply(session, undo, session.Current, saved);
    }

    private static string ModuleOf(SaveStore slot) => Path.GetDirectoryName(Path.GetDirectoryName(slot.Source)!)!;

    private static string[] Slots(string module) =>
        Directory.EnumerateFileSystemEntries(Path.Combine(module, "saves"))
            .Where(path => IsSlotName(Path.GetFileName(path))).Order(StringComparer.OrdinalIgnoreCase).ToArray();

    private static string Locked(SaveStore slot, Func<Session, string> operation)
    {
        slot.RequireWritable();
        string module = ModuleOf(slot);
        string tablePath = Path.Combine(module, "Scripts", "items.xml");
        return WithMutex(tablePath, () => slot.WithLockedSlot(current =>
        {
            if (Directory.GetParent(module)?.Parent?.Parent is { } root)
                ModLab.RequireFinishedIcon(root.FullName);
            RejectLinks(tablePath);
            using var table = OpenLock(tablePath, "道具表", ReplaceShare);
            string[] slots = Slots(module);
            var held = new List<FileStream>();
            try
            {
                foreach (var path in slots.Where(path => !Same(path, slot.Source)))
                {
                    RejectLinks(path);
                    held.Add(OpenLock(path, Path.GetFileName(path), FileShare.Read));
                }
                // WithLockedSlot 已比對開啟進度時的兩份配套檔，且在本次操作全程禁止替換。
                string support = Hash(ReadFile(module + ".xml", "SSWS.xml")) + Hash(ReadFile(Path.Combine(module, "moddata.xml"), "共用進度"));
                var now = new Contents(ReadFile(tablePath, "道具表", ReplaceShare), current);
                return operation(new Session(slot, module, tablePath, support, slots, now));
            }
            finally { foreach (var file in held) file.Dispose(); }
        }));
    }

    private static void CheckAddition(Contents before, Contents after, string key, string? template = null)
    {
        if (after.Table.Length > 32 * 1024 * 1024 || after.Slot.Length > 32 * 1024 * 1024)
            throw new InvalidDataException("新品資料超出工具的 32 MiB 讀取範圍。");
        using var oldXml = new MemoryStream(before.Table);
        using var newXml = new MemoryStream(after.Table);
        var original = GameXml.Read(oldXml);
        var next = GameXml.Read(newXml);
        var item = next.Root?.Elements("item").Where(node => node.Attr("name") == key).ToArray();
        if (original.Root?.Name != "root" || item is not [var added] || !Catalog.MayAdd(added)
            || original.Root.Elements("item").Any(node => Same(node.Attr("name"), key))
            || (template != null && !original.Root.Elements("item").Any(node =>
                node.Attr("name") == template && node.Attr("type") == added.Attr("type"))))
            throw new InvalidDataException("直接儲存需使用不重名且與範本同類的新品。");
        if (added != next.Root!.Elements("item").Last())
            throw new InvalidDataException("新品須加入道具表末尾。");
        if (added.PreviousNode is XText indent && string.IsNullOrWhiteSpace(indent.Value)) indent.Remove();
        added.Remove();
        if (!XNode.DeepEquals(original, next) || original.Descendants("require").Any(node =>
            node.Attr("name") is "item" or "!item" && node.Attr("argvs").Split(',')[0].Trim() == key))
            throw new InvalidDataException("原有道具定義被改動，或已有道具引用這個名稱。");
        var save = new SaveDraft(after.Slot).Root;
        if (save.Elements("i").Where(node => node.Attr("n") == key).ToArray() is not [var row]
            || !XNode.DeepEquals(row, new XElement("i", new XAttribute("n", key), new XAttribute("c", 1))))
            throw new InvalidDataException("目前槽位僅能加入一件新品。");
        row.Remove();
        if (!XNode.DeepEquals(save, new SaveDraft(before.Slot).Root))
            throw new InvalidDataException("除了新品入袋，進度還有其他變更。請先處理草稿。");
    }

    private static void CheckReferences(Session session, string name, bool added)
    {
        var report = ItemReferences.Scan(session.Module, name);
        var slots = report.Files.Where(file => !file.IsBackup).ToArray();
        if (slots.Length != session.Slots.Length || slots.Any(file => !file.Read || file.Issues.Count != 0))
            throw new IOException("未能完整核對各槽位的道具引用，請先檢查存檔格式及占用狀態。");
        foreach (var file in slots)
        {
            bool expected = added && Same(Path.GetFileName(file.Path), session.Slot);
            if (expected ? file.Matches is not [{ Kind: ItemReferenceKind.Bag, Count: 1 }] : file.Matches.Count > 0)
                throw new IOException($"「{name}」在 {file.Path} 的持有或引用狀態與預期不同，請先核對其他槽、裝備與儲物箱。");
        }
    }

    private static IEnumerable<Entry> Active(Entry[] entries)
    {
        var restored = entries.Where(e => !e.Pending && e.Info.UndoOf != null)
            .Select(e => e.Info.UndoOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return entries.Where(e => e.Pending || e.Info.UndoOf == null && !restored.Contains(e.Info.Folder))
            .OrderByDescending(e => e.Pending).ThenByDescending(e => e.Folder, StringComparer.OrdinalIgnoreCase);
    }

    private static IEnumerable<Entry> Entries(string root, string? slot)
    {
        if (!Directory.Exists(root)) yield break;
        RejectLinks(root);
        foreach (var folder in Directory.EnumerateDirectories(root))
        {
            if (slot != null && !Path.GetFileName(folder).StartsWith(slot + "-", StringComparison.OrdinalIgnoreCase)) continue;
            RejectLinks(folder);
            bool pending = File.Exists(Path.Combine(folder, "pending"));
            if (!pending && (slot == null || !File.Exists(Path.Combine(folder, "complete")))) continue;
            yield return ReadEntry(folder, pending);
        }
    }

    internal static void RequireComplete(string module)
    {
        var pending = Entries(Path.Combine(module, "DirectItemBackups"), null).FirstOrDefault();
        if (pending != null)
            throw new IOException($"請先切回 {pending.Info.Slot}，在工作室用「還原上次直接儲存」處理「{pending.Info.Name}」的中斷紀錄。");
    }

    private static Entry? Pending(Session session)
    {
        var entries = Entries(session.Root, null).ToArray();
        if (entries.Length > 1) throw new IOException("有多筆中斷的新品操作，請先保留檔案並核對備份。");
        var pending = entries.SingleOrDefault();
        if (pending != null && !Same(pending.Info.Source, session.Store.Source))
            throw new IOException($"請先切回 {pending.Info.Slot}，從新品還原入口處理「{pending.Info.Name}」的中斷紀錄。");
        return pending;
    }

    private static byte[] ReadPart(string folder, string name)
    {
        string path = Path.Combine(folder, name);
        RejectLinks(path);
        return ReadFile(path, name);
    }

    private static Entry ReadEntry(string folder, bool pending)
    {
        byte[] bytes = ReadPart(folder, "receipt.json");
        if (Encoding.ASCII.GetString(ReadPart(folder, pending ? "pending" : "complete")) != Hash(bytes))
            throw new IOException("新品備份收據或狀態標記已改動。");
        Receipt? info;
        try { info = JsonSerializer.Deserialize<Receipt>(bytes); }
        catch (JsonException error) { throw new InvalidDataException("無法讀取新品備份收據。", error); }
        if (info is not { Version: 1, Before: not null, After: not null }
            || !Same(info.Folder, Path.GetFileName(folder)) || string.IsNullOrWhiteSpace(info.Name)
            || !info.Folder.StartsWith(info.Slot + "-", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("新品備份收據與資料夾不符。");
        return new(folder, info, pending);
    }

    private static (Contents Saved, byte[] Draft) VerifyBackup(Session session, Entry entry)
    {
        var info = entry.Info;
        if (!Same(info.Source, session.Store.Source) || !Same(info.Slot, session.Slot) || info.Support != session.Support)
            throw new IOException("新品備份的槽位、模組版本或共用進度不符。");
        var saved = new Contents(ReadPart(entry.Folder, "items.xml"), ReadPart(entry.Folder, "slot.xml"));
        byte[] draft = ReadPart(entry.Folder, "design.jxdraft.json");
        if (saved.Fingerprint != info.Before || Hash(draft) != info.Design)
            throw new IOException("新品備份或設計稿與收據不符。");
        return (saved, draft);
    }

    // 兩份原檔、設計與收據全部核對完畢才發布 pending。完成狀態也只需一次更名。
    private static Entry Backup(Session session, Contents before, Contents after, string name, byte[] draft, string? undoOf)
    {
        RejectLinks(session.Module);
        Directory.CreateDirectory(session.Root);
        RejectLinks(session.Root);
        string id = $"{session.Slot}-{DateTime.UtcNow:yyyyMMdd'T'HHmmssfffffff'Z'}-{Guid.NewGuid():N}";
        string folder = Path.Combine(session.Root, id);
        Directory.CreateDirectory(folder);
        RejectLinks(folder);
        var info = new Receipt(1, id, session.Store.Source, session.Slot, name, session.Support, before.Fingerprint,
            after.Fingerprint, Hash(draft), undoOf);
        var entry = new Entry(folder, info, true);
        byte[] receipt = JsonSerializer.SerializeToUtf8Bytes(info);
        WriteNew(Path.Combine(folder, "items.xml"), before.Table);
        WriteNew(Path.Combine(folder, "slot.xml"), before.Slot);
        WriteNew(Path.Combine(folder, "design.jxdraft.json"), draft);
        WriteNew(Path.Combine(folder, "receipt.json"), receipt);
        VerifyBackup(session, entry);
        VerifyFile(Path.Combine(folder, "receipt.json"), receipt, "新品收據");
        WriteNew(Path.Combine(folder, "pending"), Encoding.ASCII.GetBytes(Hash(receipt)));
        if (ReadEntry(folder, true) != entry) throw new IOException("新品備份收據核對失敗。");
        return entry;
    }

    private static void Finish(Entry entry, string status)
    {
        if (ReadEntry(entry.Folder, true) != entry) throw new IOException("新品收據已變動，請重新核對。");
        File.Move(Path.Combine(entry.Folder, "pending"), Path.Combine(entry.Folder, status));
    }

    // 安裝先新增定義，還原先移除持有。兩個方向的中間狀態都是「定義存在，背包沒有」。
    private static Pair Middle(Receipt info) => info.UndoOf == null
        ? new(info.After.Table, info.Before.Slot) : new(info.Before.Table, info.After.Slot);

    private static void CheckState(Receipt info, Pair current)
    {
        if (current != info.Before && current != Middle(info) && current != info.After)
            throw new IOException("中斷後的檔案已有外部變更，請保留現況及備份並核對。");
    }

    private static Pair Current(Session session)
    {
        RejectLinks(session.TablePath);
        RejectLinks(session.Store.Source);
        using var table = OpenLock(session.TablePath, "道具表", ReplaceShare);
        using var save = OpenLock(session.Store.Source, session.Slot, ReplaceShare);
        return new(Hash(table), Hash(save));
    }

    private static void Verify(Session session, Pair expected)
    {
        if (Current(session) != expected || !Slots(session.Module).SequenceEqual(session.Slots))
            throw new IOException("道具表、存檔或槽位清單已變動，請重新核對。");
    }

    private static string Apply(Session session, Entry entry, Contents before, Contents after)
    {
        var info = entry.Info;
        bool adding = info.UndoOf == null;
        var current = session.Current.Fingerprint;
        CheckState(info, current);
        CheckReferences(session, info.Name, adding ? current == info.After : current == info.Before);
        try
        {
            if (current == info.Before)
                Replace(session, entry, adding, info.Before, adding ? after.Table : after.Slot);
            if (current != info.After)
                Replace(session, entry, !adding, Middle(info), adding ? after.Slot : after.Table);
            Verify(session, info.After);
            VerifyBackup(session, entry);
            Finish(entry, "complete");
            return entry.Folder;
        }
        catch (Exception error) when (GameXml.Expected(error))
        {
            try { RollBack(session, entry, before); }
            catch (Exception recovery) when (GameXml.Expected(recovery))
            {
                throw new IOException($"請勿重複加入。從新品還原入口核對中斷結果與備份 {entry.Folder}。{error.Message} {recovery.Message}",
                    new AggregateException(error, recovery));
            }
            throw new IOException($"新品操作未完成，兩份檔案均已核對為操作前的內容。{error.Message}", error);
        }
    }

    private static void RollBack(Session session, Entry entry, Contents before)
    {
        var info = entry.Info;
        var current = Current(session);
        CheckState(info, current);
        if (current == info.After) throw new IOException("兩份檔案均已寫入，請重新開啟後核對。");
        if (current == Middle(info))
        {
            CheckReferences(session, info.Name, false);
            bool table = info.UndoOf == null;
            Replace(session, entry, table, current, table ? before.Table : before.Slot, true);
        }
        Verify(session, info.Before);
        Finish(entry, "cancelled");
    }

    private static void Replace(Session session, Entry entry, bool table, Pair expected, byte[] candidate, bool rollback = false)
    {
        string destination = table ? session.TablePath : session.Store.Source;
        string stage = StagePath(Path.GetDirectoryName(destination)!);
        string displaced = Path.Combine(entry.Folder, $"{Guid.NewGuid():N}.displaced");
        try
        {
            RejectLinks(destination);
            WriteNew(stage, candidate);
            VerifyFile(stage, candidate, "新品暫存檔");
            HeroLimitStore.RequireGameClosed(session.Module);
            Verify(session, expected);
            RejectLinks(stage);
            RejectLinks(entry.Folder);
            File.Replace(stage, destination, displaced);
            RejectLinks(displaced);
            if (Hash(ReadFile(displaced, "換出的檔案", ReplaceShare)) != (table ? expected.Table : expected.Slot))
                throw new IOException($"替換期間原檔已變更，請保留並核對 {displaced}。");
            VerifyFile(destination, candidate, "寫入後的檔案", ReplaceShare);
            if (!rollback) TryDelete(displaced);
        }
        finally { TryDelete(stage); }
    }
}
