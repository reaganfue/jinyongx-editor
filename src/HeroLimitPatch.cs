using System.IO;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
using static Mono.Cecil.Cil.Instruction;
using static Mono.Cecil.Cil.OpCodes;

namespace JinYongX;

internal static class HeroLimitPatch
{
    public const string OriginalHash = "9CEF7A806CE9A24D4B912D5A7258050CDE046027A74652B5B13139FEA690C763";
    public const string PatchedHash = "573AC2117E04D5B98E9246F806DD7F8C4595E5C82ABCFD6C6E912ADD2AACF732";
    public const int Maximum = 900;

    public static byte[] Build(byte[] original)
    {
        if (SaveStore.Hash(original) != OriginalHash)
            throw new InvalidDataException("僅支援已核對的原版遊戲組件。");
        using var input = new MemoryStream(original, writable: false);
        using var assembly = AssemblyDefinition.ReadAssembly(input);
        var module = assembly.MainModule;
        var rules = AddRules(module);
        var limit = Method(rules, "Limit");
        var forRole = Method(rules, "ForRole");
        var save = module.GetType("JyGame.GameSaveRole");
        var role = module.GetType("JyGame.Role");

        // Keep the original getter and Min(3000, ...) in place. Only replace its
        // per-character input. BattleField also uses the global value for combat.
        AtCaps(Method(save, "GenerateRole"), 1, _ =>
            [Create(Ldarg_0), Create(Ldfld, Field(save, "key")), Create(Call, limit)]);
        var create = save.Methods.Single(m => m.Name == "Create" && m.Parameters[0].ParameterType == role);
        AtCaps(create, 1, _ => [Create(Ldarg_0), Create(Call, forRole)]);
        AtCaps(Method(role, "AddExp"), 1, _ => [Create(Ldarg_0), Create(Call, forRole)]);

        var battle = Method(role, "AddExp_Battle");
        var processor = battle.Body.GetILProcessor();
        var first = battle.Body.Instructions.First();
        foreach (var op in new[] { Create(Ldarg_2), Create(Ldarg_0), Create(Call, forRole), Create(Starg, battle.Parameters[1]) })
            processor.InsertBefore(first, op);

        foreach (string name in new[] { "RolePanelUI", "LeftPointPanelUI" })
        {
            var panel = module.GetType(name);
            Instruction[] Selected(Instruction _) => [Create(Ldarg_0), Create(Ldfld, Field(panel, "_role")), Create(Call, forRole)];
            foreach (string attr in new[] { "Bili", "Wuxing", "Shenfa", "Fuyuan", "Gengu", "Dingli" })
                AtCaps(Method(panel, "Add" + attr), 1, Selected);
            if (name == "RolePanelUI") AtCaps(Method(panel, "QuickAddPoint"), 2, Selected);
        }

        var map = module.GetType("MapUI");
        AtCaps(Method(map, "OnUseItem_Upgrade"), 20, _ => [Create(Ldarg_2), Create(Call, forRole)]);
        AtCaps(Method(map, "ExecuteAction"), 20, cap =>
        {
            var load = cap.Previous.OpCode == Ldfld ? cap.Previous.Previous : cap.Previous;
            if (load.OpCode != Ldloc_S || load.Operand is not VariableDefinition target || target.VariableType != role)
                throw new InvalidDataException("劇情屬性的目標角色無法核對。");
            return [Create(Ldloc, target), Create(Call, forRole)];
        });

        // addAttrib computes its cap once for the whole party. Derive a fresh
        // cap inside the loop so the next companion never inherits the hero's.
        var party = Method(module.GetType("JyGame.RuntimeData"), "addAttrib").Body;
        var member = party.Variables[4];
        var assigned = party.Instructions.Single(i => i.OpCode == Stloc_S && i.Operand == member);
        var uses = party.Instructions.Where(i => i.OpCode == Ldloc_1).ToArray();
        if (member.VariableType != role || uses.Length != 20)
            throw new InvalidDataException("無法確認隊伍屬性的個別上限。");
        var personal = new VariableDefinition(module.TypeSystem.Int32);
        party.Variables.Add(personal);
        foreach (var use in uses)
        {
            use.OpCode = Ldloc;
            use.Operand = personal;
        }
        After(party, assigned, Create(Ldloc_1), Create(Ldloc, member), Create(Call, forRole), Create(Stloc, personal));
        party.SimplifyMacros();

        var display = Method(role, "GetAttributeString").Body;
        var format = display.Instructions.Single(i => i.Offset == 178 && i.OpCode == Call && i.Next.OpCode == Ret);
        After(display, format, Create(Ldarg_0), Create(Ldarg_1), Create(Call, Method(rules, "Describe")));
        display.SimplifyMacros();

        using var output = new MemoryStream();
        assembly.Write(output, new WriterParameters { Timestamp = 0 });
        var bytes = output.ToArray();
        if (SaveStore.Hash(bytes) != PatchedHash)
            throw new InvalidDataException("產生的組件與已驗證的主角 900 版本不同，未替換遊戲組件。");
        return bytes;
    }

    private static void AtCaps(MethodDefinition method, int count, Func<Instruction, Instruction[]> select)
    {
        var caps = method.Body.Instructions.Where(i => i.OpCode == Call && i.Operand is MethodReference
            { Name: "get_MAX_ATTRIBUTE", DeclaringType.FullName: "JyGame.CommonSettings" }).ToArray();
        if (caps.Length != count) throw new InvalidDataException($"無法核對 {method.Name} 的屬性上限。");
        foreach (var cap in caps) After(method.Body, cap, select(cap));
        // Added calls can move a short branch beyond the signed byte range.
        method.Body.SimplifyMacros();
    }

    private static void After(MethodBody body, Instruction cursor, params Instruction[] additions)
    {
        var il = body.GetILProcessor();
        foreach (var next in additions)
        {
            il.InsertAfter(cursor, next);
            cursor = next;
        }
    }

    private static MethodDefinition Method(TypeDefinition type, string name) => type.Methods.Single(m => m.Name == name);
    private static FieldDefinition Field(TypeDefinition type, string name) => type.Fields.Single(f => f.Name == name);

    // Use the game's own mscorlib references. The old Mono runtime cannot
    // resolve references to the editor's .NET 8 runtime or to Mono.Cecil.
    internal static TypeDefinition AddRules(ModuleDefinition module)
    {
        var types = module.TypeSystem;
        var rules = new TypeDefinition("JinYongX", "HeroRules", TypeAttributes.Abstract | TypeAttributes.Sealed, types.Object);
        module.Types.Add(rules);
        MethodDefinition Add(string name, TypeReference result, params TypeReference[] parameters)
        {
            var method = new MethodDefinition(name, MethodAttributes.Public | MethodAttributes.Static, result);
            foreach (var parameter in parameters) method.Parameters.Add(new ParameterDefinition(parameter));
            rules.Methods.Add(method);
            return method;
        }
        var role = module.GetType("JyGame.Role");
        var key = Field(role, "Key");
        var final = Field(role, "AttributesFinal");
        var item = Method(module.GetType("JyGame.AttributeFinalHelper"), "get_Item");
        var format = new MethodReference("Format", types.String, types.String);
        format.Parameters.Add(new(types.String));
        format.Parameters.Add(new(types.Object));
        format.Parameters.Add(new(types.Object));

        var hero = AddIsHero(module, rules);
        var limit = Add("Limit", types.Int32, types.Int32, types.String);
        var original = Create(Ldarg_0);
        Emit(limit, Create(Ldarg_1), Create(Call, hero), Create(Brfalse, original), Create(Ldc_I4, Maximum), Create(Ret),
            original, Create(Ret));
        var forRole = Add("ForRole", types.Int32, types.Int32, role);
        original = Create(Ldarg_0);
        Emit(forRole, Create(Ldarg_1), Create(Brfalse, original), Create(Ldarg_0), Create(Ldarg_1), Create(Ldfld, key),
            Create(Call, limit), Create(Ret), original, Create(Ret));

        var describe = Add("Describe", types.String, types.String, role, types.String);
        original = Create(Ldarg_0);
        Emit(describe, Create(Ldarg_1), Create(Ldfld, key), Create(Call, hero), Create(Brfalse, original),
            Create(Ldarg_1), Create(Ldfld, final), Create(Brfalse, original),
            Create(Ldstr, "{0}={1}"), Create(Ldarg_0), Create(Ldarg_1), Create(Ldfld, final), Create(Ldarg_2),
            Create(Callvirt, item), Create(Box, types.Int32), Create(Call, format), Create(Ret), original, Create(Ret));
        return rules;
    }

    internal static MethodDefinition AddIsHero(ModuleDefinition module, TypeDefinition rules)
    {
        var types = module.TypeSystem;
        var mod = module.GetType("ModInfo");
        var current = Method(module.GetType("JyGame.GlobalData"), "get_CurrentMod");
        var equal = new MethodReference("op_Equality", types.Boolean, types.String);
        equal.Parameters.Add(new(types.String));
        equal.Parameters.Add(new(types.String));
        var hero = new MethodDefinition("IsHero", MethodAttributes.Public | MethodAttributes.Static, types.Boolean);
        hero.Parameters.Add(new(types.String));
        rules.Methods.Add(hero);
        hero.Body.Variables.Add(new(mod));
        hero.Body.InitLocals = true;
        var no = Create(Ldc_I4_0);
        Emit(hero, Create(Ldarg_0), Create(Ldstr, "主角"), Create(Call, equal), Create(Brfalse, no),
            Create(Call, current), Create(Stloc_0), Create(Ldloc_0), Create(Brfalse, no),
            Create(Ldloc_0), Create(Ldfld, Field(mod, "key")), Create(Ldstr, "SSWS"), Create(Call, equal), Create(Brfalse, no),
            Create(Ldloc_0), Create(Ldfld, Field(mod, "version")), Create(Ldstr, "19"), Create(Call, equal), Create(Ret),
            no, Create(Ret));
        return hero;
    }

    private static void Emit(MethodDefinition method, params Instruction[] instructions)
    {
        foreach (var instruction in instructions) method.Body.Instructions.Add(instruction);
    }
}
