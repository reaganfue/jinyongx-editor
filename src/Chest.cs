using System.Globalization;
using System.Xml.Linq;
using static JinYongX.Rules;

namespace JinYongX;

internal static class Chest
{
    public const string Rows = "XiangziItems";
    // V19 的 Load 以 addItem 與 xiangziAddItem 建回兩個容器，兩者均對堆疊增量封頂。
    private const int StackLimit = 999999;

    public static int? Quantity(XElement item) =>
        int.TryParse(item.Attr("c"), NumberStyles.None, CultureInfo.InvariantCulture, out int count) ? count : null;

    public static long? Occupied(XElement save)
    {
        long total = 0;
        foreach (var row in save.Elements(Rows))
        {
            if (Quantity(row) is not int count) return null;
            total += count;
        }
        return total;
    }

    public static Change Transfer(XElement save, Catalog catalog, bool toChest, int index, int amount, int? capacity = null)
    {
        string from = toChest ? "i" : Rows, to = toChest ? Rows : "i";
        string fromLabel = toChest ? "背包" : "儲物箱", toLabel = toChest ? "儲物箱" : "背包";
        var selected = save.Elements(from).ElementAtOrDefault(index)
            ?? throw new InvalidOperationException($"請選擇{fromLabel}中的物品。");
        string name = selected.Attr("n");
        var definition = catalog.Items.GetValueOrDefault(name);
        Check(Catalog.MayAdd(definition), "這件物品的圖鑑、用途或移動規則尚未確認。");
        Check(KnownShape(selected), "物品含未知欄位，保留原列。");
        int originalCount = Quantity(selected) ?? 0;
        Check(originalCount > 0, "來源數量無效，保留原列。");
        Check(amount > 0 && amount <= originalCount, $"移動數量須為 1 到 {originalCount} 件。");
        bool gear = Catalog.IsGear(definition);
        Check(gear ? originalCount == 1 && amount == 1 : !selected.HasElements,
            "限單件裝備或沒有附加資料的道具堆疊。");

        var source = WithName(save, from, name);
        int sourceIndex = Array.IndexOf(source, selected);
        var destination = WithName(save, to, name);
        Check(destination.All(KnownShape), $"{toLabel}有同名稱鍵但欄位不明的物品，無法確認目的列。");
        var selectedAffixes = Affixes(selected).ToArray();
        var matches = destination.Where(row => Affixes(row).SequenceEqual(selectedAffixes)).ToArray();
        Check(!gear || matches.Length == 0, $"{toLabel}已有相同名稱鍵與詞綴的裝備，遊戲讀檔時會將它們合為一筆。");
        Check(matches.Length <= 1, $"{toLabel}已有多筆相同堆疊，無法確認應合併的目的列。");
        var target = matches.SingleOrDefault();
        int destinationIndex = target == null ? -1 : Array.IndexOf(destination, target);
        int destinationCount = 0;
        if (target != null)
        {
            destinationCount = Quantity(target) ?? 0;
            Check(destinationCount > 0, $"{toLabel}同款堆疊的數量無效，保留原列。");
        }
        long result = (long)destinationCount + amount;
        Check(result <= StackLimit, $"{toLabel}這筆堆疊最多 {StackLimit} 件，目前可再放 {Math.Max(0, StackLimit - destinationCount)} 件。");
        if (toChest) CheckCapacity(save, capacity, amount);

        var beforeSource = source.Select(x => new XElement(x)).ToArray();
        var beforeDestination = destination.Select(x => new XElement(x)).ToArray();
        string summary = $"{name} × {amount}　{fromLabel} {originalCount} → {originalCount - amount}　"
            + $"{toLabel} {destinationCount} → {result}" + (gear ? "　保留單件詞綴" : "");
        return new("儲物箱", summary, root =>
        {
            var currentSource = WithName(root, from, name);
            var currentDestination = WithName(root, to, name);
            Check(beforeSource.SequenceEqual(currentSource, XNode.EqualityComparer)
                && beforeDestination.SequenceEqual(currentDestination, XNode.EqualityComparer),
                "來源或目的已有同款資料變動，請重新選擇物品。");
            if (toChest) CheckCapacity(root, capacity, amount);

            var current = currentSource[sourceIndex];
            if (destinationIndex < 0)
            {
                var moved = new XElement(current) { Name = to };
                moved.SetAttributeValue("c", amount);
                var last = root.Elements().LastOrDefault(row => row.Name == to || row.Name == "Roles"
                    || row.Name == "Follows" || toChest && row.Name == "i");
                if (last == null) root.AddFirst(moved);
                else last.AddAfterSelf(moved);
            }
            else currentDestination[destinationIndex].SetAttributeValue("c", (int)result);

            if (originalCount == amount) current.Remove();
            else current.SetAttributeValue("c", originalCount - amount);
        });
    }

    private static XElement[] WithName(XElement save, string container, string name) =>
        save.Elements(container).Where(row => row.Attr("n") == name).ToArray();

    private static void CheckCapacity(XElement save, int? capacity, int amount)
    {
        Check(capacity is > 0, "請填入遊戲畫面顯示的儲物箱總容量。");
        long occupied = Occupied(save) ?? throw new InvalidOperationException("箱內有數量無法辨識的物品，目前無法核對剩餘容量。");
        long available = Math.Max(0, capacity!.Value - occupied);
        Check(amount <= available, $"箱內已放 {occupied}／{capacity} 件，目前最多可存入 {available} 件。");
    }

    private static bool KnownShape(XElement item) =>
        item.Attributes().All(a => a.Name == "n" || a.Name == "c")
        && item.Nodes().All(node => Whitespace(node) || node is XElement t && t.Name == "t"
            && t.Attr("name").Length != 0 && t.Attribute("argvs") != null && t.Nodes().All(Whitespace)
            && t.Attributes().All(a => a.Name == "name" || a.Name == "argvs" || a.Name == "lv")
            && (t.Attribute("lv") == null || int.TryParse(t.Attr("lv"), NumberStyles.Integer, CultureInfo.InvariantCulture, out _)));

    private static bool Whitespace(XNode node) =>
        node.NodeType == System.Xml.XmlNodeType.Text && node is XText text && string.IsNullOrWhiteSpace(text.Value);

    private static IEnumerable<(string Name, string Args, int Level)> Affixes(XElement item) =>
        item.Elements("t").Select(t => (t.Attr("name"), t.Attr("argvs"),
            t.Attribute("lv") == null ? -1 : int.Parse(t.Attr("lv"), CultureInfo.InvariantCulture)));
}
