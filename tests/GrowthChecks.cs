using System.IO;
using System.Xml.Linq;
using static JinYongX.Rules;

namespace JinYongX;

internal static class GrowthChecks
{
    internal static void Run(string root)
    {
        string savePath = MainWindow.FindSlots(root).Single(path => Path.GetFileName(path) == "save0");
        string module = Directory.GetParent(Path.GetDirectoryName(savePath)!)!.FullName;
        string scripts = Path.Combine(module, "Scripts");
        var catalog = new Catalog(scripts, Path.Combine(module, "moddata.xml"));
        byte[] bytes = File.ReadAllBytes(savePath);
        CheckRoleGrowth(bytes, catalog);
        CheckProficiencySources(bytes, catalog);
        CheckLimits(catalog, new Catalog(scripts, null), Role(new SaveDraft(bytes).Root, 0));
        Console.WriteLine("角色成長與武學上限預覽檢查通過（升級門檻、武學常識、四系來源與共用紀錄）");
    }

    private static void CheckRoleGrowth(byte[] bytes, Catalog catalog)
    {
        var draft = new SaveDraft(bytes);
        var hero = Role(draft.Root, 0);
        var companion = new XElement(Role(draft.Root, 1));
        Require(Growth.ExperienceThreshold(1) == 20 && Growth.ExperienceThreshold(10) == 1502
            && Growth.ExperienceThreshold(5) == 342 && Growth.ExperienceThreshold(0) == null
            && Growth.ExperienceThreshold(int.MaxValue) == null, "經驗門檻應逐級截尾，保留未知或溢位情況。");
        Require(Growth.ExperienceNeeded(1502, 1493) == 10 && Growth.ExperienceNeeded(1502, 1502) == 1
            && Growth.ExperienceNeeded(1502, 1503) == 0, "角色經驗須超過公式門檻才滿足升級的經驗條件。");
        Require(Growth.TemplateWuxue(catalog, hero) == 22 && Growth.Wuxue(10, 22) == 320
            && Growth.TemplateWuxue(catalog, companion) == 16 && Growth.Wuxue(5, 16) == 180
            && Growth.Wuxue(int.MaxValue, 22) == null, "應以各人模板與草稿等級推算武學常識。");
        Require(Growth.OwnTalentCost(catalog, hero) == 5 && Growth.TalentCost(catalog, "武学奇才") == 10,
            "裝備提供的武學奇才不應計入自身天賦成本。");
        Require(Growth.LevelForWuxue(342, 22) == 11 && Growth.LevelForWuxue(116, 16) == 1,
            "應依本人的模板換算需要的等級。");
        foreach (var (target, rate) in new[] { (343,22), (100,16), (180,0), (int.MinValue,1) })
        {
            try { Growth.LevelForWuxue(target, rate); }
            catch (InvalidOperationException) { continue; }
            throw new InvalidDataException("無法達成的武學常識不應自動調整。");
        }
        Require(!draft.Dirty && draft.Encode().AsSpan().SequenceEqual(bytes), "預覽應保留原始位元組。");

        draft.Apply(Attribute(draft.Root, 0, "leftpoint", 24));
        draft.Apply(Attribute(draft.Root, 0, "level", 11));
        draft.Apply(CharacterEdits.Talent(draft.Root, catalog, 0, "武学奇才", true));
        var edited = Role(new SaveDraft(draft.Encode()).Root, 0);
        Require(edited.Attr("leftpoint") == "24" && edited.Attr("exp") == "1493" && Growth.OwnTalentCost(catalog, edited) == 15,
            "剩餘點數、等級與自身天賦應獨立，直接設等級須保留經驗及已設定點數。");
        Require(XNode.DeepEquals(companion, Role(draft.Root, 1)), "編輯主角後應保留田青文。");
        edited.SetAttributeValue("grow_template", "缺少的模板");
        edited.SetAttributeValue("talent", "未知的舊天賦");
        Require(Growth.TemplateWuxue(catalog, edited) == null && Growth.OwnTalentCost(catalog, edited) == null,
            "缺模板或天賦時應標示未知。");
    }

    private static void CheckProficiencySources(byte[] bytes, Catalog catalog)
    {
        var draft = new SaveDraft(bytes);
        var hero = new XElement(Role(draft.Root, 0));
        draft.Apply(CharacterEdits.Skill(draft.Root, catalog, 1, "sk", "南山刀法", 9, 0, false));
        Require(Growth.ProficiencyBonuses(catalog, Role(draft.Root, 1)).Sources.All(source => source.Field != "daofa"),
            "南山刀法 9 級不得預覽其 10 級加成。");

        draft.Apply(CharacterEdits.Skill(draft.Root, catalog, 1, "sk", "南山刀法", 10, 0));
        var companion = new XElement(Role(new SaveDraft(draft.Encode()).Root, 1));
        var knife = Growth.ProficiencyBonuses(catalog, companion).Sources.Single(source => source.Field == "daofa");
        Require(companion.Attr("daofa") == "10" && knife.Amount == 10 && knife.RequiredLevel == 10
            && companion.Elements("sk").Single(skill => skill.Attr("name") == "南山刀法").Attr("equipped") == "0",
            "南山刀法 10 級應預覽 +10，即使未啟用也不應改寫刀法基值。");
        Require(XNode.DeepEquals(hero, Role(draft.Root, 0)), "變更田青文的外功應保留主角。");

        string gear = "測試裝備";
        catalog.Items.Add(gear, XElement.Parse("""<item><trigger name="attribute" argvs="耍刀技巧,3"/></item>"""));
        try
        {
            companion.Add(XElement.Parse("""<e n="測試裝備"><t name="attribute" argvs="耍刀技巧,-2"/></e>"""));
            companion.Add(XElement.Parse("""<e n="未收錄"><t name="attribute" argvs="使剑技巧,5"/></e>"""));
            var effects = Growth.ProficiencyBonuses(catalog, companion);
            Require(effects.Sources.Where(source => source.Field == "daofa").Select(source => source.Amount).SequenceEqual([3, -2, 10])
                && effects.Sources.Single(source => source.Field == "jianfa").Amount == 5 && effects.Issues.Count == 1,
                "應分別呈現共用裝備、單件詞綴與武功原始加成，並指出缺少的定義。");
        }
        finally { catalog.Items.Remove(gear); }
    }

    private static void CheckLimits(Catalog catalog, Catalog unlinked, XElement hero)
    {
        var basic = hero.Elements("i").Single(skill => skill.Attr("name") == "基本内功");
        var cap = Growth.Limit(catalog, "基本内功", basic.Attr("level"));
        Require(cap is { SharedRecord: "11", Unlocked: 11, BeforeSettings: 15 } && basic.Attr("level") == "15",
            "基本內功的個人 15 級及共用紀錄 11 應分開，並保留既有等級。");
        Require(Growth.Limit(catalog, "南山刀法", "9") is { SharedRecord: null, Unlocked: 10, BeforeSettings: 10 },
            "已載入共用檔但沒有該武學紀錄時應套用 10 級基準。");
        Require(Growth.Limit(unlinked, "南山刀法", "9") is { Unlocked: null, BeforeSettings: null },
            "未取得共用檔應標示未知。");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
