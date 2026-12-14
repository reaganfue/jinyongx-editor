namespace JyGame
{
    internal static partial class JxBattleLive
    {
        internal static void AdjustDamage(AttackResult result, BattleSprite source, BattleSprite target)
        {
            if (result == null || result.Hp <= 0 || !ActiveFor(source) || !ActiveFor(target) ||
                source.battleRole == null || target.battleRole == null || source.IsDead || target.IsDead ||
                source.Team != 1 || target.Team != 2 || target.Hp <= 0) return;

            // 保留原本的致死傷害以及遊戲後續的復活判定。
            if ((FlagsFor(source) & 32) != 0)
            {
                if (result.Hp < target.Hp) result.Hp = target.Hp;
                return;
            }
            if (DamagePercent <= 100) return;
            long scaled = (long)result.Hp * DamagePercent / 100;
            result.Hp = scaled > int.MaxValue ? int.MaxValue : (int)scaled;
        }
    }
}
