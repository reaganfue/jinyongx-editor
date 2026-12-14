using System.IO;
using System.Reflection;
using Mono.Cecil;

namespace JinYongX;

internal static class LiveBattleChecks
{
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidDataException(message);
    }

    internal static void Run(string gameRoot)
    {
        var root = Directory.CreateTempSubdirectory("JinYongX-Live-");
        try
        {
            var store = new HeroLimitStore(root.FullName);
            string managed = Directory.CreateDirectory(Path.GetDirectoryName(store.Source)!).FullName;
            string cache = Directory.CreateDirectory(Path.Combine(root.FullName, "gamedata", "modcache")).FullName;
            File.Copy(Path.Combine(gameRoot, "gamedata", "modcache", "SSWS.xml"), Path.Combine(cache, "SSWS.xml"));
            var original = File.ReadAllBytes(new HeroLimitStore(gameRoot).Source);
            Check(SaveStore.Hash(original) == HeroLimitPatch.OriginalHash, "即時組件測試須提供 V19 原版樣本。");
            File.WriteAllBytes(store.Source, original);
            using var client = new LiveBattleClient(root.FullName);
            Check(!client.Installed && !client.Poll(1, 100, 0).Connected, "未安裝時禁止控制");
            client.SetInstalled(true);
            Check(client.Installed && File.ReadAllBytes(store.Backup).SequenceEqual(original), "組件安裝與備份");
            using (var module = ModuleDefinition.ReadModule(store.Source))
            {
                var calls = module.Types.SelectMany(t => t.Methods).Where(m => m.HasBody)
                    .Where(m => m.DeclaringType.FullName != "JyGame.JxBattleLive")
                    .SelectMany(m => m.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>())
                    .Where(m => m.DeclaringType.FullName == "JyGame.JxBattleLive").ToList();
                Check(calls.Count == 10 && calls.Count(m => m.Name == "AdjustDamage") == 1 &&
                    calls.All(m => m.Resolve().IsAssembly), "戰場與結算入口");
                Check(module.AssemblyReferences.All(r => !r.Name.StartsWith("JinYongX")), "不得引用編輯器或測試型別");
            }
            Simulate(client, root.FullName, Path.Combine(managed, "JinYongX.Live"));
            client.SetInstalled(false);
            Check(File.ReadAllBytes(store.Source).SequenceEqual(original), "移除後須與原版逐位元組相同");
            store.Enable();
            store.SetCombat(store.State, new HeroCombat(2500, 500000));
            var prior = store.State;
            var baseline = File.ReadAllBytes(store.Source);
            try { client.SetInstalled(true); throw new Exception("誤用舊設定"); }
            catch (InvalidDataException) { }
            Check(!client.Installed, "應可重新檢查版本");
            client.SetInstalled(true);
            Check(store.State == (prior with { Live = true }), "保留主角上限及攻防");
            store.Restore();
            Check(store.State == (prior with { Live = true, Hero900 = false }), "重設主角上限保留即時模組");
            store.Enable();
            client.SetInstalled(false);
            Check(File.ReadAllBytes(store.Source).SequenceEqual(baseline), "移除後須完整保留主角上限及攻防");
            store.SetCombat(store.State, HeroCombat.Default);
            store.Restore();
            Check(File.ReadAllBytes(store.Source).SequenceEqual(original), "多組件還原");
            Console.WriteLine("即時戰鬥　組件、主角設定共存與還原、雙向通訊、陣營切換、援軍、斷線與戰鬥模擬通過");
        }
        finally { root.Delete(true); }
    }

    private static void Simulate(LiveBattleClient client, string root, string folder)
    {
        using var stream = typeof(LiveBattleChecks).Assembly.GetManifestResourceStream("JinYongX.BattleRuntime.dll")!;
        // 只留下測試驅動器。執行發行版內嵌的模組，連同實際安裝所用的 Cecil 型別重繫結一併驗證。
        using var simulation = ModuleDefinition.ReadModule(stream);
        var driver = simulation.GetType("JyGame.JxBattleLive");
        driver.Name = "Simulation";
        var entry = driver.Methods.Single(m => m.Name == "Step");
        var live = LiveBattlePatch.ImportRuntime(simulation);
        foreach (var instruction in entry.Body.Instructions)
        {
            if (instruction.Operand is FieldDefinition f && f.DeclaringType == driver && f.Name != "field")
            {
                var field = live.Fields.Single(v => v.Name == f.Name);
                field.IsAssembly = true;
                instruction.Operand = field;
            }
            if (instruction.Operand is MethodDefinition m && m.DeclaringType == driver)
                instruction.Operand = live.Methods.Single(method => method.Name == m.Name);
        }
        foreach (var method in driver.Methods.Where(m => m != entry).ToArray()) driver.Methods.Remove(method);
        foreach (var field in driver.Fields.Where(f => f.Name != "field").ToArray()) driver.Fields.Remove(field);
        using var copy = new MemoryStream();
        simulation.Write(copy);
        var step = Assembly.Load(copy.ToArray()).GetType("JyGame.Simulation")!.GetMethod("Step")!.CreateDelegate<Func<string, int>>();
        Check(!client.Poll(31, 250, 0).Connected && step(folder) == 0, "首次握手不套用");
        using (var another = new LiveBattleClient(root))
            Check(another.Installed && !another.Poll(0, 100, 0).Connected, "同一安裝只接受一位控制者");
        var initial = client.Poll(31, 250, 0);
        Check(initial.Connected && initial.AppliedFlags == 0 && initial.Units.Length == 3 &&
            initial.Units[1].Current && initial.Units[0].Hp == 50, "敵方行動時正確列名並排除未知陣營");
        Check(step("tick") == 31 && step("hp") == 100 && step("mp") == 60 && step("rage") == 100, "持續保護與致死輸入");
        var updated = client.Poll(32, 100, 0);
        Check(updated.AppliedFlags == 31 && updated.DamagePercent == 250 &&
            updated.Units[0] is { Hp: 100, Mp: 60, Balls: 100, Cooldowns: "南山刀法 0" } &&
            !updated.Units[0].Status.Contains("中毒") && updated.Units[0].Status.Contains("加速") &&
            updated.Units[1] == initial.Units[1] && updated.Units[2] == initial.Units[2], "敵人、倒地角色與增益不變");
        Check(step("damage") == 37 && step("reverse") == 15 && step("friendly") == 15, "倍率只套用正向傷害");
        Check(step("tick") == 32 && step("damage") == 50 && step("hp") == 0, "切換必殺、取消鎖血");
        Check(client.Poll(0, 100, 1).AwaitingPulse, "已送出不等同已生效");
        Check(step("consume") == 0, "一次補滿");
        Check(step("readHp") == 100, "補滿生命");
        step("consume");
        var ack = client.Poll(0, 100, 0);
        Check(ack.ConfirmedPulse == 1 && !ack.AwaitingPulse && ack.Units[0].Hp == 15, "重複收到同一命令不重複補血");
        client.Poll(0, 100, 2);
        step("tick");
        Check(client.Poll(1, 100, 1).Units[0] is { Hp: 15, Cooldowns: "南山刀法 0" }, "一次清除技能冷卻");
        Check(step("reset") == 0 && client.Poll(1, 100, 0).Units[0].Hp == 50, "切場不套用舊命令");
        step("swap");
        var swapped = client.Poll(1, 100, 0);
        Check(swapped.Units[0] is { Team: 2, Hp: 32 } && swapped.Units.Last() is { Team: 1, Hp: 100 }, "換邊及新援軍");
        Check(step("story") == 0, "劇情期間停用");
        step("reset");
        client.Poll(1, 100, 0);
        Check(step("tick") == 1 && step("expire") == 0, "命令過期");
        step("reset");
        client.Poll(1, 100, 0);
        Check(step("tick") == 1 && step("version") == 0, "版本不符");
        var response = Directory.GetFiles(folder, "*.txt").Single(p => Path.GetFileName(p) != "control.txt");
        File.WriteAllText(response, "incomplete");
        Check(!client.Poll(0, 100, 0).Connected, "不完整回報須斷線");
    }
}
