using System.Globalization;
using System.IO;

namespace JinYongX;

internal sealed record HeroAssemblyState(bool Hero900, HeroCombat Combat, bool Live = false);

internal sealed record HeroCombat(int? Attack, int? DefenceUnits)
{
    internal static HeroCombat Default { get; } = new(null, null);
    private const int Scale = 1_000_000;
    internal static string Percent(int units) => (units / 10000m).ToString("0.####", CultureInfo.InvariantCulture);

    internal void Validate()
    {
        if (Attack is < 0 || DefenceUnits is < 0 or >= Scale)
            throw new InvalidDataException("攻擊不可為負，防禦須在 0% 至未滿 100% 之間。");
    }

    internal static int ParsePercent(string text)
    {
        if (!decimal.TryParse(text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            || value < 0 || value >= 100 || decimal.Truncate(value * 10000m) != value * 10000m)
            throw new InvalidOperationException("防禦請填 0 至未滿 100 的百分數，最多 4 位小數。");
        return (int)(value * 10000m);
    }

    // Role.get_Defence 先除以剩餘傷害比例，再除以 30，面板最後截去小數。
    private static double Raw(int hp, int units) => hp / (1d - HeroCombatPatch.DefenceRate(units)) / 30d;

    internal static int Toughness(int hp, int units)
    {
        Rules.Check(hp > 0 && units is >= 0 and < Scale, "請核對生命上限與防禦。");
        double value = Raw(hp, units);
        Rules.Check(value < int.MaxValue + 1d, "此生命和防禦換算的韌性超出面板整數範圍。");
        return (int)value;
    }

    internal static int FromToughness(int hp, int target)
    {
        int minimum = Toughness(hp, 0);
        Rules.Check(target >= minimum, $"保留生命上限 {hp} 時，韌性至少為 {minimum}。");
        // 找到能達成指定面板整數的最低減傷率。高減傷時相鄰兩格可能跳過目標。
        int low = 0, high = Scale - 1;
        while (low < high)
        {
            int mid = low + (high - low) / 2;
            if (Raw(hp, mid) < target) low = mid + 1;
            else high = mid;
        }
        Rules.Check(Raw(hp, low) >= target && Raw(hp, low) < target + 1d,
            "目前生命上限無法精確換算到此韌性，請改用防禦百分比預覽。");
        return low;
    }

    internal string Summary => $"攻擊　{Attack?.ToString() ?? "依遊戲計算"}　｜　防禦　" +
        (DefenceUnits is int units ? Percent(units) + "%" : "依遊戲計算");
}
