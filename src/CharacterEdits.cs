using System.Xml.Linq;
using static JinYongX.Rules;

namespace JinYongX;

internal static class CharacterEdits
{
    private static void AddAfter(XElement parent, XElement node, params string[] prior)
    {
        var last = parent.Elements().LastOrDefault(x => prior.Contains(x.Name.LocalName) && x.Name.Namespace == XNamespace.None);
        if (last != null) last.AddAfterSelf(node);
        else parent.AddFirst(node);
    }

    private static void ReplaceRow(XContainer owner, string kind, int index, XElement expected, XElement? replacement)
    {
        // 撤銷其他操作時，位移後的同款裝備可能連詞綴都相同。核對整個容器的排列。
        Check(expected.Parent != null && owner.Elements(kind).Select(e => e.Attr("n"))
            .SequenceEqual(expected.Parent.Elements(kind).Select(e => e.Attr("n"))));
        var actual = owner.Elements(kind).ElementAtOrDefault(index);
        Check(actual != null && XNode.DeepEquals(actual, expected));
        if (replacement == null) actual!.Remove();
        else actual!.ReplaceWith(new XElement(replacement));
    }

    public static Change Skill(XElement save, Catalog catalog, int index, string kind, string name,
        int level, int experience, bool? enabled = null, bool forget = false)
    {
        var role = Role(save, index);
        Check(Catalog.SkillTypes.ContainsKey(kind) && name.Length > 0, "請選擇武學。");
        var rows = role.Elements(kind).ToArray();
        var found = rows.Where(r => r.Attr("name") == name).ToArray();
        Check(found.Length <= 1, "同一人有多筆同名武功，無法辨識實例。");
        var original = found.SingleOrDefault();
        Check(original != null || (!forget && catalog.Skills[kind].ContainsKey(name)), "此招式缺少圖鑑依據。");
        bool switchInner = kind == "i" && enabled == true;
        if (original != null && (forget || enabled == false))
        {
            Check(role.Attr("currentSkillName") != name, "請先在遊戲內切換當前招式。");
            Check(kind != "i" || Number(original.Attr("equipped")) == 0, "請先選擇另一門主修內功。");
            Check(kind != "sk" || rows.Any(r => r != original && Number(r.Attr("equipped")) > 0),
                "請先啟用另一門外功，保留可出招的武學。");
        }
        if (kind != "sp") Check(level > 0 && experience >= 0, "武學等級須為正數，經驗不可為負。");
        var updated = original == null
            ? new XElement(kind, new XAttribute("equipped", 0), new XAttribute("level", 0),
                new XAttribute("exp", 0), new XAttribute("name", name))
            : new XElement(original);
        if (kind != "sp")
        {
            updated.SetAttributeValue("level", level);
            updated.SetAttributeValue("exp", experience);
        }
        if (enabled != null) updated.SetAttributeValue("equipped", enabled.Value ? 1 : 0);
        string Describe(XElement r) => (kind == "sp" ? "" : $"{r.Attr("level")} 級／經驗 {r.Attr("exp")} ")
            + $"啟用值 {r.Attr("equipped")}";
        var desc = $"{Catalog.SkillTypes[kind]}・{name}　{(original == null ? "未學" : Describe(original))} → "
            + (forget ? "遺忘" : Describe(updated));
        if (switchInner)
        {
            var off = rows.Where(r => r != original && Number(r.Attr("equipped")) > 0).Select(r => r.Attr("name")).ToArray();
            if (off.Length > 0) desc += $"，解除 {string.Join("、", off)}";
        }
        return new(Identity(role), desc, x =>
        {
            var person = Role(x, index);
            var skills = person.Elements(kind).ToArray();
            var matched = skills.Where(s => s.Attr("name") == name).ToArray();
            Check(matched.Length == found.Length && XNode.DeepEquals(matched.SingleOrDefault(), original));
            if (kind == "i" || forget || enabled != null)
                Check(XNode.DeepEquals(new XElement("rows", rows), new XElement("rows", skills)));
            if (switchInner)
                foreach (var skill in skills) skill.SetAttributeValue("equipped", 0);
            if (forget) matched.Single().Remove();
            else if (original != null) matched.Single().ReplaceWith(new XElement(updated));
            else AddAfter(person, new XElement(updated), kind == "sk" ? ["sk"] : kind == "i" ? ["sk","i"] : ["sk","i","sp"]);
        });
    }

    public static Change Talent(XElement root, Catalog catalog, int index, string name, bool add)
    {
        var role = Role(root, index);
        string original = role.Attr("talent");
        var values = original.Split('#', StringSplitOptions.RemoveEmptyEntries).ToList();
        Check(role.Attribute("talent") != null && name.Length != 0 && !name.Contains('#') && catalog.Talents.ContainsKey(name),
            "缺少自身天賦欄或此項天賦的定義。");
        Check(values.Count(v => v == name) == (add ? 0 : 1), "此天賦已存在、重複或不屬於該角色自身。");
        if (add) values.Add(name);
        else values.Remove(name);
        return new(Identity(role), $"{(add ? "加入" : "移除")}自身天賦・{name}", x =>
        {
            var person = Role(x, index);
            Check(person.Attr("talent") == original);
            person.SetAttributeValue("talent", string.Join('#', values));
        });
    }

    public static Change Item(XElement root, Catalog catalog, string name, int row, int count)
    {
        Check(catalog.Items.TryGetValue(name, out var item) && Catalog.MayAdd(item),
            "缺少圖鑑，或屬於用途未確認、任務及場景物品。");
        bool gear = Catalog.IsGear(item);
        var existing = root.Elements("i").ToArray();
        var original = row < 0 ? null : existing.ElementAtOrDefault(row);
        Check(row == -1 || (original != null && original.Attr("n") == name));
        Check(count >= 0 && (count > 0 || original != null), "請輸入有效數量。");
        if (original == null)
        {
            Check(gear || existing.All(e => e.Attr("n") != name), "已有同名道具，請從背包列調整。");
            Check(!gear || count == 1, "單件裝備請一次新增一件。");
        }
        else
        {
            Check(!gear && !original.HasElements || count == 0, "單件裝備與帶詞綴物品不能直接變更堆疊量。");
            Number(original.Attr("c"), 1);
            if (count == 0) Check(!original.Elements().Any(e => e.Name != "t") &&
                original.Attributes().All(a => a.Name == "n" || a.Name == "c"), "含未知資料，無法安全移除。");
        }
        var before = original?.Attr("c") ?? "0";
        var after = original == null ? new XElement("i", new XAttribute("n", name)) : new XElement(original);
        after.SetAttributeValue("c", count);
        return new("背包", $"{name}　{(row < 0 ? "新增" : $"第 {row+1} 筆")}　{before} → {count}" +
            (count == 0 ? $"（移除本筆及 {after.Elements("t").Count()} 條詞綴）" : ""), save =>
        {
            if (original == null)
            {
                Check(gear || save.Elements("i").All(i => i.Attr("n") != name));
                AddAfter(save, new XElement(after), "Roles", "i");
            }
            else ReplaceRow(save, "i", row, original, count == 0 ? null : after);
        });
    }

    public static string? GearBlock(XElement role, XElement item)
    {
        if (!Catalog.IsGear(item)) return "未識別為裝備";
        foreach (var req in item.Elements("require"))
        {
            string field = req.Attr("name"), value = req.Attr("argvs");
            if (Fields.TryGetValue(field, out var label))
            {
                if (!int.TryParse(value, out int min) || !int.TryParse(role.Attr(field), out int current) || current < min)
                    return $"依存檔基值需 {label} {value}";
            }
            else if (field == "female" || field == "rolekey")
            {
                if (role.Attr(field == "rolekey" ? "key" : field) != value) return "角色條件不符";
            }
            else if (field == "talent")
            {
                if (!role.Attr("talent").Split('#').Contains(value)) return "需要自身天賦 " + value;
            }
            else return $"尚未驗證的條件 {field}";
        }
        return null;
    }

    public static Change Equip(XElement root, Catalog catalog, int index, int row, bool wear)
    {
        var role = Role(root, index);
        var from = (wear ? root : role).Elements(wear ? "i" : "e").ElementAtOrDefault(row)
            ?? throw new InvalidOperationException("請選取裝備。");
        string name = from.Attr("n");
        Check(from.Attr("c") == "1" && Catalog.IsGear(catalog.Items.GetValueOrDefault(name)), "僅限可辨識的單件裝備。");
        var def = catalog.Items[name];
        var worn = role.Elements("e").ToArray();
        var same = worn.Where(e => catalog.Items.GetValueOrDefault(e.Attr("n"))?.Attr("type") == def.Attr("type")).ToArray();
        if (wear)
        {
            if (GearBlock(role, def) is { } error) throw new InvalidOperationException(error);
            Check(same.Length <= 1 && worn.All(e => Catalog.IsGear(catalog.Items.GetValueOrDefault(e.Attr("n")))
                && e.Attr("c") == "1"), "穿戴清單含未知或衝突的裝備位置。");
        }
        var previous = same.FirstOrDefault();
        string description = wear ? $"穿戴 {name}" + (previous == null ? "" : $"，{previous.Attr("n")} 退回背包")
            : $"卸下 {name}，放回背包";
        return new(Identity(role), description + "（保留單件詞綴）", save =>
        {
            var actor = Role(save, index);
            Check(XNode.DeepEquals(new XElement("gear", actor.Elements("e")), new XElement("gear", worn)));
            if (wear)
            {
                Check(GearBlock(actor, def) == null);
                var outfit = new XElement(from) { Name = "e" };
                ReplaceRow(save, "i", row, from, previous == null ? null : new XElement(previous) { Name = "i" });
                if (previous == null) actor.Add(outfit);
                else ReplaceRow(actor, "e", Array.IndexOf(worn, previous), previous, outfit);
            }
            else
            {
                ReplaceRow(actor, "e", row, from, null);
                AddAfter(save, new XElement(from) { Name = "i" }, "Roles", "i");
            }
        });
    }

    public static Change Affix(XElement root, Catalog catalog, int row, int pos, string kind, string args, bool remove)
    {
        var item = root.Elements("i").ElementAtOrDefault(row) ?? throw new InvalidOperationException("請先選擇背包裝備。");
        Check(Catalog.IsGear(catalog.Items.GetValueOrDefault(item.Attr("n"))) && item.Attr("c") == "1", "僅限單件裝備。");
        var next = new XElement(item);
        var old = pos < 0 ? null : next.Elements("t").ElementAtOrDefault(pos);
        Check(pos == -1 || old != null);
        var label = old == null ? "新增" : $"{old.Attr("name")} {old.Attr("argvs")}";
        if (remove)
        {
            Check(old != null, "請先選擇要移除的詞綴。");
            old!.Remove();
        }
        else
        {
            var parts = args.Split(',');
            Check(parts.Length == 2, "請使用兩欄參數，並以半形逗號分隔。");
            switch (kind)
            {
                case "attack": case "defence": Number(parts[0]); Number(parts[1]); break;
                case "mingzhong": Number(parts[0]); Check(parts[1] == "", "命中第二欄請留空。"); break;
                case "powerup_skill": case "powerup_internalskill":
                    Check(catalog.Skills[kind == "powerup_skill" ? "sk" : "i"].ContainsKey(parts[0]), "請選擇有效武學。");
                    Number(parts[1]); break;
                case "talent": Check(catalog.Talents.ContainsKey(parts[0]) && parts[1] == "", "請選擇有效天賦。"); break;
                case "attribute":
                    Check(catalog.Attributes.Contains(parts[0]), "找不到該屬性。");
                    Number(parts[1]); break;
                default: throw new InvalidOperationException("此效果尚未驗證。");
            }
            if (old == null) next.Add(new XElement("t", new XAttribute("name", kind), new XAttribute("argvs", args), new XAttribute("lv", "-1")));
            else { old.SetAttributeValue("name", kind); old.SetAttributeValue("argvs", args); }
        }
        return new($"背包第 {row+1} 筆・{item.Attr("n")}", $"{label} → {(remove ? "移除" : kind + " " + args)}",
            save => ReplaceRow(save, "i", row, item, next));
    }
}
