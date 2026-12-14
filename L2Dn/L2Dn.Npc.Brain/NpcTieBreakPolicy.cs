using L2Dn.NpcContracts;

namespace L2Dn.NpcBrain;

/// <summary>Explicit tactical priority used only when eligible candidates have equal scores.</summary>
internal enum NpcTieBreakPolicy
{
    PreferOffensive = 0,
    PreferDefensive = 1,
    PreferMobility = 2
}

/// <summary>
/// Order-independent tactical tie breaker. Score and eligibility are decided before this policy;
/// it can only choose between already eligible candidates with equal scores.
/// </summary>
internal static class NpcTacticalTieBreaker
{
    public static NpcTieBreakPolicy Resolve(NpcStrategyArchetype style) => style switch
    {
        NpcStrategyArchetype.Balanced => NpcTieBreakPolicy.PreferOffensive,
        NpcStrategyArchetype.AggressivePressure => NpcTieBreakPolicy.PreferOffensive,
        NpcStrategyArchetype.RangedControl => NpcTieBreakPolicy.PreferMobility,
        NpcStrategyArchetype.Survival => NpcTieBreakPolicy.PreferDefensive,
        _ => throw new ArgumentOutOfRangeException(nameof(style), style, "Unknown strategy style.")
    };

    public static NpcTacticalScore Select(
        ReadOnlySpan<NpcTacticalScore> candidates,
        NpcTieBreakPolicy policy)
    {
        if (policy is not (NpcTieBreakPolicy.PreferOffensive or
            NpcTieBreakPolicy.PreferDefensive or
            NpcTieBreakPolicy.PreferMobility))
        {
            throw new ArgumentOutOfRangeException(nameof(policy), policy,
                "Unknown tactical tie-break policy.");
        }

        NpcTacticalScore selected = default;
        for (int index = 0; index < candidates.Length; index++)
        {
            selected = Prefer(selected, candidates[index], policy);
        }

        return selected;
    }

    public static NpcTacticalScore Prefer(
        in NpcTacticalScore current,
        in NpcTacticalScore candidate,
        NpcTieBreakPolicy? policy)
    {
        if (candidate.Action == NpcTacticalAction.None)
        {
            return current;
        }

        if (current.Action == NpcTacticalAction.None || candidate.Score > current.Score)
        {
            return candidate;
        }

        if (candidate.Score < current.Score || policy is null)
        {
            return current;
        }

        int candidatePriority = Priority(candidate, policy.Value);
        int currentPriority = Priority(current, policy.Value);
        if (candidatePriority != currentPriority)
        {
            return candidatePriority < currentPriority ? candidate : current;
        }

        return CompareStable(candidate, current) < 0 ? candidate : current;
    }

    private static int Priority(in NpcTacticalScore candidate, NpcTieBreakPolicy policy)
    {
        NpcTieBreakCategory category = Category(candidate);
        return policy switch
        {
            NpcTieBreakPolicy.PreferOffensive => category switch
            {
                NpcTieBreakCategory.Attack => 0,
                NpcTieBreakCategory.OffensiveSkill => 1,
                NpcTieBreakCategory.Approach => 2,
                NpcTieBreakCategory.MaintainRange => 3,
                NpcTieBreakCategory.Heal => 4,
                NpcTieBreakCategory.Retreat => 5,
                NpcTieBreakCategory.Flee => 6,
                _ => int.MaxValue
            },
            NpcTieBreakPolicy.PreferDefensive => category switch
            {
                NpcTieBreakCategory.Heal => 0,
                NpcTieBreakCategory.Retreat => 1,
                NpcTieBreakCategory.Flee => 2,
                NpcTieBreakCategory.MaintainRange => 3,
                NpcTieBreakCategory.Approach => 4,
                NpcTieBreakCategory.Attack => 5,
                NpcTieBreakCategory.OffensiveSkill => 6,
                _ => int.MaxValue
            },
            NpcTieBreakPolicy.PreferMobility => category switch
            {
                NpcTieBreakCategory.Approach => 0,
                NpcTieBreakCategory.MaintainRange => 1,
                NpcTieBreakCategory.Retreat => 2,
                NpcTieBreakCategory.Flee => 3,
                NpcTieBreakCategory.Attack => 4,
                NpcTieBreakCategory.OffensiveSkill => 5,
                NpcTieBreakCategory.Heal => 6,
                _ => int.MaxValue
            },
            _ => throw new ArgumentOutOfRangeException(nameof(policy), policy,
                "Unknown tactical tie-break policy.")
        };
    }

    private static NpcTieBreakCategory Category(in NpcTacticalScore candidate) => candidate.Action switch
    {
        NpcTacticalAction.BasicAttack => NpcTieBreakCategory.Attack,
        NpcTacticalAction.Approach => NpcTieBreakCategory.Approach,
        NpcTacticalAction.Flee => NpcTieBreakCategory.Flee,
        NpcTacticalAction.CastSkill when candidate.Skill is { } skill &&
            skill.Category is NpcSkillCategory.Heal or NpcSkillCategory.Buff =>
            NpcTieBreakCategory.Heal,
        NpcTacticalAction.CastSkill => NpcTieBreakCategory.OffensiveSkill,
        NpcTacticalAction.MaintainRange => NpcTieBreakCategory.MaintainRange,
        NpcTacticalAction.Retreat => NpcTieBreakCategory.Retreat,
        _ => NpcTieBreakCategory.None
    };

    private static int CompareStable(in NpcTacticalScore left, in NpcTacticalScore right)
    {
        int actionComparison = ((int)left.Action).CompareTo((int)right.Action);
        if (actionComparison != 0)
        {
            return actionComparison;
        }

        int leftSkillId = left.Skill?.SkillId ?? int.MaxValue;
        int rightSkillId = right.Skill?.SkillId ?? int.MaxValue;
        int skillComparison = leftSkillId.CompareTo(rightSkillId);
        if (skillComparison != 0)
        {
            return skillComparison;
        }

        int leftSkillLevel = left.Skill?.Level ?? int.MinValue;
        int rightSkillLevel = right.Skill?.Level ?? int.MinValue;
        int levelComparison = rightSkillLevel.CompareTo(leftSkillLevel);
        if (levelComparison != 0)
        {
            return levelComparison;
        }

        return left.DesiredRange.CompareTo(right.DesiredRange);
    }

    private enum NpcTieBreakCategory
    {
        None = 0,
        Attack = 1,
        OffensiveSkill = 2,
        Approach = 3,
        MaintainRange = 4,
        Heal = 5,
        Retreat = 6,
        Flee = 7
    }
}
