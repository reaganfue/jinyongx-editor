using System.IO;
using System.Xml.Linq;
using static JinYongX.Rules;
using static JinYongX.WorkshopDefinition;

namespace JinYongX;

internal static class ManualStoreChecks
{
    internal static void Run(string module)
    {
        var temp = Directory.CreateTempSubdirectory("JinYongX-Manual-");
        try
        {
            string copy = Path.Combine(temp.FullName, "gamedata", "modcache", "SSWS");
            string scripts = Directory.CreateDirectory(Path.Combine(copy, "Scripts")).FullName;
            string saves = Directory.CreateDirectory(Path.Combine(copy, "saves")).FullName;
            string slotPath = Path.Combine(saves, "save0");
            string other = Path.Combine(saves, "save1");
            string itemPath = Path.Combine(scripts, Items.File);
            string shared = Path.Combine(copy, "moddata.xml");
            foreach (string file in Directory.EnumerateFiles(Path.Combine(module, "Scripts"), "*.xml"))
                File.Copy(file, Path.Combine(scripts, Path.GetFileName(file)));
            File.Copy(module + ".xml", copy + ".xml");
            File.Copy(Path.Combine(module, "moddata.xml"), shared);
            File.Copy(Path.Combine(module, "saves", "save0"), slotPath);
            File.Copy(slotPath, other);
            File.WriteAllText(Path.Combine(temp.FullName, GameLab.ExecutableName), "test");
            var slot = new SaveStore(slotPath);
            var installed = ModLab.OpenInstalled(slot);
            var originals = All.Select(d => Path.Combine(scripts, d.File)).Concat([slotPath, other, shared])
                .ToDictionary(path => path, File.ReadAllBytes);
            void CheckOriginals()
            {
                foreach (var (path, bytes) in originals) SaveStore.VerifyFile(path, bytes, Path.GetFileName(path));
                Check(DirectItemStore.Backups(slot).Length == 0, "還原後仍有未結案的秘籍入袋紀錄");
            }

            foreach (var (def, basis, title, effect, limit) in new[]
            {
                (Skills, "猴抓", "雨後晴空拳", "skill", 17),
                (Internals, "基本内功", "雨後心法", "internalskill", 1),
                (Specials, "凌波微步", "雨後踏雲", "specialskill", 0)
            })
            {
                string name = title + "試製本";
                string path = Path.Combine(scripts, def.File);
                var table = new WorkshopTable(scripts, def);
                var skill = new WorkshopDraft(1, def.File, table.SourceSha256, basis, title, [], NewSkillOnly: true);
                byte[] expected = table.Candidate(skill);
                ManualStore.Result Commit() => ManualStore.Commit(installed, slot, skill, name, limit);
                if (def == Skills)
                {
                    Reject(() => ManualStore.Commit(installed, new SaveStore(other), skill, name, limit), "同內容異槽仍可入袋");
                    Reject(() => ManualStore.Commit(installed, slot, skill, "小還丹", limit), "繁簡同名未攔截");
                    Reject(() => ManualStore.Commit(installed, slot, skill, name, 0), "外功秘籍接受零上限");
                    Reject(() => ManualStore.Commit(installed, slot, skill with { NewKey = null }, name, limit), "原武功被覆寫");
                    CheckOriginals();

                    string earlier = installed.Apply(skill);
                    Reject(() => Commit(), "曾單獨儲存的武功誤認為本次新增");
                    SaveStore.VerifyFile(path, expected, "先前新增的武功");
                    installed.Restore(earlier);

                    // 允許讀取但阻止第三檔替換，確定前兩張表已依反序撤回。
                    using (File.OpenRead(slotPath)) Reject(() => Commit(), "槽位占用時仍顯示入袋成功");
                    Check(Directory.EnumerateFiles(Path.Combine(copy, "DirectItemBackups"), "cancelled",
                        SearchOption.AllDirectories).Any(), "未走到進度替換失敗後的道具回滾");
                    CheckOriginals();
                }

                var result = Commit();
                SaveStore.VerifyFile(result.SkillBackup, originals[path], "原武學表備份");
                SaveStore.VerifyFile(Path.Combine(result.ItemBackup, "items.xml"), originals[itemPath], "原道具表備份");
                SaveStore.VerifyFile(Path.Combine(result.ItemBackup, "slot.xml"), slot.Original, "原槽備份");
                SaveStore.VerifyFile(path, expected, "新武學表");
                SaveStore.VerifyFile(other, originals[other], "未選槽");
                SaveStore.VerifyFile(shared, originals[shared], "共用進度");
                var item = GameXml.Load(itemPath).Elements("item").Single(i => i.Attr("name") == name);
                var trigger = item.Elements().Single();
                Check(item.Attr("type") == (def == Specials ? "6" : "4") && item.Attr("drop") == "false" &&
                    trigger.Name == "trigger" && trigger.Attr("name") == effect &&
                    trigger.Attr("argvs") == (def == Specials ? title : title + "," + limit), "秘籍類別或教學效果錯誤");
                Reject(() => Commit(), "重送成功後又新增了一本書");
                var current = new SaveStore(slotPath);
                var save = new SaveDraft(current.Original).Root;
                var row = save.Elements("i").Single(i => i.Attr("n") == name);
                Check(row.Attr("c") == "1" && DirectItemStore.Backups(current).SequenceEqual([result.ItemBackup]),
                    "應只有一本秘籍和一份可還原的新書備份");
                row.Remove();
                Check(XNode.DeepEquals(save, new SaveDraft(slot.Original).Root), "角色自動學習或進度發生額外變更");
                Reject(() => ModLab.OpenInstalled(current).Restore(result.SkillBackup), "秘籍仍引用時可先撤回武功");
                if (def == Internals)
                {
                    // 模擬寫完兩張表、尚未入袋即中斷，沿用玩家實際的還原入口。
                    File.Move(Path.Combine(result.ItemBackup, "complete"), Path.Combine(result.ItemBackup, "pending"));
                    File.WriteAllBytes(slotPath, slot.Original);
                    current = new SaveStore(slotPath);
                    Reject(() => Commit(), "重試時跳過未完成的新書紀錄");
                    Check(DirectItemStore.PreviewRestore(current, result.ItemBackup).Contains("中斷"), "找不到中斷紀錄");
                }
                DirectItemStore.Restore(current, result.ItemBackup);
                installed.Restore(result.SkillBackup);
                CheckOriginals();
            }
            Console.WriteLine("自創三類武功、秘籍入袋、名稱與槽位衝突、重送、三檔回滾及中斷後反序還原通過");
        }
        finally { temp.Delete(true); }
    }

    private static void Reject(Action action, string failure)
    {
        try { action(); }
        catch (Exception error) when (GameXml.Expected(error)) { return; }
        throw new InvalidOperationException(failure);
    }
}
