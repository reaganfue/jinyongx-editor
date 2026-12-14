using System.IO;
using System.Xml.Linq;
using static JinYongX.Rules;

namespace JinYongX;

internal static class HeroAttributeChecks
{
    internal static void Run(string module)
    {
        string scripts = Path.Combine(module, "Scripts");
        var catalog = new Catalog(scripts, null);
        byte[] original = File.ReadAllBytes(Path.Combine(module, "saves", "save0"));
        CheckObservedSources(catalog, original);
        CheckGearAffix(catalog, original);
        CheckThreshold(catalog, original);
        CheckIncompleteSources(catalog);
        CheckTotals(catalog);
        Console.WriteLine("角色屬性離線預覽通過（六維四系、裝備詞綴、內外功等級門檻及不完整來源）");
    }

    private static void CheckObservedSources(Catalog catalog, byte[] original)
    {
        var draft = new SaveDraft(original);
        var hero = Role(draft.Root, 0);
        var preview = HeroAttributes.Read(catalog, hero);
        Require(preview.Rows.Count == 10 && preview.Rows.Select(row => row.Field).Distinct().Count() == 10,
            "應恰好列出六維與四系各一次。");
        Require(Row(preview, "wuxing") is { Base: 200, Gear: 8888, Skill: 0, Estimate: 9088, EstimateWithCap: 3200 },
            "原諒帽應列原始 +8888，加成受限時另顯示套用 3000 的推算。");
        Require(Row(preview, "gengu") is { Base: 200, Gear: 15, Skill: 30, Estimate: 245 },
            "根骨應包括金絲道袍、基本內功及第九套廣播體操所有已達等級的加成。");
        Require(!draft.Dirty && draft.Encode().AsSpan().SequenceEqual(original), "預覽應為唯讀。");

        draft.Apply(Attribute(draft.Root, 0, "gengu", 201));
        Require(Row(HeroAttributes.Read(catalog, Role(draft.Root, 0)), "gengu") is { Base: 201, Gear: 15, Skill: 30, Estimate: 246 },
            "修改根骨草稿應更新基值與推算，保留原裝備與武學加成。");
    }

    private static void CheckGearAffix(Catalog catalog, byte[] original)
    {
        var draft = new SaveDraft(original);
        var hero = new XElement(Role(draft.Root, 0));
        int bracelet = Array.FindIndex(draft.Root.Elements("i").ToArray(), item => item.Attr("n") == "银手镯");
        Require(Row(HeroAttributes.Read(catalog, Role(draft.Root, 1)), "qimen").Gear == 0,
            "銀手鐲於背包時不應計入隊員加成。");
        draft.Apply(CharacterEdits.Equip(draft.Root, catalog, 1, bracelet, true));
        var worn = Row(HeroAttributes.Read(catalog, Role(draft.Root, 1)), "qimen");
        Require(worn is { Base: 10, Gear: 3, Skill: 0, Estimate: 13 }
            && worn.Sources.Single().Source == "詞綴・银手镯", "銀手鐲穿戴後應列出 +3 奇門詞綴。");
        draft.Apply(CharacterEdits.Equip(draft.Root, catalog, 1, 0, false));
        Require(Row(HeroAttributes.Read(catalog, Role(draft.Root, 1)), "qimen") is { Gear: 0, Estimate: 10 }
            && XNode.DeepEquals(hero, Role(draft.Root, 0)), "卸下後應移除隊員加成，主角保持原樣。");
    }

    private static void CheckThreshold(Catalog catalog, byte[] original)
    {
        var draft = new SaveDraft(original);
        foreach (var (level, expected) in new[] { (9, 0), (10, 10), (14, 20) })
        {
            draft.Apply(CharacterEdits.Skill(draft.Root, catalog, 1, "sk", "南山刀法", level, 0, false));
            var companion = Role(draft.Root, 1);
            var row = Row(HeroAttributes.Read(catalog, companion), "daofa");
            Require(row.Base == 10 && row.Skill == expected && row.Estimate == 10 + expected,
                $"未啟用的南山刀法 {level} 級應只累計已達門檻的 +{expected} 刀法。");
        }
    }

    private static void CheckIncompleteSources(Catalog catalog)
    {
        const string gearName = "測試缺值裝備";
        catalog.Items.Add(gearName, XElement.Parse("""
            <item><trigger name="attribute" argvs="臂力,無效" /></item>
            """));
        var actor = XElement.Parse("""
            <Roles bili="50" daofa="10" fuyuan="bad"><e n="測試缺值裝備"><t name="attribute" argvs="耍刀技巧,-2" /></e></Roles>
            """);
        var preview = HeroAttributes.Read(catalog, actor);
        Require(Row(preview, "bili") is { GearIncomplete: true, SkillIncomplete: false, Estimate: null }
            && Row(preview, "daofa") is { Gear: -2, Estimate: 8 }
            && Row(preview, "fuyuan") is { Base: null, Estimate: null } && preview.Issues.Count == 1,
            "裝備的欄位缺值應只使受影響的臂力無法推算，其他有效欄位仍可顯示負加成。");
        actor.Add(new XElement("sk", new XAttribute("name", "未收錄武學"), new XAttribute("level", "9")));
        preview = HeroAttributes.Read(catalog, actor);
        Require(Row(preview, "daofa") is { Gear: -2, GearIncomplete: false, SkillIncomplete: true, Estimate: null },
            "未知武學應指出武學加成不完整，並保留已辨識的裝備數值。");
        catalog.Items.Remove(gearName);
    }

    private static void CheckTotals(Catalog catalog)
    {
        var actor = XElement.Parse("""
            <Roles wuxing="2147483647">
                <e n="银手镯"><t name="attribute" argvs="悟性,2147483647" /><t name="attribute" argvs="悟性,2147483647" /></e>
            </Roles>
            """);
        var row = Row(HeroAttributes.Read(catalog, actor), "wuxing");
        Require(row is { Base: int.MaxValue, Gear: 4_294_967_294L, Estimate: 6_442_450_941L, EstimateWithCap: 2_147_486_647L },
            "資料合計應保持精度，超出遊戲整數範圍的數字只用於離線推算。");
    }

    private static HeroAttributes.AttributeRow Row(HeroAttributes.Preview preview, string field) =>
        preview.Rows.Single(row => row.Field == field);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
