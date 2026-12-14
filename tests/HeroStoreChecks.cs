using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

namespace JinYongX;

internal static class HeroStoreChecks
{
    public static void Run(string gameRoot)
    {
        var root = Directory.CreateTempSubdirectory("JinYongX-HeroStore-");
        try
        {
            var store = new HeroLimitStore(root.FullName);
            string managed = Path.GetDirectoryName(store.Source)!;
            Directory.CreateDirectory(managed);
            byte[] original = File.ReadAllBytes(new HeroLimitStore(gameRoot).Source);
            Require(SaveStore.Hash(original) == HeroLimitPatch.OriginalHash, "需使用支援的原版組件樣本。");
            File.WriteAllBytes(store.Source, original);

            string cache = Path.Combine(root.FullName, "gamedata", "modcache");
            string saves = Path.Combine(cache, "SSWS", "saves");
            Directory.CreateDirectory(saves);
            string manifest = Path.Combine(cache, "SSWS.xml");
            byte[] descriptor = File.ReadAllBytes(Path.Combine(gameRoot, "gamedata", "modcache", "SSWS.xml"));
            File.WriteAllBytes(manifest, descriptor);
            string slot = Path.Combine(saves, "save0");
            string shared = Path.Combine(cache, "SSWS", "moddata.xml");
            File.WriteAllText(slot, "<gamesave/>");
            File.WriteAllText(shared, "<globalsave/>");

            Require(!store.Enabled && !File.Exists(store.Backup), "查詢原版狀態不應建立備份。");
            using (File.Open(store.Source, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Reject(store.Enable, "占用");
            File.WriteAllText(manifest, """<root><mod key="SSWS" version="20"/></root>""");
            Reject(store.Enable, "V19");
            File.WriteAllBytes(manifest, descriptor);
            ChangeOneByte(store.Source, () => Reject(store.Enable, "原版不符"));
            RejectHardLink(store.Source, store.Enable);
            Require(!File.Exists(store.Backup), "組件不支援或占用時不可建立備份。");
            Directory.CreateDirectory(store.Backup);
            Reject(store.Enable, "備份");
            Directory.Delete(store.Backup);
            CheckFile(store.Source, original);

            store.Enable();
            byte[] patched = HeroLimitPatch.Build((byte[])original.Clone());
            CheckFile(store.Source, patched);
            HeroLimitChecks.CheckPatched(original, patched);
            CheckFile(store.Backup, original);
            Require(new HeroLimitStore(root.FullName).Enabled, "重開後應辨認已套用狀態。");
            Require(File.ReadAllText(slot) == "<gamesave/>" && File.ReadAllText(shared) == "<globalsave/>",
                "套用不應改動存檔或共用進度。");
            CheckFile(manifest, descriptor);
            CheckRetry(store, store.Enable);

            using (File.Open(store.Backup, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Reject(store.Restore, "占用");
            using (File.Open(store.Source, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Reject(store.Restore, "占用");
            RejectHardLink(store.Backup, store.Restore);
            ChangeOneByte(store.Source, () =>
            {
                Reject(store.Restore, "已變更");
                Reject(store.Enable, "已變更");
                Reject(() => _ = store.Enabled, "已變更");
            });
            ChangeOneByte(store.Backup, () =>
            {
                Reject(store.Restore, "備份內容不符");
                Reject(store.Enable, "備份內容不符");
            });
            File.Delete(store.Backup);
            Reject(store.Restore, "找不到原版備份");
            Reject(store.Enable, "找不到原版備份");
            Require(!File.Exists(store.Backup), "不可將已套用的組件誤備份為原版。");
            CheckFile(store.Source, patched);
            File.WriteAllBytes(store.Backup, original);

            // 使用者有新進度且模組已移除，仍可獨立還原原版組件。
            File.WriteAllText(slot, "<gamesave day='2'/>");
            File.WriteAllText(shared, "<globalsave day='2'/>");
            File.Delete(manifest);
            Require(store.Enabled, "缺少模組清單仍應辨認可還原的組件。");
            store.Restore();
            CheckFile(store.Source, original);
            CheckFile(store.Backup, original);
            CheckRetry(store, store.Restore);
            Require(!store.Enabled, "缺少模組清單時，還原後仍應能查回原版狀態。");
            Require(File.ReadAllText(slot) == "<gamesave day='2'/>" && File.ReadAllText(shared) == "<globalsave day='2'/>",
                "還原不應覆蓋新進度。");

            File.WriteAllBytes(manifest, descriptor);
            Require(!store.Enabled, "還原後應回到原版。");
            ChangeOneByte(store.Backup, () => Reject(store.Enable, "備份內容不符"));
            CheckFile(store.Source, original);
            // 允許讀取但不准更名，讓替換在最後一步失敗，再從同一份原版備份重試。
            using (File.Open(store.Source, FileMode.Open, FileAccess.Read, FileShare.Read))
                Reject(store.Enable, "無法確認替換結果");
            CheckFile(store.Source, original);
            CheckFile(store.Backup, original);
            store.Enable();
            CheckFile(store.Source, patched);
            store.Restore();
            CheckFile(store.Source, original);
            CheckFile(store.Backup, original);
            Require(Directory.GetFiles(managed).Length == 2, "只應留下組件與一份原版備份。");
        }
        finally { root.Delete(recursive: true); }
    }

    private static void CheckRetry(HeroLimitStore store, Action operation)
    {
        using var source = File.Open(store.Source, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var backup = File.Open(store.Backup, FileMode.Open, FileAccess.Read, FileShare.Read);
        operation(); // 禁止替換的讀取鎖下，重送相同狀態仍應直接完成。
    }

    private static void ChangeOneByte(string path, Action check)
    {
        byte[] before = File.ReadAllBytes(path);
        DateTime written = File.GetLastWriteTimeUtc(path);
        byte[] changed = (byte[])before.Clone();
        changed[^1] ^= 1;
        File.WriteAllBytes(path, changed);
        File.SetLastWriteTimeUtc(path, written);
        check();
        CheckFile(path, changed);
        File.WriteAllBytes(path, before);
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool CreateHardLinkW(string link, string existing, IntPtr reserved);

    private static void RejectHardLink(string path, Action operation)
    {
        if (new DriveInfo(Path.GetPathRoot(path)!).DriveFormat != "NTFS") return;
        string alias = path + ".link";
        if (!CreateHardLinkW(alias, path, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        try { Reject(operation, "硬連結"); }
        finally { File.Delete(alias); }
    }

    private static void Reject(Action operation, string expected)
    {
        try { operation(); }
        catch (Exception error) when (GameXml.Expected(error))
        {
            Require(error.Message.Contains(expected, StringComparison.Ordinal),
                $"應提示「{expected}」，實際得到「{error.Message}」。");
            return;
        }
        throw new InvalidOperationException($"應拒絕操作並提示「{expected}」。");
    }

    private static void CheckFile(string path, byte[] expected) =>
        Require(File.ReadAllBytes(path).AsSpan().SequenceEqual(expected), $"{Path.GetFileName(path)} 內容與預期不同。");

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
