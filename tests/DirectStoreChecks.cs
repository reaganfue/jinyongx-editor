using System.IO;
using System.Xml.Linq;
using static JinYongX.Rules;

namespace JinYongX;

internal static class DirectStoreChecks
{
    private sealed record Request(SaveStore Store, WorkshopDraft Design, byte[] Table, byte[] Updated, byte[] Slot)
    {
        internal string Commit() => DirectItemStore.Commit(Store, Table, Updated, Slot, Design);
    }

    private static Request Prepare(string scripts, string slot, string name)
    {
        var source = new SaveStore(slot);
        var table = new WorkshopTable(scripts, WorkshopDefinition.Items);
        var design = new WorkshopDraft(1, "items.xml", table.SourceSha256, "小还丹", name, []);
        byte[] updated = table.Candidate(design, appendItem: true);
        var book = new Catalog(scripts, null);
        using var stream = new MemoryStream(updated);
        book.Items.Add(name, GameXml.Read(stream).Root!.Elements("item").Single(row => row.Attr("name") == name));
        var draft = new SaveDraft(source.Original);
        draft.Apply(CharacterEdits.Item(draft.Root, book, name, -1, 1));
        return new(source, design, File.ReadAllBytes(Path.Combine(scripts, "items.xml")), updated, draft.Encode());
    }

    internal static void Run(string module)
    {
        var temp = Directory.CreateTempSubdirectory("JinYongX-Direct-");
        try
        {
            string copy = Path.Combine(temp.FullName, "gamedata", "modcache", "SSWS");
            string slots = Directory.CreateDirectory(Path.Combine(copy, "saves")).FullName;
            string scripts = Directory.CreateDirectory(Path.Combine(copy, "Scripts")).FullName;
            string file = Path.Combine(scripts, "items.xml");
            string shared = Path.Combine(copy, "moddata.xml");
            string slot = Path.Combine(slots, "save0");
            string other = Path.Combine(slots, "save1");
            string backups = Path.Combine(copy, "DirectItemBackups");
            File.Copy(Path.Combine(module, "Scripts", "items.xml"), file);
            File.Copy(Path.Combine(module, "saves", "save0"), slot);
            string sample = Path.Combine(module, "saves", "save1");
            File.Copy(File.Exists(sample) ? sample : slot, other);
            File.Copy(Path.Combine(module, "moddata.xml"), shared);
            File.Copy(module + ".xml", copy + ".xml");
            var originalOther = File.ReadAllBytes(other);
            var originalShared = File.ReadAllBytes(shared);
            const string name = "朝露試製丹";
            var add = Prepare(scripts, slot, name);
            void Before()
            {
                SaveStore.VerifyFile(slot, add.Store.Original, "原進度");
                SaveStore.VerifyFile(file, add.Table, "原表");
            }
            void After()
            {
                SaveStore.VerifyFile(slot, add.Slot, "新品入袋");
                SaveStore.VerifyFile(file, add.Updated, "新品定義");
            }
            File.WriteAllText(backups, "阻擋備份");
            Reject(() => add.Commit(), "備份路徑受阻仍寫入");
            Before();
            File.Delete(backups);
            File.AppendAllText(shared, " ");
            Reject(() => add.Commit(), "共用進度已更新仍寫入");
            File.WriteAllBytes(shared, originalShared);
            File.WriteAllBytes(other, add.Slot);
            Reject(() => add.Commit(), "另一槽已有同名未知引用仍寫入");
            File.WriteAllBytes(other, originalOther);
            Before();
            // 保持可讀但不允許更名，使定義已替換後的進度替換失敗。
            using (File.OpenRead(slot))
                Reject(() => add.Commit(), "存檔占用時未停止");
            Before();
            Check(Directory.EnumerateFiles(backups, "cancelled", SearchOption.AllDirectories).Any()
                && DirectItemStore.Backups(add.Store).Length == 0, "第二檔失敗後未完成回滾");

            string backup = add.Commit();
            After();
            SaveStore.VerifyFile(Path.Combine(backup, "items.xml"), add.Table, "原表備份");
            SaveStore.VerifyFile(Path.Combine(backup, "slot.xml"), add.Store.Original, "原槽備份");
            Check(WorkshopTable.ReadDraft(Path.Combine(backup, "design.jxdraft.json")).NewKey == name,
                "設計稿未一併保留");
            Check(add.Commit() == backup && DirectItemStore.Backups(add.Store).SequenceEqual([backup]),
                "重送新增不得產生第二筆");
            var current = new SaveStore(slot);
            Check(DirectItemStore.PreviewRestore(current, backup).Contains(name), "還原預覽未正確顯示品名");
            Reject(() => DirectItemStore.Restore(new SaveStore(other), backup), "同內容異槽不可還原");
            string oldTable = Path.Combine(backup, "items.xml");
            File.AppendAllText(oldTable, " ");
            Reject(() => DirectItemStore.Restore(current, backup), "備份被改動仍可還原");
            File.WriteAllBytes(oldTable, add.Table);
            File.WriteAllBytes(other, add.Slot);
            Reject(() => DirectItemStore.Restore(current, backup), "別槽已持有仍撤回定義");
            File.WriteAllBytes(other, originalOther);
            var changed = new SaveDraft(add.Slot);
            changed.Apply(new Change("測試", "同名穿戴", root =>
                Role(root, 0).Add(new XElement("e", new XAttribute("n", name), new XAttribute("c", 1)))));
            File.WriteAllBytes(slot, changed.Encode());
            Reject(() => DirectItemStore.Restore(new SaveStore(slot), backup), "穿戴後仍可還原");
            File.WriteAllBytes(slot, add.Slot);
            using (File.OpenRead(file))
                Reject(() => DirectItemStore.Restore(current, backup), "道具表占用時還原仍成功");
            After();

            var second = Prepare(scripts, slot, "暮風試製丹");
            string later = second.Commit();
            Check(DirectItemStore.Backups(second.Store).SequenceEqual([later, backup]), "還原清單次序不符");
            Reject(() => DirectItemStore.Restore(new SaveStore(slot), backup), "跨過第二筆直接還原");
            DirectItemStore.Restore(new SaveStore(slot), later);
            After();
            Check(DirectItemStore.Backups(current).SequenceEqual([backup]), "還原後仍列出已撤回的新品");

            // 重現三種中斷點。收據與兩份原始備份沿用實際寫入結果。
            MarkPending(backup);
            Check(add.Commit() == backup, "已寫入但尚未標記完成時不應重複加入");
            MarkPending(backup);
            File.WriteAllBytes(slot, add.Store.Original);
            Check(add.Commit() == backup, "只寫入表格時重送應接續入袋");
            After();
            string reverse = DirectItemStore.Restore(current, backup);
            Before();
            SaveStore.VerifyFile(Path.Combine(reverse, "items.xml"), add.Updated, "還原前道具表");
            SaveStore.VerifyFile(Path.Combine(reverse, "slot.xml"), add.Slot, "還原前進度");
            MarkPending(reverse);
            File.WriteAllBytes(file, add.Updated);
            var resumed = new SaveStore(slot);
            Check(DirectItemStore.Backups(resumed).First() == reverse
                && DirectItemStore.PreviewRestore(resumed, reverse).Contains("中斷"), "中斷還原無法從清單恢復");
            Check(DirectItemStore.Restore(resumed, reverse) == reverse
                && DirectItemStore.Restore(resumed, backup) == reverse, "中斷還原或重送未辨認先前結果");
            Before();
            backup = add.Commit();
            MarkPending(backup);
            File.WriteAllBytes(slot, add.Store.Original);
            DirectItemStore.Restore(new SaveStore(slot), backup);
            Before();
            Check(DirectItemStore.Backups(add.Store).Length == 0, "取消後仍有未完成紀錄");
            SaveStore.VerifyFile(other, originalOther, "未選槽");
            SaveStore.VerifyFile(shared, originalShared, "共用進度");
            Console.WriteLine("新品直接儲存、引用衝突、兩檔回滾、中斷與重送、反序還原通過");
        }
        finally { temp.Delete(true); }
    }

    private static void MarkPending(string folder) =>
        File.Move(Path.Combine(folder, "complete"), Path.Combine(folder, "pending"));

    private static void Reject(Action action, string failure)
    {
        try { action(); }
        catch (Exception error) when (GameXml.Expected(error)) { return; }
        throw new InvalidOperationException(failure);
    }
}
