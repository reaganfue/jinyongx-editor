using System.IO;
using System.Text;
using System.Xml.Linq;
using static JinYongX.Rules;

namespace JinYongX;

internal static class EditChecks
{
    public static void Run(string savesDir, string scriptsDir)
    {
        var established = File.ReadAllBytes(Path.Combine(savesDir, "save0"));
        var early = File.ReadAllBytes(Path.Combine(savesDir, "save2"));
        var catalog = new Catalog(scriptsDir, null);

        CheckCatalog(catalog);
        CheckScalarEdits(established);
        CheckExactEncoding();
        CheckMonthBoundary(established);
        CheckInventory(early, catalog);
        CheckStructuralEncoding(catalog);
        CheckGear(established, catalog);
        CheckSkillsAndTalents(established, catalog);
        CheckUndo(established, catalog);
        CheckInvalidInputs(established, catalog);
        Console.WriteLine("角色、背包、武學與日期的隔離草稿檢查通過（10 組）");
    }

    private static void CheckCatalog(Catalog catalog)
    {
        var medicine = catalog.Items["小还丹"];
        var quest = catalog.Items["闯王军刀"];
        Require(Catalog.Category(medicine) == "消耗品" && Catalog.MayAdd(medicine), "小還丹應可作為消耗品加入。");
        Require(Catalog.Category(quest) == "任務物品" && !Catalog.MayAdd(quest), "闖王軍刀須列為任務物品。");
        Require(Catalog.IsGear(catalog.Items["银手镯"]) && catalog.Explain("银手镯").Contains("飾品"),
            "銀手鐲的共用定義應可查為飾品。");
        Require(catalog.Skills["sk"].ContainsKey("黑沙掌") && catalog.Skills["i"].ContainsKey("基本内功") &&
            catalog.Talents.ContainsKey("武学奇才"), "武學與自身天賦應從對應資料表查得。");
        Require(GameXml.Matches("银手镯", "銀手鐲"), "繁中名稱應能搜尋簡中圖鑑。");
    }

    private static void CheckScalarEdits(byte[] bytes)
    {
        var draft = new SaveDraft(bytes);
        var expected = new XElement(draft.Root);
        Require(!draft.Dirty && draft.Encode().AsSpan().SequenceEqual(bytes), "無變更時須保留完整原始位元組。");
        Require(Role(expected, 1).Attr("name") == "田青文" && Role(expected, 1).Attr("shenfa") == "46", "應以田青文身法 46 作為樣本起點。");

        draft.Apply(Attribute(draft.Root, 1, "shenfa", 47));
        draft.Apply(Money(draft.Root, 1007451));
        draft.Apply(Clock(draft.Root, ParseDate("0001-02-19 14:00:00").AddHours(12)));
        Require(draft.Changes.Count == 3, "三個不同範圍的編輯應保留於同一草稿。");

        Role(expected, 1).SetAttributeValue("shenfa", "47");
        Key(expected, "money").SetAttributeValue("v", "1007451");
        Key(expected, "date").SetAttributeValue("v", "0001-02-20 02:00:00");
        var parts = expected.Attr("information").Split('#');
        parts[2] = "0001-02-20 02:00:00";
        expected.SetAttributeValue("information", string.Join('#', parts));
        Require(XNode.DeepEquals(expected, Reload(draft)), "跨日應同步日期及選單摘要，保留主角高生命值與其餘 XML。");

        draft.Remove(1);
        Key(expected, "money").SetAttributeValue("v", "1007450");
        Require(draft.Changes.Count == 2 && XNode.DeepEquals(expected, Reload(draft)),
            "局部撤銷銀兩應保留角色及之後的日期編輯。");
        draft.Reset();
        Require(!draft.Dirty && draft.Encode().AsSpan().SequenceEqual(bytes), "重置後應完整取回原始進度。");
    }

    private static void CheckExactEncoding()
    {
        const string original = "<?xml version='1.0' encoding='utf-8'?>\r\n" +
            "<gamesave name='save' future = '&#x9;甲&amp;乙'>\r\n" +
            "  <Roles key='主角' name='甲' maxhp='99060' />\r\n" +
            "  <!-- 未知資料 -->\r\n  <k k='money' v = '007' />\r\n" +
            "  <extra><![CDATA[甲<乙]]></extra>\r\n</gamesave>\r\n";
        byte[] source = [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(original)];
        var draft = new SaveDraft(source);
        draft.Apply(Money(draft.Root, 18));
        byte[] result = draft.Encode();
        byte[] expected = [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(original.Replace("'007'", "'18'", StringComparison.Ordinal))];
        Require(result.AsSpan().SequenceEqual(expected), "純屬性更新應只更動數值的位元組，保留 BOM、換行、引號、跳脫及未知資料。");
    }

    private static void CheckMonthBoundary(byte[] bytes)
    {
        const string before = "0001-02-28 23:47:29";
        const string after = "0001-03-01 00:17:29";
        var sample = new SaveDraft(bytes);
        sample.Apply(Clock(sample.Root, ParseDate(before)));
        var original = sample.Encode();

        var draft = new SaveDraft(original);
        draft.Apply(Clock(draft.Root, ParseDate(draft.Root.ValueOf("date")).AddMinutes(30)));
        var reloaded = Reload(draft);
        Require(reloaded.ValueOf("date") == after && reloaded.Attr("information").Split('#')[2] == after,
            "二月底 23:47:29 前進 30 分應在兩處記為三月一日 00:17:29。");

        draft.Apply(Clock(draft.Root, ParseDate(reloaded.ValueOf("date")).AddMinutes(-30)));
        Require(!draft.Dirty && draft.Encode().AsSpan().SequenceEqual(original),
            "跨月底往返應恢復原分秒、選單摘要及完整原始位元組。");
    }

    private static void CheckInventory(byte[] bytes, Catalog catalog)
    {
        var draft = new SaveDraft(bytes);
        var expected = new XElement(draft.Root);
        var medicine = BagRow(draft.Root, "小还丹");
        var medicineIndex = BagIndex(draft.Root, medicine);
        Require(medicine.Attr("c") == "3", "早期槽小還丹應有 3 顆。");
        draft.Apply(CharacterEdits.Item(draft.Root, catalog, "小还丹", medicineIndex, 8));
        BagRow(expected, "小还丹").SetAttributeValue("c", "8");
        Require(XNode.DeepEquals(expected, Reload(draft)), "小還丹 3 → 8 應保留松果、角色及劇情紀錄。");

        draft.Apply(CharacterEdits.Item(draft.Root, catalog, "小还丹", medicineIndex, 0));
        BagRow(expected, "小还丹").Remove();
        Require(XNode.DeepEquals(expected, Reload(draft)), "數量設零應僅移除所選列。");
        draft.Apply(CharacterEdits.Item(draft.Root, catalog, "小还丹", -1, 1));
        Require(BagRow(Reload(draft), "小还丹").Attr("c") == "1", "已移除的道具可重新加入一顆。");
    }

    private static void CheckStructuralEncoding(Catalog catalog)
    {
        var draft = new SaveDraft(
            """<gamesave name="save"><Roles key="主角"/><i n="小还丹" c="3"/><!-- 未知資料 --><i n="松果" c="3"/></gamesave>"""u8.ToArray());
        draft.Apply(CharacterEdits.Item(draft.Root, catalog, "小还丹", 0, 0));
        draft.Apply(CharacterEdits.Item(draft.Root, catalog, "小还丹", -1, 1));

        var expected = XElement.Parse(
            """<gamesave name="save"><Roles key="主角"/><!-- 未知資料 --><i n="松果" c="3"/><i n="小还丹" c="1"/></gamesave>""");
        Require(XNode.DeepEquals(expected, Reload(draft)), "移除後新增同名道具應保留其餘節點與註解在草稿中的次序。");
    }

    private static void CheckGear(byte[] bytes, Catalog catalog)
    {
        var annotated = new XElement(new SaveDraft(bytes).Root);
        var bracelet = BagRow(annotated, "银手镯");
        var twin = new XElement(bracelet);
        bracelet.Add(new XElement("future", new XAttribute("value", "未知")));
        bracelet.AddAfterSelf(twin);
        var sharedDefinition = new XElement(catalog.Items["银手镯"]);
        var draft = new SaveDraft(Encoding.UTF8.GetBytes(annotated.ToString(SaveOptions.DisableFormatting)));
        var row = BagIndex(draft.Root, BagRow(draft.Root, "银手镯", 0));
        var affixes = bracelet.Elements("t").ToArray();
        Require(affixes.Length == 6 && affixes[2].Attr("name") == "attack", "銀手鐲範本應有六條詞綴，第三條為攻擊。");

        draft.Apply(CharacterEdits.Affix(draft.Root, catalog, row, 2, "attack", "8,9", false));
        var adjusted = new XElement(bracelet);
        adjusted.Elements("t").ElementAt(2).SetAttributeValue("argvs", "8,9");
        var reloaded = Reload(draft);
        Require(XNode.DeepEquals(adjusted, BagRow(reloaded, "银手镯", 0)) &&
            XNode.DeepEquals(twin, BagRow(reloaded, "银手镯", 1)), "修改一條詞綴應保留其餘五條、未知資料與另一件同款。");
        draft.Apply(CharacterEdits.Affix(draft.Root, catalog, row, -1, "mingzhong", "9,", false));
        adjusted.Add(new XElement("t", new XAttribute("name", "mingzhong"), new XAttribute("argvs", "9,"), new XAttribute("lv", "-1")));
        Require(XNode.DeepEquals(adjusted, BagRow(Reload(draft), "银手镯", 0)), "新增詞綴應附在該件裝備。");
        draft.Apply(CharacterEdits.Affix(draft.Root, catalog, row, 1, "", "", true));
        adjusted.Elements("t").ElementAt(1).Remove();

        var originalRole = Role(annotated, 0);
        var hat = originalRole.Elements("e").Single(e => e.Attr("n") == "原谅帽");
        draft.Apply(CharacterEdits.Equip(draft.Root, catalog, 0, row, true));
        reloaded = Reload(draft);
        Require(XNode.DeepEquals(new XElement(adjusted) { Name = "e" },
                Role(reloaded, 0).Elements("e").Single(e => e.Attr("n") == "银手镯")) &&
            XNode.DeepEquals(new XElement(hat) { Name = "i" }, reloaded.Elements("i").ElementAt(row)),
            "換裝應把指定銀手鐲及詞綴一起穿戴，原諒帽回到背包原列。");
        Require(reloaded.Elements("i").Count() == annotated.Elements("i").Count() &&
            Role(reloaded, 0).Elements("e").Count() == originalRole.Elements("e").Count() &&
            XNode.DeepEquals(Role(reloaded, 1), Role(annotated, 1)) &&
            XNode.DeepEquals(twin, BagRow(reloaded, "银手镯")) &&
            XNode.DeepEquals(sharedDefinition, catalog.Items["银手镯"]), "換裝須保持件數、隊友、同款對照及共用定義。");

        int wornIndex = Role(draft.Root, 0).Elements("e").TakeWhile(e => e.Attr("n") != "银手镯").Count();
        draft.Apply(CharacterEdits.Equip(draft.Root, catalog, 0, wornIndex, false));
        reloaded = Reload(draft);
        Require(!Role(reloaded, 0).Elements("e").Any(e => e.Attr("n") == "银手镯") &&
            XNode.DeepEquals(adjusted, BagRow(reloaded, "银手镯", 1)), "卸下後單件應帶著修改後的詞綴回到背包。");
    }

    private static void CheckSkillsAndTalents(byte[] bytes, Catalog catalog)
    {
        var original = new SaveDraft(bytes).Root;
        var annotated = new XElement(original);
        var actor = Role(annotated, 0);
        actor.SetAttributeValue("talent", actor.Attr("talent") + "#未識別的模組天賦");
        SkillRow(actor, "sk", "黑沙掌").SetAttributeValue("future", "保留");
        var draft = new SaveDraft(Encoding.UTF8.GetBytes(annotated.ToString(SaveOptions.DisableFormatting)));

        draft.Apply(CharacterEdits.Skill(draft.Root, catalog, 0, "sk", "黑沙掌", 15, 226));
        draft.Apply(CharacterEdits.Skill(draft.Root, catalog, 0, "sp", "打鸡血", 99, 88, false));
        draft.Apply(CharacterEdits.Skill(draft.Root, catalog, 0, "i", "神水内功", 9, 0, true));
        draft.Apply(CharacterEdits.Talent(draft.Root, catalog, 0, "武学奇才", true));
        var current = Role(Reload(draft), 0);
        var palm = SkillRow(current, "sk", "黑沙掌");
        var special = SkillRow(current, "sp", "打鸡血");
        Require(palm.Attr("exp") == "226" && palm.Attr("equipped") == "20" && palm.Attr("future") == "保留" &&
            current.Attr("exp") == actor.Attr("exp"), "逐門修練應保留角色經驗、既有啟用值與未知屬性。");
        Require(special.Attr("level") == "0" && special.Attr("exp") == "0" && special.Attr("equipped") == "0",
            "特殊技能切換時應維持樣本的等級與經驗。");
        Require(SkillRow(current, "i", "神水内功").Attr("equipped") == "1" &&
            SkillRow(current, "i", "基本内功").Attr("level") == "15" &&
            current.Elements("i").Where(i => i.Attr("name") != "神水内功").All(i => i.Attr("equipped") == "0"),
            "主修內功切換應只留下新主修，保留既有修為。");
        Require(current.Attr("talent") == actor.Attr("talent") + "#武学奇才", "加入自身天賦應保留未知天賦及原順序。");

        draft.Apply(CharacterEdits.Skill(draft.Root, catalog, 0, "sk", "子午十二剑", 1, 0));
        Require(SkillRow(Role(Reload(draft), 0), "sk", "子午十二剑").Attr("level") == "1", "可從圖鑑新學一門外功。");
        draft.Apply(CharacterEdits.Skill(draft.Root, catalog, 0, "sk", "子午十二剑", 1, 0, forget: true));
        draft.Apply(CharacterEdits.Talent(draft.Root, catalog, 0, "武学奇才", false));
        current = Role(Reload(draft), 0);
        Require(current.Elements("sk").Count() == actor.Elements("sk").Count() && current.Attr("talent") == actor.Attr("talent"),
            "遺忘新學外功與移除新增天賦應保留既有清單。");
    }

    private static void CheckUndo(byte[] bytes, Catalog catalog)
    {
        var draft = new SaveDraft(bytes);
        var row = BagIndex(draft.Root, BagRow(draft.Root, "银手镯"));
        draft.Apply(CharacterEdits.Affix(draft.Root, catalog, row, 2, "attack", "8,9", false));
        draft.Apply(CharacterEdits.Equip(draft.Root, catalog, 0, row, true));
        var before = draft.Encode();
        Reject(() => draft.Remove(0), "後續操作依賴");
        Require(draft.Changes.Count == 2 && draft.Encode().AsSpan().SequenceEqual(before),
            "無法撤銷前置詞綴時須保留原草稿與後續換裝。");
        draft.Remove(1);
        Require(BagRow(Reload(draft), "银手镯").Elements("t").ElementAt(2).Attr("argvs") == "8,9",
            "先撤銷換裝後，前置詞綴應仍留在背包。");
        draft.Remove(0);
        Require(!draft.Dirty && draft.Encode().AsSpan().SequenceEqual(bytes), "撤銷全部操作後須回到完整原始位元組。");

        var twinSource = new XElement(draft.Root);
        var bracelet = BagRow(twinSource, "银手镯");
        bracelet.AddAfterSelf(new XElement(bracelet));
        var twins = new SaveDraft(Encoding.UTF8.GetBytes(twinSource.ToString(SaveOptions.DisableFormatting)));
        twins.Apply(CharacterEdits.Item(twins.Root, catalog, "银手镯", row, 0));
        twins.Apply(CharacterEdits.Affix(twins.Root, catalog, row, 2, "attack", "12,5", false));
        Reject(() => twins.Remove(0), "後續操作依賴");
        Require(BagRow(Reload(twins), "银手镯").Elements("t").ElementAt(2).Attr("argvs") == "12,5",
            "撤銷刪除不得把修改改套在同內容的前一件。");
    }

    private static void CheckInvalidInputs(byte[] bytes, Catalog catalog)
    {
        Require(Number(" 2147483647 ") == int.MaxValue && Target("1", "1", 2) == 0, "整數上界及允許歸零的下界應能輸入。");
        Reject(() => Number("2147483648"), "32 位元");
        Reject(() => Number("１２"), "整數");
        Reject(() => Target("2147483647", "1", 1), "整數範圍");
        Reject(() => Target("1", "1", 2, 1), "至少為 1");
        Reject(() => ParseDate("0001-02-29 00:00:00"), "日期無效");

        var draft = new SaveDraft(bytes);
        Reject(() => Attribute(draft.Root, 0, "level", 0), "數值過低");
        Reject(() => draft.Apply(Money(draft.Root, 1007450)), "內容沒有變化");
        Reject(() => CharacterEdits.Item(draft.Root, catalog, "闯王军刀", -1, 1), "任務");
        Reject(() => CharacterEdits.Item(draft.Root, catalog, "银手镯", -1, 2), "一次新增一件");
        var row = BagIndex(draft.Root, BagRow(draft.Root, "银手镯"));
        Reject(() => CharacterEdits.Affix(draft.Root, catalog, row, -1, "mingzhong", "9,1", false), "第二欄請留空");
        var sword = BagIndex(draft.Root, BagRow(draft.Root, "天龙宝剑"));
        Reject(() => CharacterEdits.Equip(draft.Root, catalog, 1, sword, true), "依存檔基值需");
        Require(!draft.Dirty && draft.Encode().AsSpan().SequenceEqual(bytes), "輸入驗證失敗後不得留下半筆變更。");

        var mismatched = new XElement(draft.Root);
        Key(mismatched, "date").SetAttributeValue("v", "0001-02-20 14:00:00");
        Reject(() => Clock(mismatched, ParseDate("0001-02-21 14:00:00")), "日期與選單摘要不一致");
        var flagged = new XElement(draft.Root);
        BagRow(flagged, "银手镯").Add(new XElement("future"));
        Reject(() => CharacterEdits.Item(flagged, catalog, "银手镯", row, 0), "含未知資料");
    }

    private static XElement Reload(SaveDraft draft) => new SaveDraft(draft.Encode()).Root;

    private static XElement BagRow(XElement root, string name, int index = 0)
        => root.Elements("i").Where(i => i.Attr("n") == name).ElementAt(index);

    private static int BagIndex(XElement root, XElement item) => root.Elements("i").TakeWhile(i => i != item).Count();

    private static XElement SkillRow(XElement role, string kind, string name)
        => role.Elements(kind).Single(skill => skill.Attr("name") == name);

    private static void Reject(Action attempt, string reason)
    {
        try
        {
            attempt();
        }
        catch (InvalidOperationException error) when (error.Message.Contains(reason, StringComparison.Ordinal))
        {
            return;
        }
        throw new InvalidOperationException($"應拒絕此操作，原因为「{reason}」。");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
