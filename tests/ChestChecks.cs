using System.IO;
using System.Text;
using System.Xml.Linq;
using static JinYongX.Rules;

namespace JinYongX;

internal static class ChestChecks
{
    private const string Medicine = "小还丹", Bracelet = "银手镯";

    internal static void Run(string module)
    {
        string path = Path.Combine(module, "saves", "save0");
        byte[] original = File.ReadAllBytes(path);
        var catalog = new Catalog(Path.Combine(module, "Scripts"), Path.Combine(module, "moddata.xml"));
        var root = new SaveDraft(original).Root;
        XElement otherKey = new(Chest.Rows, new XAttribute("n", "小還丹"), new XAttribute("c", 2),
            new XAttribute("mod", "保留"));
        XElement otherGear = Item(Chest.Rows, Bracelet, 1, new XElement("t", new XAttribute("name", "attack"),
            new XAttribute("argvs", "7,3"), new XAttribute("lv", -1)));
        root.Add(Item(Chest.Rows, Medicine, 14), otherKey, otherGear);
        byte[] fixture = Encode(root);
        var draft = new SaveDraft(fixture);
        int bagMedicine = Index(draft.Root, "i", Medicine);
        var move = Chest.Transfer(draft.Root, catalog, true, bagMedicine, 3, 20);
        Check(move.Summary.Contains("背包 8 → 5") && move.Summary.Contains("儲物箱 14 → 17")
            && !draft.Dirty && Chest.Occupied(draft.Root) == 17, "預覽應顯示兩邊的原值與新值");
        draft.Apply(move);
        Check(Chest.Occupied(draft.Root) == 20 && Count(draft.Root, "i", Medicine) == 5
            && Count(draft.Root, Chest.Rows, Medicine) == 17, "部分存入應合併目的堆疊且剛好用滿容量");
        draft.Apply(Chest.Transfer(draft.Root, catalog, false, Index(draft.Root, Chest.Rows, Medicine), 17));
        var roundTrip = new SaveDraft(draft.Encode()).Root;
        Check(Count(roundTrip, "i", Medicine) == 22 && Find(roundTrip, Chest.Rows, Medicine) == null
            && Chest.Occupied(roundTrip) == 3 && XNode.DeepEquals(Find(roundTrip, Chest.Rows, "小還丹"), otherKey)
            && XNode.DeepEquals(Find(roundTrip, Chest.Rows, Bracelet), otherGear)
            && roundTrip.Elements("Roles").SequenceEqual(root.Elements("Roles"), XNode.EqualityComparer),
            "全部取回後應移除零件數來源，保留不同原文鍵、未選裝備和角色");
        Reject(() => draft.Remove(0), "後續操作依賴");
        Check(XNode.DeepEquals(draft.Root, roundTrip) && draft.Changes.Count == 2, "相依撤銷失敗須保留兩筆草稿");
        draft.Remove(1);
        draft.Remove(0);
        Check(!draft.Dirty && draft.Encode().SequenceEqual(fixture), "撤銷後須回到原始位元組");

        var gear = new SaveDraft(fixture);
        XElement sourceGear = Find(gear.Root, "i", Bracelet)!;
        gear.Apply(Chest.Transfer(gear.Root, catalog, true, Index(gear.Root, "i", Bracelet), 1, 30));
        var moved = gear.Root.Elements(Chest.Rows).Last();
        Check(Find(gear.Root, "i", Bracelet) == null && XNode.DeepEquals(new XElement(sourceGear) { Name = Chest.Rows }, moved)
            && XNode.DeepEquals(Find(gear.Root, Chest.Rows, Bracelet), otherGear), "存入單件裝備應保留所有詞綴及同款對照");
        gear.Apply(Chest.Transfer(gear.Root, catalog, false, gear.Root.Elements(Chest.Rows).Count() - 1, 1));
        var gearReopened = new SaveDraft(gear.Encode()).Root;
        Check(XNode.DeepEquals(Find(gearReopened, "i", Bracelet), sourceGear)
            && XNode.DeepEquals(Find(gearReopened, Chest.Rows, Bracelet), otherGear), "取回後應保留原裝備詞綴");

        var empty = new SaveDraft(original);
        Check(Chest.Occupied(empty.Root) == 0, "原槽應為空箱");
        empty.Apply(Chest.Transfer(empty.Root, catalog, true, Index(empty.Root, "i", Medicine), 8, 8));
        Check(Find(empty.Root, "i", Medicine) == null && Count(empty.Root, Chest.Rows, Medicine) == 8,
            "空箱可新增堆疊，完整移動會移除來源");
        empty.Apply(Chest.Transfer(empty.Root, catalog, false, 0, 1));
        Check(Count(empty.Root, "i", Medicine) == 1 && Count(empty.Root, Chest.Rows, Medicine) == 7,
            "空背包目的列應新增，儲物箱仍保留剩餘數量");

        CheckLimitsAndUnknowns(root, catalog);
        var stale = new SaveDraft(fixture);
        var planned = Chest.Transfer(stale.Root, catalog, true, bagMedicine, 1, 18);
        stale.Apply(new Change("對照", "變更目的堆疊", x => Find(x, Chest.Rows, Medicine)!.SetAttributeValue("c", 13)));
        XElement before = new(stale.Root);
        Reject(() => stale.Apply(planned), "同款資料變動");
        Check(stale.Changes.Count == 1 && XNode.DeepEquals(before, stale.Root), "衝突後不可留下部分移動");
        stale.Reset();
        stale.Apply(new Change("對照", "其他列佔用容量", x => Find(x, Chest.Rows, "小還丹")!.SetAttributeValue("c", 3)));
        Reject(() => stale.Apply(planned), "最多可存入 0 件");
        Check(Count(stale.Root, "i", Medicine) == 8 && Count(stale.Root, Chest.Rows, Medicine) == 14
            && original.SequenceEqual(File.ReadAllBytes(path)), "容量衝突不得修改來源或落盤");
    }

    private static void CheckLimitsAndUnknowns(XElement fixture, Catalog catalog)
    {
        var save = new XElement(fixture);
        int medicine = Index(save, "i", Medicine);
        int bracelet = Index(save, "i", Bracelet);
        Reject(() => Chest.Transfer(save, catalog, true, medicine, 1), "填入遊戲畫面");
        Reject(() => Chest.Transfer(save, catalog, true, medicine, 1, 17), "最多可存入 0 件");
        Reject(() => Chest.Transfer(save, catalog, true, medicine, 3, 19), "最多可存入 2 件");
        Reject(() => Chest.Transfer(save, catalog, true, medicine, 0, 30), "移動數量");
        Reject(() => Chest.Transfer(save, catalog, true, medicine, 9, 30), "移動數量");
        var chestMedicine = Find(save, Chest.Rows, Medicine)!;
        chestMedicine.SetAttributeValue("c", 0);
        Reject(() => Chest.Transfer(save, catalog, false, Index(save, Chest.Rows, Medicine), 1), "來源數量");
        Reject(() => Chest.Transfer(save, catalog, true, medicine, 1, 30), "堆疊的數量無效");
        chestMedicine.SetAttributeValue("c", 999998);
        var atLimit = new XElement(save);
        Chest.Transfer(save, catalog, true, medicine, 1, 1000002).Edit(atLimit);
        Check(Count(atLimit, Chest.Rows, Medicine) == 999999, "應允許剛好達到單筆堆疊上限");
        chestMedicine.SetAttributeValue("c", int.MaxValue);
        Reject(() => Chest.Transfer(save, catalog, true, medicine, 1, int.MaxValue), "堆疊最多");
        var bagMedicine = Find(save, "i", Medicine)!;
        bagMedicine.SetAttributeValue("c", int.MaxValue);
        Reject(() => Chest.Transfer(save, catalog, false, Index(save, Chest.Rows, Medicine), 1), "堆疊最多");
        bagMedicine.SetAttributeValue("c", 8);
        Check(Chest.Occupied(save) == (long)int.MaxValue + 3, "儲物箱總件數加總不得溢位");
        Reject(() => Chest.Transfer(save, catalog, true, bracelet, 1, int.MaxValue), "最多可存入 0 件");

        chestMedicine.SetAttributeValue("c", 14);
        var bagGear = Find(save, "i", Bracelet)!;
        bagGear.SetAttributeValue("unknown", "保留");
        Reject(() => Chest.Transfer(save, catalog, true, bracelet, 1, 30), "未知欄位");
        bagGear.Attribute("unknown")!.Remove();
        var duplicate = new XElement(bagGear) { Name = Chest.Rows };
        foreach (var affix in duplicate.Elements("t")) affix.Attribute("lv")?.Remove();
        save.Add(duplicate);
        Reject(() => Chest.Transfer(save, catalog, true, bracelet, 1, 30), "合為一筆");
        duplicate.Remove();
        chestMedicine.Add(new XElement("unknown"));
        Reject(() => Chest.Transfer(save, catalog, true, medicine, 1, 30), "欄位不明");
        chestMedicine.RemoveNodes();
        var another = Find(save, Chest.Rows, "小還丹")!;
        another.SetAttributeValue("c", "未知");
        Reject(() => Chest.Transfer(save, catalog, true, medicine, 1, 30), "無法核對剩餘容量");
        Chest.Transfer(save, catalog, false, Index(save, Chest.Rows, Medicine), 1).Edit(save);
        Check(Count(save, "i", Medicine) == 9 && another.Attr("c") == "未知", "不明的其他列不應影響已知物品取回");
    }

    private static byte[] Encode(XElement root) => Encoding.UTF8.GetBytes(root.ToString(SaveOptions.DisableFormatting));

    private static XElement Item(string container, string name, int count, params XElement[] extras) =>
        new(container, new XAttribute("n", name), new XAttribute("c", count), extras);

    private static XElement? Find(XElement root, string container, string name) =>
        root.Elements(container).FirstOrDefault(x => x.Attr("n") == name);

    private static int? Count(XElement root, string container, string name) =>
        Find(root, container, name) is { } item ? Chest.Quantity(item) : null;

    private static int Index(XElement root, string container, string name) =>
        Array.IndexOf(root.Elements(container).ToArray(), Find(root, container, name));

    private static void Reject(Action action, string expected)
    {
        try { action(); }
        catch (InvalidOperationException error) when (error.Message.Contains(expected, StringComparison.Ordinal)) { return; }
        throw new InvalidOperationException($"儲物箱操作應拒絕，預期包含「{expected}」。");
    }
}
