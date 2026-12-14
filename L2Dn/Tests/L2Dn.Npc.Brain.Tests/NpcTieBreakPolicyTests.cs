using FluentAssertions;
using L2Dn.NpcBrain;
using L2Dn.NpcContracts;

namespace L2Dn.Npc.Brain.Tests;

/// <summary>
/// NPC-4B5-11 — Explicit tactical tie-break policy tests (4B5-A9, DoD A10).
/// </summary>
public sealed class NpcTieBreakPolicyTests
{
    private static readonly EntityKey Player = new(9001, 0, EntityKind.Player);

    private static readonly NpcIntelligenceProfile TieBreakProfile = new(
        NpcIntelligenceArchetype.BasicCasterMob,
        ReflexEnabled: true,
        TacticalEnabled: true,
        AcquireVisibleHostiles: true,
        FleeAllowed: true,
        FleeHpPercent: 100,
        PreferredRange: 400,
        LeashDistance: 200);

    [Fact]
    public void Resolve_maps_style_to_documented_tie_break_policy()
    {
        NpcTacticalTieBreaker.Resolve(NpcStrategyArchetype.Balanced)
            .Should().Be(NpcTieBreakPolicy.PreferOffensive);
        NpcTacticalTieBreaker.Resolve(NpcStrategyArchetype.AggressivePressure)
            .Should().Be(NpcTieBreakPolicy.PreferOffensive);
        NpcTacticalTieBreaker.Resolve(NpcStrategyArchetype.RangedControl)
            .Should().Be(NpcTieBreakPolicy.PreferMobility);
        NpcTacticalTieBreaker.Resolve(NpcStrategyArchetype.Survival)
            .Should().Be(NpcTieBreakPolicy.PreferDefensive);
    }

    [Fact]
    public void Resolve_rejects_unknown_style()
    {
        Action act = () => NpcTacticalTieBreaker.Resolve((NpcStrategyArchetype)999);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Select_rejects_unknown_policy_even_without_tie()
    {
        NpcTacticalScore[] candidates = [new(NpcTacticalAction.BasicAttack, 100)];

        Action act = () => NpcTacticalTieBreaker.Select(candidates, (NpcTieBreakPolicy)999);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void TieBreak_ExplicitPolicy_NotCodeOrder()
    {
        // In TacticalActionEvaluator.EvaluateCore, Flee and Heal are evaluated BEFORE BasicAttack,
        // while MaintainRange and Retreat are evaluated AFTER BasicAttack.
        // Equal scores across all candidates must follow the explicit policy, not evaluation order.
        NpcPerceptionSnapshot perception = NpcScenarioBuilder.CreateMelee()
            .WithHp(0.80)
            .WithCurrentTarget(Player)
            .WithHostileAt(Player, distance2D: 25)
            .WithSkillReady(id: 1013, NpcSkillCategory.Heal, range: 600,
                flags: NpcSkillObservationFlags.Ready | NpcSkillObservationFlags.Magic)
            .WithSkillReady(id: 1177, NpcSkillCategory.Offensive, range: 600,
                flags: NpcSkillObservationFlags.Ready | NpcSkillObservationFlags.Magic)
            .Build();

        NpcStrategyProfile equalScoresProfile = new(
            "tie-test",
            NpcStrategyArchetype.AggressivePressure,
            BasicAttackScore: 200,
            ApproachScore: 200,
            OffensiveSkillScore: 200,
            HealScore: 200,
            FleeScore: 200,
            HealHpPercent: 100,
            FleeHpPercentOverride: 100,
            PreferredRangeOverride: 600);

        // 1. AggressivePressure (PreferOffensive): BasicAttack beats Flee and Heal despite later code order.
        NpcStrategyDirective zeroBiasDirective = new(
            NpcStrategicPosture.Recover,
            AttackBias: 0,
            ApproachBias: 0,
            OffensiveSkillBias: 0,
            HealBias: 0,
            FleeBias: 0,
            RetreatBias: 200,
            PreferredRange: 600,
            NpcPostureTransitionReason.Initial);

        NpcTacticalScore offensiveWinner = new TacticalActionEvaluator().Evaluate(
            perception,
            TieBreakProfile,
            Strategy(equalScoresProfile, 600),
            in zeroBiasDirective,
            targetDistance: 25,
            targetCollisionRadius: 0,
            diagnostics: null);

        offensiveWinner.Action.Should().Be(NpcTacticalAction.BasicAttack,
            because: "PreferOffensive ranks Attack above Flee and Heal even though Flee/Heal are evaluated first");

        // 2. Survival (PreferDefensive): Heal beats Flee (earlier), BasicAttack, and Retreat.
        NpcStrategyDecision survivalDecision = Strategy(
            equalScoresProfile with { Archetype = NpcStrategyArchetype.Survival }, 600);

        NpcTacticalScore defensiveWinner = new TacticalActionEvaluator().Evaluate(
            perception,
            TieBreakProfile,
            survivalDecision,
            in zeroBiasDirective,
            targetDistance: 25,
            targetCollisionRadius: 0,
            diagnostics: null);

        defensiveWinner.Action.Should().Be(NpcTacticalAction.CastSkill);
        defensiveWinner.Skill!.Value.Category.Should().Be(NpcSkillCategory.Heal,
            because: "PreferDefensive ranks Heal first on tie, overriding Flee evaluated earlier");

        // 3. RangedControl (PreferMobility): MaintainRange beats BasicAttack, OffensiveSkill, Flee, and Heal.
        NpcStrategyDecision mobilityDecision = Strategy(
            equalScoresProfile with { Archetype = NpcStrategyArchetype.RangedControl }, 600);
        NpcStrategyDirective controlRangeDirective = zeroBiasDirective with
        {
            Posture = NpcStrategicPosture.ControlRange
        };

        NpcTacticalScore mobilityWinner = new TacticalActionEvaluator().Evaluate(
            perception,
            TieBreakProfile,
            mobilityDecision,
            in controlRangeDirective,
            targetDistance: 25,
            targetCollisionRadius: 0,
            diagnostics: null);

        mobilityWinner.Action.Should().Be(NpcTacticalAction.MaintainRange,
            because: "PreferMobility ranks MaintainRange above Attack, OffensiveSkill, Flee, and Heal");
    }

    [Fact]
    public void TieBreak_OrderIndependent()
    {
        NpcSkillObservation healSkill = new(1013, 1, 600, 10, NpcSkillCategory.Heal,
            NpcSkillObservationFlags.Ready | NpcSkillObservationFlags.Magic);
        NpcSkillObservation offensiveSkill = new(1177, 1, 600, 10, NpcSkillCategory.Offensive,
            NpcSkillObservationFlags.Ready | NpcSkillObservationFlags.Magic);

        NpcTacticalScore attack = new(NpcTacticalAction.BasicAttack, 500);
        NpcTacticalScore skill = new(NpcTacticalAction.CastSkill, 500, offensiveSkill);
        NpcTacticalScore approach = new(NpcTacticalAction.Approach, 500, DesiredRange: 400);
        NpcTacticalScore maintainRange = new(NpcTacticalAction.MaintainRange, 500, DesiredRange: 600);
        NpcTacticalScore heal = new(NpcTacticalAction.CastSkill, 500, healSkill);
        NpcTacticalScore retreat = new(NpcTacticalAction.Retreat, 500, DesiredRange: 500);
        NpcTacticalScore flee = new(NpcTacticalAction.Flee, 500);

        NpcTacticalScore[] forward = [flee, retreat, heal, maintainRange, approach, skill, attack];
        NpcTacticalScore[] reversed = [attack, skill, approach, maintainRange, heal, retreat, flee];
        NpcTacticalScore[] interleaved = [heal, attack, flee, maintainRange, skill, retreat, approach];

        NpcTacticalTieBreaker.Select(forward, NpcTieBreakPolicy.PreferOffensive).Should().Be(attack);
        NpcTacticalTieBreaker.Select(reversed, NpcTieBreakPolicy.PreferOffensive).Should().Be(attack);
        NpcTacticalTieBreaker.Select(interleaved, NpcTieBreakPolicy.PreferOffensive).Should().Be(attack);

        NpcTacticalTieBreaker.Select(forward, NpcTieBreakPolicy.PreferDefensive).Should().Be(heal);
        NpcTacticalTieBreaker.Select(reversed, NpcTieBreakPolicy.PreferDefensive).Should().Be(heal);
        NpcTacticalTieBreaker.Select(interleaved, NpcTieBreakPolicy.PreferDefensive).Should().Be(heal);

        NpcTacticalTieBreaker.Select(forward, NpcTieBreakPolicy.PreferMobility).Should().Be(approach);
        NpcTacticalTieBreaker.Select(reversed, NpcTieBreakPolicy.PreferMobility).Should().Be(approach);
        NpcTacticalTieBreaker.Select(interleaved, NpcTieBreakPolicy.PreferMobility).Should().Be(approach);
    }

    [Fact]
    public void Same_category_ties_break_stably_regardless_of_input_order()
    {
        NpcSkillObservation skillLowId = new(100, 1, 600, 10, NpcSkillCategory.Offensive,
            NpcSkillObservationFlags.Ready);
        NpcSkillObservation skillLowIdHigherLevel = new(100, 5, 600, 10, NpcSkillCategory.Offensive,
            NpcSkillObservationFlags.Ready);
        NpcSkillObservation skillHighId = new(200, 10, 600, 10, NpcSkillCategory.Offensive,
            NpcSkillObservationFlags.Ready);

        NpcTacticalScore[] orderA =
        [
            new(NpcTacticalAction.CastSkill, 300, skillHighId),
            new(NpcTacticalAction.CastSkill, 300, skillLowId),
            new(NpcTacticalAction.CastSkill, 300, skillLowIdHigherLevel)
        ];
        NpcTacticalScore[] orderB =
        [
            new(NpcTacticalAction.CastSkill, 300, skillLowIdHigherLevel),
            new(NpcTacticalAction.CastSkill, 300, skillHighId),
            new(NpcTacticalAction.CastSkill, 300, skillLowId)
        ];

        NpcTacticalScore winnerA = NpcTacticalTieBreaker.Select(orderA, NpcTieBreakPolicy.PreferOffensive);
        NpcTacticalScore winnerB = NpcTacticalTieBreaker.Select(orderB, NpcTieBreakPolicy.PreferOffensive);

        winnerA.Should().Be(new NpcTacticalScore(NpcTacticalAction.CastSkill, 300, skillLowIdHigherLevel));
        winnerB.Should().Be(winnerA);
    }

    [Fact]
    public void Higher_score_always_beats_tie_break_priority()
    {
        NpcSkillObservation healSkill = new(1013, 1, 600, 10, NpcSkillCategory.Heal,
            NpcSkillObservationFlags.Ready | NpcSkillObservationFlags.Magic);

        NpcTacticalScore attack = new(NpcTacticalAction.BasicAttack, 500);
        NpcTacticalScore heal = new(NpcTacticalAction.CastSkill, 501, healSkill);

        NpcTacticalScore[] forward = [attack, heal];
        NpcTacticalScore[] reversed = [heal, attack];

        NpcTacticalTieBreaker.Select(forward, NpcTieBreakPolicy.PreferOffensive).Should().Be(heal);
        NpcTacticalTieBreaker.Select(reversed, NpcTieBreakPolicy.PreferOffensive).Should().Be(heal);
    }

    [Fact]
    public void Static_phase4b_pipeline_does_not_apply_tie_break_policy()
    {
        NpcPerceptionSnapshot perception = NpcScenarioBuilder.CreateMelee()
            .WithHp(0.50)
            .WithCurrentTarget(Player)
            .WithHostileAt(Player, distance2D: 25)
            .Build();

        NpcStrategyProfile equalProfile = new(
            "static-tie-test",
            NpcStrategyArchetype.AggressivePressure,
            BasicAttackScore: 100,
            ApproachScore: 100,
            OffensiveSkillScore: 100,
            HealScore: 100,
            FleeScore: 100,
            HealHpPercent: 35,
            FleeHpPercentOverride: 100,
            PreferredRangeOverride: 0);

        // Static Phase 4B path (no NpcStrategyDirective) keeps TieBreakPolicy = null -> code order (Flee first).
        NpcTacticalScore staticWinner = new TacticalActionEvaluator().Evaluate(
            perception,
            TieBreakProfile,
            Strategy(equalProfile, 0),
            targetDistance: 25);

        staticWinner.Action.Should().Be(NpcTacticalAction.Flee,
            because: "Static Phase 4B pipeline must remain unchanged and not apply adaptive tie-breaking");
    }

    [Fact]
    public void TacticalBrain_directive_applies_tie_break_policy_end_to_end()
    {
        NpcPerceptionSnapshot perception = NpcScenarioBuilder.CreateArcher()
            .WithHp(0.80)
            .WithCurrentTarget(Player)
            .WithHostileAt(Player, distance2D: 25)
            .WithSkillReady(id: 1013, NpcSkillCategory.Heal, range: 600,
                flags: NpcSkillObservationFlags.Ready | NpcSkillObservationFlags.Magic)
            .Build();

        NpcStrategyProfile equalScores = new(
            "brain-tie-test",
            NpcStrategyArchetype.RangedControl,
            BasicAttackScore: 200,
            ApproachScore: 200,
            OffensiveSkillScore: 200,
            HealScore: 200,
            FleeScore: 200,
            HealHpPercent: 100,
            FleeHpPercentOverride: 100,
            PreferredRangeOverride: 600);
        NpcStrategyDirective directive = new(
            NpcStrategicPosture.ControlRange,
            AttackBias: 0,
            ApproachBias: 0,
            OffensiveSkillBias: 0,
            HealBias: 0,
            FleeBias: 0,
            RetreatBias: 200,
            PreferredRange: 600,
            NpcPostureTransitionReason.TargetInsideRange);
        NpcBrainState state = new(perception.Envelope.Npc);

        NpcIntent? intent = new TacticalBrain().Decide(
            perception,
            TieBreakProfile,
            Strategy(equalScores, 600),
            in directive,
            state,
            decisionSequence: 1);

        RetreatIntent retreat = intent.Should().BeOfType<RetreatIntent>().Subject;
        retreat.Threat.Should().Be(Player);
        retreat.Distance.Should().Be(600);
    }

    [Fact]
    public void Prefer_ignores_none_action_and_preserves_current_when_policy_is_null()
    {
        NpcTacticalScore attack = new(NpcTacticalAction.BasicAttack, 200);
        NpcTacticalScore heal = new(NpcTacticalAction.CastSkill, 200,
            new NpcSkillObservation(1013, 1, 600, 10, NpcSkillCategory.Heal, NpcSkillObservationFlags.Ready));

        NpcTacticalTieBreaker.Prefer(attack, default, NpcTieBreakPolicy.PreferDefensive).Should().Be(attack);
        NpcTacticalTieBreaker.Prefer(attack, heal, policy: null).Should().Be(attack);
        NpcTacticalTieBreaker.Prefer(default, default, NpcTieBreakPolicy.PreferOffensive).Should().Be(default(NpcTacticalScore));
    }

    [Fact]
    public void TieBreak_does_not_allocate()
    {
        NpcSkillObservation offensiveA = new(100, 1, 600, 10, NpcSkillCategory.Offensive,
            NpcSkillObservationFlags.Ready);
        NpcSkillObservation offensiveB = new(200, 2, 600, 10, NpcSkillCategory.Offensive,
            NpcSkillObservationFlags.Ready);
        NpcTacticalScore[] candidates =
        [
            new(NpcTacticalAction.Flee, 250),
            new(NpcTacticalAction.CastSkill, 250, offensiveB),
            new(NpcTacticalAction.CastSkill, 250, offensiveA),
            new(NpcTacticalAction.BasicAttack, 250)
        ];

        _ = NpcTacticalTieBreaker.Select(candidates, NpcTieBreakPolicy.PreferDefensive);
        _ = NpcTacticalTieBreaker.Prefer(candidates[1], candidates[2], NpcTieBreakPolicy.PreferOffensive);

        long before = GC.GetAllocatedBytesForCurrentThread();
        int checksum = 0;
        for (int iteration = 0; iteration < 10_000; iteration++)
        {
            NpcTacticalScore winner = NpcTacticalTieBreaker.Select(
                candidates,
                NpcTieBreakPolicy.PreferDefensive);
            NpcTacticalScore sameCategoryWinner = NpcTacticalTieBreaker.Prefer(
                candidates[1],
                candidates[2],
                NpcTieBreakPolicy.PreferOffensive);
            checksum += winner.Score + sameCategoryWinner.Score;
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        checksum.Should().Be(5_000_000);
        allocated.Should().Be(0);
    }

    private static NpcStrategyDecision Strategy(NpcStrategyProfile profile, int preferredRange) => new(
        profile,
        EffectiveFleeHpPercent: profile.FleeHpPercentOverride ?? 20,
        EffectivePreferredRange: preferredRange,
        NpcStrategyModifierFlags.None);
}
