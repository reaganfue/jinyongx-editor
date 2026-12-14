using System.IO;
using System.Security.Cryptography;
using System.Xml.Linq;
using static JinYongX.Rules;

namespace JinYongX;

internal static class ItemReferenceChecks
{
    internal static void Run(string root)
    {
        var source = MainWindow.FindSlots(root);
        var temp = Directory.CreateTempSubdirectory("JinYongX-References-");
        try
        {
            string module = Path.Combine(temp.FullName, "SSWS");
            string saves = Directory.CreateDirectory(Path.Combine(module, "saves")).FullName;
            foreach (string name in new[] { "save0", "save1", "save2" })
                File.Copy(source.Single(path => Path.GetFileName(path) == name), Path.Combine(saves, name));

            var medicine = ItemReferences.Scan(module, "小还丹");
            Check(medicine.Issues.Count == 0 && medicine.Files.Count == 3, "未正確辨認三份現役槽或沒有備份的情況");
            Check(medicine.Files.Select(file => file.Matches.Single().Count).SequenceEqual(new int?[] { 8, 8, 3 })
                && medicine.Files.All(file => file.Read && file.Issues.Count == 0 && file.Matches[0].Kind == ItemReferenceKind.Bag),
                "未區分同內容的兩槽及第三槽的小還丹數量");

            var cap = ItemReferences.Scan(module, "原谅帽");
            Check(cap.Files[0].Matches.Single() is { Kind: ItemReferenceKind.Equipment, OwnerKey: "主角", Count: 1 }
                && cap.Files[2].Matches.Count == 0, "未辨認實際樣本的持有人或空白對照");

            const string custom = "引用檢查新品";
            string selected = Path.Combine(saves, "save1");
            XElement modified = GameXml.Load(selected);
            modified.Add(new XElement("i", new XAttribute("n", custom), new XAttribute("c", 2)),
                new XElement("XiangziItems", new XAttribute("n", custom), new XAttribute("c", 4)),
                new XElement("i", new XAttribute("n", custom + "・異鍵"), new XAttribute("c", 99)),
                new XElement("Follows", new XAttribute("key", "跟隨者測試鍵"), new XAttribute("name", "測試同名人物"),
                    new XElement("e", new XAttribute("n", custom), new XAttribute("c", 1))),
                new XElement("Temps", new XAttribute("key", "暫存人物測試鍵"), new XAttribute("name", "測試同名人物"),
                    new XElement("e", new XAttribute("n", custom), new XAttribute("c", "未知數量"))),
                new XElement("UnknownChest", new XElement("item", new XAttribute("code", custom)),
                    new XElement("key", custom), new XElement("description", $"物品：{custom}")));
            modified.Save(selected);

            string backups = Directory.CreateDirectory(Path.Combine(module, "EditorBackups", "save1")).FullName;
            File.Copy(selected, Path.Combine(backups, "20261214T010000Z-copy.xml"));
            File.WriteAllText(Path.Combine(backups, "broken.xml"), "<gamesave>");
            File.WriteAllText(Path.Combine(backups, "receipt-only.json"), "{}");
            File.WriteAllText(Path.Combine(saves, "save9"), "<unknown />");
            var before = Digests(module);

            var report = ItemReferences.Scan(module, custom);
            Check(report.Files.Count(file => !file.IsBackup) == 4 && report.Files.Count(file => file.IsBackup) == 2,
                "查詢須涵蓋三槽、損壞槽和兩份備份");
            var active = report.Files.Single(file => !file.IsBackup && Path.GetFileName(file.Path) == "save1");
            var backup = report.Files.Single(file => file.IsBackup && file.Read);
            Check(active.Read && active.Matches.Single(match => match.Kind == ItemReferenceKind.Bag).Count == 2
                && active.Matches.Single(match => match.Kind == ItemReferenceKind.Chest).Count == 4
                && active.Matches.SequenceEqual(backup.Matches), "新品應在目前槽和舊備份中各命中一筆背包列，數量相同");
            Check(active.Matches.Where(match => match.Kind == ItemReferenceKind.Equipment).Select(match => match.OwnerKey)
                .SequenceEqual(new[] { "跟隨者測試鍵", "暫存人物測試鍵" })
                && active.Matches.Single(match => match.OwnerKey == "暫存人物測試鍵").Count is null,
                "同名人物要依持有人鍵辨識，數量損壞需保留引用與未知數量");
            Check(active.Matches.Where(match => match.Kind == ItemReferenceKind.Possible).Select(match => match.Location)
                .SequenceEqual(new[] { "gamesave/UnknownChest[1]/item[1]/@code", "gamesave/UnknownChest[1]/key[1]/text()" }),
                "未知區段應列出完整欄位值命中，不包含文字中的子字串");
            Check(active.Issues.Count == 2 && report.Files.Count(file => !file.Read && file.Issues.Count == 1) == 2
                && report.Issues.Single().Contains("receipt-only.json"), "錯誤根節點、損壞 XML、缺備份檔或未知資料未回報");
            Check(report.Files.Where(file => !file.IsBackup && file != active && file.Read).All(file => file.Matches.Count == 0),
                "其他兩份現役槽不應命中新品");
            Check(before.SequenceEqual(Digests(module)), "掃描前後的存檔、備份與收據雜湊必須相同");
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    private static string[] Digests(string directory) => Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
        .Order(StringComparer.Ordinal).Select(path => $"{path} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))}").ToArray();
}
