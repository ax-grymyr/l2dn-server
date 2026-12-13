using System.Runtime.CompilerServices;
using L2Dn.GameServer.Model;
using L2Dn.GameServer.Model.Actor;
using L2Dn.GameServer.Model.Actor.Stats;
using L2Dn.GameServer.Model.Actor.Templates;
using L2Dn.GameServer.Model.Skills;
using L2Dn.GameServer.Network.Enums;
using L2Dn.GameServer.Network.OutgoingPackets;
using L2Dn.GameServer.Scripts.Handlers.SkillConditionHandlers;
using L2Dn.GameServer.Utilities;
using L2Dn.Model.Enums;

namespace L2Dn.GameServer.StaticData.Tests;

public sealed class MomentumSkillConditionTests
{
    [Theory]
    [InlineData(1620, 3, 8)]
    [InlineData(6814, 8, 3)]
    [InlineData(1619, 3, 3)]
    [InlineData(6813, 3, 3)]
    public void AutomaticFocusStopsSilentlyAtEitherLimit(int skillId, int skillLimit, int playerLimit)
    {
        int cap = Math.Min(skillLimit, playerLimit);
        Player player = CreatePlayer(cap, playerLimit);
        RecordingCaster caster = new(player);
        Skill skill = CreateFocusSkill(skillId, skillLimit, triggered: true);

        SkillCaster.triggerCast(caster, caster, skill);
        SkillCaster.triggerCast(caster, caster, skill);

        Assert.Equal(cap, player.getCharges());
        Assert.False(caster.isSkillDisabled(skill));
        Assert.Empty(caster.Messages);

        Charges(player).set(cap - 1);

        Assert.True(skill.checkCondition(caster, caster, true));
        Assert.Empty(caster.Messages);
    }

    [Fact]
    public void ManualFocusAtCapacityStillShowsFeedback()
    {
        RecordingCaster caster = new(CreatePlayer(charges: 3, playerLimit: 3));
        Skill skill = CreateFocusSkill(50, skillLimit: 3, triggered: false);

        Assert.False(skill.checkCondition(caster, caster, true));
        Assert.Contains(SystemMessageId.YOUR_FORCE_HAS_REACHED_MAXIMUM_CAPACITY, caster.Messages);
    }

    [Fact]
    public void AutomaticSkillStillReportsAnUnrelatedFailedCondition()
    {
        RecordingCaster caster = new(CreatePlayer(charges: 0, playerLimit: 3));
        Skill skill = CreateFocusSkill(1620, skillLimit: 3, triggered: true);
        skill.addCondition(SkillConditionScope.TARGET, new RejectingCondition());

        Assert.False(skill.checkCondition(caster, caster, true));
        Assert.Equal(SystemMessageId.S1_CANNOT_BE_USED_THE_REQUIREMENTS_ARE_NOT_MET, Assert.Single(caster.Messages));
    }

    private static Skill CreateFocusSkill(int id, int skillLimit, bool triggered)
    {
        StatSet parameters = new();
        parameters.set(".id", id);
        parameters.set(".level", 1);
        parameters.set("operateType", "A1");
        parameters.set("reuseDelay", 10_000);
        parameters.set("isTriggeredSkill", triggered);
        Skill skill = new(parameters);

        StatSet cap = new();
        cap.set("amount", skillLimit);
        skill.addCondition(SkillConditionScope.GENERAL, new OpEnergyMaxSkillCondition(cap));
        return skill;
    }

    private static Player CreatePlayer(int charges, int playerLimit)
    {
        // Player construction loads database state. The condition only needs its charges and stat.
        Player player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
        Charges(player) = new AtomicInteger(charges);
        CreatureStats(player) = new PlayerStat(player);
        player.getStat().addFixedValue(Stat.MAX_MOMENTUM, playerLimit);
        return player;
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_charges")]
    private static extern ref AtomicInteger Charges(Player player);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_stat")]
    private static extern ref CreatureStat CreatureStats(Creature creature);

    private sealed class RecordingCaster(Player player): Attackable(CreateTemplate())
    {
        public List<SystemMessageId> Messages { get; } = [];

        public override Player getActingPlayer() => player;

        public override void sendPacket(SystemMessageId id) => Messages.Add(id);

        public override void sendPacket<TPacket>(TPacket packet)
        {
            if (packet is SystemMessagePacket message)
                Messages.Add(message.Params.MessageId);
        }

        private static NpcTemplate CreateTemplate()
        {
            StatSet parameters = new();
            parameters.set("id", 9_400_001);
            parameters.set("type", "Monster");
            parameters.set("name", "Momentum test caster");
            parameters.set("baseHpMax", 100d);
            parameters.set("baseMpMax", 100d);
            return new NpcTemplate(parameters);
        }
    }

    private sealed class RejectingCondition: ISkillCondition
    {
        public bool canUse(Creature caster, Skill skill, WorldObject? target) => false;
    }
}
