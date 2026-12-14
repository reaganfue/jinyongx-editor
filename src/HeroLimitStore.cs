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
    internal HeroAssemblyState State => CheckOrSet(null);
    public bool Enabled => State.Hero900;
    internal void SetCombat(HeroAssemblyState expected, HeroCombat settings) =>
        CheckOrSet(null, expected, settings);
    internal void SetLive(HeroAssemblyState expected, bool enabled) => CheckOrSet(null, expected, live: enabled);
    public void Enable() => CheckOrSet(true);
    public void Restore() => CheckOrSet(false);

    // 查詢、執行與中斷後重試都從磁碟重新辨認。原版備份一旦發布就不覆寫。
    private HeroAssemblyState CheckOrSet(bool? requested, HeroAssemblyState? expected = null, HeroCombat? combat = null, bool? live = null)
        => WithMutex(Source, () =>
    {
        combat?.Validate();
        bool writing = requested.HasValue || combat != null || live.HasValue;
        if (writing) RequireGameClosed(assembly: Source);
        using var source = Open(Source, "遊戲組件", ReplaceShare);
        byte[] current = Read(source);
        string fingerprint = Hash(current);
        bool original = fingerprint == HeroLimitPatch.OriginalHash;

        // 僅套用時核對模組。即使 SSWS 已移除，也要能還原並查回原版狀態。
        using var version = live == true || requested == true || combat != null && combat != HeroCombat.Default
            ? Open(manifest, "SSWS.xml") : null;
        if (version != null) ValidateManifest(Read(version));

        if (!HasBackup())
        {
            if (!original)
                throw new InvalidDataException($"遊戲組件與支援的原版不符，且找不到原版備份。請核對版本與 {Backup}。");
            var clean = new HeroAssemblyState(false, HeroCombat.Default);
            if (expected != null && expected != clean) throw Changed();
            if (!writing || combat == HeroCombat.Default || live == false) return clean;
            if (requested == false)
                throw new IOException("目前已是原版，沒有可供還原的主角 900 備份。");
            CreateBackup(current);
        }

        using var backup = Open(Backup, "主角 900 原版備份");
        byte[] before = Read(backup);
        if (Hash(before) != HeroLimitPatch.OriginalHash)
            throw new InvalidDataException($"原版備份內容不符，已停止操作。請核對 {Backup}。");
        var state = original ? new HeroAssemblyState(false, HeroCombat.Default)
            : fingerprint == HeroLimitPatch.PatchedHash ? new HeroAssemblyState(true, HeroCombat.Default)
            : ReadCombat(current, before, fingerprint);
        if (expected != null && expected != state) throw Changed();
        var desired = new HeroAssemblyState(requested ?? state.Hero900, combat ?? state.Combat, live ?? state.Live);
        if (!writing || desired == state) return state;

        byte[] next = Build(before, desired);
        Replace(source, current, next);
        return desired;
    });

    private static InvalidDataException Changed() =>
        new("遊戲組件已變更，請重載並核對版本、主角 900、戰鬥設定與即時模組。");

    private static byte[] Build(byte[] original, HeroAssemblyState state)
    {
        byte[] baseline = state.Hero900 ? HeroLimitPatch.Build(original) : original;
        if (state.Combat != HeroCombat.Default) baseline = HeroCombatPatch.Build(baseline, state.Combat);
        return state.Live ? LiveBattlePatch.Build(baseline, state.Hero900) : baseline;
    }

    // 只有整份組件與可信備份重建的結果一致才採信設定。換頁時仍核對組件與備份的 SHA-256。
    private sealed record Verified(string Hash, HeroAssemblyState State);
    private static volatile Verified? verified;
    private static HeroAssemblyState ReadCombat(byte[] current, byte[] original, string fingerprint)
    {
        if (verified is { } known && known.Hash == fingerprint) return known.State;
        bool live = LiveBattlePatch.TryRead(current, out bool base900);
        if (!HeroCombatPatch.TryRead(current, out var combat, out bool hero900) && !live)
            throw Changed();
        combat.Validate();
        var state = new HeroAssemblyState(live ? base900 : hero900, combat, live);
        if (!current.AsSpan().SequenceEqual(Build(original, state))) throw Changed();
        verified = new(fingerprint, state);
        return state;
    }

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
            RequireGameClosed(assembly: Source);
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

    internal static void RequireGameClosed(string? module = null, string? assembly = null)
    {
        Process[] games = [];
        try
        {
            games = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(GameLab.ExecutableName));
            foreach (var game in games)
            {
                // 只有檔案身分確認為不同安裝，才允許離線操作另一個副本。
                if ((module != null || assembly != null) && game.MainModule?.FileName is string exe)
                {
                    string root = Path.GetDirectoryName(exe)!;
                    string running = assembly == null ? Path.Combine(root, "gamedata", "modcache", "SSWS.xml")
                        : Path.Combine(root, GameLab.DataName, "Managed", "Assembly-CSharp.dll");
                    string destination = assembly ?? module + ".xml";
                    if (string.Equals(running, destination, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("請先關閉《金庸群俠傳 X》，再寫入或還原遊戲檔案。");
                    using var active = Open(running, "執行中的遊戲檔案", ReplaceShare);
                    using var target = Open(destination, "要寫入的遊戲檔案", ReplaceShare);
                    if (Identity(active) != Identity(target)) continue;
                }
                throw new IOException("請先關閉《金庸群俠傳 X》，再寫入或還原遊戲檔案。");
            }
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            throw new IOException("無法確認遊戲是否已關閉，請稍後再試。", error);
        }
        finally { foreach (var game in games) game.Dispose(); }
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
