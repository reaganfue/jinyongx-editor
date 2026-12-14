using System.IO;
using System.Text.Json;
using System.Xml.Linq;
using static JinYongX.Rules;

namespace JinYongX;

internal static class ItemDesignChecks
{
    public static void Run(string module)
    {
        var temp = Directory.CreateTempSubdirectory("JinYongX-ItemDesign-");
        try
        {
            string scripts = Directory.CreateDirectory(Path.Combine(temp.FullName, "SSWS", "Scripts")).FullName;
            foreach (string file in new[] { "items.xml", "skills.xml", "internal_skills.xml", "special_skills.xml", "resource.xml" })
                File.Copy(Path.Combine(module, "Scripts", file), Path.Combine(scripts, file));
            string fileName = Path.Combine(scripts, "items.xml");
            byte[] original = File.ReadAllBytes(fileName);
            var items = new WorkshopTable(scripts, WorkshopDefinition.Items);
            var snapshot = File.ReadAllBytes(Path.Combine(module, "saves", "save2"));
            CheckTemplates(items, snapshot);
            var team = File.ReadAllBytes(Path.Combine(module, "saves", "save0"));
            var armor = new WorkshopDraft(1, "items.xml", items.SourceSha256, "粗布道袍", "替換道袍", []);
            Check(items.Trial(armor, team, 0, 1).Contains("金丝道袍 退回背包"), "試裝防具須核對舊品去向及其他隊員。");
            Check(original.SequenceEqual(File.ReadAllBytes(fileName)), "試裝後隔離原表應保持不變。");
            CheckStructure(fileName, temp.FullName);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    private static void CheckTemplates(WorkshopTable items, byte[] snapshot)
    {
        var drug = new WorkshopDraft(1, "items.xml", items.SourceSha256, "小还丹", null, []);
        foreach (var item in items.Entries)
        {
            string key = item.Attr("name");
            var rows = items.Effects(key);
            var unchanged = drug with { Key = key, Effects = rows };
            Check(items.Preview(unchanged).Count == 0, $"「{key}」讀回清單不應產生差異。");
            // 把原表的每種參數當作新增輸入，驗證規則可接受本機的實際格式。
            items.Preview(unchanged with { Effects = rows.Select(e => e with { SourceIndex = -1 }).ToList() });
        }
        var reference = items.Entries.First(e => e.Attr("name") == drug.Key);
        reference.RemoveNodes();
        Check(items.Effects(drug.Key).Count == 2, "搜尋索引不可改動範本。");
        string[] before = items.Effects(drug.Key).Select(e => e.Args).ToArray();
        var heal = items.Effects(drug.Key).Single(e => e.Name == "AddHp");
        var legacy = drug with { Values = new() { [$"{heal.SourceIndex}/argvs"] = "1350" } };
        var oldContract = new { legacy.Schema, legacy.File, legacy.SourceSha256, legacy.Key, legacy.NewKey, legacy.Values };
        Check(JsonSerializer.SerializeToUtf8Bytes(legacy).SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(oldContract)),
            "舊版設計稿不可改變副本收據雜湊。");
        var edited = drug with { Effects = items.Effects(drug.Key).Select(e => e == heal ? e with { Args = "1350" } : e).ToList() };
        Check(items.Candidate(legacy).SequenceEqual(items.Candidate(edited)), "舊參數稿與新版清單應產生同一份表。");
        Check(items.Effects(drug.Key).Select(e => e.Args).SequenceEqual(before), "調整效果不可污染原表。");
        Reject(() => items.Preview(legacy with { Effects = [] }), "同時指定舊子列與新清單");
        Reject(() => items.Preview(drug with { Values = new() { ["drop"] = "yes" } }), "無效掉落旗標");
        var removed = Candidate(items, drug with { Effects = [], Values = new() { ["drop"] = "false" } });
        Check(!removed.HasElements && removed.Attr("drop") == "false", "清空效果與關閉共用掉落。");

        byte[] saved = snapshot.ToArray();
        foreach (string key in new[] { "木刀", "粗布道袍" })
        {
            var gear = drug with { Key = key, NewKey = "工作室" + key, Effects = [.. items.Effects(key), new(-1, "require", "level", "1")] };
            string log = items.Trial(gear, snapshot, 0, 1);
            Check(log.Contains("穿戴 " + gear.NewKey) && log.Contains("卸下 " + gear.NewKey), $"{key} 新品試裝與卸下。");
            Reject(() => items.Trial(gear, snapshot, 0, 2), "裝備一次兩件");
            Reject(() => items.Trial(gear with { Effects = [new(-1, "require", "level", "2")] }, snapshot, 0, 1),
                "忽略試裝所需等級");
        }
        Check(saved.SequenceEqual(snapshot), "試裝與失敗時須保留進度快照。");
    }

    private static void CheckStructure(string fileName, string output)
    {
        File.WriteAllText(fileName, """
            <root xmlns:extra="urn:extension">
              <item name="原品" type="3" drop="true" unknown="保留">
                <trigger name="attack" argvs="3,0" lv="7" extra:key="甲"><extra:detail/></trigger>
                <!--保留註解-->
                <skills><skill name="其他"/></skills>
                <require name="item" argvs="原品,1"/>
                <extra:trigger name="不編輯" argvs="0"/>
                <trigger name="defence" argvs="2,0" other="乙"/>
                <require name="!item" argvs="原品,2,6"/>
                <require name="item" argvs="原品二,3,0"/>
              </item>
              <item name="原品二" type="3" drop="false"/>
              <item name="原品三" type="0">
                <trigger name="AddHp" argvs="5"/>
                <trigger name="AddHp" argvs="5"/>
              </item>
            </root>
            """);
        var items = new WorkshopTable(Path.GetDirectoryName(fileName)!, WorkshopDefinition.Items);
        var rows = items.Effects("原品");
        Check(rows.Select(e => e.SourceIndex).SequenceEqual([0, 2, 4, 5, 6]), "子列索引應跳過非效果及命名空間節點。");
        var original = new WorkshopDraft(1, "items.xml", items.SourceSha256, "原品", "新品", []);
        var swapped = items.Effects("原品三");
        swapped.Reverse();
        Check(items.Preview(original with { Key = "原品三", NewKey = null, Effects = swapped }).Count == 0,
            "交換兩列完全相同的效果不應產生變更。");
        var unchanged = Candidate(items, original);
        Check(unchanged.Attr("drop") == "false" && unchanged.Elements("require").Select(r => r.Attr("argvs"))
            .SequenceEqual(["新品,1", "新品,2,6", "原品二,3,0"]), "舊稿新品只改自身條件，保留原始參數個數。");
        var design = original with
        {
            Values = new() { ["drop"] = "true" },
            Effects = [
                rows[2] with { Args = "8,0" }, new(-1, "trigger", "attribute", "身法,-3"),
                rows[0] with { Name = "AddHp", Args = "77" }, rows[3], rows[4],
                new(-1, "require", "item", "原品,4,1")]
        };
        var changes = items.Preview(design);
        Check(changes.Any(c => c.Label.Contains("順序")) && changes.Any(c => c.Label.Contains("移除")) &&
            changes.Any(c => c.Label.Contains("新增")) && changes.Any(c => c.After == "新品,2,6"), "預覽須含增刪、排序與自身條件。");
        string path = Path.Combine(output, "item.jxdraft.json");
        items.SaveDraft(path, design);
        var reloaded = WorkshopTable.ReadDraft(path);
        Check(reloaded.Effects!.SequenceEqual(design.Effects!) && items.Preview(reloaded).SequenceEqual(changes),
            "保留設計稿列序與原始參數。");
        var result = Candidate(items, reloaded);
        Check(result.Attr("drop") == "true" && result.Attr("unknown") == "保留", "可明確沿用允許掉落並保留未知欄位。");
        var triggers = result.Elements("trigger").ToArray();
        Check(triggers.Select(t => t.Attr("name")).SequenceEqual(["defence", "attribute", "AddHp"]) &&
            triggers.Select(t => t.Attr("argvs")).SequenceEqual(["8,0", "身法,-3", "77"]), "排序與更換效果及參數。");
        XNamespace extra = "urn:extension";
        Check(triggers[0].Attr("other") == "乙" && triggers[2].Attr("lv") == "7" &&
            (string?)triggers[2].Attribute(extra + "key") == "甲" && triggers[2].Element(extra + "detail") != null,
            "未知屬性與巢狀資料須跟隨原始效果。");
        Check(result.Nodes().OfType<XComment>().Single().Value == "保留註解" && result.Element("skills") != null &&
            result.Element(extra + "trigger")?.Attr("name") == "不編輯", "保留註解、武學及命名空間節點。");
        Check(result.Elements("require").Select(r => r.Attr("argvs")).SequenceEqual(["新品,2,6", "原品二,3,0", "新品,4,1"]),
            "含新列的自身條件同步改名，跨物品維持原鍵。");
        Check(!Candidate(items, original with { Key = "原品二", Effects = [new(-1, "trigger", "attack", "0,0")] })
            .IsEmpty, "無原列也可新增效果。");

        Reject(() => items.Preview(design with { Effects = [rows[0], rows[0]] }), "重複來源列");
        Reject(() => items.Preview(design with { Effects = [rows[0] with { SourceIndex = 1 }] }), "挪用非效果節點");
        Reject(() => items.Preview(design with { Effects = [rows[0] with { Kind = "require" }] }), "來源種類不符");
        foreach (WorkshopEffect invalid in new WorkshopEffect[] {
            new(-1, "unknown", "attack", "0,1"), new(-1, "trigger", "", "1"),
            new(-1, "trigger", "attack", "1"), new(-1, "trigger", "attribute", "悟性,1.5"),
            new(-1, "trigger", "AddHp", "2147483648"), new(-1, "trigger", "AddBuff", "堅守.5"),
            new(-1, "require", "level", "A"), new(-1, "require", "item", "甲#乙,2"),
            new(-1, "require", "!item", "甲,0"), new(-1, "require", "item", "甲,1,7"),
            new(-1, "require", "!item", "甲,1,2,3") })
            Reject(() => items.Preview(design with { Effects = [invalid] }), $"無效效果或條件 {invalid}");
    }

    private static XElement Candidate(WorkshopTable items, WorkshopDraft draft)
    {
        using var stream = new MemoryStream(items.Candidate(draft));
        var root = GameXml.Read(stream).Root!;
        var result = root.Elements("item").Single(item => item.Attr("name") == (draft.NewKey ?? draft.Key));
        if (draft.NewKey != null)
        {
            var old = GameXml.Load(Path.Combine(items.ScriptsDir, "items.xml"));
            Check(root.Elements("item").Except([result]).SequenceEqual(old.Elements("item"), XNode.EqualityComparer),
                "複製新品不可改動原品或其他道具。");
        }
        return result;
    }

    private static void Reject(Action action, string label)
    {
        try { action(); }
        catch (Exception error) when (error is InvalidDataException or InvalidOperationException) { return; }
        throw new InvalidOperationException($"應拒絕{label}。");
    }
}
