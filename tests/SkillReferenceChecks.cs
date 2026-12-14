using System.IO;
using System.Xml.Linq;
using static JinYongX.Rules;

namespace JinYongX;

internal static class SkillReferenceChecks
{
    public static void Run(string module)
    {
        var temp = Directory.CreateTempSubdirectory("JinYongX-SkillReferences-");
        try
        {
            var lab = ModLab.Create(Path.Combine(module, "Scripts"), temp.FullName);
            var slots = MainWindow.FindSlots(lab.Module);
            var original = slots.Select(File.ReadAllBytes).ToArray();
            string shared = Path.Combine(lab.Module, "moddata.xml");
            byte[] sharedBefore = File.ReadAllBytes(shared);
            string Add(WorkshopDefinition definition, string source, string key)
            {
                var table = new WorkshopTable(lab.Scripts, definition);
                var draft = new WorkshopDraft(1, definition.File, table.SourceSha256, source, key, []);
                string backup = lab.Apply(draft);
                Check(lab.Apply(draft) == backup, "重送武功設計稿不可重複加入。");
                var rows = GameXml.Load(Path.Combine(lab.Scripts, definition.File)).Elements(definition.Element);
                Check(rows.Count(e => e.Attr("name") == key) == 1 && XNode.DeepEquals(
                    rows.Single(e => e.Attr("name") == source),
                    GameXml.Load(backup).Elements(definition.Element).Single(e => e.Attr("name") == source)),
                    "新增武功不應覆蓋原範本。");
                return backup;
            }

            const string move = "驗證流雲刀", inner = "驗證流雲心法", special = "驗證流雲步";
            string attackBackup = Add(WorkshopDefinition.Skills, "南山刀法", move);
            string innerBackup = Add(WorkshopDefinition.Internals, "基本内功", inner);
            string specialBackup = Add(WorkshopDefinition.Specials, "扳手腕", special);
            var catalog = new Catalog(lab.Scripts, shared);
            var slot = new SaveStore(slots[2]);
            var trial = new SaveDraft(slot.Original);
            trial.Apply(CharacterEdits.Skill(trial.Root, catalog, 0, "sk", move, 3, 0));
            string unlearned = slot.Save(trial.Encode())!;
            Reject(() => lab.Restore(attackBackup), "save2");
            string learned = new SaveStore(slots[2]).Restore(unlearned)!;
            var earlier = new SaveDraft(new SaveStore(slots[2]).PreviewRestore(learned)).Root;

            // 每次只改一處，確保不會因其他引用而誤判為通過。
            void Blocked(string path, string backup, Action<XElement> change)
            {
                byte[] before = File.ReadAllBytes(path);
                XElement root = GameXml.Load(path);
                change(root);
                File.WriteAllText(path, root.ToString(SaveOptions.DisableFormatting));
                try { Reject(() => lab.Restore(backup), path == shared ? "共用解鎖" : Path.GetFileName(path)); }
                finally { File.WriteAllBytes(path, before); }
            }
            Blocked(slots[0], innerBackup, root => root.Add(new XElement("Temps", new XElement("i", new XAttribute("name", inner)))));
            Blocked(slots[1], specialBackup, root => root.Add(new XElement("Follows", new XElement("sp", new XAttribute("name", special)))));
            Blocked(slots[1], attackBackup, root => root.Element("Roles")!.SetAttributeValue("currentSkillName", move));
            Blocked(slots[2], innerBackup, root => root.Add(new XElement("XiangziItems", new XAttribute("n", "银手镯"),
                new XAttribute("c", 1), new XElement("t", new XAttribute("name", "powerup_internalskill"),
                    new XAttribute("argvs", inner + ",15")))));
            Blocked(shared, innerBackup, root => root.Add(new XElement("s", new XAttribute("k", inner), new XAttribute("v", 12))));
            Blocked(Path.Combine(lab.Scripts, "roles.xml"), specialBackup, root => root.Element("role")!.Add(
                new XElement("special_skills", new XElement("skill", new XAttribute("name", special)))));
            Blocked(Path.Combine(lab.Scripts, "aoyis.xml"), attackBackup, root => root.Element("aoyi")!.SetAttributeValue("start", move));
            Blocked(Path.Combine(lab.Scripts, "internal_skills.xml"), attackBackup, root => root.Element("internal_skill")!.Add(
                new XElement("trigger", new XAttribute("name", "powerup_skill"), new XAttribute("argvs", move + ",20"))));

            var items = new WorkshopTable(lab.Scripts, WorkshopDefinition.Items);
            string attached = lab.Apply(new WorkshopDraft(1, "items.xml", items.SourceSha256, "木刀", null, [],
                Skills: [new(-1, false, move, "3", "", ""), new(-1, true, special, "", "", "")]));
            Reject(() => lab.Restore(attackBackup), "items.xml");
            Reject(() => lab.Restore(specialBackup), "items.xml");
            string attachmentBackup = lab.Restore(attached);
            string manual = lab.Apply(items.Manual(WorkshopDefinition.Internals, inner));
            Reject(() => lab.Restore(innerBackup), "items.xml");
            string manualBackup = lab.Restore(manual);

            string design = Path.ChangeExtension(attackBackup, ".jxdraft.json");
            byte[] savedDesign = File.ReadAllBytes(design);
            File.AppendAllText(design, " ");
            Reject(() => lab.Restore(attackBackup), "收據");
            File.WriteAllBytes(design, savedDesign);
            string reverse = lab.Restore(attackBackup);
            lab.Restore(innerBackup);
            lab.Restore(specialBackup);
            Reject(() => lab.Restore(attachmentBackup), move);
            Reject(() => lab.Restore(manualBackup), inner);
            var before = GameXml.Load(slots[2]);
            var missing = new Catalog(lab.Scripts, shared);
            Reject(() => SkillReferences.CheckRestore(before, earlier, missing), move);
            XElement unknown = new(before);
            unknown.Element("Roles")!.Add(new XElement("sk", new XAttribute("name", "未收錄的舊招")));
            SkillReferences.CheckRestore(unknown, new XElement(unknown), missing);
            lab.Restore(reverse);
            SkillReferences.CheckRestore(before, earlier, new Catalog(lab.Scripts, shared));
            lab.Restore(attackBackup);
            foreach (var (backup, def) in new[] { (attackBackup, WorkshopDefinition.Skills),
                (innerBackup, WorkshopDefinition.Internals), (specialBackup, WorkshopDefinition.Specials) })
            {
                string file = Path.Combine(lab.Scripts, def.File);
                Check(File.ReadAllBytes(file).SequenceEqual(File.ReadAllBytes(backup)), "武功原表未精確還原。");
            }
            Check(slots.Select((path, i) => File.ReadAllBytes(path).SequenceEqual(original[i])).All(x => x) &&
                sharedBefore.SequenceEqual(File.ReadAllBytes(shared)), "副本進度或共用值被改動。");
            Console.WriteLine("三類自創武功、跨槽與定義引用、撤回及舊備份還原保護通過");
        }
        finally { temp.Delete(true); }
    }

    private static void Reject(Action action, string reason)
    {
        try { action(); }
        catch (Exception error) when (GameXml.Expected(error) && error.Message.Contains(reason)) { return; }
        throw new InvalidOperationException($"應因「{reason}」阻擋還原。");
    }
}
