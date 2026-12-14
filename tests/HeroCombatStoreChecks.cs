using System.IO;
using System.Text;

namespace JinYongX;

internal static class HeroCombatStoreChecks
{
    internal static void Run(string gameRoot)
    {
        var root = Directory.CreateTempSubdirectory("JinYongX-HeroCombatStore-");
        try
        {
            var store = new HeroLimitStore(root.FullName);
            byte[] original = File.ReadAllBytes(new HeroLimitStore(gameRoot).Source);
            Require(SaveStore.Hash(original) == HeroLimitPatch.OriginalHash, "需使用支援的原版組件樣本。");
            Directory.CreateDirectory(Path.GetDirectoryName(store.Source)!);
            File.WriteAllBytes(store.Source, original);

            string cache = Path.Combine(root.FullName, "gamedata", "modcache");
            string saves = Path.Combine(cache, "SSWS", "saves");
            Directory.CreateDirectory(saves);
            string manifest = Path.Combine(cache, "SSWS.xml");
            byte[] descriptor = File.ReadAllBytes(Path.Combine(gameRoot, "gamedata", "modcache", "SSWS.xml"));
            (string Path, byte[] Contents)[] controls =
            [
                (manifest, descriptor),
                (Path.Combine(saves, "save0"), Encoding.UTF8.GetBytes("<gamesave day='1'/>")),
                (Path.Combine(saves, "save1"), Encoding.UTF8.GetBytes("<gamesave day='2'/>")),
                (Path.Combine(cache, "SSWS", "moddata.xml"), Encoding.UTF8.GetBytes("<globalsave/>"))
            ];
            foreach (var (path, contents) in controls)
                File.WriteAllBytes(path, contents);

            var defaults = new HeroAssemblyState(false, HeroCombat.Default);
            CheckState(root.FullName, defaults);
            store.SetCombat(defaults, HeroCombat.Default);
            Reject(() => store.SetCombat(defaults, new HeroCombat(-1, null)), "負數固定攻擊");
            Reject(() => store.SetCombat(defaults, new HeroCombat(null, 1_000_000)), "100% 固定防禦率");
            Require(!File.Exists(store.Backup), "沒有有效設定變更時不應建立原版備份。");
            CheckFile(store.Source, original);

            var attackOnly = new HeroCombat(0, null);
            store.SetCombat(defaults, attackOnly);
            var originalWithAttack = new HeroAssemblyState(false, attackOnly);
            CheckState(root.FullName, originalWithAttack);
            CheckFile(store.Backup, original);
            using (File.Open(store.Source, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (File.Open(store.Backup, FileMode.Open, FileAccess.Read, FileShare.Read))
                store.SetCombat(originalWithAttack, attackOnly);

            store.Enable();
            var hero900WithAttack = new HeroAssemblyState(true, attackOnly);
            CheckState(root.FullName, hero900WithAttack);
            byte[] current = File.ReadAllBytes(store.Source);
            Reject(() => store.SetCombat(originalWithAttack, HeroCombat.Default), "主角 900 狀態已改變的舊設定");
            CheckFile(store.Source, current);

            var both = new HeroCombat(int.MaxValue, 999_999);
            store.SetCombat(hero900WithAttack, both);
            var hero900WithBoth = new HeroAssemblyState(true, both);
            CheckState(root.FullName, hero900WithBoth);
            current = File.ReadAllBytes(store.Source);
            Reject(() => store.SetCombat(hero900WithAttack, HeroCombat.Default), "戰鬥數值已改變的舊設定");
            CheckFile(store.Source, current);
            CheckFile(store.Backup, original);

            byte[] tampered = (byte[])current.Clone();
            tampered[^1] ^= 1;
            DateTime writeTime = File.GetLastWriteTimeUtc(store.Source);
            File.WriteAllBytes(store.Source, tampered);
            File.SetLastWriteTimeUtc(store.Source, writeTime);
            Reject(() => _ = store.State, "讀取遭篡改的組件");
            Reject(() => store.SetCombat(hero900WithBoth, HeroCombat.Default), "覆寫遭篡改的組件");
            CheckFile(store.Source, tampered);
            CheckFile(store.Backup, original);
            File.WriteAllBytes(store.Source, current);

            store.SetCombat(hero900WithBoth, HeroCombat.Default);
            var hero900Defaults = new HeroAssemblyState(true, HeroCombat.Default);
            CheckState(root.FullName, hero900Defaults);
            Require(SaveStore.Hash(File.ReadAllBytes(store.Source)) == HeroLimitPatch.PatchedHash,
                "清除戰鬥設定後應回到僅啟用主角 900 的既有組件。");

            var defenceOnly = new HeroCombat(null, 0);
            store.SetCombat(hero900Defaults, defenceOnly);
            CheckState(root.FullName, new HeroAssemblyState(true, defenceOnly));
            store.Restore();
            var originalWithDefence = new HeroAssemblyState(false, defenceOnly);
            CheckState(root.FullName, originalWithDefence);
            store.SetCombat(originalWithDefence, HeroCombat.Default);
            CheckState(root.FullName, defaults);
            CheckFile(store.Source, original);
            CheckFile(store.Backup, original);
            foreach (var (path, contents) in controls)
                CheckFile(path, contents);
        }
        finally { root.Delete(recursive: true); }
    }

    private static void CheckState(string root, HeroAssemblyState expected)
    {
        var store = new HeroLimitStore(root);
        var actual = store.State;
        Require(actual == expected, $"重開後預期 {expected}，實際為 {actual}。");
        Require(store.Enabled == expected.Hero900, "既有主角 900 查詢應反映實際狀態。");
    }

    private static void Reject(Action operation, string description)
    {
        try { operation(); }
        catch (Exception error) when (GameXml.Expected(error)) { return; }
        throw new InvalidOperationException($"應拒絕{description}。");
    }

    private static void CheckFile(string path, byte[] expected) =>
        Require(File.ReadAllBytes(path).AsSpan().SequenceEqual(expected), $"「{Path.GetFileName(path)}」內容與預期不同。");

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
