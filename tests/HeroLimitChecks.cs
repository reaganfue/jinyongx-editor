using System.IO;
using System.Runtime.CompilerServices;
using Mono.Cecil;
using Mono.Cecil.Cil;
using static JinYongX.Rules;

namespace JinYongX;

internal static class HeroLimitChecks
{
    public static void Run(string module)
    {
        var draft = new SaveDraft(File.ReadAllBytes(Path.Combine(module, "saves", "save0")));
        var companion = Role(draft.Root, 1).ToString();
        foreach (string field in new[] { "wuxing", "shenfa", "bili", "gengu", "fuyuan", "dingli", "quanzhang", "jianfa", "daofa", "qimen" })
        {
            foreach (int value in new[] { 899, 900 }) draft.Apply(Attribute(draft.Root, 0, field, value));
            try
            {
                Attribute(draft.Root, 0, field, 901);
                throw new InvalidDataException("主角超額值未阻擋 " + field);
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("900")) { }
            draft = new SaveDraft(draft.Encode());
            Check(Role(draft.Root, 0).Attr(field) == "900", "重新讀取草稿時數值回退 " + field);
        }
        Check(Role(draft.Root, 1).ToString() == companion, "隊友受到主角調整影響");
        draft.Apply(Attribute(draft.Root, 1, "bili", 901));
        draft.Apply(Attribute(draft.Root, 0, "maxhp", 10001));
        Check(Role(draft.Root, 1).Attr("bili") == "901" && Role(draft.Root, 0).Attr("maxhp") == "10001", "不應限制隊友的檔案值或生命");
        RunIsolatedRules();
        Console.WriteLine("主角十項草稿 899、900、901 與隔離規則執行通過");
    }

    public static void CheckPatched(byte[] original, byte[] patched)
    {
        using var source = ModuleDefinition.ReadModule(new MemoryStream(original));
        using var game = ModuleDefinition.ReadModule(new MemoryStream(patched));
        Check(source.RuntimeVersion == game.RuntimeVersion &&
            source.AssemblyReferences.Select(r => r.FullName).SequenceEqual(game.AssemblyReferences.Select(r => r.FullName)),
            "不可引入修改器或新執行環境的依賴");
        static bool IsRule(Instruction i) => i.OpCode == OpCodes.Call && i.Operand is MethodReference
            { DeclaringType.FullName: "JinYongX.HeroRules" };
        int sites = 0;
        foreach (var type in game.GetTypes().Where(t => t.FullName != "JinYongX.HeroRules"))
        foreach (var method in type.Methods.Where(m => m.HasBody))
        {
            var instructions = method.Body.Instructions;
            var calls = instructions.Where(IsRule).ToArray();
            if (calls.Length == 0) continue;
            int expected = (type.FullName, method.Name) switch
            {
                ("JyGame.GameSaveRole", "GenerateRole" or "Create") => 1,
                ("JyGame.Role", "AddExp" or "AddExp_Battle" or "GetAttributeString") => 1,
                ("JyGame.RuntimeData", "addAttrib") => 1,
                ("RolePanelUI", "QuickAddPoint") => 2,
                ("LeftPointPanelUI" or "RolePanelUI", "AddBili" or "AddWuxing" or "AddShenfa" or "AddFuyuan" or "AddGengu" or "AddDingli") => 1,
                ("MapUI", "ExecuteAction" or "OnUseItem_Upgrade") => 20,
                _ => 0
            };
            Check(calls.Length == expected, "不應更動 " + method.FullName);
            sites += calls.Length;
            foreach (var call in calls)
            {
                string selector = ((MethodReference)call.Operand).Name;
                Check(selector == (method.Name switch { "GenerateRole" => "Limit", "GetAttributeString" => "Describe", _ => "ForRole" }),
                    "角色判斷入口不符 " + method.Name);
                if (method.Name == "AddExp_Battle")
                    Check(call.Next.OpCode == OpCodes.Starg && call.Next.Operand == method.Parameters[1], "戰鬥升級需回寫個別參數");
                else if (method.Name == "addAttrib")
                    Check(call.Next.OpCode == OpCodes.Stloc && instructions.Count(i => i.OpCode == OpCodes.Ldloc &&
                        i.Operand == call.Next.Operand) == 20, "全隊加成未依角色各自取值");
                else if (method.Name != "GetAttributeString")
                    Check((call.Previous.OpCode == OpCodes.Ldfld ? call.Previous.Previous.Previous : call.Previous.Previous)
                        .Operand is MethodReference { Name: "get_MAX_ATTRIBUTE" }, "原版上限讀取順序不符 " + method.Name);
            }
        }
        Check(sites == 60, $"上限及顯示呼叫數不符 {sites}");
        Console.WriteLine("主角組件 60 處呼叫核對通過，SHA-256 " + SaveStore.Hash(patched));
    }

    // Only the editor's emitted rules and these mock types run. No game code is loaded.
    private static void RunIsolatedRules()
    {
        using var module = ModuleDefinition.CreateModule("HeroRuleFixture", ModuleKind.Dll);
        var types = module.TypeSystem;
        TypeDefinition AddType(string ns, string name)
        {
            var type = new TypeDefinition(ns, name, TypeAttributes.Public, types.Object);
            module.Types.Add(type);
            return type;
        }
        var mod = AddType("", "ModInfo");
        mod.Fields.Add(new("key", FieldAttributes.Public, types.String));
        mod.Fields.Add(new("version", FieldAttributes.Public, types.String));
        var global = AddType("JyGame", "GlobalData");
        var active = new FieldDefinition("Active", FieldAttributes.Static | FieldAttributes.Public, mod);
        global.Fields.Add(active);
        var current = new MethodDefinition("get_CurrentMod", MethodAttributes.Static | MethodAttributes.Public, mod);
        global.Methods.Add(current);
        current.Body.Instructions.Add(Instruction.Create(OpCodes.Ldsfld, active));
        current.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
        var final = AddType("JyGame", "AttributeFinalHelper");
        var get = new MethodDefinition("get_Item", MethodAttributes.Public, types.Int32);
        final.Methods.Add(get);
        get.Parameters.Add(new(types.String));
        get.Body.Instructions.Add(Instruction.Create(OpCodes.Ldc_I4, 945));
        get.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
        var role = AddType("JyGame", "Role");
        role.Fields.Add(new("Key", FieldAttributes.Public, types.String));
        role.Fields.Add(new("AttributesFinal", FieldAttributes.Public, final));
        var rules = HeroLimitPatch.AddRules(module);
        using var stream = new MemoryStream();
        module.Write(stream);
        var fixture = System.Reflection.Assembly.Load(stream.ToArray());
        Type Resolve(TypeDefinition t) => fixture.GetType(t.FullName, true)!;
        object Blank(TypeDefinition t) => RuntimeHelpers.GetUninitializedObject(Resolve(t));
        object Call(string method, params object?[] args) => Resolve(rules).GetMethod(method)!.Invoke(null, args)!;
        var hero = Blank(role);
        var other = Blank(role);
        Resolve(role).GetField("Key")!.SetValue(hero, "主角");
        Resolve(role).GetField("Key")!.SetValue(other, "田青文");
        var info = Blank(mod);
        int Cap(object? who) => (int)Call("ForRole", 233, who);
        Check(Cap(hero) == 233 && Cap(null) == 233, "空模組或空角色應沿用原值");
        Resolve(global).GetField("Active")!.SetValue(null, info);
        foreach (var (id, version, cap) in new[] { ("SSWS", "19", 900), ("SSWS", "20", 233), ("Other", "19", 233) })
        {
            Resolve(mod).GetField("key")!.SetValue(info, id);
            Resolve(mod).GetField("version")!.SetValue(info, version);
            Check(Cap(hero) == cap && Cap(other) == 233 && (int)Call("Limit", 233, "主角") == cap &&
                (int)Call("Limit", 233, "小虾米") == 233, "角色鍵或模組判定失敗");
            Resolve(role).GetField("AttributesFinal")!.SetValue(hero, Blank(final));
            Check((string)Call("Describe", "900+45", hero, "悟性") == (cap == 900 ? "900+45=945" : "900+45"),
                "角色面板最終值不符");
        }
    }
}
