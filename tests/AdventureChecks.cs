using System.Xml.Linq;

namespace JinYongX;

internal static class AdventureChecks
{
    public static void Run(string scriptsDir, XElement save)
    {
        var original = new XElement(save);
        var snapshot = new XElement(save);
        var selected = snapshot.Elements("Roles").First();
        var teammate = snapshot.Elements("Roles").Skip(1).First();
        string[] skills = ["子午十二剑", "快慢十七剑", "寒冰真气"];
        foreach (var actor in new[] { selected, teammate })
        {
            actor.Elements().Where(element => skills.Contains((string?)element.Attribute("name"))).Remove();
        }
        selected.Add(Skill("sk", skills[0], 10));
        teammate.Add(Skill("sk", skills[1], 10));
        teammate.Add(Skill("i", skills[2], 10));

        var data = new AdventureConditions(scriptsDir, snapshot, 0);
        var routes = data.Aoyis.Single(entry => entry.Name == "冰凛嵩山").ReadGroups();
        Assert(routes.Count == 2 && routes.All(group => group.Caption.Contains("0.3") && group.Conditions.Count == 3),
            "冰凜嵩山須列兩條起手路線、三條等級門檻及表列機率");
        Assert(routes.Select(group => group.Title).Distinct().Count() == 2 &&
            routes.All(group => group.Conditions.Count(condition => condition.Status == AdventureStatus.Met) == 1) &&
            routes.All(group => group.Conditions.Any(condition => condition.Preparation is { Kind: "i", Name: "寒冰真气", Value: 10 })),
            "每路線只比對選定角色，隊友持有同招須仍顯示缺口");
        Assert(routes[0].Conditions.Count(condition => condition.Preparation is not null) == 2,
            "已符合的武功不能再加入草稿");

        selected.Add(Skill("sk", skills[1], 10), Skill("i", skills[2], 10));
        var all = new AdventureConditions(scriptsDir, snapshot, 0).Aoyis.Single(entry => entry.Name == "冰凛嵩山").ReadGroups();
        Assert(all.All(group => group.Conditions.All(condition =>
            condition.Status == AdventureStatus.Met && condition.Preparation is null)), "同一人學齊才符合武學門檻");
        Assert(data.Aoyis.Single(entry => entry.Name == "冰凛嵩山").ReadGroups()[0].Conditions
            .Count(condition => condition.Status == AdventureStatus.Met) == 1, "已建立的唯讀比較使用原草稿快照");

        snapshot.Elements("k").Where(element => (string?)element.Attribute("k") == "original_新手引导.买药继续").Remove();
        snapshot.Elements("i").Where(element => (string?)element.Attribute("n") == "小还丹").Remove();
        var medicine = new XElement("i", new XAttribute("n", "小还丹"), new XAttribute("c", "3"));
        snapshot.Add(medicine);
        data = new AdventureConditions(scriptsDir, snapshot, 0);
        var task = data.Stories.Single(entry => entry.Name == "购买物品").ReadGroups();
        Assert(task[0].Conditions.Single().Status == AdventureStatus.Unknown &&
            task[1].Conditions.Single().Preparation is { Kind: "item", Name: "小还丹", Value: 5 },
            "買藥任務檢查劇情節點，另顯示背包備品計畫");
        medicine.SetAttributeValue("c", "5");
        data = new AdventureConditions(scriptsDir, snapshot, 0);
        task = data.Stories.Single(entry => entry.Name == "购买物品").ReadGroups();
        Assert(task[1].Conditions.Single().Status == AdventureStatus.Met &&
            task[0].Conditions.Single().Status != AdventureStatus.Met, "五顆小還丹不能視為買藥劇情已完成");

        var deadline = data.Stories.Single(entry => entry.Name == "门派大轮寺_新的一天").ReadGroups();
        var forty = deadline.Single(group => group.Conditions.Any(condition => condition.Label == "期限・40 日"));
        var sixty = deadline.Single(group => group.Conditions.Any(condition => condition.Label == "期限・60 日"));
        Assert(forty.Conditions.Count == 2 && sixty.Conditions.Count == 1 &&
            forty.Conditions.All(condition => condition.Preparation is null) &&
            sixty.Conditions.Single().Status == AdventureStatus.Unknown, "大輪寺期限與未完成條件須留在各自路線");

        snapshot.Elements("i").Where(element => (string?)element.Attribute("n") == "九花玉露丸").Remove();
        data = new AdventureConditions(scriptsDir, snapshot, 0);
        var branch = data.Stories.Single(entry => entry.Name == "黑衣温青青4").ReadGroups()
            .Single(group => group.Conditions.Any(condition => condition.Label.Contains("九花玉露丸")));
        Assert(branch.Conditions.Count == 2 && branch.Conditions.Any(condition =>
            condition.Preparation is { Kind: "item", Name: "九花玉露丸", Value: 2 }), "已確認的多件劇情門檻保留件數");

        Assert(XNode.DeepEquals(original, save), "條件查閱及測試不得改動傳入進度");
        Assert(AdventureConditions.Traditional("冰凛嵩山") == "冰凜嵩山", "繁中奧義名稱可搜尋");
        Console.WriteLine("奧義與劇情條件檢查通過");
    }

    private static XElement Skill(string kind, string name, int level) => new(kind,
        new XAttribute("name", name), new XAttribute("level", level), new XAttribute("equipped", "1"));

    private static void Assert(bool condition, string label)
    {
        if (!condition)
        {
            throw new InvalidOperationException(label);
        }
    }
}
