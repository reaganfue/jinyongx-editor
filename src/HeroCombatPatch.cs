using System.Buffers.Binary;
using System.IO;
using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.Instruction;
using static Mono.Cecil.Cil.OpCodes;

namespace JinYongX;

internal static class HeroCombatPatch
{
    private static ReadOnlySpan<byte> Signature => "JinYongX.HeroCombat/v1/"u8;

    internal static double DefenceRate(int units)
    {
        double rate = units / 1_000_000d;
        // 四個面板均直接截去小數。29%、57%、58% 乘回 100 時會少一點。
        return (int)(rate * 100d) < units / 10_000 ? Math.BitIncrement(rate) : rate;
    }

    internal static byte[] Build(byte[] baseline, HeroCombat settings)
    {
        settings.Validate();
        if (settings == HeroCombat.Default) throw new InvalidDataException("請至少指定一項主角戰鬥設定。");
        bool hero900 = SaveStore.Hash(baseline) switch
        {
            HeroLimitPatch.OriginalHash => false,
            HeroLimitPatch.PatchedHash => true,
            _ => throw new InvalidDataException("主角戰鬥設定只支援已核對的原版或主角 900 組件。")
        };
        using var input = new MemoryStream(baseline, writable: false);
        using var module = ModuleDefinition.ReadModule(input);
        AddRules(module, settings);

        byte[] marker = new byte[Signature.Length + 9];
        Signature.CopyTo(marker);
        marker[^9] = hero900 ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteInt32LittleEndian(marker.AsSpan(^8), settings.Attack ?? -1);
        BinaryPrimitives.WriteInt32LittleEndian(marker.AsSpan(^4), settings.DefenceUnits ?? -1);
        module.Resources.Add(new EmbeddedResource("JinYongX.HeroCombat", ManifestResourceAttributes.Private, marker));
        using var output = new MemoryStream();
        module.Write(output, new WriterParameters { Timestamp = 0 });
        return output.ToArray();
    }

    // 未知來源只取固定長度的設定，不載入組件。由 HeroLimitStore 從可信備份重建並逐位元組核對。
    internal static bool TryRead(byte[] bytes, out HeroCombat settings, out bool hero900)
    {
        settings = HeroCombat.Default;
        hero900 = false;
        int offset = bytes.AsSpan().IndexOf(Signature);
        if (offset < 0 || bytes.Length - offset < Signature.Length + 9) return false;
        var data = bytes.AsSpan(offset + Signature.Length, 9);
        int attack = BinaryPrimitives.ReadInt32LittleEndian(data[1..]);
        int defence = BinaryPrimitives.ReadInt32LittleEndian(data[5..]);
        if (data[0] > 1 || attack < -1 || defence is < -1 or >= 1_000_000 || attack == -1 && defence == -1)
            return false;
        settings = new(attack == -1 ? null : attack, defence == -1 ? null : defence);
        hero900 = data[0] == 1;
        return true;
    }

    internal static void AddRules(ModuleDefinition module, HeroCombat settings)
    {
        var types = module.TypeSystem;
        var rules = new TypeDefinition("JinYongX", "HeroCombatRules", TypeAttributes.Abstract | TypeAttributes.Sealed, types.Object);
        module.Types.Add(rules);
        var role = module.GetType("JyGame.Role");
        var key = role.Fields.Single(f => f.Name == "Key");
        var isHero = module.GetType("JinYongX.HeroRules") is { } limits
            ? Method(limits, "IsHero") : HeroLimitPatch.AddIsHero(module, rules);
        var battle = Method(role, "SetRoleBattleValue").Body.Instructions;
        MethodDefinition Add(string name, TypeReference result, params TypeReference[] parameters)
        {
            var method = new MethodDefinition(name, MethodAttributes.Public | MethodAttributes.Static, result);
            foreach (var type in parameters) method.Parameters.Add(new(type));
            rules.Methods.Add(method);
            return method;
        }

        // 靜態方法接收原 stfld 堆疊上的角色和值，保留所有分支目標及其他欄位的計算。
        void ReplaceStore(string field, string name, params Instruction[] adjusted)
        {
            var target = role.Fields.Single(f => f.Name == field);
            var store = battle.Single(i => i.OpCode == Stfld && i.Operand == target);
            var setter = Add(name, types.Void, role, types.Double);
            var original = Create(Ldarg_1);
            var write = Create(Stfld, target);
            Emit(setter, Create(Ldarg_0), Create(Ldarg_0), Create(Ldfld, key), Create(Call, isHero),
                Create(Brfalse, original));
            Emit(setter, adjusted);
            Emit(setter, Create(Br, write), original, write, Create(Ret));
            store.OpCode = Call;
            store.Operand = setter;
        }

        if (settings.Attack is int attack)
        {
            // 保留原 getter 給戰鬥求差，避免使用面板快取或重複加入裝備的固定加成。
            var natural = Method(role, "get_Attack");
            var display = Add("DisplayAttack", types.Double, role);
            var original = Create(Ldarg_0);
            Emit(display, Create(Ldarg_0), Create(Ldfld, key), Create(Call, isHero), Create(Brfalse, original),
                Create(Ldc_R8, (double)attack), Create(Ret), original, Create(Callvirt, natural), Create(Ret));
            foreach (string panel in new[] { "RolePanelUI", "TeamRoleItemUI" })
            foreach (string refresh in new[] { "Refresh", "Refresh2" })
            {
                var instructions = Method(module.GetType(panel), refresh).Body.Instructions;
                var get = instructions.Single(i => i.OpCode == Callvirt && i.Operand == natural);
                get.OpCode = Call;
                get.Operand = display;
            }
            ReplaceStore("attackValue", "SetBattleAttack", Create(Ldarg_1), Create(Ldc_R8, (double)attack),
                Create(Ldarg_0), Create(Callvirt, natural), Create(Sub), Create(OpCodes.Add));
        }
        if (settings.DefenceUnits is int units)
        {
            // 原 get_Defence 仍會更新 Defencep，並以當前 maxhp 計算韌性。
            double rate = DefenceRate(units);
            var body = Method(role, "GetdefenceDescAttack").Body;
            var first = body.Instructions.First();
            var il = body.GetILProcessor();
            foreach (var op in new[] { Create(Ldarg_0), Create(Ldfld, key), Create(Call, isHero), Create(Brfalse, first),
                Create(Ldc_R8, rate), Create(Ret) })
                il.InsertBefore(first, op);

            // 戰鬥另加基礎減傷，因此此處只寫差額，保留戰鬥中對基礎防禦的修正。
            var defence = role.Fields.Single(f => f.Name == "DefanceValue");
            var reduction = Method(module.GetType("JyGame.AttackLogic"), "defenceDescAttack");
            ReplaceStore("EquipmentDefencePercent", "SetBattleDefence", Create(Ldc_R8, rate), Create(Ldarg_0),
                Create(Ldfld, defence), Create(Call, reduction), Create(Sub));
        }
    }

    private static MethodDefinition Method(TypeDefinition type, string name) => type.Methods.Single(m => m.Name == name);

    private static void Emit(MethodDefinition method, params Instruction[] instructions)
    {
        foreach (var op in instructions) method.Body.Instructions.Add(op);
    }
}
