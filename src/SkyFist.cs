using System.IO;
using static JinYongX.WorkshopDefinition;

namespace JinYongX;

internal sealed partial class WorkshopTable
{
    internal const string SkyFistName = "九霄踏岳拳";

    // 沿用 V19 拳掌動畫、音效與圖示。由範本當下的子列定位絕技，不把 XML 列號寫死。
    internal WorkshopDraft SkyFist()
    {
        if (Definition != Skills) throw new InvalidOperationException("九霄踏岳拳須由外功表建立。");
        const string basis = "太极拳";
        var source = Row(basis);
        var children = source.Elements().ToArray();
        int[] moves = Enumerable.Range(0, children.Length).Where(i => children[i].Name == "unique").ToArray();
        if (source.Attr("type") != "0" || moves.Length != 2 || children.Any(c => c.Name != "unique" && c.Name != "trigger"))
            throw new InvalidDataException("本版太極拳的拳掌類別或招式結構不同，未帶入設計。");
        var resources = this.resources.Value?.Root?.Elements("resource").Select(e => e.Attr("key")).ToHashSet();
        foreach (var key in new[] { "天赋.斗转星移", "buff.防御强化", "buff.内伤", "buff.定身", "buff.神行", "buff.轻身" })
            if (resources?.Contains(key) != true) throw new InvalidDataException($"缺少「{key}」，請核對 SSWS 資料版本。");

        var values = new Dictionary<string, string>
        {
            ["info"] = "傳奇武學 · 拳腳功夫 · 內外兼修\n剛柔並濟、借勢化勁、拳鎮山河、步踏九霄。\n" +
                "身如山岳不可撼，步若驚雷不可追。\n一拳起而百川逆流，一足落而天地俱寂。",
            ["hard"] = "12", ["basepower"] = "8", ["step"] = "0.8", ["cd"] = "0",
            ["suit"] = "0", ["tiaohe"] = "1", ["buff"] = "防御强化.2.2.100",
            ["castsize"] = "3", ["covertype"] = "1", ["coversize"] = "1"
        };
        void Move(int index, string name, string info, string level, string distance, string shape,
            string size, string power, string rage, string cooldown, string buff)
        {
            string prefix = index + "/";
            values[prefix + "name"] = name;
            values[prefix + "info"] = info;
            values[prefix + "requirelv"] = level;
            values[prefix + "castsize"] = distance;
            values[prefix + "covertype"] = shape;
            values[prefix + "coversize"] = size;
            values[prefix + "poweradd"] = power;
            values[prefix + "costball"] = rage;
            values[prefix + "cd"] = cooldown;
            values[prefix + "buff"] = buff;
            if (children[index].Attribute("hard") != null) values[prefix + "hard"] = "12";
        }
        Move(moves[0], "拳鎮山河", "沉肩墜肘，借來勢還一拳。拳勁透地，震傷經脈，封住敵人退路。",
            "5", "3", "4", "4", "4", "3", "3", "内伤.3.2.100#定身.1.2.100");
        Move(moves[1], "步踏九霄", "足尖一點，凌空換步。拳勁分走八方，收勢時身輕氣勻。",
            "10", "5", "2", "3", "6", "4", "4", "轻身.2.2.100#神行.3.2.100");
        return new(1, Skills.File, SourceSha256, basis, SkyFistName, values,
            Bonuses: [new("3", "attribute", "根骨,12"), new("5", "defence", "80,10"),
                new("7", "attribute", "身法,18"), new("10", "talent", "斗转星移"),
                new("12", "attack", "60,6"), new("15", "attribute", "搏击格斗,20"),
                new("20", "powerup_quanzhang", "15")],
            RemovedTriggers: Enumerable.Range(0, children.Length).Where(i => children[i].Name == "trigger").ToArray(),
            NewSkillOnly: true, Creator: [new(basis, 0), new(basis, 1)]);
    }
}

internal sealed partial class Workshop
{
    private void LoadSkyFist()
    {
        Rules.Check(staged.Count == 0, "請先整批儲存或移出暫存道具，再建立拳法。");
        var skills = GetTable(Skills);
        string name = WorkshopTable.SkyFistName;
        string? existing = skills.Search(name).SingleOrDefault(n => GameXml.Traditional(n) == GameXml.Traditional(name));
        var draft = existing == null ? skills.SkyFist() : null;
        if (draft != null) skills.Preview(draft);
        if (!AllowDiscard()) return;
        table = skills;
        UpdateControls(() => tableSelector.SelectedItem = Skills);
        ResetFilters();
        string selection = existing ?? draft!.Key;
        SetSubject(selection);
        if (draft != null)
        {
            var baseline = cleanDraft;
            SetSubject(selection, draft);
            cleanDraft = baseline;
        }
        RefreshResults();
        results.ScrollIntoView(selection);
        details.SelectedItem = rangeTab;
        message.Text = draft == null
            ? "已開啟現有的九霄踏岳拳，未重設數值。可按「製成秘籍」或前往武學頁學習。"
            : "已載入九霄踏岳拳。可直接製成秘籍入袋，或只儲存武功。";
    }
}
