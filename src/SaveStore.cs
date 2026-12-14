using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

namespace JinYongX;

internal sealed class SaveStore
{
    private readonly byte[] original;
    private readonly string saveDirectory;
    private readonly string manifestPath;
    private readonly string sharedPath;
    private readonly SupportFingerprint? support;

    public SaveStore(string path)
    {
        Source = Path.GetFullPath(path);
        saveDirectory = Path.GetDirectoryName(Source)
            ?? throw new ArgumentException("請選擇一個存檔檔案。", nameof(path));
        original = ReadFile(Source, "存檔");
        ValidateSave(original, "存檔");

        string slot = Path.GetFileName(Source);
        string moduleDirectory = Path.GetDirectoryName(saveDirectory) ?? saveDirectory;
        string manifestDirectory = Path.GetDirectoryName(moduleDirectory) ?? moduleDirectory;
        manifestPath = Path.Combine(manifestDirectory, "SSWS.xml");
        sharedPath = Path.Combine(moduleDirectory, "moddata.xml");
        BackupFolder = Path.Combine(moduleDirectory, "EditorBackups", slot);

        if (!IsSavesDirectory(saveDirectory) || !IsSlotName(slot))
        {
            WriteBlock = "此進度是獨立檔案，只能另存 XML 副本。";
            return;
        }

        try
        {
            RejectLinks(Source);
            RejectLinks(manifestPath);
            RejectLinks(sharedPath);
            byte[] manifest = ReadFile(manifestPath, "SSWS.xml");
            byte[] shared = ReadFile(sharedPath, "模組的 moddata.xml");
            ValidateManifest(manifest);
            if (ParseXml(shared, "模組的 moddata.xml").Root?.Name != "globalsave")
                throw new InvalidDataException("模組的 moddata.xml 缺少 globalsave 根節點。");
            support = new SupportFingerprint(Hash(manifest), Hash(shared));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            WriteBlock = $"目前只可另存副本。{error.Message}";
        }
    }

    public string Source { get; }
    public byte[] Original => (byte[])original.Clone();
    public string? WriteBlock { get; }
    public string BackupFolder { get; }

    public void Export(byte[] candidate, string destination)
    {
        candidate = CopyCandidate(candidate);
        destination = Path.GetFullPath(destination);
        if (!string.Equals(Path.GetExtension(destination), ".xml", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("請使用 .xml 副檔名另存。", nameof(destination));
        string folder = Path.GetDirectoryName(destination)!;
        for (string? ancestor = folder; ancestor != null; ancestor = Path.GetDirectoryName(ancestor))
        {
            if (IsSavesDirectory(ancestor))
                throw new IOException("請選擇 SSWS 存檔資料夾以外的位置另存副本。");
        }

        string stage = StagePath(folder);
        try
        {
            RejectLinks(folder);
            if (File.Exists(destination) || Directory.Exists(destination))
                throw new IOException("已有同名項目，請另選新檔名。");
            WriteNew(stage, candidate);
            VerifyFile(stage, candidate, "另存暫存檔");
            File.Move(stage, destination);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            throw new IOException($"無法另存副本。{error.Message}", error);
        }
        finally
        {
            TryDelete(stage);
        }
    }

    public string? Save(byte[] candidate)
    {
        RequireWritable();
        candidate = CopyCandidate(candidate);
        return WithLockedSlot(current =>
        {
            if (current.AsSpan().SequenceEqual(candidate))
                return null;
            RequireOriginal(current);
            return Commit(candidate);
        });
    }

    public byte[] PreviewRestore(string backupPath)
    {
        RequireWritable();
        return WithLockedSlot(current =>
        {
            RequireOriginal(current);
            return ReadRestore(backupPath, current);
        });
    }

    public string? Restore(string backupPath)
    {
        RequireWritable();
        return WithLockedSlot(current =>
        {
            RequireOriginal(current);
            byte[] candidate = ReadRestore(backupPath, current);
            return Commit(candidate);
        });
    }

    internal static T WithMutex<T>(string path, Func<T> operation)
    {
        using var gate = AcquireMutex(path);
        return operation();
    }

    private sealed class HeldMutex(Mutex mutex) : IDisposable
    {
        public void Dispose()
        {
            try { mutex.ReleaseMutex(); }
            finally { mutex.Dispose(); }
        }
    }

    internal static IDisposable AcquireMutex(string path)
    {
        string key = Hash(Encoding.UTF8.GetBytes(path.ToUpperInvariant()));
        var mutex = new Mutex(false, @"Local\JinYongX-Slot-" + key);
        try
        {
            if (!mutex.WaitOne(0))
                throw new IOException("其他修改器視窗正在處理這份進度，請稍後再試。");
        }
        catch (AbandonedMutexException)
        {
            // 上次操作中斷。取得鎖後以目前磁碟上的檔案重新核對。
        }
        catch
        {
            mutex.Dispose();
            throw;
        }
        return new HeldMutex(mutex);
    }

    internal T WithLockedSlot<T>(Func<byte[], T> operation) =>
        WithMutex(Source, () =>
        {
            RejectLinks(Source);
            RejectLinks(manifestPath);
            RejectLinks(sharedPath);
            using var manifest = OpenLock(manifestPath, "SSWS.xml", FileShare.Read);
            using var shared = OpenLock(sharedPath, "模組的 moddata.xml", FileShare.Read);
            using var slot = OpenLock(Source, "目前選取的存檔", FileShare.Read | FileShare.Delete);
            if (new SupportFingerprint(Hash(manifest), Hash(shared)) != support)
                throw new IOException("SSWS.xml 或模組的 moddata.xml 已變更，請重新載入並核對草稿。");

            return operation(ReadFile(Source, "目前選取的存檔", FileShare.Read | FileShare.Delete));
        });

    // 模組配套檔只讀，並在核對至替換完成期間保持開啟，限制寫入與更名。
    private string Commit(byte[] candidate)
    {
        DirectItemStore.RequireComplete(Path.GetDirectoryName(saveDirectory)!);
        var receipt = new Receipt(1, Source, Hash(original), Hash(candidate), support!);
        string backup = CreateBackup(receipt);
        string stage = StagePath(saveDirectory);
        string displaced = Path.ChangeExtension(backup, ".displaced");
        try
        {
            WriteNew(stage, candidate);
            VerifyFile(stage, candidate, "寫回暫存檔");
            RequireOriginal(ReadFile(Source, "目前選取的存檔", FileShare.Read | FileShare.Delete));
            RejectLinks(Source);
            RejectLinks(BackupFolder);
            try
            {
                File.Replace(stage, Source, displaced);
                VerifyFile(displaced, original, "換出的存檔", FileShare.Read | FileShare.Delete);
                VerifyFile(Source, candidate, "寫入後的存檔", FileShare.Read | FileShare.Delete);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                string displacedNotice = File.Exists(displaced) ? $"換出的檔案另保留於 {displaced}。" : "";
                throw new IOException($"無法確認替換結果，請先重新載入並核對，再決定是否重試。備份位於 {backup}。{displacedNotice}{error.Message}", error);
            }
            TryDelete(displaced);
            return backup;
        }
        catch (UnauthorizedAccessException error)
        {
            throw new IOException($"存檔寫入受限。備份位於 {backup}。{error.Message}", error);
        }
        finally
        {
            TryDelete(stage);
        }
    }

    private string CreateBackup(Receipt receipt)
    {
        try
        {
            string parent = Path.GetDirectoryName(BackupFolder)!;
            Directory.CreateDirectory(parent);
            RejectLinks(parent);
            Directory.CreateDirectory(BackupFolder);
            RejectLinks(BackupFolder);
            string backup = Path.Combine(BackupFolder, $"{DateTime.UtcNow:yyyyMMdd'T'HHmmss'Z'}-{Guid.NewGuid():N}.xml");
            // 在備份掃描範圍外寫完並核對，再先發布可獨立掃描的 XML。
            string stagedXml = StagePath(saveDirectory);
            string stagedInfo = StagePath(saveDirectory);
            try
            {
                byte[] info = JsonSerializer.SerializeToUtf8Bytes(receipt);
                WriteNew(stagedXml, original);
                WriteNew(stagedInfo, info);
                VerifyFile(stagedXml, original, "備份暫存檔");
                VerifyFile(stagedInfo, info, "收據暫存檔");
                RejectLinks(BackupFolder);
                File.Move(stagedXml, backup);
                File.Move(stagedInfo, Path.ChangeExtension(backup, ".json"));
            }
            finally
            {
                TryDelete(stagedXml);
                TryDelete(stagedInfo);
            }
            var verified = ReadBackup(backup);
            if (verified.Info != receipt || !verified.Bytes.AsSpan().SequenceEqual(original))
                throw new IOException("備份內容或收據與原始存檔不符。");
            return backup;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            throw new IOException($"無法建立並核對備份，已停止寫回。{error.Message}", error);
        }
    }

    private byte[] ReadRestore(string backupPath, byte[] current)
    {
        var (bytes, receipt) = ReadBackup(Path.GetFullPath(backupPath));
        if (receipt.After != Hash(current))
            throw new IOException("目前進度與這份備份記錄的寫入結果不同，請改用比對或將備份另存。");
        return bytes;
    }

    private (byte[] Bytes, Receipt Info) ReadBackup(string path)
    {
        if (!string.Equals(Path.GetDirectoryName(path), BackupFolder, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(Path.GetExtension(path), ".xml", StringComparison.OrdinalIgnoreCase))
            throw new IOException("請選擇目前槽位備份資料夾內的 XML 備份。");
        string receiptPath = Path.ChangeExtension(path, ".json");
        RejectLinks(path);
        RejectLinks(receiptPath);
        Receipt? receipt;
        try
        {
            receipt = JsonSerializer.Deserialize<Receipt>(ReadFile(receiptPath, "備份收據"));
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("備份收據格式無法辨識。", error);
        }

        if (receipt is not { Version: 1 } || !string.Equals(receipt.Source, Source, StringComparison.OrdinalIgnoreCase))
            throw new IOException("備份收據的槽位或路徑與目前選取不符。");
        if (receipt.Support != support)
            throw new IOException("目前模組版本或共用進度與備份收據不符。");
        byte[] contents = ReadFile(path, "XML 備份");
        ValidateSave(contents, "XML 備份");
        if (receipt.Before != Hash(contents))
            throw new IOException("XML 備份內容與收據不符。");
        return (contents, receipt);
    }

    internal void RequireWritable()
    {
        if (WriteBlock != null)
            throw new InvalidOperationException(WriteBlock);
    }

    internal void RequireOriginal(byte[] current)
    {
        if (!current.AsSpan().SequenceEqual(original))
            throw new IOException("目前選取的存檔已變更，請重新載入並核對草稿。");
    }

    private static byte[] CopyCandidate(byte[] candidate)
    {
        if (candidate.Length > 32 * 1024 * 1024)
            throw new InvalidDataException("候選存檔超出工具的 32 MiB 讀取範圍。");
        byte[] copy = (byte[])candidate.Clone();
        ValidateSave(copy, "候選存檔");
        return copy;
    }

    internal static bool IsSlotName(string name) =>
        name.Length > 4 && name.StartsWith("save", StringComparison.OrdinalIgnoreCase)
        && name[4..].All(char.IsAsciiDigit);

    private static bool IsSavesDirectory(string path) =>
        string.Equals(Path.GetFileName(path), "saves", StringComparison.OrdinalIgnoreCase)
        && string.Equals(Path.GetFileName(Path.GetDirectoryName(path)), "SSWS", StringComparison.OrdinalIgnoreCase);

    internal static void ValidateManifest(byte[] manifest)
    {
        XElement? root = ParseXml(manifest, "SSWS.xml").Root;
        var modules = root?.Elements("mod").Where(node => (string?)node.Attribute("key") == "SSWS").ToArray();
        if (root?.Name != "root" || modules is not [var mod] || (string?)mod.Attribute("version") != "19")
            throw new InvalidDataException("SSWS.xml 未確認為 SSWS V19。");
    }

    private static void ValidateSave(byte[] contents, string label)
    {
        if (ParseXml(contents, label).Root?.Name != "gamesave")
            throw new InvalidDataException($"{label}缺少 gamesave 根節點。");
    }

    private static XDocument ParseXml(byte[] contents, string label)
    {
        try
        {
            using var input = new MemoryStream(contents);
            using var xml = XmlReader.Create(input, new XmlReaderSettings
            {
                MaxCharactersInDocument = 32 * 1024 * 1024,
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null
            });
            return XDocument.Load(xml);
        }
        catch (XmlException error)
        {
            throw new InvalidDataException($"{label}的 XML 格式無法讀取（第 {error.LineNumber} 行）。", error);
        }
    }

    internal static void RejectLinks(string path)
    {
        for (string? current = path; current != null; current = Path.GetDirectoryName(current))
        {
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException($"路徑包含連結或重新導向位置：{current}。");
            }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException
                or UnauthorizedAccessException)
            {
                throw new IOException($"路徑已不存在或無法存取：{current}。", error);
            }
        }
    }

    internal static FileStream OpenLock(string path, string label, FileShare share)
    {
        try
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, share);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"無法存取{label}，請確認路徑及檔案占用狀態。", error);
        }
    }

    internal static byte[] ReadFile(string path, string label, FileShare share = FileShare.Read)
    {
        using var input = OpenLock(path, label, share);
        if (input.Length > 32 * 1024 * 1024)
            throw new InvalidDataException($"{label}超出工具的 32 MiB 讀取範圍。");
        byte[] contents = new byte[input.Length];
        input.ReadExactly(contents);
        return contents;
    }

    internal static void VerifyFile(string path, byte[] expected, string label, FileShare share = FileShare.Read)
    {
        if (!ReadFile(path, label, share).AsSpan().SequenceEqual(expected))
            throw new IOException($"{label}內容與預期不符。");
    }

    internal static string StagePath(string folder) => Path.Combine(folder, $".jinyongx-{Guid.NewGuid():N}.tmp");

    internal static void WriteNew(string path, byte[] contents)
    {
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        output.Write(contents);
        output.Flush(flushToDisk: true);
    }

    internal static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // 保留殘留檔，讓原本的替換或存取結果可被回報。
        }
    }

    internal static string Hash(byte[] contents) => Convert.ToHexString(SHA256.HashData(contents));
    internal static string Hash(Stream contents) => Convert.ToHexString(SHA256.HashData(contents));

    private sealed record SupportFingerprint(string Manifest, string Shared);
    private sealed record Receipt(int Version, string Source, string Before, string After, SupportFingerprint Support);
}
