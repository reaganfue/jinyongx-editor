using System.IO;
using System.Text;
using System.Xml.Linq;

namespace JinYongX;

internal static class StoreChecks
{
    public static void Run(string savesDir)
    {
        DirectoryInfo testRoot = Directory.CreateTempSubdirectory("JinYongX-Store-");
        try
        {
            string module = Path.Combine(testRoot.FullName, "SSWS");
            string slots = Path.Combine(module, "saves");
            Directory.CreateDirectory(slots);
            foreach (string name in new[] { "save0", "save1", "save2" })
                File.Copy(Path.Combine(savesDir, name), Path.Combine(slots, name));
            string sourceModule = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(savesDir))!;
            string manifest = Path.Combine(testRoot.FullName, "SSWS.xml");
            string shared = Path.Combine(module, "moddata.xml");
            File.Copy(Path.Combine(Path.GetDirectoryName(sourceModule)!, "SSWS.xml"), manifest);
            File.Copy(Path.Combine(sourceModule, "moddata.xml"), shared);

            string slot0 = Path.Combine(slots, "save0");
            string slot1 = Path.Combine(slots, "save1");
            string slot2 = Path.Combine(slots, "save2");
            var store = new SaveStore(slot0);
            Require(store.WriteBlock == null, $"V19 樣本應可寫回。{store.WriteBlock}");
            byte[] original = store.Original;
            byte[] comparison1 = File.ReadAllBytes(slot1);
            byte[] comparison2 = File.ReadAllBytes(slot2);
            byte[] originalShared = File.ReadAllBytes(shared);
            byte[] originalManifest = File.ReadAllBytes(manifest);
            Require(original.AsSpan().SequenceEqual(comparison1), "save0、save1 應使用同內容異路徑的原始樣本。");
            byte[] candidate = ChangeMoney(original, "1007451");

            Require(store.Save(original) == null, "相同內容應略過寫回。");
            Require(!Directory.Exists(store.BackupFolder), "相同內容不應產生備份。");
            Reject(() => store.Save("<other/>"u8.ToArray()), "gamesave");
            Reject(() => store.Save("<!DOCTYPE gamesave [<!ENTITY e SYSTEM 'file:///missing'>]><gamesave>&e;</gamesave>"u8.ToArray()), "XML");
            RequireFile(slot0, original);

            TestExport(testRoot.FullName, slots, store, original, candidate);
            TestConflicts(store, slot0, shared, manifest, original, candidate);
            TestBackupFailure(store, candidate);

            string backup = store.Save(candidate) ?? throw new InvalidOperationException("變更應回傳備份位置。");
            RequireFile(backup, original);
            RequireFile(slot0, candidate);
            Require(store.Save(candidate) == null, "寫回後重送相同內容應略過，不再增加備份。");
            Require(Directory.GetFiles(store.BackupFolder, "*.xml").Length == 1, "應只建立一次 XML 備份。");
            Require(Directory.GetFiles(slots).Length == 3, "完成寫回後應清除暫存檔。");
            RequireFile(slot1, comparison1);
            RequireFile(slot2, comparison2);
            RequireFile(shared, originalShared);
            RequireFile(manifest, originalManifest);

            var modified = new SaveStore(slot0);
            Require(modified.PreviewRestore(backup).AsSpan().SequenceEqual(original), "還原預覽應傳回原始存檔。");
            TestRestoreBlocks(slot0, slot1, backup, original, candidate, comparison1);
            string reverse = modified.Restore(backup) ?? throw new InvalidOperationException("還原前的內容應另建備份。");
            RequireFile(reverse, candidate);
            RequireFile(slot0, original);
            RequireFile(slot1, comparison1);
            RequireFile(slot2, comparison2);
            RequireFile(shared, originalShared);
            RequireFile(manifest, originalManifest);
            Reject(() => new SaveStore(slot0).Restore(backup), "寫入結果不同");
            Require(new SaveStore(slot0).PreviewRestore(reverse).AsSpan().SequenceEqual(candidate), "應可預覽撤銷這次還原。");
        }
        finally
        {
            testRoot.Delete(recursive: true);
        }
    }

    private static void TestExport(string root, string slots, SaveStore store, byte[] original, byte[] candidate)
    {
        string standalone = Path.Combine(root, "outside.xml");
        File.WriteAllBytes(standalone, original);
        var selected = new SaveStore(standalone);
        Require(selected.WriteBlock != null, "獨立檔案僅能另存。");
        Reject(() => selected.Save(candidate), "獨立檔案");
        string export = Path.Combine(root, "copy.xml");
        selected.Export(candidate, export);
        RequireFile(export, candidate);
        Reject(() => store.Export(original, export), "同名");
        RequireFile(export, candidate);
        Reject(() => store.Export(candidate, Path.Combine(root, "copy.txt")), ".xml");
        Reject(() => store.Export(candidate, Path.Combine(slots, "copy.xml")), "以外");
        RequireFile(standalone, original);
    }

    private static void TestConflicts(SaveStore store, string slot, string shared, string manifest, byte[] original, byte[] candidate)
    {
        using (File.Open(slot, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Reject(() => store.Save(candidate), "占用");
        using (File.Open(shared, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Reject(() => store.Save(candidate), "占用");
        Require(!Directory.Exists(store.BackupFolder), "檔案占用時應在備份前停下。");

        ChangeOnDisk(slot, bytes => ReplaceText(bytes, "1007450", "1007452"),
            () => Reject(() => store.Save(candidate), "存檔已變更"));
        ChangeOnDisk(shared, bytes => ReplaceText(bytes, "v=\"0\"", "v=\"1\""),
            () => Reject(() => store.Save(candidate), "moddata.xml 已變更"));
        ChangeOnDisk(manifest, bytes => ReplaceText(bytes, "version=\"19\"", "version=\"20\""), () =>
        {
            Reject(() => store.Save(candidate), "SSWS.xml");
            Require(new SaveStore(slot).WriteBlock?.Contains("V19", StringComparison.Ordinal) == true, "V20 標記只可另存。");
        });
        RequireFile(slot, original);
        Require(!Directory.Exists(store.BackupFolder), "偵測異動時應在備份前停下。");
    }

    private static void TestBackupFailure(SaveStore store, byte[] candidate)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(store.BackupFolder)!);
        File.WriteAllText(store.BackupFolder, "阻擋備份資料夾建立");
        try
        {
            Reject(() => store.Save(candidate), "核對備份");
            RequireFile(store.Source, store.Original);
        }
        finally
        {
            File.Delete(store.BackupFolder);
        }
    }

    private static void TestRestoreBlocks(string slot0, string slot1, string backup, byte[] original, byte[] candidate, byte[] comparison1)
    {
        string receipt = Path.ChangeExtension(backup, ".json");
        ChangeOnDisk(backup, _ => ChangeMoney(original, "1007453"), () =>
            Reject(() => new SaveStore(slot0).PreviewRestore(backup), "備份內容"));
        ChangeOnDisk(slot0, _ => ChangeMoney(candidate, "1007454"), () =>
            Reject(() => new SaveStore(slot0).Restore(backup), "寫入結果不同"));
        File.WriteAllBytes(slot1, candidate);
        try
        {
            var other = new SaveStore(slot1);
            Reject(() => other.Restore(backup), "備份資料夾");
            Directory.CreateDirectory(other.BackupFolder);
            string wrongSlotBackup = Path.Combine(other.BackupFolder, Path.GetFileName(backup));
            File.Copy(backup, wrongSlotBackup);
            File.Copy(receipt, Path.ChangeExtension(wrongSlotBackup, ".json"));
            Reject(() => other.Restore(wrongSlotBackup), "槽位");
            RequireFile(slot1, candidate);
        }
        finally
        {
            File.WriteAllBytes(slot1, comparison1);
        }
        RequireFile(slot0, candidate);
    }

    private static void ChangeOnDisk(string path, Func<byte[], byte[]> change, Action check)
    {
        byte[] before = File.ReadAllBytes(path);
        DateTime lastWrite = File.GetLastWriteTimeUtc(path);
        byte[] changed = change(before);
        try
        {
            File.WriteAllBytes(path, changed);
            File.SetLastWriteTimeUtc(path, lastWrite);
            check();
            RequireFile(path, changed);
        }
        finally
        {
            File.WriteAllBytes(path, before);
            File.SetLastWriteTimeUtc(path, lastWrite);
        }
    }

    private static byte[] ReplaceText(byte[] bytes, string before, string after)
    {
        byte[] marker = Encoding.UTF8.GetBytes(before);
        byte[] replacement = Encoding.UTF8.GetBytes(after);
        int start = bytes.AsSpan().IndexOf(marker);
        Require(start >= 0 && marker.Length == replacement.Length, "外部衝突樣本必須能維持原長度。");
        byte[] changed = (byte[])bytes.Clone();
        replacement.AsSpan().CopyTo(changed.AsSpan(start));
        return changed;
    }

    private static byte[] ChangeMoney(byte[] source, string value)
    {
        using var input = new MemoryStream(source);
        var document = XDocument.Load(input, LoadOptions.PreserveWhitespace);
        document.Root!.Elements("k").Single(node => (string?)node.Attribute("k") == "money").SetAttributeValue("v", value);
        using var output = new MemoryStream();
        document.Save(output, SaveOptions.DisableFormatting);
        return output.ToArray();
    }

    private static void Reject(Action operation, string message)
    {
        try
        {
            operation();
        }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException or InvalidDataException)
        {
            Require(error.Message.Contains(message, StringComparison.Ordinal), $"預期錯誤包含「{message}」，實際得到「{error.Message}」。");
            return;
        }
        throw new InvalidOperationException($"預期應拒絕操作並提示「{message}」。");
    }

    private static void RequireFile(string path, byte[] expected) =>
        Require(File.ReadAllBytes(path).AsSpan().SequenceEqual(expected), $"檔案內容與預期不同：{Path.GetFileName(path)}。");

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
