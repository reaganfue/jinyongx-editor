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
        var earlyPeople = data.Rows(missing.Root).Where(row => row.Kind == RelationKind.Person).ToArray();
        Assert(earlyPeople.Length == 100 && earlyPeople.All(row => !row.Present), "早期槽應顯示全部候選，保留缺欄狀態。");
        var earlyKeys = earlyPeople.Select(row => row.Key).ToArray();
        Reject(() => data.EditPeople(missing.Root, earlyKeys, "0", 0, false), "預設不得為早期槽建立任何好感。");
        var earlyOriginal = new XElement(missing.Root);
        missing.Apply(data.EditPeople(missing.Root, earlyKeys, "0", 0, true));
        var earlyWritten = new SaveDraft(missing.Encode()).Root;
        foreach (string key in earlyKeys)
        {
            var entry = Rules.Key(earlyWritten, key);
            Assert(entry.Attr("v") == "0", "明確設為零須與未記錄區分。");
            entry.Remove();
        }
        Assert(XNode.DeepEquals(earlyOriginal, earlyWritten), "早期槽不可補造道德、門派或計數。");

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
        CheckPeopleBatch(data, File.ReadAllBytes(Path.Combine(saves, "save0")), person, morality, sect);
        Console.WriteLine("人物好感、門派關係、本槽道德與草稿往返檢查通過");
    }

    private static void CheckPeopleBatch(Relations data, byte[] bytes, string person, string morality, string sect)
    {
        const string guoXiang = "HAOGAN郭襄";
        const string yangNianXi = "HAOGAN杨念昔";
        const string yangTemplate = "HAOGAN黄衫女子";
        const string unknown = "HAOGAN未識別";
        var draft = new SaveDraft(bytes);
        var original = new XElement(draft.Root);
        var rows = data.Rows(draft.Root);
        var present = rows.Single(row => row.Key == guoXiang);
        var missing = rows.First(row => row.Kind == RelationKind.Person && !row.Present && row.Key != yangNianXi);
        Assert(present is { Kind: RelationKind.Person, Present: true, Writable: true, Raw: "50" },
            "本槽與角色表都能核對的郭襄應可加入批次。");
        Assert(rows.SingleOrDefault(row => row.Key == yangNianXi) is { Kind: RelationKind.Person, Present: false },
            "楊念昔缺欄應以劇情使用的原始鍵列出。");

        string[] existing = [person, present.Key];
        var increase = data.EditPeople(draft.Root, existing, "5", 1, false);
        Assert(increase.Group == Relations.PersonGroup && XNode.DeepEquals(original, draft.Root),
            "批次預覽歸入人物好感，並維持原草稿。");
        draft.Apply(increase);
        var expectedIncrease = new XElement(original);
        Rules.Key(expectedIncrease, person).SetAttributeValue("v", "65");
        Rules.Key(expectedIncrease, present.Key).SetAttributeValue("v", "55");
        Assert(draft.Changes.Count == 1 && XNode.DeepEquals(expectedIncrease, draft.Root),
            "批次增加只改兩位選定人物，並保留一筆草稿。");
        draft.Apply(data.EditPeople(draft.Root, existing, "5", 2, false));
        Assert(XNode.DeepEquals(original, draft.Root), "批次減少應逐一依人物現值計算。");

        var formatted = new XElement(original);
        Rules.Key(formatted, person).SetAttributeValue("v", "+60");
        data.EditPeople(formatted, existing, "60", 0, false).Edit(formatted);
        Assert(formatted.ValueOf(person) == "+60" && formatted.ValueOf(present.Key) == "60",
            "同值人物維持原寫法，其他選取人物仍會更新。");

        void RejectBatch(XElement save, string[] keys, string input, int mode, bool includeMissing, string label)
        {
            var before = new XElement(save);
            Reject(() => data.EditPeople(save, keys, input, mode, includeMissing), label);
            Assert(XNode.DeepEquals(before, save), $"批次遭拒絕後原草稿須保留。{label}");
        }

        RejectBatch(draft.Root, [person, missing.Key], "60", 0, false, "預設不可建立缺欄人物。");
        RejectBatch(draft.Root, [person, missing.Key], "1", 1, true, "缺欄人物不可做加法。");
        RejectBatch(draft.Root, [person, missing.Key], "1", 2, true, "缺欄人物不可做減法。");
        RejectBatch(draft.Root, [person, yangTemplate], "60", 0, true, "楊念昔的角色模板鍵不可另建好感。");
        RejectBatch(draft.Root, [person], "60", 0, false, "全批同值不可加入草稿。");
        RejectBatch(draft.Root, [person, person], "61", 0, false, "重複選取不可加入草稿。");
        RejectBatch(draft.Root, existing, "-1", 0, false, "人物好感不可設為負值。");
        RejectBatch(draft.Root, existing, "51", 2, false, "任一結果低於零應整批拒絕。");
        RejectBatch(draft.Root, existing, "2147483647", 1, false, "溢位應整批拒絕。");
        foreach (string key in new[] { morality, sect, "HAOGANntr" })
            RejectBatch(draft.Root, [person, key], "61", 0, true, $"「{key}」不可加入人物好感批次。");

        var invalid = new XElement(original);
        invalid.Add(new XElement("k", new XAttribute("k", unknown), new XAttribute("v", "50")));
        RejectBatch(invalid, [person, unknown], "61", 0, true, "用途未確認的鍵保留唯讀。");
        var invalidPerson = Rules.Key(invalid, present.Key);
        invalidPerson.SetAttributeValue("v", "win#50");
        RejectBatch(invalid, existing, "61", 0, true, "任一人物原值無效應整批拒絕。");
        invalidPerson.SetAttributeValue("v", "50");
        invalid.Add(new XElement(invalidPerson));
        RejectBatch(invalid, existing, "61", 0, true, "任一人物原鍵重複應整批拒絕。");
        Assert(!draft.Dirty, "拒絕的批次與相抵操作均無實際差異。");

        var mixed = data.EditPeople(draft.Root, [person, present.Key, yangNianXi], "60", 0, true);
        draft.Apply(mixed);
        var reread = new SaveDraft(draft.Encode()).Root;
        Assert(draft.Changes.Count == 1 && XNode.DeepEquals(draft.Root, reread)
            && reread.ValueOf(yangNianXi) == "60", "改現值與建立缺欄應同筆寫入，重讀保留劇情原鍵。");
        Rules.Key(reread, yangNianXi).Remove();
        var expectedMixed = new XElement(original);
        Rules.Key(expectedMixed, present.Key).SetAttributeValue("v", "60");
        Assert(XNode.DeepEquals(expectedMixed, reread), "同值應略過，其他人物、門派、道德與計數應保留。");
        Reject(() => draft.Apply(mixed), "已套用的批次不可重播。");

        draft.Apply(data.Edit(draft.Root, morality, "51", 0));
        draft.Remove(0);
        var expectedUndo = new XElement(original);
        Rules.Key(expectedUndo, morality).SetAttributeValue("v", "51");
        Assert(draft.Changes.Count == 1 && XNode.DeepEquals(expectedUndo, draft.Root),
            "撤銷整批要恢復人物原值並移除新鍵，保留後來的道德草稿。");

        draft.Apply(data.EditPeople(draft.Root, [yangNianXi], "70", 0, true));
        var beforeStale = new XElement(draft.Root);
        Reject(() => draft.Apply(mixed), "缺欄在確認前已建立時，整批預覽須失效。");
        Assert(draft.Changes.Count == 2 && XNode.DeepEquals(beforeStale, draft.Root),
            "過期批次不得在較晚的新增失敗前留下先前人物的改動。");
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
