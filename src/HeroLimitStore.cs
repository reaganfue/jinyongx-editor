using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using static JinYongX.SaveStore;

namespace JinYongX;

internal sealed class HeroLimitStore
{
    private const FileShare ReplaceShare = FileShare.Read | FileShare.Delete;
    private readonly string manifest;
    private readonly string managed;

    public HeroLimitStore(string gameRoot)
    {
        string root = Path.GetFullPath(gameRoot);
        managed = Path.Combine(root, "金庸群侠传X_Data", "Managed");
        manifest = Path.Combine(root, "gamedata", "modcache", "SSWS.xml");
        Source = Path.Combine(managed, "Assembly-CSharp.dll");
        Backup = Source + ".hero900.bak";
    }

    public string Source { get; }
    public string Backup { get; }
    public bool Enabled => CheckOrSet(null);
    public void Enable() => CheckOrSet(true);
    public void Restore() => CheckOrSet(false);

    // 查詢、執行與中斷後重試都從磁碟重新辨認。原版備份一旦發布就不覆寫。
    private bool CheckOrSet(bool? requested) => WithMutex(Source, () =>
    {
        if (requested.HasValue) RequireGameClosed();
        using var source = Open(Source, "遊戲組件", ReplaceShare);
        byte[] current = Read(source);
        string fingerprint = Hash(current);
        bool original = fingerprint == HeroLimitPatch.OriginalHash;

        // 僅套用時核對模組。即使 SSWS 已移除，也要能還原並查回原版狀態。
        using var version = requested == true ? Open(manifest, "SSWS.xml") : null;
        if (version != null) ValidateManifest(Read(version));

        if (!HasBackup())
        {
            if (!original)
                throw new InvalidDataException($"遊戲組件與支援的原版不符，且找不到原版備份。請核對版本與 {Backup}。");
            if (requested == null) return false;
            if (requested == false)
                throw new IOException("目前已是原版，沒有可供還原的主角 900 備份。");
            CreateBackup(current);
        }

        using var backup = Open(Backup, "主角 900 原版備份");
        byte[] before = Read(backup);
        if (Hash(before) != HeroLimitPatch.OriginalHash)
            throw new InvalidDataException($"原版備份內容不符，已停止操作。請核對 {Backup}。");
        if (original && requested != true) return false;

        // Restore must work without rebuilding a DLL with the current toolchain.
        if (!original && fingerprint != HeroLimitPatch.PatchedHash)
            throw new InvalidDataException("遊戲組件已變更，與原版及本工具的主角 900 版本均不符。請核對遊戲更新或其他模組。");
        bool enabled = !original;
        if (!requested.HasValue || requested.Value == enabled) return enabled;

        Replace(source, current, requested.Value ? HeroLimitPatch.Build(before) : before);
        return requested.Value;
    });

    private bool HasBackup()
    {
        try
        {
            if ((File.GetAttributes(Backup) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                throw new IOException($"原版備份位置是資料夾或連結，請核對 {Backup}。");
            return true;
        }
        catch (FileNotFoundException) { return false; }
    }

    private void CreateBackup(byte[] original)
    {
        string stage = StagePath(managed);
        try
        {
            WriteNew(stage, original);
            Verify(stage, original, "原版備份暫存檔");
            File.Move(stage, Backup);
        }
        catch (Exception error) when (GameXml.Expected(error))
        {
            throw new IOException($"無法建立原版備份，未替換遊戲組件。{error.Message}", error);
        }
        finally { TryDelete(stage); }
    }

    private void Replace(FileStream source, byte[] current, byte[] next)
    {
        string stage = StagePath(managed);
        string displaced = StagePath(managed);
        try
        {
            WriteNew(stage, next);
            RequireGameClosed();
            RejectLinks(Backup);
            Verify(stage, next, "遊戲組件暫存檔");
            Verify(Source, current, "目前的遊戲組件", source);
            try
            {
                File.Replace(stage, Source, displaced);
                Verify(displaced, current, "換出的遊戲組件", source);
                Verify(Source, next, "寫入後的遊戲組件");
            }
            catch (Exception error) when (GameXml.Expected(error))
            {
                string notice = File.Exists(displaced) ? $"換出的檔案保留於 {displaced}。" : "";
                throw new IOException($"無法確認替換結果，請檢查檔案占用並重新核對組件狀態。原版備份位於 {Backup}。{notice}{error.Message}", error);
            }
            TryDelete(displaced);
        }
        finally { TryDelete(stage); }
    }

    private static void RequireGameClosed()
    {
        Process[] games;
        try { games = Process.GetProcessesByName("金庸群侠传X"); }
        catch (Win32Exception error)
        {
            throw new IOException("無法確認遊戲是否已關閉，請稍後再試。", error);
        }
        foreach (var game in games) game.Dispose();
        if (games.Length != 0)
            throw new IOException("請先關閉《金庸群俠傳 X》，再套用或還原主角 900。");
    }

    private static FileStream Open(string path, string label, FileShare share = FileShare.Read)
    {
        RejectLinks(path);
        return OpenLock(path, label, share);
    }

    private static byte[] Read(FileStream input)
    {
        Identity(input);
        if (input.Length > 32 * 1024 * 1024)
            throw new InvalidDataException($"{Path.GetFileName(input.Name)} 超出工具的 32 MiB 讀取範圍。");
        byte[] bytes = new byte[input.Length];
        input.ReadExactly(bytes);
        return bytes;
    }

    private static void Verify(string path, byte[] expected, string label, FileStream? source = null)
    {
        using var file = Open(path, label, ReplaceShare);
        if (!Read(file).AsSpan().SequenceEqual(expected) || (source != null && Identity(file) != Identity(source)))
            throw new IOException($"{label}已變更或遭替換，請重新核對。");
    }

    // 路徑的 ReparsePoint 無法辨認硬連結。以開啟中的檔案代碼一併核對替換前後的來源。
    private static (uint Volume, uint High, uint Low) Identity(FileStream file)
    {
        if (!GetFileInformationByHandle(file.SafeFileHandle, out var info))
            throw new IOException("無法核對檔案身分，已停止操作。", new Win32Exception(Marshal.GetLastWin32Error()));
        if (info.NumberOfLinks != 1)
            throw new IOException($"{Path.GetFileName(file.Name)} 具有硬連結或無法確認連結數，請使用獨立副本。");
        return (info.VolumeSerialNumber, info.FileIndexHigh, info.FileIndexLow);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
        public uint VolumeSerialNumber, SizeHigh, SizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation info);
}
