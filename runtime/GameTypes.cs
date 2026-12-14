using System.Collections.Generic;

// 僅供編譯。安裝時只移植 JxBattleLive，以下型別和成員均繫結至遊戲原有定義。
public class ModInfo
{
    public string key;
    public string version;
}

namespace JyGame
{
    public static class GlobalData
    {
        public static ModInfo CurrentMod { get; set; }
    }

    public enum BattleStatus
    {
        Starting, WaitingForActivePerson, NextActivePersonAction, PlayingStory, Win, Lose,
        AI, UISelectAction, UISelectMove, UISelectItem, UISelectItemTarget, UISelectSkill,
        UISelectTarget, UISelectRest, Acting
    }

    public enum BattleSpriteStatus { Standing, Moving, PreAttack, BeAttack, Attacking, NoState }

    public abstract class BattleField
    {
        public abstract BattleStatus Status { get; set; }
        public abstract IEnumerable<BattleSprite> Sprites { get; }
        public BattleSprite currentSprite;
    }

    public class BattleRole
    {
        public int Team;
        public Role role { get; set; }
    }

    public abstract class BattleSprite
    {
        public BattleRole battleRole;
        public BattleField ParentBattleField { get; set; }
        public bool IsDead;
        public abstract int Team { get; }
        public abstract Role Role { get; }
        public abstract string Name { get; }
        public int Hp { get; set; }
        public int MaxHp { get; set; }
        public int Mp { get; set; }
        public int MaxMp { get; set; }
        public int Balls { get; set; }
        public double Sp { get; set; }
        public bool IsCurrent { get; set; }
        public BattleSpriteStatus Status { get; set; }
        public List<BuffInstance> Buffs;
        public abstract void DeleteBuff(string name);
        public abstract void SkillCdRecover();
    }

    public abstract class Role
    {
        public abstract IEnumerable<SkillBox> GetAvaliableSkills();
    }

    public abstract class SkillBox
    {
        public abstract string Name { get; }
        public int CurrentCd;
    }

    public class Buff
    {
        public string Name;
        public bool IsDebuff { get; private set; }
    }

    public class BuffInstance
    {
        public Buff buff;
        public bool IsDebuff { get; private set; }
    }

    public class AttackResult
    {
        public int Hp;
    }
}
