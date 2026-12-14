using System;
using System.Collections.Generic;

namespace JyGame
{
    internal sealed class Skill : SkillBox
    {
        public override string Name { get { return "南山刀法"; } }
    }

    internal sealed class Fighter : Role
    {
        public readonly Skill Skill = new Skill { CurrentCd = 3 };
        public override IEnumerable<SkillBox> GetAvaliableSkills() { return new SkillBox[] { Skill }; }
    }

    internal sealed class Unit : BattleSprite
    {
        public readonly Fighter Fighter = new Fighter();
        public override int Team { get { return battleRole.Team; } }
        public override string Name { get { return "田青文"; } }
        public override Role Role { get { return Fighter; } }
        public override void DeleteBuff(string name) { Buffs.RemoveAll(b => b.buff.Name == name); }
        public override void SkillCdRecover() { Fighter.Skill.CurrentCd = 0; }

        public Unit(BattleField field, int team)
        {
            ParentBattleField = field;
            battleRole = new BattleRole { Team = team, role = Fighter };
            Hp = 50; MaxHp = 100; Mp = 20; MaxMp = 60; Balls = 10;
            Buffs = new List<BuffInstance>();
            var bad = new BuffInstance { buff = new Buff { Name = "中毒" } };
            typeof(BuffInstance).GetProperty("IsDebuff").SetValue(bad, true, null);
            Buffs.Add(bad);
            Buffs.Add(new BuffInstance { buff = new Buff { Name = "加速" } });
        }
    }

    internal sealed class Field : BattleField
    {
        public readonly List<Unit> Units = new List<Unit>();
        public override BattleStatus Status { get; set; }
        public override IEnumerable<BattleSprite> Sprites { get { return Units.ToArray(); } }

        public Field()
        {
            Status = BattleStatus.AI;
            Units.Add(new Unit(this, 1));
            Units.Add(new Unit(this, 2) { IsCurrent = true });
            Units.Add(new Unit(this, 1) { IsDead = true, Hp = 0 });
            Units.Add(new Unit(this, 3));
            currentSprite = Units[1];
        }
    }

    // 與實際模組使用相同 C# 5 原始碼，測試在暫存目錄推進每輪取樣。
    internal static partial class JxBattleLive
    {
        static Field field;
        public static int Step(string action)
        {
            if (field == null)
            {
                field = new Field();
                GlobalData.CurrentMod = new ModInfo { key = "SSWS", version = "19" };
                directory = action;
            }
            var ally = field.Units[0];
            var enemy = field.Units[1];
            var damage = new AttackResult { Hp = 15 };
            switch (action)
            {
                case "damage": AdjustDamage(damage, ally, enemy); return damage.Hp;
                case "reverse": AdjustDamage(damage, enemy, ally); return damage.Hp;
                case "friendly": AdjustDamage(damage, ally, ally); return damage.Hp;
                case "hp": return ProtectHp(ally, 0);
                case "readHp": return ally.Hp;
                case "mp": return ProtectMp(ally, 0);
                case "rage": return ProtectBalls(ally, 0);
                case "expire": validUntil = DateTime.UtcNow.Ticks - 1; return ProtectHp(ally, 0);
                case "swap":
                    ally.battleRole.Team = 2;
                    ally.Hp = 32;
                    field.Units.Add(new Unit(field, 1));
                    break;
                case "story": field.Status = BattleStatus.PlayingStory; break;
                case "reset": Reset(); field = new Field(); break;
                case "consume": ally.Hp = 15; ally.Mp = 10; ally.Fighter.Skill.CurrentCd = 4; break;
                case "version": GlobalData.CurrentMod.version = "18"; break;
            }
            nextPoll = 0;
            Tick(field);
            return flags;
        }
    }
}
