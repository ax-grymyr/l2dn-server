using L2Dn.GameServer.Model;
using L2Dn.GameServer.Model.Actor;
using L2Dn.GameServer.Model.Skills;
using L2Dn.GameServer.Network.Enums;
using L2Dn.Model.Enums;

namespace L2Dn.GameServer.Scripts.Handlers.SkillConditionHandlers;

/**
 * @author UnAfraid
 */
public class OpEnergyMaxSkillCondition: ISkillCondition
{
    private readonly int _amount;

    public OpEnergyMaxSkillCondition(StatSet @params)
    {
        _amount = @params.getInt("amount");
    }

    public bool canUse(Creature caster, Skill skill, WorldObject? target)
    {
        Player? player = caster.getActingPlayer();
        if (player == null)
            return true;

        int maxCharges = Math.Min(_amount, (int)player.getStat().getValue(Stat.MAX_MOMENTUM, 1));
        if (player.getCharges() < maxCharges)
            return true;

        if (ShouldSendFailureMessage(skill))
            caster.sendPacket(SystemMessageId.YOUR_FORCE_HAS_REACHED_MAXIMUM_CAPACITY);

        return false;
    }

    public bool ShouldSendFailureMessage(Skill skill) => !skill.isTriggeredSkill();
}
