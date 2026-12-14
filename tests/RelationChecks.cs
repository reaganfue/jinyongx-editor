using System.IO;
using System.Xml.Linq;

namespace JinYongX;

internal static class RelationChecks
{
    public static void Run(string module)
    {
        const string person = "HAOGAN田青文";
        const string morality = "daode";
        const string sect = "HAOGAN神水宫道德";
        string saves = Path.Combine(module, "saves");
        var data = new Relations(Path.Combine(module, "Scripts"));
        var draft = new SaveDraft(File.ReadAllBytes(Path.Combine(saves, "save0")));
        var original = new XElement(draft.Root);
        var rows = data.Rows(draft.Root);
        RelationRow Find(string key) => rows.Single(row => row.Key == key);
        Assert(Find(person) is { Kind: RelationKind.Person, Raw: "60", Writable: true }
            && Find(morality) is { Kind: RelationKind.Morality, Raw: "50", Writable: true }
            && Find(sect) is { Kind: RelationKind.Sect, Raw: "112", Writable: true }, "本槽三種數值的來源應各自辨識。");
        Assert(GameXml.Matches(Find(sect).Name, "神水宮") && GameXml.Matches(Find(sect).Name, "神水宫"),
            "門派名稱的繁簡搜尋應命中相同的原始鍵。");

        foreach (var key in new[] { "HAOGANntr", "HAOGAN淫邪", "HAOGAN淫乱", "HAOGAN女性化" })
        {
            Assert(Find(key) is { Kind: RelationKind.Other, Present: true, Writable: false },
                $"「{key}」是其他計數，即使有同名模板仍須唯讀。");
            Reject(() => data.Edit(draft.Root, key, "99", 0), "其他計數須拒絕修改。");
        }

        var plusFive = data.Edit(draft.Root, person, "5", 1);
        Assert(plusFive.Summary.Contains("田青文　60 → 65", StringComparison.Ordinal), "預覽應顯示本次對象與前後值。");
        draft.Apply(plusFive);
        Reject(() => draft.Apply(plusFive), "同一預覽不可重放而再次加值。");
        draft.Apply(data.Edit(draft.Root, morality, "51", 0));
        draft.Apply(data.Edit(draft.Root, sect, "1", 2));
        var expected = new XElement(original);
        Rules.Key(expected, person).SetAttributeValue("v", "65");
        Rules.Key(expected, morality).SetAttributeValue("v", "51");
        Rules.Key(expected, sect).SetAttributeValue("v", "111");
        Assert(XNode.DeepEquals(expected, draft.Root) && XNode.DeepEquals(expected, new SaveDraft(draft.Encode()).Root),
            "編碼重讀後只能有三筆指定的變更。");

        draft.Remove(0);
        Rules.Key(expected, person).SetAttributeValue("v", "60");
        Assert(XNode.DeepEquals(expected, draft.Root), "撤銷人物好感應保留同槽道德和門派操作。");
        draft.Apply(data.Edit(draft.Root, person, "5", 1));
        draft.Apply(data.Edit(draft.Root, person, "1", 1));
        var beforeUndo = new XElement(draft.Root);
        Reject(() => draft.Remove(2), "後續同一人物的加減依賴前次修改，須拒絕部分撤銷。");
        Assert(XNode.DeepEquals(beforeUndo, draft.Root), "撤銷失敗後草稿應維持原樣。");
        draft.Reset();
        Assert(XNode.DeepEquals(original, draft.Root), "重設應還原所有關係鍵。");

        var missing = new SaveDraft(File.ReadAllBytes(Path.Combine(saves, "save2")));
        Assert(data.Rows(missing.Root).Count(row => (row.Key == person || row.Key == morality || row.Key == sect)
            && !row.Writable && !row.Present) == 3, "save2 的缺欄不可視為零。");
        Reject(() => data.Edit(missing.Root, morality, "0", 0), "缺少道德鍵不可新建。");
        Reject(() => data.Edit(missing.Root, person, "50", 0), "缺少人物鍵不可新建。");

        var invalid = new XElement(original);
        invalid.Add(new XElement(Rules.Key(invalid, person)));
        Assert(data.Rows(invalid).Single(row => row.Key == person).Problem == "鍵重複", "重複鍵保留唯讀。");
        Reject(() => data.Edit(invalid, person, "65", 0), "重複鍵須拒絕修改。");
        var invalidMorality = Rules.Key(invalid, morality);
        invalidMorality.SetAttributeValue("v", null);
        Reject(() => data.Edit(invalid, morality, "51", 0), "缺少 v 屬性的鍵保留唯讀。");
        invalidMorality.SetAttributeValue("v", "win#50");
        Reject(() => data.Edit(invalid, morality, "51", 0), "含標記的原值保留唯讀。");
        invalid.Add(new XElement("k", new XAttribute("k", "HAOGAN未識別"), new XAttribute("v", "50")));
        Assert(data.Rows(invalid).Single(row => row.Key == "HAOGAN未識別") is { Raw: "50", Writable: false },
            "未知前綴鍵的原值仍可查閱。");
        Reject(() => data.Edit(draft.Root, person, "-1", 0), "人物好感不寫入負值。");
        Reject(() => data.Edit(draft.Root, person, "2147483647", 1), "加法超出整數型別須拒絕。");
        Reject(() => data.Edit(draft.Root, person, "1.5", 0), "小數須拒絕。");
        Reject(() => data.Edit(draft.Root, person, "60", 0), "同值不得加入草稿。");
        Assert(!draft.Dirty, "預覽與驗證錯誤均不應保留修改。");
        draft.Apply(data.Edit(draft.Root, morality, "51", 2));
        Assert(draft.Root.ValueOf(morality) == "-1", "道德可跨零，保留有號整數。");
        Console.WriteLine("人物好感、門派關係、本槽道德與草稿往返檢查通過");
    }

    private static void Assert(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
    }

    private static void Reject(Action action, string label)
    {
        try { action(); }
        catch (InvalidOperationException) { return; }
        throw new InvalidOperationException(label);
    }
}
