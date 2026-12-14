using System.IO;
using Mono.Cecil;
using static Mono.Cecil.Cil.Instruction;
using static Mono.Cecil.Cil.OpCodes;

namespace JinYongX;

internal static class LiveDamagePatch
{
    internal static void Apply(ModuleDefinition module, TypeDefinition live)
    {
        var attack = module.GetType("JyGame.AttackLogic").Methods.Single(m => m.Name == "Attack");
        var result = module.GetType("JyGame.AttackResult");
        var sprite = module.GetType("JyGame.BattleSprite");
        var critical = result.Fields.Single(f => f.Name == "Critical");
        var adjust = live.Methods.Single(m => m.Name == "AdjustDamage");

        // V19 主攻正傷害先分一般與暴擊顯示，再共用扣血。連擊另讀 Critical 設定顏色，
        // 其數值已由主攻 Hp 衍生，不能再乘一次。保留 switch 指向的原 ldloc.0。
        var branch = attack.Body.Instructions.SingleOrDefault(i => i.OpCode == Ldfld &&
            i.Operand == critical && i.Previous.OpCode == Ldloc_0 &&
            i.Next.OpCode == Brtrue_S && i.Next.Next.OpCode == Ldc_I4);
        if (branch is null || !attack.IsStatic || attack.Body.Variables[0].VariableType != result ||
            attack.Parameters[1].ParameterType != sprite || attack.Parameters[2].ParameterType != sprite)
            throw new InvalidDataException("無法核對 V19 的攻擊者、目標或傷害結算位置。");

        var il = attack.Body.GetILProcessor();
        il.InsertBefore(branch, Create(Dup));
        il.InsertBefore(branch, Create(Ldarg_1));
        il.InsertBefore(branch, Create(Ldarg_2));
        il.InsertBefore(branch, Create(Call, adjust));
    }
}
