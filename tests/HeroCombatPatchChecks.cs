using System.IO;
using System.Runtime.CompilerServices;
using Mono.Cecil;
using Mono.Cecil.Cil;
using static JinYongX.Rules;
using static Mono.Cecil.Cil.Instruction;
using static Mono.Cecil.Cil.OpCodes;

namespace JinYongX;

internal static class HeroCombatPatchChecks
{
    internal static void Run(byte[] original)
    {
        var both = new HeroCombat(1234, 290_000);
        foreach (byte[] baseline in new[] { original, HeroLimitPatch.Build(original) })
        {
            bool hero900 = SaveStore.Hash(baseline) == HeroLimitPatch.PatchedHash;
            Check(!HeroCombatPatch.TryRead(baseline, out _, out _), "不應把純基底辨認為主角戰鬥設定。");
            byte[] patched = HeroCombatPatch.Build(baseline, both);
            Check(HeroCombatPatch.TryRead(patched, out var settings, out bool flag) && settings == both && flag == hero900,
                "主角戰鬥設定或基底標記未正確讀回。");
            Check(HeroCombatPatch.Build(baseline, settings).AsSpan().SequenceEqual(patched), "相同設定重建組件不一致。");
            CheckModule(baseline, patched);
            RunFixture(both, hero900);
        }
        RunFixture(new(0, null), false);
        RunFixture(new(null, 0), true);
        RunFixture(new(int.MaxValue, 999_999), true);
        for (int percent = 0; percent < 100; percent++)
            Check((int)(HeroCombatPatch.DefenceRate(percent * 10_000) * 100) == percent, $"防禦 {percent}% 取整不符。");
        Console.WriteLine("主角戰鬥設定兩種基底、四個面板入口與隔離戰鬥規則通過");
    }

    private static void CheckModule(byte[] baseline, byte[] patched)
    {
        using var source = ModuleDefinition.ReadModule(new MemoryStream(baseline));
        using var game = ModuleDefinition.ReadModule(new MemoryStream(patched));
        Check(source.RuntimeVersion == game.RuntimeVersion && source.Mvid == game.Mvid &&
            source.AssemblyReferences.Select(r => r.FullName).SequenceEqual(game.AssemblyReferences.Select(r => r.FullName)),
            "不可更換遊戲的執行環境、組件識別碼或依賴。");
        static MethodDefinition Method(ModuleDefinition module, string type, string name) =>
            module.GetType(type).Methods.Single(m => m.Name == name);
        static bool Calls(Instruction i, string name) => i.OpCode == Call &&
            i.Operand is MethodReference { DeclaringType.FullName: "JinYongX.HeroCombatRules" } m && m.Name == name;
        foreach (string panel in new[] { "RolePanelUI", "TeamRoleItemUI" })
        foreach (string refresh in new[] { "Refresh", "Refresh2" })
            Check(Method(game, panel, refresh).Body.Instructions.Count(i => Calls(i, "DisplayAttack")) == 1,
                $"{panel}.{refresh} 未使用主角攻擊設定。");
        var battle = Method(game, "JyGame.Role", "SetRoleBattleValue").Body.Instructions;
        foreach (string setter in new[] { "SetBattleAttack", "SetBattleDefence" })
            Check(battle.Count(i => Calls(i, setter)) == 1, $"戰鬥初始化缺少 {setter}。");
        foreach (string method in new[] { "get_Attack", "get_Defence" })
            Check(Method(source, "JyGame.Role", method).Body.Instructions.Select(i => i.ToString())
                .SequenceEqual(Method(game, "JyGame.Role", method).Body.Instructions.Select(i => i.ToString())),
                $"應保留原有的 {method} 計算。");
        byte[] marker = game.Resources.OfType<EmbeddedResource>().Single(r => r.Name == "JinYongX.HeroCombat").GetResourceData();
        Check(!HeroCombatPatch.TryRead(marker[..^1], out _, out _), "設定標記截斷後仍可讀取。");
        marker[^1] = 1;
        Check(!HeroCombatPatch.TryRead(marker, out _, out _), "不應接受超出範圍的防禦標記。");
    }

    // 只載入合成類型和修改器產生的 IL。遊戲組件僅供上方檔案結構核對。
    private static void RunFixture(HeroCombat settings, bool hero900)
    {
        using var module = ModuleDefinition.CreateModule("HeroCombatFixture", ModuleKind.Dll);
        var types = module.TypeSystem;
        TypeDefinition AddType(string ns, string name)
        {
            var type = new TypeDefinition(ns, name, TypeAttributes.Public, types.Object);
            module.Types.Add(type);
            return type;
        }
        static FieldDefinition Field(TypeDefinition type, string name, TypeReference value)
        {
            var field = new FieldDefinition(name, FieldAttributes.Public, value);
            type.Fields.Add(field);
            return field;
        }
        static MethodDefinition Add(TypeDefinition type, string name, TypeReference result, params Instruction[] code)
        {
            var method = new MethodDefinition(name, MethodAttributes.Public, result);
            type.Methods.Add(method);
            foreach (var op in code) method.Body.Instructions.Add(op);
            method.Body.Instructions.Add(Create(Ret));
            return method;
        }

        var mod = AddType("", "ModInfo");
        Field(mod, "key", types.String);
        Field(mod, "version", types.String);
        var global = AddType("JyGame", "GlobalData");
        var active = Field(global, "Active", mod);
        active.IsStatic = true;
        var current = Add(global, "get_CurrentMod", mod, Create(Ldsfld, active));
        current.IsStatic = true;
        current.HasThis = false;
        if (hero900) HeroLimitPatch.AddIsHero(module, AddType("JinYongX", "HeroRules"));

        var role = AddType("JyGame", "Role");
        Field(role, "Key", types.String);
        var natural = Field(role, "Natural", types.Double);
        var reads = Field(role, "Reads", types.Int32);
        var hp = Field(role, "maxhp", types.Int32);
        var rate = Field(role, "Defencep", types.Double);
        var attack = Field(role, "attackValue", types.Double);
        var defence = Field(role, "DefanceValue", types.Double);
        var equipment = Field(role, "EquipmentDefencePercent", types.Double);
        var getAttack = Add(role, "get_Attack", types.Double, Create(Ldarg_0), Create(Dup), Create(Ldfld, reads),
            Create(Ldc_I4_1), Create(OpCodes.Add), Create(Stfld, reads), Create(Ldarg_0), Create(Ldfld, natural));
        var getRate = Add(role, "GetdefenceDescAttack", types.Double, Create(Ldc_R8, 0.375));
        Add(role, "get_Defence", types.Double, Create(Ldarg_0), Create(Ldarg_0), Create(Call, getRate), Create(Stfld, rate),
            Create(Ldarg_0), Create(Ldfld, hp), Create(Conv_R8), Create(Ldc_R8, 1d), Create(Ldarg_0), Create(Ldfld, rate),
            Create(Sub), Create(Div), Create(Ldc_R8, 30d), Create(Div));
        Add(role, "SetRoleBattleValue", types.Void,
            Create(Ldarg_0), Create(Ldc_R8, 0.5), Create(Stfld, defence),
            Create(Ldarg_0), Create(Ldc_R8, 0.125), Create(Stfld, equipment),
            Create(Ldarg_0), Create(Ldc_R8, 17.25), Create(Stfld, attack));
        var reduce = Add(AddType("JyGame", "AttackLogic"), "defenceDescAttack", types.Double,
            Create(Ldarg_0), Create(Ldc_R8, 2d), Create(Div));
        reduce.IsStatic = true;
        reduce.HasThis = false;
        reduce.Parameters.Add(new(types.Double));
        string[] panels = ["RolePanelUI", "TeamRoleItemUI"];
        foreach (string panel in panels)
        {
            var view = AddType("", panel);
            foreach (string refresh in new[] { "Refresh", "Refresh2" })
                Add(view, refresh, types.Double, Create(Ldarg_1), Create(Callvirt, getAttack)).Parameters.Add(new(role));
        }
        HeroCombatPatch.AddRules(module, settings);
        using var output = new MemoryStream();
        module.Write(output);
        var fixture = System.Reflection.Assembly.Load(output.ToArray());
        Type Resolve(string name) => fixture.GetType(name, true)!;
        object Blank(string name) => RuntimeHelpers.GetUninitializedObject(Resolve(name));
        var actor = Blank(role.FullName);
        var info = Blank(mod.FullName);
        void Set(string name, object value) => actor.GetType().GetField(name)!.SetValue(actor, value);
        T Read<T>(string name) => (T)actor.GetType().GetField(name)!.GetValue(actor)!;
        object? CallRole(string name) => actor.GetType().GetMethod(name)!.Invoke(actor, null);
        foreach (var (key, id, version, hero) in new[] {
            ("主角", "", "", false), ("主角", "SSWS", "20", false), ("主角", "Other", "19", false),
            ("主角", "SSWS", "19", true), ("田青文", "SSWS", "19", false) })
        {
            info.GetType().GetField("key")!.SetValue(info, id);
            info.GetType().GetField("version")!.SetValue(info, version);
            Resolve(global.FullName).GetField("Active")!.SetValue(null, id.Length == 0 ? null : info);
            Set("Key", key);
            foreach (var (normal, life) in new[] { (137.25, 3000), (184.75, 6000) })
            {
                Set("Natural", normal);
                Set("Reads", 0);
                Set("maxhp", life);
                bool adjust = hero && settings.Attack.HasValue;
                double expected = adjust ? settings.Attack!.Value : normal;
                double reduction = hero && settings.DefenceUnits is int units ? units / 1_000_000d : 0.375;
                CallRole("SetRoleBattleValue");
                Check(Read<int>("Reads") == (adjust ? 1 : 0) && Read<double>("attackValue") == 17.25 + (expected - normal),
                    $"{key} 戰鬥攻擊差額或原攻擊讀取次數錯誤。");
                Check(Read<double>("DefanceValue") == 0.5 &&
                    Math.Abs(Read<double>("EquipmentDefencePercent") + 0.25 - reduction) < 1e-12,
                    $"{key} 戰鬥減傷計算錯誤。");
                foreach (string panel in panels)
                foreach (string refresh in new[] { "Refresh", "Refresh2" })
                    Check((double)Resolve(panel).GetMethod(refresh)!.Invoke(Blank(panel), [actor])! == expected,
                        $"{panel}.{refresh} 的 {key} 攻擊顯示錯誤。");
                double toughness = (double)CallRole("get_Defence")!;
                Check(Read<int>("maxhp") == life && Math.Abs(Read<double>("Defencep") - reduction) < 1e-12 &&
                    (int)toughness == (int)(life / (1d - reduction) / 30d), $"{key} 生命、減傷或韌性計算錯誤。");
            }
        }
    }
}
