using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using static JinYongX.Rules;

namespace JinYongX;

internal static class WorkshopIconChecks
{
    public static void Run(string module)
    {
        var temp = Directory.CreateTempSubdirectory("JinYongX-Icons-");
        try
        {
            var lab = ModLab.Create(Path.Combine(module, "Scripts"), temp.FullName);
            string folder = Path.Combine(lab.Module, "Items");
            string resource = Path.Combine(lab.Scripts, "resource.xml");
            string index = Path.Combine(lab.Module, "index.xml");
            string items = Path.Combine(lab.Scripts, "items.xml");
            byte[] originalResource = File.ReadAllBytes(resource), originalItems = File.ReadAllBytes(items);
            var slots = MainWindow.FindSlots(lab.Module).Append(Path.Combine(lab.Module, "moddata.xml"))
                .ToDictionary(path => path, File.ReadAllBytes);
            Check(!Directory.Exists(folder) && !Directory.Exists(Path.Combine(lab.Module, "Audios")), "精簡副本不應預先複製媒體");
            string input = Path.Combine(temp.FullName, "input.png");
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(3, 2, 96, 96, PixelFormats.Bgra32, null, new byte[24], 12)));
            using (var stream = File.Create(input)) encoder.Save(stream);
            byte[] image = File.ReadAllBytes(input);
            if (!File.Exists(index))
                File.WriteAllText(index, $"<root><data url=\"Scripts/resource.xml\" hash=\"{Md5(originalResource)}\" /></root>");
            byte[] originalIndex = File.ReadAllBytes(index);
            var icons = ModLab.Icons(lab.Scripts);
            Check(icons.Single(x => x.Key == "物品.小还丹").Preview() == null, "缺少圖檔的副本仍可列出映射");
            File.WriteAllBytes(input, image[..^12]);
            Reject(() => lab.PreviewIconImport(input, "小还丹"), "截斷的 PNG 不可匯入");
            File.WriteAllBytes(input, image);
            var plan = lab.PreviewIconImport(input, "小还丹");
            Check(plan.Key != "物品.小还丹" && plan.Width == 3 && plan.Height == 2, "預覽須避免覆蓋原鍵並核對實際尺寸");
            Check(!Directory.Exists(folder) && !Directory.Exists(lab.IconHistory), "確認前不可寫入副本");
            string destination = Path.Combine(lab.Module, plan.Receipt.Url);

            File.AppendAllText(input, " ");
            Reject(() => lab.ImportIcon(plan), "來源圖案變更時不可匯入");
            File.WriteAllBytes(input, image);
            File.AppendAllText(index, " ");
            Reject(() => lab.ImportIcon(plan), "預覽後索引變動應停止");
            Check(File.ReadAllBytes(index).Length == originalIndex.Length + 1, "不可覆蓋外部索引");
            File.WriteAllBytes(index, originalIndex);
            using (File.OpenRead(resource))
                Reject(() => lab.ImportIcon(plan), "最後一張表被占用時不可部分提交");
            Check(!File.Exists(destination) && originalIndex.SequenceEqual(File.ReadAllBytes(index))
                && originalResource.SequenceEqual(File.ReadAllBytes(resource)), "匯入失敗須復原圖檔與索引");

            string backup = lab.ImportIcon(plan);
            Check(File.Exists(backup) && lab.ImportIcon(plan) == backup, "同一請求重試不應重複登記");
            var added = ModLab.Icons(lab.Scripts).Single(x => x.Key == plan.Key);
            Check(added.Preview() is { PixelWidth: 3, PixelHeight: 2, IsFrozen: true }
                && image.SequenceEqual(File.ReadAllBytes(destination)), "匯入後須能解碼原圖");
            var resourceRow = GameXml.Load(resource).Elements("resource").Single(x => x.Attr("key") == plan.Key);
            Check(resourceRow.Attr("value") + ".png" == plan.Receipt.Url, "資源表需省略圖檔副檔名");
            var entries = GameXml.Load(index).Elements("data").ToArray();
            var indexed = entries.Single(x => x.Attr("url") == plan.Receipt.Url);
            Check(indexed.Attr("w") == "3" && indexed.Attr("h") == "2" && indexed.Attr("hash") == Md5(image)
                && entries.Single(x => x.Attr("url") == "Scripts/resource.xml").Attr("hash") == Md5(File.ReadAllBytes(resource)),
                "索引需包含實際尺寸、圖檔及資源表 MD5");
            Check(originalItems.SequenceEqual(File.ReadAllBytes(items)), "匯入不能自動改寫道具表");
            string old = Path.Combine(folder, "danyao.jpg");
            File.WriteAllBytes(old, image);
            Check(ModLab.Icons(lab.Scripts).Single(x => x.Key == "物品.小还丹").Preview()?.PixelWidth == 3,
                "原圖示可依圖檔內容解碼");

            var restore = lab.PreviewIconRestore(backup);
            var table = new WorkshopTable(lab.Scripts, WorkshopDefinition.Items);
            var design = new WorkshopDraft(1, "items.xml", table.SourceSha256, "小还丹", null, new() { ["pic"] = plan.Key });
            string previous = lab.Apply(design);
            Reject(() => lab.RestoreIcon(restore), "預覽後道具引用已變更");
            Reject(() => lab.PreviewIconRestore(backup), "仍使用圖示的道具必須先解除引用");
            string reverse = lab.Restore(previous);
            restore = lab.PreviewIconRestore(backup);
            byte[] installedResource = File.ReadAllBytes(resource), installedIndex = File.ReadAllBytes(index);
            File.AppendAllText(destination, " ");
            Reject(() => lab.RestoreIcon(restore), "外部修改圖檔時不可還原");
            Check(File.ReadAllBytes(destination).Length == image.Length + 1, "保留外部圖片");
            File.WriteAllBytes(destination, image);
            string savedResource = Path.Combine(lab.IconHistory, plan.Receipt.Id + ".resource.xml");
            File.AppendAllText(savedResource, " ");
            Reject(() => lab.RestoreIcon(restore), "備份變更時不可還原");
            File.WriteAllBytes(savedResource, originalResource);
            using (File.OpenRead(destination))
                Reject(() => lab.RestoreIcon(restore), "圖檔被占用時須撤回先前的表格變更");
            Check(installedResource.SequenceEqual(File.ReadAllBytes(resource)) && installedIndex.SequenceEqual(File.ReadAllBytes(index)),
                "還原失敗後仍須保留已登記的兩張表");
            lab.RestoreIcon(restore);
            Reject(() => lab.Restore(reverse), "舊設計不能引用已撤回的圖示");
            Reject(() => lab.RestoreIcon(restore), "已撤回的圖示不可重複撤回");
            Check(!File.Exists(destination) && image.SequenceEqual(File.ReadAllBytes(old)), "撤回不得移除其他圖示");

            // 模擬寫完圖檔與索引、資源表尚未發布就中斷。
            File.WriteAllBytes(destination, image);
            File.WriteAllBytes(index, installedIndex);
            var reopened = ModLab.FromScripts(lab.Scripts)!;
            var interrupted = reopened.PreviewIconRestore(backup);
            Check(interrupted.Applied == 2, "重開後應辨認部分套用");
            reopened.RestoreIcon(interrupted);
            Check(!File.Exists(destination) && originalIndex.SequenceEqual(File.ReadAllBytes(index))
                && originalResource.SequenceEqual(File.ReadAllBytes(resource)) && originalItems.SequenceEqual(File.ReadAllBytes(items)),
                "圖檔與兩張登記表應精確復原");
            Check(slots.All(x => x.Value.SequenceEqual(File.ReadAllBytes(x.Key))), "共用進度與各槽應保持不變");
            Console.WriteLine("圖示預覽、PNG 登記、占用回復、引用阻擋及中斷還原通過");
        }
        finally { temp.Delete(true); }
        RunInstalled(module);
    }

    private static void RunInstalled(string module)
    {
        var temp = Directory.CreateTempSubdirectory("JinYongX-Installed-Icons-");
        try
        {
            string installed = Path.Combine(temp.FullName, "gamedata", "modcache", "SSWS");
            string scripts = Directory.CreateDirectory(Path.Combine(installed, "Scripts")).FullName;
            string images = Directory.CreateDirectory(Path.Combine(installed, "Items")).FullName;
            string saves = Directory.CreateDirectory(Path.Combine(installed, "saves")).FullName;
            string slot = Path.Combine(saves, "save0"), other = Path.Combine(saves, "save1");
            string[] samples = MainWindow.FindSlots(module);
            File.Copy(samples[0], slot);
            File.Copy(samples.ElementAtOrDefault(1) ?? samples[0], other);
            File.Copy(module + ".xml", installed + ".xml");
            File.Copy(Path.Combine(module, "moddata.xml"), Path.Combine(installed, "moddata.xml"));
            File.Copy(Path.Combine(module, "Scripts", "items.xml"), Path.Combine(scripts, "items.xml"));
            File.WriteAllText(Path.Combine(temp.FullName, GameLab.ExecutableName), "測試用辨識檔");
            var untouched = Directory.GetFiles(saves).Append(Path.Combine(installed, "moddata.xml"))
                .Append(Path.Combine(scripts, "items.xml")).ToDictionary(path => path, File.ReadAllBytes);

            string original = Path.Combine(images, "original.jpg"), resource = Path.Combine(scripts, "resource.xml");
            string index = Path.Combine(installed, "index.xml"), community = Path.Combine(temp.FullName, "community.gif");
            var originalFrame = BitmapFrame.Create(BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null, new byte[16], 8));
            var communityFrame = BitmapFrame.Create(BitmapSource.Create(5, 4, 96, 96, PixelFormats.Bgra32, null, new byte[80], 20));
            SaveImage(original, new JpegBitmapEncoder(), originalFrame);
            SaveImage(community, new GifBitmapEncoder(), communityFrame);
            SaveImage(Path.Combine(images, "missing.png"), new PngBitmapEncoder(), communityFrame);
            byte[] originalImage = File.ReadAllBytes(original);
            const string key = "物品.小还丹";
            File.WriteAllText(resource, $"""
                <root>
                  <resource key="{key}" value="Items/original" note="保留" />
                  <resource key="物品.共用" value="Items/original" />
                  <resource key="物品.待補登" value="Items/missing" />
                </root>
                """);
            byte[] beforeResource = File.ReadAllBytes(resource);
            File.WriteAllText(index, $"""
                <root>
                  <data url="Items/original.jpg" hash="{Md5(originalImage)}" w="2" h="2" />
                  <data url="Scripts/resource.xml" hash="{Md5(beforeResource)}" />
                </root>
                """);
            byte[] beforeIndex = File.ReadAllBytes(index);
            var lab = ModLab.OpenInstalled(new SaveStore(slot));
            Check(lab.IsInstalled && ModLab.FromScripts(scripts) == null, "原遊戲入口須由實際槽位開啟");
            Check(ModLab.Icons(scripts).Single(icon => icon.Key == key).Preview()?.PixelWidth == 2, "原始 JPEG 須可預覽");
            var indexPlan = lab.PreviewMissingIcons();
            var plan = lab.PreviewIconReplacement(community, key);
            Check(plan.Receipt.Replaces == "Items/original" && plan.Width == 5 && plan.Height == 4
                && plan.Summary.Contains("各個存檔槽") && !Directory.Exists(lab.IconHistory), "預覽應列出共享影響、圖示差異，且不寫入");
            string backup = lab.ImportIcon(plan);
            string custom = Path.Combine(installed, plan.Receipt.Url);
            byte[] imported = File.ReadAllBytes(custom), updatedIndex = File.ReadAllBytes(index);
            Check(WorkshopIcon.Decode(imported, true).PixelWidth == 5 && lab.ImportIcon(plan) == backup,
                "原遊戲 GIF 應轉為 PNG，重送仍使用同一收據");
            var entries = GameXml.Load(resource).Elements("resource").ToArray();
            Check(entries[0].Attr("value") == plan.Receipt.Value && entries[0].Attr("note") == "保留" &&
                  entries[1].Attr("value") == "Items/original" && originalImage.SequenceEqual(File.ReadAllBytes(original)),
                "替換映射應保留同圖的其他鍵、自訂欄位及原圖檔");
            var acrossSlots = ModLab.OpenInstalled(new SaveStore(other));
            acrossSlots.RestoreIcon(acrossSlots.PreviewIconRestore(backup));
            Check(beforeResource.SequenceEqual(File.ReadAllBytes(resource)) && beforeIndex.SequenceEqual(File.ReadAllBytes(index)),
                "換槽仍須可用同一收據復原共享圖示");

            // 在提交圖檔及索引之後中斷，保留實際產生的收據與原始備份。
            File.WriteAllBytes(custom, imported);
            File.WriteAllBytes(index, updatedIndex);
            string pending = Path.Combine(lab.IconHistory, "pending-icon.json");
            File.WriteAllBytes(pending, JsonSerializer.SerializeToUtf8Bytes(new { plan.Receipt.Lab, plan.Receipt.Id }));
            Reject(() => acrossSlots.PreviewIconImport(original, "另一圖示"), "圖示操作不得交錯寫入");
            Reject(() => acrossSlots.RegisterMissingIcons(indexPlan), "圖示部分寫入時不得補登索引");
            var interrupted = acrossSlots.PreviewIconRestore(backup);
            Check(interrupted.Applied == 2, "須辨識已套用的兩個檔案");
            acrossSlots.RestoreIcon(interrupted);
            Check(!File.Exists(pending) && !File.Exists(custom), "還原後應移除中斷紀錄和匯入圖檔");

            var jpeg = lab.PreviewIconImport(original, "測試 JPEG");
            string jpegReceipt = lab.ImportIcon(jpeg);
            Check(WorkshopIcon.Decode(File.ReadAllBytes(Path.Combine(installed, jpeg.Receipt.Url)), true).PixelWidth == 2,
                "原遊戲 JPEG 應轉為 PNG");
            lab.RestoreIcon(lab.PreviewIconRestore(jpegReceipt));
            string invalid = Path.Combine(temp.FullName, "invalid.webp");
            File.WriteAllBytes(invalid, originalImage);
            Reject(() => lab.PreviewIconImport(invalid, "測試 WebP"), "副檔名與內容不符時須拒絕");

            Check(indexPlan.Count == 1, "原遊戲須列出可補登的實體圖檔");
            string indexReceipt = lab.RegisterMissingIcons(indexPlan);
            Check(GameXml.Load(index).Elements("data").Any(row => row.Attr("url") == "Items/missing.png"), "原遊戲應可補登索引");
            lab.RestoreIconIndex(indexReceipt);
            Check(beforeResource.SequenceEqual(File.ReadAllBytes(resource)) && beforeIndex.SequenceEqual(File.ReadAllBytes(index)) &&
                untouched.All(pair => pair.Value.SequenceEqual(File.ReadAllBytes(pair.Key))), "原遊戲圖示還原須保留槽位、共用紀錄與道具定義");
            Console.WriteLine("原遊戲圖示替換、GIF／JPEG 轉檔、跨槽還原、中斷鎖定及補登通過");
        }
        finally { temp.Delete(true); }
    }

    private static void SaveImage(string path, BitmapEncoder encoder, BitmapFrame frame)
    {
        encoder.Frames.Add(frame);
        using var file = File.Create(path);
        encoder.Save(file);
    }

    private static string Md5(byte[] bytes) => Convert.ToHexString(MD5.HashData(bytes)).ToLowerInvariant();

    private static void Reject(Action action, string message)
    {
        try { action(); }
        catch (Exception error) when (GameXml.Expected(error)) { return; }
        throw new InvalidOperationException(message);
    }
}
