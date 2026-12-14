using System.IO;
using System.Security.Cryptography;
using System.Xml.Linq;
using static JinYongX.Rules;

namespace JinYongX;

internal static class TrialChecks
{
    public static void Run(string module)
    {
        var temp = Directory.CreateTempSubdirectory("JinYongX-Trial-");
        try
        {
            string isolated = Path.Combine(temp.FullName, "SSWS");
            string scripts = Directory.CreateDirectory(Path.Combine(isolated, "Scripts")).FullName;
            string saves = Directory.CreateDirectory(Path.Combine(isolated, "saves")).FullName;
            string[] slots = ["save0", "save2"];
            foreach (string slot in slots)
                File.Copy(Path.Combine(module, "saves", slot), Path.Combine(saves, slot));
            foreach (string file in new[] { "items.xml", "skills.xml", "internal_skills.xml", "special_skills.xml", "resource.xml" })
                File.Copy(Path.Combine(module, "Scripts", file), Path.Combine(scripts, file));

            string[] diskBefore = DiskState(temp.FullName);
            var items = new WorkshopTable(scripts, WorkshopDefinition.Items);
            var heal = items.Fields("小还丹").Single(field => field.Label.Contains("AddHp", StringComparison.Ordinal));
            var defence = items.Fields("银手镯").Single(field => field.Label.Contains("defence", StringComparison.Ordinal));
            var drug = new WorkshopDraft(1, "items.xml", items.SourceSha256, "小还丹", "回春散", new() { [heal.Id] = "1350" });
            var accessory = new WorkshopDraft(1, "items.xml", items.SourceSha256, "银手镯", "青玉手鐲", new() { [defence.Id] = "12,0" });

            foreach (string slot in slots)
            {
                byte[] snapshot = File.ReadAllBytes(Path.Combine(saves, slot));
                byte[] before = snapshot.ToArray();
                XElement save = new SaveDraft(snapshot).Root;
                int drugActor = slot == "save0" ? 1 : 0;
                string drugTrial = items.Trial(drug, snapshot, drugActor, 3);
                Shows(drugTrial, slot, drug.NewKey!, drug.Key, Role(save, drugActor).Attr("name"), "1350", "0 → 3 → 2");
                Check(snapshot.SequenceEqual(before), $"{slot} 試放藥品後的快照須一致");

                string accessoryTrial = items.Trial(accessory, snapshot, 0, 1);
                Shows(accessoryTrial, slot, accessory.NewKey!, accessory.Key, Role(save, 0).Attr("name"), "12,0", "穿戴", "卸下");
                Check(snapshot.SequenceEqual(before), $"{slot} 試放飾品後的快照須一致");
            }

            byte[] early = File.ReadAllBytes(Path.Combine(saves, "save2"));
            byte[] earlyBefore = early.ToArray();
            Shows(items.Trial(drug, early, 0, 1), "save2", "0 → 1 → 0");
            Reject(() => items.Trial(drug, early, 0, 0), "藥品數量為零");
            Reject(() => items.Trial(drug, early, 0, -1), "藥品數量為負");
            Reject(() => items.Trial(accessory, early, 0, 2), "超過一件飾品");
            Reject(() => items.Trial(drug, early, -1, 1), "角色索引為負");
            Reject(() => items.Trial(accessory, early, 1, 1), "角色索引超出只有一人的存檔");
            Reject(() => items.Trial(drug with { NewKey = drug.Key }, early, 0, 1), "名稱碰撞來源定義");
            Reject(() => items.Trial(drug with { NewKey = null }, early, 0, 1), "未複製為新品");
            Reject(() => items.Trial(drug with { Values = new() { ["type"] = "3" } }, early, 0, 1), "藥品更改為飾品");
            var armor = drug with { Key = "金丝道袍", NewKey = "試放道袍", Values = [] };
            Shows(items.Trial(armor, early, 0, 1), "save2", "試放道袍", "穿戴", "卸下");
            Reject(() => items.Trial(armor, early, 0, 2), "防具一次只可試放一件");
            Reject(() => items.Trial(accessory with { Values = new() { [defence.Id] = "12" } }, early, 0, 1), "效果參數個數錯誤");
            Check(early.SequenceEqual(earlyBefore), "邊界與錯誤參數試放後的快照須一致");

            foreach (string container in new[] { "i", "e" })
            {
                var colliding = new SaveDraft(early);
                colliding.Apply(new Change("試放測試", "加入未定義的同鍵物品", root =>
                {
                    XElement owner = container == "i" ? root : Role(root, 0);
                    owner.Add(new XElement(container, new XAttribute("n", drug.NewKey!), new XAttribute("c", 1)));
                }));
                byte[] snapshot = colliding.Encode();
                byte[] before = snapshot.ToArray();
                Reject(() => items.Trial(drug, snapshot, 0, 1), $"進度已有未定義的同鍵物品（{container}）");
                Check(snapshot.SequenceEqual(before), "拒絕同鍵試放後的快照須一致");
            }

            Check(drug.Values.Count == 1 && drug.Values.GetValueOrDefault(heal.Id) == "1350" &&
                accessory.Values.Count == 1 && accessory.Values.GetValueOrDefault(defence.Id) == "12,0",
                "試放不得改動設計稿欄位");
            Check(diskBefore.SequenceEqual(DiskState(temp.FullName)), "試放前後的隔離檔案、目錄及內容須一致");
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    private static string[] DiskState(string directory) => Directory.EnumerateFileSystemEntries(directory, "*", SearchOption.AllDirectories)
        .Order(StringComparer.Ordinal).Select(path => Directory.Exists(path)
            ? path
            : $"{path} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))}").ToArray();

    private static void Shows(string result, string slot, params string[] expected)
    {
        foreach (string value in expected)
            Check(result.Contains(value, StringComparison.Ordinal), $"{slot} 的試放結果缺少「{value}」");
    }

    private static void Reject(Action action, string check)
    {
        try { action(); }
        catch (Exception error) when (error is InvalidOperationException or InvalidDataException) { return; }
        throw new InvalidOperationException($"試放驗證失敗（應拒絕{check}）。");
    }
}
