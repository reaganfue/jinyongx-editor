using System.Globalization;

namespace JinYongX;

// V19 的 ItemTrigger 說明與實際表格分開看。相同代碼在道具及武功表的分隔符號可能不同。
internal sealed record EffectGuide(string[] Labels, string Example, string Note = "", char Separator = ',',
    bool TrailingComma = false)
{
    public static EffectGuide For(string code, bool condition = false, bool skill = false)
    {
        var title = Workshop.EffectTitle(code);
        if (condition) return code switch
        {
            "item" or "!item" => new(["物品", "數量門檻", "統計範圍"], "木刀,2,0", "第三段可省略，預設只計背包。"),
            "talent" => new(["所需天賦"], "金刚"),
            "rolekey" => new(["角色原文鍵"], "韩菱纱,夙玉", "多名角色以半形逗號分隔。"),
            "story" => new(["劇情鍵", "條件說明"], "original_道心种魔需要,道心种魔"),
            "female" or "male" => new(["性別條件"], "1", "填 1 套用條件，原表的 0 可保留。"),
            "level" or "bili" or "gengu" or "wuxing" or "shenfa" or "dingli" or "fuyuan" or
            "quanzhang" or "jianfa" or "daofa" or "qimen" or "wuxue" or "neigong"
                => new([title + "門檻"], "10", "填寫所需的整數。"),
            _ => Unknown()
        };
        return code switch
        {
            "attack" => new(["攻擊力", "暴擊率加值（百分點）"], "10,1"),
            "defence" => new(["防禦力", "降低被暴擊率（百分點）"], "15,0"),
            "解毒" => new(["解毒等級", "持續時間"], "5,5"),
            "attribute" => new(["屬性", "增減值"], "身法,5"),
            "skill" or "internalskill" => new([code == "skill" ? "外功名稱" : "內功名稱", "學習等級上限"],
                code == "skill" ? "罗汉拳,10" : "龙象般若功,10",
                "秘籍只指定要教的武功與等級。調整增幅請在範本庫選「內功」→「編輯參數」。"),
            "specialskill" => new(["特殊技能名稱"], "凌波微步"),
            "talent" => new(["被動天賦"], "百毒不侵"),
            "eq_talent" => new(["裝備生效的天賦"], "斗魂"),
            "powerup_internalskill" => new(["目標內功", "增益（%）"], "九阳神功,50",
                "只增強指定內功的攻防加成。填 50 代表原加成乘 1.5，暴擊率增幅另計。"),
            "powerup_skill" => new(["目標外功", "威力增幅（%）"], "野球拳,50"),
            "powerup_uniqueskill" => new(["目標絕技", "威力增幅（%）"], "碧海潮生曲,30"),
            "powerup_aoyi" => new(["奧義名稱", "威力增幅（%）", "發動機率加成（%）"], "华山一剑,15,10"),
            "powerup_jianfa" or "powerup_daofa" or "powerup_quanzhang" or "powerup_qimen" or "powerup_xianshu"
                => new([title + "（%）"], "10"),
            "critical" or "criticalp" or "xi" => new([title + "（%）"], "10"),
            "anti_debuff" => new(["負面狀態抵抗（%）"], "30", "填 30 代表 30%。本版合計抗性最高 90%，各狀態另行判定。"),
            "mingzhong" => new(["命中率加成（%）"], skill ? "30" : "30,", TrailingComma: !skill),
            "sp" => new(["集氣速度加值"], skill ? "0.1" : "1,", skill ? "可填小數。" : "填整數。", TrailingComma: !skill),
            "AddBuff" => new(["狀態名稱", "強度", "持續回合", "機率（%，可留空）"], "防御强化.30.2",
                "第四欄留空時保留三段格式。", '.'),
            "animation" => new(["角色名稱", "動畫代碼"], "血刀门弟子,fanseng", "單段動畫代碼可使用原始參數。"),
            "RecoverHp" or "RecoverMp" => new([title + "（%）"], "10"),
            "AddHp" or "AddMp" or "Balls" => new([title + "增加量"], code == "Balls" ? "2" : "1000"),
            "AddMaxBili" or "AddMaxDaofa" or "AddMaxDingli" or "AddMaxFuyuan" or "AddMaxGengu" or
            "AddMaxJianfa" or "AddMaxQimen" or "AddMaxQuanzhang" or "AddMaxShenfa" or "AddMaxWuxing" or
            "AddMaxHp" or "AddMaxMp" => new([title + "增加量"], "10"),
            "att_atk" or "att_def" => new([title + "加值"], "100", "社群裝備範本。V19 原表使用攻擊或防禦的雙欄格式。"),
            "NLS" or "NLS2" => new(["武學原文名稱"], "罗汉拳", "社群秘籍範本。V19 建議選「傳授外功」或「傳授內功」。"),
            "SwitchGameScene" => new(["場景參數"], "story#劇情原文鍵@顯示文字", "社群格式，請替換為模組的實際劇情鍵與文字。"),
            "att_atk_pct" or "att_def_pct" or "att_gedang" or "att_poge" or "att_baoji" or "att_anticriticalp"
                or "base_pozhao" or "base_chaizhao" or "anti_special_def" or "powerup_special" or "getitem" or "祛毒"
                => new([], "", $"社群代碼「{title}」未提供參數規格。請保留原文，未確認前避免新增。"),
            "15" => new([], "", "原表使用數字 15 作為效果名，作用待確認。請保留原文。"),
            "" => new([], "", "請先選擇效果。"),
            _ => Unknown()
        };
        static EffectGuide Unknown() => new([], "", "自訂代碼的格式未確認。請核對來源定義，保留完整原文。");
    }

    internal static string? Percent(string raw)
    {
        if (!decimal.TryParse(raw, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out var value) || Math.Abs(value) > decimal.Truncate(decimal.MaxValue / 100m))
            return null;
        return (value * 100m).ToString("0.############################", CultureInfo.InvariantCulture);
    }

    public string Describe(string code, string raw)
    {
        var parts = Split(code, raw);
        if (parts == null) return GameXml.Traditional(raw);
        return string.Join("、", parts.Select((value, i) => value == "" ? "" :
            Labels[i].EndsWith("（%）", StringComparison.Ordinal)
                ? $"{Labels[i][..^3]} {value}%" : $"{Labels[i]} {GameXml.Traditional(value)}").Where(t => t != ""));
    }

    public string[]? Split(string code, string raw)
    {
        if (Labels.Length == 0) return null;
        if (raw.Length == 0) return Enumerable.Repeat("", Labels.Length).ToArray();
        if (code == "rolekey") return [raw];
        var parts = raw.Split(Separator);
        if (TrailingComma) return parts is [var value, ""] ? [value] : null;
        if (code == "AddBuff" && parts.Length == 3) return [.. parts, ""];
        return parts.Length == Labels.Length ? parts : null;
    }

    public string Join(string code, string[] parts)
    {
        if (TrailingComma) return parts[0] + ",";
        return string.Join(Separator, code == "AddBuff" && parts[3] == "" ? parts[..3] : parts);
    }
}
