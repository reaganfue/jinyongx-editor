using System.IO;
using System.Xml.Linq;
using static JinYongX.Rules;

namespace JinYongX;

internal static class BatchChecks
{
    internal static void Run(string module)
    {
        var catalog = new Catalog(Path.Combine(module, "Scripts"), null);
        var original = File.ReadAllBytes(Path.Combine(module, "saves", "save0"));
        CheckCombined(catalog, original);
        CheckUndoOfUnrelatedEdit(catalog, original);
        CheckInvalidBatches(catalog, original);
        Console.WriteLine("批次修改預覽、單筆草稿、重試、同名歧義、失敗原子性及復原通過");
    }

    private static void CheckCombined(Catalog catalog, byte[] original)
    {
        const int recipient = 1;
        var draft = new SaveDraft(original);
        var baseline = new XElement(draft.Root);
        var roles = baseline.Elements("Roles").ToArray();
        var lessons = catalog.Skills["i"].Keys
            .Where(name => !name.Contains('|') && roles[recipient].Elements("i").All(skill => skill.Attr("name") != name))
            .Take(2).ToArray();
        string stack = baseline.Elements("i").GroupBy(item => item.Attr("n"))
            .Where(group => group.Count() == 1 && !group.Single().HasElements && group.Key != "" && !group.Key.Contains('|'))
            .Select(group => group.Key)
            .First(name => Catalog.MayAdd(catalog.Items.GetValueOrDefault(name)) && !Catalog.IsGear(catalog.Items[name]));
        string addedItem = catalog.Items.First(pair => Catalog.MayAdd(pair.Value) && !Catalog.IsGear(pair.Value)
            && !pair.Key.Contains('|') && baseline.Elements("i").All(row => row.Attr("n") != pair.Key)).Key;
        int quantity = Number(baseline.Elements("i").Single(row => row.Attr("n") == stack).Attr("c"), 1) + 1;
        string command = $"""
            # 一次養成與補給
            主角六維 | 900
            主角四系 | 900
            全隊等級 | 61
            學習 | 目前隊員 | 內功 | {lessons[0]} | 2
            學習 | 目前隊員 | 內功 | {lessons[1]} | 3
            學習 | 目前隊員 | 內功 | {lessons[0]} | 2
            道具 | {addedItem} | 7
            道具 | {stack} | {quantity}
            """;
        var preview = BatchEdits.Plan(draft.Root, catalog, recipient, command);
        Check(preview.Change != null && preview.Lines.Any(line => line.Contains("→")) &&
            preview.Lines.Any(line => line.Contains("已學習")) && XNode.DeepEquals(draft.Root, baseline) && !draft.Dirty,
            "預覽須列確切差異與重複學習，讀取來源保持原樣。");
        draft.Apply(preview.Change!);
        Check(draft.Changes.Count == 1, "整批應只新增一筆草稿。");
        var encoded = new SaveDraft(draft.Encode());
        var hero = encoded.Root.Elements("Roles").Single(role => role.Attr("key") == "主角");
        Check(BatchEdits.SixAttributes.Concat(Growth.Proficiencies.Keys).All(field => hero.Attr(field) == "900"),
            "主角六維及四系基礎值均應設為 900。");
        Check(encoded.Root.Elements("Roles").All(role => role.Attr("level") == "61"), "全隊等級應設為 61。");
        foreach (var (name, level) in lessons.Zip(new[] { "2", "3" }))
        {
            var skill = Role(encoded.Root, recipient).Elements("i").Single(row => row.Attr("name") == name);
            var beforeHero = roles.Single(role => role.Attr("key") == "主角");
            Check(skill.Attr("equipped") == "0" && skill.Attr("level") == level &&
                XNode.DeepEquals(new XElement("inner", beforeHero.Elements("i")), new XElement("inner", hero.Elements("i"))),
                "只替目前隊員學武，保留主角對照及已學內功。");
        }
        Check(Role(encoded.Root, recipient).Attr("wuxing") == roles[recipient].Attr("wuxing")
            && Role(encoded.Root, recipient).Attr("leftpoint") == roles[recipient].Attr("leftpoint"),
            "隊員基值及剩餘點數應保持原樣。");
        Check(encoded.Root.Elements("i").Single(row => row.Attr("n") == stack).Attr("c") == quantity.ToString()
            && encoded.Root.Elements("i").Single(row => row.Attr("n") == addedItem).Attr("c") == "7",
            "同批新增新道具和改現有堆疊應各生效一次。");
        Check(BatchEdits.Plan(draft.Root, catalog, recipient, command).Change == null,
            "重複預覽相同最終值與已學武功應沒有實際變更。");
        draft.Remove(0);
        Check(XNode.DeepEquals(draft.Root, baseline) && draft.Encode().AsSpan().SequenceEqual(original),
            "一次撤銷應回到原始存檔內容與位元組。");
    }

    private static void CheckUndoOfUnrelatedEdit(Catalog catalog, byte[] original)
    {
        var draft = new SaveDraft(original);
        int silver = Number(draft.Root.ValueOf("money"));
        draft.Apply(Money(draft.Root, silver == 0 ? 1 : silver - 1));
        draft.Apply(BatchEdits.Plan(draft.Root, catalog, 0, "角色 | ID=主角 | 等級 | 71").Change!);
        draft.Remove(0);
        Check(Number(draft.Root.ValueOf("money")) == silver && draft.Changes.Count == 1
            && draft.Root.Elements("Roles").Single(role => role.Attr("key") == "主角").Attr("level") == "71",
            "撤銷銀兩應成功重播獨立的批次。");
    }

    private static void CheckInvalidBatches(Catalog catalog, byte[] original)
    {
        var draft = new SaveDraft(original);
        draft.Apply(Attribute(draft.Root, 0, "level", 62));
        var previous = new XElement(draft.Root);
        ExpectError(draft.Root, catalog, "全隊等級 | 80\n主角六維 | 901", "第 2 行");
        ExpectError(draft.Root, catalog, "全隊等級 | 0", "第 1 行");
        ExpectError(draft.Root, catalog, "全隊等級 | 80\n角色 | ID=主角 | 等級 | 81", "重複設定");
        ExpectError(draft.Root, catalog, "道具 | 银手镯 | 10", "非裝備道具");
        Check(draft.Changes.Count == 1 && XNode.DeepEquals(draft.Root, previous),
            "無效批次不能留下第一行的效果或移除先前草稿。");

        var duplicates = new XElement(draft.Root);
        Role(duplicates, 0).SetAttributeValue("name", "測試同名");
        Role(duplicates, 1).SetAttributeValue("name", "測試同名");
        ExpectError(duplicates, catalog, "角色 | 測試同名 | 等級 | 72", "符合 2 筆");
        ExpectError(duplicates, catalog, "角色 | ID=找不到的角色 | 等級 | 72", "不存在");
        int oldLevel = Number(Role(duplicates, 1).Attr("level"));
        int target = oldLevel == 72 ? 73 : 72;
        var selected = BatchEdits.Plan(duplicates, catalog, 1, $"角色 | 目前隊員 | 等級 | {target}");
        selected.Change!.Edit(duplicates);
        Check(Role(duplicates, 0).Attr("level") == "62" && Role(duplicates, 1).Attr("level") == target.ToString(),
            "目前隊員應精確指向所選角色，即使角色同名。");

        Role(duplicates, 1).SetAttributeValue("name", "批次比對唯一隊友");
        var unique = BatchEdits.Plan(duplicates, catalog, 0, $"角色 | 唯一隊友 | 等級 | {oldLevel}");
        unique.Change!.Edit(duplicates);
        Check(Role(duplicates, 0).Attr("level") == "62" && Number(Role(duplicates, 1).Attr("level")) == oldLevel,
            "唯一名稱片段應指向符合的隊員。");
    }

    private static void ExpectError(XElement root, Catalog catalog, string command, string message)
    {
        try { BatchEdits.Plan(root, catalog, 0, command); }
        catch (InvalidOperationException ex) when (ex.Message.Contains(message)) { return; }
        throw new InvalidOperationException($"無效批次應顯示「{message}」。");
    }
}
