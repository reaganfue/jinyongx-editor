using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace JyGame
{
    internal static partial class JxBattleLive
    {
        // 排除初始化、劇情、勝敗結算及未知狀態。戰場可能完全沒有主角。
        static bool InBattle(BattleField field)
        {
            if (field == null) return false;
            BattleStatus state = field.Status;
            return state == BattleStatus.WaitingForActivePerson || state == BattleStatus.NextActivePersonAction ||
                (state >= BattleStatus.AI && state <= BattleStatus.Acting);
        }

        static bool LivingAlly(BattleSprite unit)
        {
            return unit != null && unit.battleRole != null && unit.Team == 1 && !unit.IsDead &&
                unit.Hp > 0 && unit.Role != null;
        }

        // 在原 setter 前調整輸入，保留遊戲的上限、角色資料同步及畫面更新。
        internal static int ProtectHp(BattleSprite unit, int value)
        {
            if ((FlagsFor(unit) & 1) != 0 && LivingAlly(unit) && unit.MaxHp > 0) return unit.MaxHp;
            return value;
        }

        internal static int ProtectMp(BattleSprite unit, int value)
        {
            if ((FlagsFor(unit) & 2) != 0 && LivingAlly(unit) && unit.MaxMp > 0) return unit.MaxMp;
            return value;
        }

        internal static int ProtectBalls(BattleSprite unit, int value)
        {
            return (FlagsFor(unit) & 8) != 0 && LivingAlly(unit) ? 100 : value;
        }

        internal static bool RejectBuff(BattleSprite unit, BuffInstance value)
        {
            return (FlagsFor(unit) & 16) != 0 && LivingAlly(unit) && value != null &&
                value.buff != null && !string.IsNullOrEmpty(value.buff.Name) && value.IsDebuff;
        }

        internal static bool RejectNamedBuff(BattleSprite unit, string name)
        {
            if ((FlagsFor(unit) & 16) == 0 || !LivingAlly(unit) || string.IsNullOrEmpty(name)) return false;
            return new Buff { Name = name }.IsDebuff;
        }

        static void ApplyEffects(BattleSprite unit, int mask, int pulse)
        {
            if (((mask & 1) != 0 || pulse == 1) && unit.Hp < unit.MaxHp) unit.Hp = unit.MaxHp;
            if (((mask & 2) != 0 || pulse == 1) && unit.MaxMp > 0 && unit.Mp < unit.MaxMp) unit.Mp = unit.MaxMp;
            if ((mask & 8) != 0 && unit.Balls < 100) unit.Balls = 100;
            // 原生方法只清除外功、內外功絕技、特殊技的 CurrentCd，保留 ItemCd。
            if ((mask & 4) != 0 || pulse == 2) unit.SkillCdRecover();
            if ((mask & 16) == 0 || unit.Buffs == null) return;
            for (int i = unit.Buffs.Count - 1; i >= 0; --i)
            {
                BuffInstance item = unit.Buffs[i];
                if (item != null && item.buff != null && !string.IsNullOrEmpty(item.buff.Name) && item.IsDebuff)
                    unit.DeleteBuff(item.buff.Name);
            }
        }

        static string UnitStatus(BattleSprite unit)
        {
            if (unit.IsDead || unit.Hp <= 0) return "已倒下";
            string action;
            switch (unit.Status)
            {
                case BattleSpriteStatus.Moving: action = "移動中"; break;
                case BattleSpriteStatus.PreAttack: action = "準備出招"; break;
                case BattleSpriteStatus.BeAttack: action = "受擊"; break;
                case BattleSpriteStatus.Attacking: action = "出招中"; break;
                default: action = unit.IsCurrent ? "行動中" : "待命"; break;
            }
            if (unit.Buffs == null || unit.Buffs.Count == 0) return action;
            StringBuilder result = new StringBuilder(action);
            for (int i = 0; i < unit.Buffs.Count; ++i)
            {
                BuffInstance item = unit.Buffs[i];
                if (item == null || item.buff == null || string.IsNullOrEmpty(item.buff.Name)) continue;
                result.Append('、').Append(item.IsDebuff ? '−' : '+').Append(item.buff.Name);
            }
            return result.ToString();
        }

        static string SkillCooldowns(Role role)
        {
            // 遊戲依已裝備的招式及絕技所需等級建立可用清單。
            List<SkillBox> skills = new List<SkillBox>(role.GetAvaliableSkills());
            StringBuilder result = new StringBuilder();
            for (int i = 0; i < skills.Count; ++i)
            {
                SkillBox skill = skills[i];
                if (skill == null) continue;
                if (result.Length > 0) result.Append('、');
                result.Append(skill.Name).Append(' ').Append(skill.CurrentCd);
            }
            return result.ToString();
        }

        static string Participants(BattleField field, int flags, int pulse)
        {
            if (!InBattle(field)) return string.Empty;
            // 每輪重新取在場名單，增援、召喚、換隊及退場不沿用上輪的索引。
            List<BattleSprite> units = new List<BattleSprite>(field.Sprites);
            StringBuilder rows = new StringBuilder();
            bool hasAlly = false;
            for (int i = 0; i < units.Count; ++i)
            {
                BattleSprite unit = units[i];
                if (unit == null || !object.ReferenceEquals(unit.ParentBattleField, field) ||
                    unit.battleRole == null || (unit.Team != 1 && unit.Team != 2) || unit.Role == null) continue;
                if (LivingAlly(unit))
                {
                    hasAlly = true;
                    ApplyEffects(unit, flags, pulse);
                }
                if (rows.Length > 0) rows.Append('\n');
                rows.Append(unit.Team).Append('\t').Append(Escape(unit.Name)).Append('\t')
                    .Append(unit.Hp).Append('\t').Append(unit.MaxHp).Append('\t')
                    .Append(unit.Mp).Append('\t').Append(unit.MaxMp).Append('\t')
                    .Append(unit.Balls).Append('\t').Append(Escape(UnitStatus(unit))).Append('\t')
                    .Append(Escape(SkillCooldowns(unit.Role))).Append('\t')
                    .Append(unit.IsCurrent && object.ReferenceEquals(unit, field.currentSprite) ? '1' : '0')
                    .Append('\t').Append(unit.Sp.ToString("0.##", CultureInfo.InvariantCulture));
            }
            if (pulse != 0 && !hasAlly) throw new InvalidOperationException("沒有存活的我方單位。");
            return rows.ToString();
        }
    }
}
