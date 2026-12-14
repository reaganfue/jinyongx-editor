using System.IO;
using System.Security.Cryptography;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static JinYongX.Rules;

namespace JinYongX;

internal static class IconIndexChecks
{
    public static void Run(string module)
    {
        var temp = Directory.CreateTempSubdirectory("JinYongX-Index-");
        try
        {
            var lab = ModLab.Create(Path.Combine(module, "Scripts"), temp.FullName);
            string folder = Directory.CreateDirectory(Path.Combine(lab.Module, "Items")).FullName;
            string resource = Path.Combine(lab.Scripts, "resource.xml"), index = Path.Combine(lab.Module, "index.xml");
            File.WriteAllText(resource, """
                <root>
                  <resource key="物品.甲" value="Items/a" />
                  <resource key="物品.共用" value="Items/a" />
                  <resource key="物品.乙" value="Items/b" />
                  <resource key="物品.已登記" value="Items/c" />
                  <resource key="物品.衝突" value="Items/d" />
                  <resource key="物品.衝突" value="Items/e" />
                  <resource key="物品.多檔" value="Items/f" />
                  <resource key="物品.損壞" value="Items/bad" />
                  <resource key="物品.缺圖" value="Items/missing" />
                  <resource key="物品.越界" value="Items/../outside" />
                </root>
                """);
            File.WriteAllText(index, "<root><!--保留--><data url=\"Items/c.png\" hash=\"unchanged\" cache=\"true\" /></root>");
            byte[] before = File.ReadAllBytes(index), definitions = File.ReadAllBytes(resource);
            var empty = lab.PreviewMissingIcons();
            Check(empty.Count == 0 && lab.RegisterMissingIcons(empty) == "" && !Directory.Exists(lab.IconHistory),
                "沒有可用圖檔時不得寫入備份");
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(4, 3, 96, 96, PixelFormats.Bgra32, null, new byte[48], 16)));
            using var output = new MemoryStream();
            encoder.Save(output);
            byte[] png = output.ToArray();
            foreach (string name in new[] { "a.png", "b.png", "c.png", "d.png", "e.png", "f.jpg", "f.png" })
                File.WriteAllBytes(Path.Combine(folder, name), png);
            File.WriteAllBytes(Path.Combine(lab.Module, "outside.png"), png);
            File.WriteAllBytes(Path.Combine(folder, "bad.png"), [1, 2, 3]);
            var plan = lab.PreviewMissingIcons();
            Check(plan.Count == 2 && plan.Summary.Contains("Items/a.png") && plan.Summary.Contains("Items/b.png"),
                "只補登兩張未登記且映射唯一的圖檔");
            string image = Path.Combine(folder, "a.png");
            File.WriteAllText(image, "無法解碼");
            Reject(() => lab.RegisterMissingIcons(plan), "確認後圖檔遭修改必須停止");
            File.WriteAllBytes(image, png);
            File.AppendAllText(resource, " ");
            Reject(() => lab.RegisterMissingIcons(plan), "資源表已變動");
            File.WriteAllBytes(resource, definitions);
            using (lab.Lock()) Reject(() => lab.RegisterMissingIcons(plan), "副本鎖必須有效");
            using (File.OpenRead(index)) Reject(() => lab.RegisterMissingIcons(plan), "占用索引不得覆寫");
            Check(before.SequenceEqual(File.ReadAllBytes(index)), "補登失敗不得變動原索引");
            string receipt = lab.RegisterMissingIcons(plan);
            var rows = GameXml.Load(index).Elements("data").ToArray();
            string md5 = Convert.ToHexString(MD5.HashData(png)).ToLowerInvariant();
            Check(rows.Length == 3 && rows[0].Attr("hash") == "unchanged" && rows[0].Attr("cache") == "true" &&
                rows.Skip(1).All(x => x.Attr("hash") == md5 && x.Attr("w") == "4" && x.Attr("h") == "3"),
                "既有登記應保留，新增登記須核對尺寸與 MD5");
            var done = lab.PreviewMissingIcons();
            Check(done.Count == 0 && lab.RegisterMissingIcons(done) == "", "重掃不重複補登");
            byte[] updated = File.ReadAllBytes(index);
            File.AppendAllText(index, " ");
            Reject(() => lab.RestoreIconIndex(receipt), "拒絕覆寫外部修改");
            File.WriteAllBytes(index, updated);
            string backup = Path.ChangeExtension(receipt, ".xml");
            File.AppendAllText(backup, " ");
            Reject(() => lab.RestoreIconIndex(receipt), "拒絕損壞的原索引備份");
            File.WriteAllBytes(backup, before);
            lab.RestoreIconIndex(receipt);
            Check(before.SequenceEqual(File.ReadAllBytes(index)) && definitions.SequenceEqual(File.ReadAllBytes(resource)) &&
                png.SequenceEqual(File.ReadAllBytes(image)), "應精確還原索引並保留圖檔和資源表");
            Reject(() => lab.RestoreIconIndex(receipt), "過期收據不可重做");
            Console.WriteLine("圖示索引批次補登、略過衝突、外部變動與還原通過");
        }
        finally { temp.Delete(true); }
    }

    private static void Reject(Action action, string message)
    {
        try { action(); }
        catch (Exception error) when (GameXml.Expected(error)) { return; }
        throw new InvalidOperationException(message);
    }
}
