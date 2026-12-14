using System.IO;
using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.Instruction;
using static Mono.Cecil.Cil.OpCodes;

namespace JinYongX;

internal static class LiveBattlePatch
{
    private static ReadOnlySpan<byte> Marker => "JinYongX/LiveBattle/1/"u8;

    internal static bool TryRead(byte[] current, out bool hero900)
    {
        int index = current.AsSpan().IndexOf(Marker);
        hero900 = false;
        if (index < 0 || index + Marker.Length >= current.Length) return false;
        byte value = current[index + Marker.Length];
        hero900 = value == 1;
        return value <= 1;
    }

    internal static Stream Runtime() => typeof(LiveBattlePatch).Assembly
        .GetManifestResourceStream("JinYongX.BattleRuntime.dll") ?? throw new InvalidDataException("找不到內建即時戰鬥模組。");

    internal static TypeDefinition ImportRuntime(ModuleDefinition module)
    {
        using var runtime = Runtime();
        using var source = ModuleDefinition.ReadModule(runtime);
        return new LiveImporter(module, source.GetType("JyGame.JxBattleLive")).Copy();
    }

    internal static byte[] Build(byte[] baseline, bool hero900)
    {
        using var input = new MemoryStream(baseline, false);
        using var module = ModuleDefinition.ReadModule(input);
        int references = module.AssemblyReferences.Count;
        var live = ImportRuntime(module);
        MethodDefinition Helper(string name) => live.Methods.Single(m => m.Name == name);
        static void Prefix(MethodDefinition method, params Instruction[] code)
        {
            var processor = method.Body.GetILProcessor();
            var first = method.Body.Instructions[0];
            foreach (var instruction in code) processor.InsertBefore(first, instruction);
        }

        var field = module.GetType("JyGame.BattleField");
        var sprite = module.GetType("JyGame.BattleSprite");
        Prefix(field.Methods.Single(m => m.Name == "Init"), Create(Call, Helper("Reset")));
        Prefix(field.Methods.Single(m => m.Name == "Update"), Create(Ldarg_0), Create(Call, Helper("Tick")));
        foreach (string name in new[] { "Hp", "Mp", "Balls" })
        {
            var setter = sprite.Methods.Single(m => m.Name == "set_" + name &&
                m.Parameters.Count == 1 && m.Parameters[0].ParameterType.MetadataType == MetadataType.Int32);
            Prefix(setter, Create(Ldarg_0), Create(Ldarg_1), Create(Call, Helper("Protect" + name)),
                Create(Starg, setter.Parameters[0]));
        }
        foreach (string name in new[] { "AddBuffOnly", "AddBuff2", "AddBuffOnly2", "Addbuff3" })
        {
            var method = sprite.Methods.Single(m => m.Name == name);
            var guard = Helper(method.Parameters[0].ParameterType.MetadataType == MetadataType.String
                ? "RejectNamedBuff" : "RejectBuff");
            var code = new List<Instruction> { Create(Ldarg_0), Create(Ldarg_1), Create(Call, guard),
                Create(Brfalse, method.Body.Instructions[0]) };
            if (method.ReturnType.MetadataType == MetadataType.Boolean) code.Add(Create(Ldc_I4_0));
            else if (method.ReturnType.MetadataType != MetadataType.Void) throw new InvalidDataException("附加狀態入口不符。");
            code.Add(Create(Ret));
            Prefix(method, code.ToArray());
        }
        LiveDamagePatch.Apply(module, live);
        module.Resources.Add(new EmbeddedResource("JinYongX.LiveBattle", ManifestResourceAttributes.Private,
            [.. Marker, (byte)(hero900 ? 1 : 0)]));
        using var output = new MemoryStream();
        module.Write(output, new WriterParameters { Timestamp = 0 });
        output.Position = 0;
        using var verify = ModuleDefinition.ReadModule(output);
        if (verify.AssemblyReferences.Count != references || verify.GetType(live.FullName) == null)
            throw new InvalidDataException("即時模組含無法載入的相依組件。");
        return output.ToArray();
    }

    // 僅將內建的靜態類別合入舊 Mono 組件。型別樁和編輯器依賴均不帶入遊戲。
    private sealed class LiveImporter(ModuleDefinition game, TypeDefinition source)
    {
        private readonly TypeDefinition target = new(source.Namespace, source.Name, source.Attributes, game.TypeSystem.Object);
        private readonly Dictionary<FieldDefinition, FieldDefinition> fields = [];
        private readonly Dictionary<MethodDefinition, MethodDefinition> methods = [];

        private TypeReference Map(TypeReference type)
        {
            if (type is GenericParameter) return type;
            if (type is ArrayType a && a.IsVector) return new ArrayType(Map(a.ElementType));
            if (type is ByReferenceType b) return new ByReferenceType(Map(b.ElementType));
            if (type is GenericInstanceType g)
            {
                var result = new GenericInstanceType(Map(g.ElementType));
                foreach (var arg in g.GenericArguments) result.GenericArguments.Add(Map(arg));
                return result;
            }
            if (type == source) return target;
            if (type is TypeDefinition)
                return game.GetType(type.FullName) ?? throw new InvalidDataException("遊戲缺少型別 " + type.FullName);
            if (type.Scope.Name != "mscorlib") throw new InvalidDataException("非預期的即時模組相依 " + type.FullName);
            type.Scope = game.TypeSystem.CoreLibrary;
            return game.ImportReference(type);
        }

        private MethodReference Method(MethodReference original)
        {
            if (original is MethodDefinition fn)
            {
                if (methods.TryGetValue(fn, out var local)) return local;
                var owner = game.GetType(fn.DeclaringType.FullName);
                var found = owner.Methods.SingleOrDefault(m => m.FullName == fn.FullName && m.IsStatic == fn.IsStatic);
                if (found == null || !(found.IsPublic || found.IsAssembly))
                    throw new InvalidDataException("無法核對遊戲函式 " + fn.FullName);
                return found;
            }
            if (original.HasGenericParameters || original is GenericInstanceMethod)
                throw new InvalidDataException("不支援即時模組泛型函式 " + original.FullName);
            var call = new MethodReference(original.Name, Map(original.ReturnType), Map(original.DeclaringType))
            {
                HasThis = original.HasThis, ExplicitThis = original.ExplicitThis, CallingConvention = original.CallingConvention
            };
            foreach (var arg in original.Parameters) call.Parameters.Add(new ParameterDefinition(Map(arg.ParameterType)));
            return call;
        }

        private FieldReference Field(FieldReference field)
        {
            if (field is not FieldDefinition f)
                return new FieldReference(field.Name, Map(field.FieldType), Map(field.DeclaringType));
            if (fields.TryGetValue(f, out var local)) return local;
            var found = game.GetType(f.DeclaringType.FullName)?.Fields.SingleOrDefault(v => v.FullName == f.FullName && v.IsStatic == f.IsStatic);
            if (found == null || !(found.IsPublic || found.IsAssembly))
                throw new InvalidDataException("無法核對遊戲欄位 " + f.FullName);
            return found;
        }

        internal TypeDefinition Copy()
        {
            game.Types.Add(target);
            foreach (var field in source.Fields)
            {
                if (field.IsLiteral) continue;
                fields[field] = new FieldDefinition(field.Name, field.Attributes, Map(field.FieldType));
                target.Fields.Add(fields[field]);
            }
            foreach (var fn in source.Methods)
            {
                var method = new MethodDefinition(fn.Name, fn.Attributes, Map(fn.ReturnType));
                if (!fn.IsConstructor) method.IsAssembly = true;
                foreach (var p in fn.Parameters) method.Parameters.Add(new ParameterDefinition(Map(p.ParameterType)));
                methods.Add(fn, method);
                target.Methods.Add(method);
            }
            foreach (var pair in methods) CopyBody(pair.Key, pair.Value);
            return target;
        }

        private void CopyBody(MethodDefinition original, MethodDefinition method)
        {
            var body = method.Body;
            body.InitLocals = original.Body.InitLocals;
            foreach (var v in original.Body.Variables) body.Variables.Add(new VariableDefinition(Map(v.VariableType)));
            var instructions = new Dictionary<Instruction, Instruction>();
            foreach (var old in original.Body.Instructions)
            {
                var instruction = Create(Nop);
                instruction.OpCode = old.OpCode;
                instructions.Add(old, instruction);
                body.Instructions.Add(instruction);
            }
            foreach (var (old, instruction) in instructions)
                instruction.Operand = old.Operand switch
                {
                    MethodReference fn => Method(fn),
                    FieldReference field => Field(field),
                    TypeReference type => Map(type),
                    VariableDefinition v => body.Variables[v.Index],
                    ParameterDefinition p => method.Parameters[p.Index],
                    Instruction next => instructions[next],
                    Instruction[] branches => branches.Select(i => instructions[i]).ToArray(),
                    null or string or int or long or float or double or sbyte or byte => old.Operand,
                    _ => throw new InvalidDataException($"無法匯入 {old.OpCode}。")
                };
            Instruction? At(Instruction? i) => i == null ? null : instructions[i];
            foreach (var h in original.Body.ExceptionHandlers)
                body.ExceptionHandlers.Add(new ExceptionHandler(h.HandlerType)
                {
                    TryStart = At(h.TryStart), TryEnd = At(h.TryEnd), HandlerStart = At(h.HandlerStart),
                    HandlerEnd = At(h.HandlerEnd), FilterStart = At(h.FilterStart),
                    CatchType = h.CatchType == null ? null : Map(h.CatchType)
                });
        }
    }
}
