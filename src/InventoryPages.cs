using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;
using static JinYongX.CharacterEdits;
using static JinYongX.Rules;

namespace JinYongX;

public partial class MainWindow
{
    private int category;
    private bool heldOnly;
    private SaveStore? chestStore;
    private string chestQuery = "", chestCapacity = "";
    private sealed record InventoryRow(string Name, int Index, string Title)
    {
        public override string ToString() => Title;
    }

    private static string Effects(XElement item) =>
        string.Join("　", item.Elements("t").Select(t => $"{t.Attr("name")} {t.Attr("argvs")}"));

    private void ShowItems()
    {
        if (!ReferenceEquals(chestStore, store))
        {
            chestStore = store;
            chestQuery = chestCapacity = "";
        }
        var bag = Save.Elements("i").ToArray();
        var search = Input("搜尋物品", itemQuery, 194);
        var categories = Books.Items.Values.Select(Catalog.Category).Distinct().ToArray();
        var filter = Choices("物品分類", new[] { "全部分類" }.Concat(categories), 143, Math.Min(category, categories.Length));
        var held = new CheckBox { Content = "只看背包", IsChecked = heldOnly, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0,0,16,0) };
        var list = List("背包與圖鑑", 202);
        var detail = Stack();
        var stats = Hint("");
        void Choose()
        {
            detail.Children.Clear();
            if (list.SelectedItem is not InventoryRow option)
            {
                detail.Children.Add(Hint("沒有符合的項目，請調整搜尋或確認圖鑑。"));
                return;
            }
            itemName = option.Name;
            itemRow = option.Index;
            var row = itemRow >= 0 ? bag[itemRow] : null;
            var def = Books.Items.GetValueOrDefault(itemName);
            var gear = Catalog.IsGear(def);
            var before = row?.Attr("c") ?? "0";
            detail.Children.Add(Label(GameXml.Traditional(Books.Explain(itemName))));
            if (row?.HasElements == true) detail.Children.Add(Hint("單件附加　" + Effects(row)));
            if (!Catalog.MayAdd(def))
            {
                detail.Children.Add(Warning("此物品屬於任務、場景、特殊或未知類別，保留原狀。"));
                return;
            }
            var actions = Row();
            var preview = Warning("");
            if (!gear && row?.HasElements != true)
            {
                var mode = Mode();
                var count = Input("物品數量", row == null ? "1" : before, 120);
                int Count() => Target(before, count.Text, mode.SelectedIndex, 1);
                Watch(preview, () => $"背包　{itemName}　{before} → {Count()}　不觸發任務或購買紀錄。", count, mode);
                actions = Row(mode, count, ActionButton(row == null ? "加入背包" : "修改數量",
                    () => Stage(Item(Save, Books, itemName, itemRow, Count())), true));
            }
            if (gear)
            {
                actions.Children.Add(ActionButton("新增一件原品", () =>
                {
                    var edit = Item(Save, Books, itemName, -1, 1);
                    itemRow = bag.Length;
                    gearRow = -1;
                    Stage(edit);
                }, true));
                preview.Text = "新增的原品不複製目前詞綴，加入後仍留在背包。";
                if (row != null) actions.Children.Add(ActionButton("換裝與詞綴", () =>
                {
                    gearRow = itemRow;
                    wornSelected = false;
                    ShowPage(3);
                }));
            }
            if (row != null) actions.Children.Add(ActionButton("移除本筆", () =>
            {
                var change = Item(Save, Books, itemName, itemRow, 0);
                Check(Confirm("從背包草稿移除", change.ToString() + "\n要加入變更嗎？"), "已取消，背包未變動。");
                gearRow = itemRow = -1;
                Stage(change);
            }));
            detail.Children.Add(actions);
            detail.Children.Add(preview);
            if (row != null) detail.Children.Add(ChestTransferControls(option, row, true));
        }
        var entries = new List<InventoryRow>();
        var heldNames = new HashSet<string>();
        for (int i = 0; i < bag.Length; i++)
        {
            var name = bag[i].Attr("n");
            heldNames.Add(name);
            var type = Books.Items.TryGetValue(name, out var def) ? Catalog.Category(def) : "未知";
            entries.Add(new(name, i, $"背包 {i+1:00}　{type}　{GameXml.Traditional(name)}　× {bag[i].Attr("c")}　{(bag[i].HasElements ? "◆ 單件附加" : "")}"));
        }
        foreach (var (name, item) in Books.Items.Where(p => !heldNames.Contains(p.Key)))
            entries.Add(new(name, -1, $"圖鑑　{Catalog.Category(item)}　{GameXml.Traditional(name)}"));
        void Filter()
        {
            itemQuery = search.Text;
            heldOnly = held.IsChecked == true;
            category = filter.SelectedIndex;
            var results = entries.Where(r => (!heldOnly || r.Index >= 0)
                && (category <= 0 || Books.Items.TryGetValue(r.Name, out var d) && Catalog.Category(d) == categories[category-1])
                && GameXml.Matches(r.Name, itemQuery)).ToArray();
            list.ItemsSource = results;
            list.SelectedIndex = Math.Max(0, Array.FindIndex(results, r => r.Name == itemName && r.Index == itemRow));
            if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem);
            stats.Text = $"顯示 {results.Length} 筆";
            Choose();
        }
        search.TextChanged += (_, _) => Filter();
        filter.SelectionChanged += (_, _) => Filter();
        held.Click += (_, _) => Filter();
        list.SelectionChanged += (_, _) => Choose();
        Filter();
        Card($"背包 {bag.Length} 筆　／　物品定義 {Books.Items.Count} 筆",
            Row(Label("搜尋"), search, filter, held, stats), list, detail);
        ShowChest();
        Card("自創道具與同款參數", Hint("工作室可試放新品、查各槽與備份引用或匯出測試表。要將新品加入副本背包，請先在工作室選「隔離套用」。"),
            ActionButton("開啟工作室", OpenWorkshop));
    }

    private void ShowChest()
    {
        var items = Save.Elements(Chest.Rows).ToArray();
        var query = Input("搜尋儲物箱", chestQuery, 190);
        var list = List("儲物箱物品", 113);
        var detail = Stack();
        var count = Hint("");
        long? occupied = Chest.Occupied(Save);
        var rows = items.Select((item, i) =>
        {
            string name = item.Attr("n");
            string amount = Chest.Quantity(item)?.ToString() ?? "數量不明";
            string title = name.Length == 0 ? "名稱缺漏" : GameXml.Traditional(name);
            return new InventoryRow(name, i, $"儲物箱 {i+1:00}　{title}　× {amount}　{(item.HasElements ? "◆ 附加資料" : "")}");
        }).ToArray();
        void Filter()
        {
            chestQuery = query.Text;
            var selected = list.SelectedItem as InventoryRow;
            var results = rows.Where(r => GameXml.Matches(r.Name, chestQuery)).ToArray();
            list.ItemsSource = results;
            count.Text = $"顯示 {results.Length}／{rows.Length} 筆　｜　"
                + (occupied is long total ? $"箱內合計 {total} 件" : "箱內總件數不明");
            if (results.Length > 0) list.SelectedIndex = Math.Max(0, Array.IndexOf(results, selected));
            else ShowSelected();
        }
        void ShowSelected()
        {
            detail.Children.Clear();
            if (list.SelectedItem is not InventoryRow row)
            {
                detail.Children.Add(Hint(items.Length == 0
                    ? "本槽儲物箱目前沒有物品。可從上方選擇背包物品存入。"
                    : "未找到箱內物品，請調整搜尋。"));
                return;
            }
            var item = items[row.Index];
            var effects = Effects(item);
            detail.Children.Add(Hint($"原文鍵　{row.Name}　｜　{GameXml.Traditional(Books.Explain(row.Name))}"
                + (effects.Length == 0 ? "" : $"\n單件附加　{effects}")));
            detail.Children.Add(ChestTransferControls(row, item, false));
        }
        query.TextChanged += (_, _) => Filter();
        list.SelectionChanged += (_, _) => ShowSelected();
        Filter();
        Card("儲物箱", Row(Label("搜尋箱內物品"), query, count), list, detail,
            Hint("目前只做過檔案層測試。請先另存副本，並在遊戲內讀取進度核對。"));
    }

    private StackPanel ChestTransferControls(InventoryRow selected, XElement row, bool toChest)
    {
        var source = Save;
        var catalog = Books;
        var amount = Input(toChest ? "存入數量" : "取回數量", "1", 64);
        amount.IsReadOnly = Catalog.IsGear(catalog.Items.GetValueOrDefault(selected.Name));
        var capacity = toChest ? Input("儲物箱總容量", chestCapacity, 80) : null;
        var preview = Hint("");
        Change Build(int quantity, int? limit)
        {
            Check(ReferenceEquals(source, Save), "草稿已變動，請重新選擇物品。");
            return Chest.Transfer(source, catalog, toChest, selected.Index, quantity, limit);
        }
        int? Limit() => string.IsNullOrWhiteSpace(capacity?.Text) ? null : Number(capacity.Text, 1);
        var apply = ActionButton(toChest ? "存入儲物箱" : "取回背包", () =>
        {
            var change = Build(Number(amount.Text, 1), Limit());
            double offset = Scroller.VerticalOffset;
            Stage(change);
            Scroller.ScrollToVerticalOffset(offset);
        });
        void Update()
        {
            try
            {
                int quantity = Number(amount.Text, 1);
                int? limit = Limit();
                var move = Build(quantity, limit);
                long? used = Chest.Occupied(source);
                string usage = used is long total
                    ? $"\n箱內合計 {total} → {total + (toChest ? quantity : -quantity)} 件"
                        + (limit == null ? "" : $"／容量 {limit} 件")
                    : "";
                preview.Text = GameXml.Traditional(move.Summary) + usage
                    + "\n加入草稿後可撤銷。檔案層已驗證，遊戲內待確認。";
                apply.IsEnabled = true;
            }
            catch (Exception ex) when (GameXml.Expected(ex))
            {
                preview.Text = ex.Message;
                apply.IsEnabled = false;
            }
        }
        amount.TextChanged += (_, _) => Update();
        var controls = Row(Label(toChest ? "存入數量" : "取回數量"), amount);
        if (capacity != null)
        {
            capacity.TextChanged += (_, _) =>
            {
                chestCapacity = capacity.Text;
                Update();
            };
            controls.Children.Add(Label("遊戲顯示的儲物箱總容量"));
            controls.Children.Add(capacity);
        }
        controls.Children.Add(apply);
        Update();
        return Stack(controls, preview);
    }

    private sealed record GearRow(bool Worn, int Number, XElement Node)
    {
        public override string ToString() =>
            $"{(Worn ? "身上" : "背包")} {Number+1:00}　{GameXml.Traditional(Node.Attr("n"))}　｜　{Node.Elements("t").Count()} 條附加";
    }

    private void ShowGear()
    {
        var gear = Person.Elements("e").Select((n,i) => new GearRow(true, i, n))
            .Concat(Save.Elements("i").Select((n,i) => new GearRow(false,i,n))
                .Where(g => Catalog.IsGear(Books.Items.GetValueOrDefault(g.Node.Attr("n"))))).ToArray();
        var list = List("裝備清單", 134);
        list.ItemsSource = gear;
        list.SelectedIndex = Math.Max(0, Array.FindIndex(gear, g => g.Worn == wornSelected && g.Number == gearRow));
        if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem);
        list.Loaded += (_, _) => { if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem); };
        var panel = Stack();
        void Show()
        {
            panel.Children.Clear();
            if (list.SelectedItem is not GearRow chosen)
            {
                panel.Children.Add(Hint("背包與身上沒有可辨識裝備。請先從背包圖鑑加入一件裝備。"));
                return;
            }
            wornSelected = chosen.Worn;
            gearRow = chosen.Number;
            string name = chosen.Node.Attr("n");
            panel.Children.Add(Hint(GameXml.Traditional(Books.Explain(name))));
            Change? move = null;
            try { move = Equip(Save, Books, actor, chosen.Number, !chosen.Worn); }
            catch (Exception e) when (GameXml.Expected(e)) { panel.Children.Add(Warning(e.Message)); }
            if (move != null)
            {
                panel.Children.Add(Row(ActionButton(chosen.Worn ? "卸回背包" : "穿戴", () =>
                {
                    gearRow = itemRow = -1;
                    Stage(move);
                }, true), Label(move.Summary)));
            }
            if (chosen.Worn)
            {
                panel.Children.Add(Hint($"單件附加　{Effects(chosen.Node)}\n若要改詞綴，請先卸回背包，再選中該件裝備。"));
                return;
            }
            var affixes = chosen.Node.Elements("t").ToArray();
            string[] keys = ["attack","defence","mingzhong","attribute","talent","powerup_skill","powerup_internalskill"];
            var affix = Choices("單件詞綴", new[] { "＋ 新增詞綴" }.Concat(affixes.Select((t, i) =>
                $"{i+1}　{t.Attr("name")}　{t.Attr("argvs")}")), 274, affixes.Length == 0 ? 0 : 1);
            var type = Choices("詞綴類別", ["攻擊","防禦","命中","屬性","天賦","外功加成","內功加成"], 146);
            var edit = Stack();
            void UpdateParameters(string? previous = null)
            {
                edit.Children.Clear();
                if (type.SelectedIndex < 0) { edit.Children.Add(Hint("未辨識此詞綴。請保留原文。")); return; }
                string effect = keys[type.SelectedIndex];
                string[] parts = (previous ?? "").Split(',');
                bool pair = effect is "attack" or "defence" or "mingzhong";
                bool noSecond = effect is "talent" or "mingzhong";
                IEnumerable<string> available = effect switch
                {
                    "talent" => Books.Talents.Keys,
                    "attribute" => Books.Attributes,
                    "powerup_skill" => Books.Skills["sk"].Keys,
                    "powerup_internalskill" => Books.Skills["i"].Keys,
                    _ => []
                };
                var choices = available.ToArray();
                var pick = Choices("詞綴對象", choices, 183, previous == null ? 0 : Array.IndexOf(choices, parts[0]));
                var first = Input("效果參數一", previous == null ? "0" : parts[0], 91);
                var second = Input("效果參數二", parts.ElementAtOrDefault(1) ?? "0", 91);
                string Args() => (pair ? first.Text : pick.SelectedItem as string ?? "") + "," + (noSecond ? "" : second.Text);
                var inputs = Row(Label(pair ? "參數一" : "對象"), pair ? first : pick);
                if (!noSecond) { inputs.Children.Add(Label(pair ? "參數二" : "數值")); inputs.Children.Add(second); }
                var preview = Warning("");
                Change Edit(bool remove) => Affix(Save, Books, chosen.Number, affix.SelectedIndex - 1, effect, Args(), remove);
                Watch(preview, () => Edit(false).Summary, first, second, pick);
                inputs.Children.Add(ActionButton("套用詞綴", () => Stage(Edit(false)), true));
                if (affix.SelectedIndex > 0) inputs.Children.Add(ActionButton("移除詞綴", () => Stage(Edit(true))));
                edit.Children.Add(inputs);
                edit.Children.Add(preview);
            }
            void SelectAffix()
            {
                var t = affix.SelectedIndex > 0 ? affixes[affix.SelectedIndex-1] : null;
                type.SelectedIndex = t == null ? 0 : Array.IndexOf(keys, t.Attr("name"));
                UpdateParameters(t?.Attr("argvs"));
            }
            affix.SelectionChanged += (_, _) => SelectAffix();
            type.SelectionChanged += (_, _) => UpdateParameters();
            SelectAffix();
            panel.Children.Add(Label("單件詞綴", 17, "#15584D", true));
            panel.Children.Add(Row(affix, type));
            panel.Children.Add(edit);
            panel.Children.Add(Hint("只修改所選裝備的附加效果。參數採存檔原始單位，實際加成與可用條數待驗證。"));
        }
        list.SelectionChanged += (_, _) => Show();
        Show();
        Card($"{Identity(Person)}　｜　穿戴與背包裝備", list, panel);
    }
}
