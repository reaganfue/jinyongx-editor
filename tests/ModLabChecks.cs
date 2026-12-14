using System.IO;
using System.Security.Cryptography;
using System.Xml.Linq;
using static JinYongX.Rules;

namespace JinYongX;

internal static class ModLabChecks
{
    public static void Run(string module)
    {
        var temp = Directory.CreateTempSubdirectory("JinYongX-Lab-Test-");
        try
        {
            string source = Path.Combine(module, "Scripts");
            string originalFile = Path.Combine(source, "items.xml");
            byte[] original = File.ReadAllBytes(originalFile);
            var sourceTable = new WorkshopTable(source, WorkshopDefinition.Items);
            string heal = sourceTable.Fields("小还丹").Single(x => x.Label.Contains("AddHp")).Id;
            var draft = new WorkshopDraft(1, "items.xml", sourceTable.SourceSha256, "小还丹", "回春散",
                new() { [heal] = "1350" });
            Check(ModLab.FromScripts(source) == null, "來源不能是隔離工作區");
            Reject(() => ModLab.Create(source, source), "拒絕在來源內建立隔離副本");
            var lab = ModLab.Create(source, temp.FullName);
            var copy = ModLab.FromScripts(lab.Scripts) ?? throw new InvalidOperationException("重新開啟副本失敗");
            string itemFile = Path.Combine(copy.Scripts, "items.xml");
            var slots = MainWindow.FindSlots(copy.Root);
            Check(slots.Length == 3 && original.SequenceEqual(File.ReadAllBytes(itemFile)), "隔離副本初始不一致");
            byte[][] before = slots.Select(File.ReadAllBytes).ToArray();
            string shared = Path.Combine(copy.Module, "moddata.xml");
            string hash = Hash(shared);
            var backup = copy.Apply(draft);
            Check(File.Exists(backup) && original.SequenceEqual(File.ReadAllBytes(backup)), "缺少原表備份");
            Check(original.SequenceEqual(File.ReadAllBytes(originalFile)), "實際來源被改動");
            Check(copy.Apply(draft) == backup, "重送相同設計不應重複新增");
            var book = new Catalog(copy.Scripts, shared);
            Check(book.Items["小还丹"].Elements("trigger").First().Attr("argvs") == "1200"
                && book.Items["回春散"].Elements("trigger").First().Attr("argvs") == "1350", "新舊定義未共存");
            var local = new SaveStore(slots[2]);
            var edited = new SaveDraft(local.Original);
            edited.Apply(CharacterEdits.Item(edited.Root, book, "回春散", -1, 2));
            string slotBackup = local.Save(edited.Encode())!;
            Check(GameXml.Load(slots[2]).Elements("i").Single(i => i.Attr("n") == "回春散").Attr("c") == "2",
                "新品未寫入選定副本槽");
            Reject(() => copy.Restore(backup), "持有新品期間拒絕撤回定義");
            new SaveStore(slots[2]).Restore(slotBackup);
            byte[] applied = File.ReadAllBytes(itemFile);
            File.AppendAllText(itemFile, " ");
            Reject(() => copy.Restore(backup), "外部變更後不可還原");
            File.WriteAllBytes(itemFile, applied);
            string reverse = copy.Restore(backup);
            Check(File.ReadAllBytes(itemFile).SequenceEqual(original) && File.ReadAllBytes(reverse).SequenceEqual(applied),
                "還原前要保留新版，原表位元組需要一致");
            Reject(() => copy.Restore(backup), "過期還原不可重做");
            Reject(() => copy.Restore(originalFile), "拒絕選取非本副本備份");
            copy.Restore(reverse);
            Check(applied.SequenceEqual(File.ReadAllBytes(itemFile)), "應能還原配合舊備份的新品定義");
            var gearTable = new WorkshopTable(copy.Scripts, WorkshopDefinition.Items);
            var defence = gearTable.Fields("银手镯").Single(x => x.Label.Contains("defence")).Id;
            var bracelet = new WorkshopDraft(1, "items.xml", gearTable.SourceSha256, "银手镯", "青玉手鐲",
                new() { [defence] = "12,0" });
            string gearBackup = copy.Apply(bracelet);
            var gearBook = new Catalog(copy.Scripts, shared);
            var wearer = new SaveStore(slots[0]);
            var gearDraft = new SaveDraft(wearer.Original);
            gearDraft.Apply(CharacterEdits.Item(gearDraft.Root, gearBook, "青玉手鐲", -1, 1));
            var index = gearDraft.Root.Elements("i").ToList().FindIndex(e => e.Attr("n") == "青玉手鐲");
            gearDraft.Apply(CharacterEdits.Equip(gearDraft.Root, gearBook, 0, index, true));
            var preGear = wearer.Save(gearDraft.Encode())!;
            var equipped = new SaveStore(slots[0]);
            var reopened = new SaveDraft(equipped.Original);
            int worn = Role(reopened.Root, 0).Elements("e").ToList().FindIndex(e => e.Attr("n") == "青玉手鐲");
            Check(worn >= 0 && copy.PreviewRestore(gearBackup).Summary.Contains("撤回「青玉手鐲」"), "穿戴或撤回提示錯誤");
            Reject(() => copy.Restore(gearBackup), "已穿戴的新品不可撤回");
            reopened.Apply(CharacterEdits.Equip(reopened.Root, gearBook, 0, worn, false));
            var dressed = equipped.Save(reopened.Encode())!;
            Check(GameXml.Load(slots[0]).Elements("i").Single(i => i.Attr("n") == "青玉手鐲").Attr("c") == "1", "卸下新品後遺失");
            new SaveStore(slots[0]).Restore(dressed);
            new SaveStore(slots[0]).Restore(preGear);
            copy.Restore(gearBackup);
            Check(File.ReadAllBytes(itemFile).SequenceEqual(applied), "還原新品飾品應保留先前套用的藥品");
            var other = new WorkshopTable(copy.Scripts, WorkshopDefinition.Skills);
            var move = other.Search("").First(key => other.Fields(key).Any(f => f.Id == "basepower" && f.Original != "2.75"));
            var skill = new WorkshopDraft(1, "skills.xml", other.SourceSha256, move, null, new() { ["basepower"] = "2.75" });
            var abilityBackup = copy.Apply(skill);
            Check(new Catalog(copy.Scripts, null).Skills["sk"][move].Attr("basepower") == "2.75", "副本武功參數未生效");
            copy.Restore(abilityBackup);
            var internalTable = new WorkshopTable(copy.Scripts, WorkshopDefinition.Internals);
            var inner = new WorkshopDraft(1, "internal_skills.xml", internalTable.SourceSha256, "基本内功", null,
                new() { ["attack"] = "0.25" });
            using (copy.Lock())
                Reject(() => copy.Apply(inner), "有其他視窗鎖定副本時應暫停套用");
            var innerBackup = copy.Apply(inner);
            Check(new Catalog(copy.Scripts, shared).Skills["i"]["基本内功"].Attr("attack") == "0.25", "內功未更新");
            var pristine = File.ReadAllBytes(innerBackup);
            File.AppendAllText(innerBackup, " ");
            Reject(() => copy.PreviewRestore(innerBackup), "備份已變動，應停止預覽");
            File.WriteAllBytes(innerBackup, pristine);
            Check(copy.PreviewRestore(innerBackup).File == inner.File, "還原預覽應顯示確實的表格");
            Reject(() => copy.Restore(innerBackup, copy.PreviewRestore(backup)), "拒絕使用不同定義的預覽");
            copy.Restore(innerBackup);
            Check(Hash(Path.Combine(copy.Scripts, inner.File)) == internalTable.SourceSha256, "內功表未精確還原");
            Check(Hash(Path.Combine(copy.Scripts, "skills.xml")) == other.SourceSha256 && Hash(shared) == hash,
                "武功原表或共用資料不符");
            Check(slots.Select((slot, i) => File.ReadAllBytes(slot).SequenceEqual(before[i])).All(x => x), "還原後三槽需保持一致");
            File.AppendAllText(copy.Module + ".xml", " ");
            Reject(() => copy.Restore(backup), "模組描述改變後不得繼續寫入");
            Console.WriteLine("隔離副本定義套用、新品發放、引用阻擋及還原通過");
        }
        finally { temp.Delete(true); }
    }

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static void Reject(Action action, string message)
    {
        try { action(); }
        catch (Exception e) when (GameXml.Expected(e)) { return; }
        throw new InvalidOperationException(message);
    }
}
