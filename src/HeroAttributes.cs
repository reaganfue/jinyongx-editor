using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;
using static JinYongX.Rules;

namespace JinYongX;

internal static class HeroAttributes
{
    private const int AdditionCap = 3000;

    private static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>
    {
        ["wuxing"] = "悟性",
        ["shenfa"] = "身法",
        ["bili"] = "臂力",
        ["gengu"] = "根骨",
        ["fuyuan"] = "福缘",
        ["dingli"] = "定力"
    }.Concat(Growth.Proficiencies).ToDictionary(field => field.Key, field => field.Value);

    public static bool IsHeroField(XElement role, string field) => role.Attr("key") == "主角" && Names.ContainsKey(field);

    public static int Validate(XElement role, string field, int value)
    {
        Check(!IsHeroField(role, field) || value <= HeroLimitPatch.Maximum, "主角六維與四系的基礎值最多可設為 900。");
        return value;
    }

    internal sealed record AttributeRow(string Field, int? Base, long Gear, long Skill, bool GearIncomplete,
        bool SkillIncomplete, IReadOnlyList<Growth.Bonus> Sources)
    {
        internal long? Estimate => GearIncomplete || SkillIncomplete ? null : Base + Gear + Skill;

        // Some GetAdditionAttribute paths cap the combined bonus before AttributeFinalHelper applies talents.
        internal long? EstimateWithCap => Estimate.HasValue && Gear + Skill > AdditionCap ? Base + (long)AdditionCap : null;
    }

    internal sealed record Preview(IReadOnlyList<AttributeRow> Rows, IReadOnlyList<string> Issues);

    internal static Preview Read(Catalog catalog, XElement role)
    {
        var bonuses = Growth.CollectBonuses(catalog, role, Names, "屬性");
        var byField = bonuses.Sources.ToLookup(source => source.Field);
        var rows = new List<AttributeRow>();
        foreach (string field in Names.Keys)
        {
            int? baseValue = int.TryParse(role.Attr(field), NumberStyles.Integer, CultureInfo.InvariantCulture,
                out int parsed) ? parsed : null;
            var sources = byField[field].ToArray();
            long gear = sources.Where(source => !source.RequiredLevel.HasValue).Sum(source => (long)source.Amount);
            long skill = sources.Where(source => source.RequiredLevel.HasValue).Sum(source => (long)source.Amount);
            bool Missing(bool isSkill) => bonuses.Issues.Any(issue => issue.IsSkill == isSkill
                && (issue.Field == null || issue.Field == field));
            rows.Add(new(field, baseValue, gear, skill, Missing(false), Missing(true), sources));
        }
        return new(rows, bonuses.Issues.Select(issue => issue.Message).Distinct().ToArray());
    }
}

public partial class MainWindow
{
    private void ShowHeroAttributes()
    {
        var attributes = HeroAttributes.Read(Books, Person);
        var grid = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        string[] headings = ["屬性", "基礎值（草稿）", "裝備加成", "武學加成", "最終數值（推算）"];
        for (int index = 0; index < headings.Length; index++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        void AddRow(bool heading, params string[] cells)
        {
            int row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int column = 0; column < cells.Length; column++)
            {
                var cell = Label(cells[column], 14, heading ? "#145548" : "#27483F", heading || column == 0);
                Grid.SetRow(cell, row);
                Grid.SetColumn(cell, column);
                grid.Children.Add(cell);
            }
        }

        static string BonusTotal(long amount, bool incomplete) => $"{amount:+#,0;-#,0;0}{(incomplete ? "（已辨識）" : "")}";

        AddRow(true, headings);
        var detail = Stack();
        foreach (var row in attributes.Rows)
        {
            string estimate = row.Estimate?.ToString("N0") ?? "無法推算";
            if (row.EstimateWithCap is long capped) estimate += $"\n{capped:N0}（加成受限時）";
            AddRow(false, Fields[row.Field], row.Base?.ToString("N0") ?? "未記錄或無效",
                BonusTotal(row.Gear, row.GearIncomplete), BonusTotal(row.Skill, row.SkillIncomplete), estimate);

            if (row.Sources.Count == 0) continue;
            var effects = row.Sources.Select(source =>
                $"{source.Source}{(source.RequiredLevel is > 0 ? $"（{source.RequiredLevel} 級生效）" : "")} {source.Amount:+#,0;-#,0;0}");
            detail.Children.Add(Hint($"{Fields[row.Field]}　｜　{string.Join("、", effects)}"));
        }
        var extras = Stack();
        if (detail.Children.Count > 0) extras.Children.Add(new Expander { Header = "加成明細", Content = detail });
        if (attributes.Issues.Count > 0) extras.Children.Add(Warning(string.Join("、", attributes.Issues)));
        Card("六維與兵器熟練度", grid, extras,
            Hint("裝備含單件詞綴。已學內外功達效果等級即納入直接加成。"),
            Hint("推算合計草稿基值與直接加成。加成受限時以合計加成最多 3,000 推算。天賦倍率及其他遊戲結算待讀檔確認。"));
    }
}
