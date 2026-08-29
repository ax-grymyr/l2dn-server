using FluentAssertions;
using L2Dn.NpcBrain;
using L2Dn.NpcContracts;

namespace L2Dn.Npc.Brain.Tests;

public sealed class StrategicDirectiveBuilderTests
{
    private static readonly EntityKey Player = new(9001, 0, EntityKind.Player);

    private static readonly NpcIntelligenceProfile RangedProfile = new(
        NpcIntelligenceArchetype.BasicCasterMob,
        ReflexEnabled: true,
        TacticalEnabled: true,
        AcquireVisibleHostiles: true,
        FleeAllowed: true,
        FleeHpPercent: 20,
        PreferredRange: 400,
        LeashDistance: 200);

    [Theory]
    [InlineData(NpcStrategicPosture.Neutral, 0, 0, 0, 0, 0, 0, 600)]
    [InlineData(NpcStrategicPosture.Pressure, 100, 150, 200, -100, -200, -150, 200)]
    [InlineData(NpcStrategicPosture.ControlRange, 50, -100, 150, 0, 0, 100, 600)]
    [InlineData(NpcStrategicPosture.Recover, -150, -200, -100, 350, 250, 200, 500)]
    [InlineData(NpcStrategicPosture.Disengage, -300, -400, -250, 100, 450, 500, 600)]
    public void Build_maps_posture_to_exact_bounded_directive(
        NpcStrategicPosture posture,
        int attack,
        int approach,
        int offensiveSkill,
        int heal,
        int flee,
        int retreat,
        int preferredRange)
    {
        NpcStrategyDirective directive = StrategicDirectiveBuilder.Build(
            posture,
            basePreferredRange: 600,
            NpcPostureTransitionReason.SkillReady);

        directive.Should().Be(new NpcStrategyDirective(
            posture,
            attack,
            approach,
            offensiveSkill,
            heal,
            flee,
            retreat,
            preferredRange,
            NpcPostureTransitionReason.SkillReady));
    }

    [Fact]
    public void Directive_Recover_IncreasesHealBias()
    {
        NpcStrategyDirective directive = StrategicDirectiveBuilder.Build(
            NpcStrategicPosture.Recover,
            basePreferredRange: 200,
            NpcPostureTransitionReason.LowHealth);

        directive.HealBias.Should().BePositive();
        directive.AttackBias.Should().BeNegative();
        directive.OffensiveSkillBias.Should().BeNegative();
        directive.Reason.Should().Be(NpcPostureTransitionReason.LowHealth);
    }

    [Fact]
    public void Build_from_state_preserves_stable_posture_and_transition_reason()
    {
        NpcStrategyState state = new(
            NpcStrategicPosture.ControlRange,
            postureEnteredWorldTick: 100,
            NpcStrategicPosture.Pressure,
            NpcPostureTransitionReason.TargetInsideRange,
            strategicDecisionSequence: 7);

        NpcStrategyDirective directive = StrategicDirectiveBuilder.Build(in state, 600);

        directive.Posture.Should().Be(NpcStrategicPosture.ControlRange);
        directive.PreferredRange.Should().Be(600);
        directive.Reason.Should().Be(NpcPostureTransitionReason.TargetInsideRange);
    }

    [Fact]
    public void All_posture_biases_remain_inside_contract_bounds()
    {
        foreach (NpcStrategicPosture posture in Enum.GetValues<NpcStrategicPosture>())
        {
            NpcStrategyDirective directive = StrategicDirectiveBuilder.Build(
                posture,
                basePreferredRange: 600,
                NpcPostureTransitionReason.Initial);

            int[] biases =
            [
                directive.AttackBias,
                directive.ApproachBias,
                directive.OffensiveSkillBias,
                directive.HealBias,
                directive.FleeBias,
                directive.RetreatBias,
            ];
            biases.Should().OnlyContain(bias =>
                bias >= StrategicDirectiveBuilder.MinimumBias &&
                bias <= StrategicDirectiveBuilder.MaximumBias);
        }
    }

    [Theory]
    [InlineData(60, -150, 0)]
    [InlineData(900, 500, 1000)]
    [InlineData(int.MaxValue, 1000, 1000)]
    [InlineData(int.MinValue, -1000, 0)]
    [InlineData(500, 5000, 1000)]
    [InlineData(500, -5000, 0)]
    public void Tactical_score_clamps_after_applying_bounded_bias(
        int baseScore,
        int bias,
        int expected)
    {
        StrategicDirectiveBuilder.ApplyBias(baseScore, bias).Should().Be(expected);
    }

    [Fact]
    public void Recover_directive_composes_with_static_style_scores()
    {
        NpcStrategyDecision strategy = Strategy(NpcStrategyProfileResolver.AggressivePressure, 200);
        NpcStrategyDirective directive = StrategicDirectiveBuilder.Build(
            NpcStrategicPosture.Recover,
            strategy.EffectivePreferredRange,
            NpcPostureTransitionReason.LowHealth);

        NpcTacticalPolicy policy = NpcTacticalPolicy.FromStrategy(strategy, in directive);

        policy.BasicAttackScore.Should().Be(0);
        policy.ApproachScore.Should().Be(0);
        policy.OffensiveSkillScore.Should().Be(5);
        policy.HealScore.Should().Be(435);
        policy.FleeScore.Should().Be(320);
        policy.MaintainRangeScore.Should().Be(0);
        policy.RetreatScore.Should().Be(200);
        policy.PreferredRange.Should().Be(500);
    }

    [Fact]
    public void ControlRange_directive_wires_preference_into_MaintainRange_candidate()
    {
        NpcPerceptionSnapshot perception = NpcScenarioBuilder.CreateArcher()
            .WithCurrentTarget(Player)
            .WithHostileAt(Player, distance2D: 100)
            .Build();
        NpcStrategyDecision strategy = Strategy(NpcStrategyProfileResolver.RangedControl, 600);
        NpcStrategyDirective directive = StrategicDirectiveBuilder.Build(
            NpcStrategicPosture.ControlRange,
            strategy.EffectivePreferredRange,
            NpcPostureTransitionReason.TargetInsideRange);

        NpcTacticalScore score = new TacticalActionEvaluator().Evaluate(
            perception,
            RangedProfile,
            strategy,
            in directive,
            targetDistance: 100,
            targetCollisionRadius: 0,
            diagnostics: null);

        score.Action.Should().Be(NpcTacticalAction.MaintainRange);
        score.Score.Should().Be(100);
        score.DesiredRange.Should().Be(600);
    }

    [Fact]
    public void TacticalBrain_ControlRangeDirective_maps_to_RetreatIntent()
    {
        NpcPerceptionSnapshot perception = NpcScenarioBuilder.CreateArcher()
            .WithCurrentTarget(Player)
            .WithHostileAt(Player, distance2D: 100)
            .Build();
        NpcStrategyDecision strategy = Strategy(NpcStrategyProfileResolver.RangedControl, 600);
        NpcStrategyDirective directive = StrategicDirectiveBuilder.Build(
            NpcStrategicPosture.ControlRange,
            strategy.EffectivePreferredRange,
            NpcPostureTransitionReason.TargetInsideRange);
        NpcBrainState state = new(perception.Envelope.Npc);

        NpcIntent? intent = new TacticalBrain().Decide(
            perception,
            RangedProfile,
            strategy,
            in directive,
            state,
            decisionSequence: 1);

        RetreatIntent retreat = intent.Should().BeOfType<RetreatIntent>().Subject;
        retreat.Threat.Should().Be(Player);
        retreat.Distance.Should().Be(600);
    }

    [Fact]
    public void MaintainRange_approach_priority_never_exceeds_tactical_score_maximum()
    {
        NpcPerceptionSnapshot perception = NpcScenarioBuilder.CreateArcher()
            .WithCurrentTarget(Player)
            .WithHostileAt(Player, distance2D: 1000)
            .Build();
        NpcStrategyDecision strategy = Strategy(NpcStrategyProfileResolver.RangedControl, 600);
        NpcStrategyDirective directive = new(
            NpcStrategicPosture.ControlRange,
            AttackBias: 0,
            ApproachBias: 1000,
            OffensiveSkillBias: 0,
            HealBias: 0,
            FleeBias: 0,
            RetreatBias: 1000,
            PreferredRange: 600,
            NpcPostureTransitionReason.TargetOutsideRange);

        NpcTacticalScore score = new TacticalActionEvaluator().Evaluate(
            perception,
            RangedProfile,
            strategy,
            in directive,
            targetDistance: 1000,
            targetCollisionRadius: 0,
            diagnostics: null);

        score.Action.Should().Be(NpcTacticalAction.Approach);
        score.Score.Should().Be(StrategicDirectiveBuilder.MaximumTacticalScore);
    }

    [Fact]
    public void Directive_bias_does_not_make_unavailable_heal_eligible()
    {
        NpcPerceptionSnapshot perception = NpcScenarioBuilder.CreateMelee()
            .WithCurrentTarget(Player)
            .WithHostileAt(Player, distance2D: 30)
            .Build();
        NpcStrategyDecision strategy = Strategy(NpcStrategyProfileResolver.AggressivePressure, 200);
        NpcStrategyDirective directive = StrategicDirectiveBuilder.Build(
            NpcStrategicPosture.Recover,
            strategy.EffectivePreferredRange,
            NpcPostureTransitionReason.LowHealth);

        NpcTacticalScore score = new TacticalActionEvaluator().Evaluate(
            perception,
            RangedProfile,
            strategy,
            in directive,
            targetDistance: 30,
            targetCollisionRadius: 0,
            diagnostics: null);

        score.Action.Should().NotBe(NpcTacticalAction.CastSkill,
            because: "a directive changes preference but cannot create an unavailable heal");
    }

    [Fact]
    public void Eligible_zero_score_remains_selectable_as_deterministic_fallback()
    {
        NpcPerceptionSnapshot perception = NpcScenarioBuilder.CreateMelee()
            .WithCurrentTarget(Player)
            .WithHostileAt(Player, distance2D: 30)
            .Build();
        NpcStrategyDecision strategy = Strategy(NpcStrategyProfileResolver.AggressivePressure, 200);
        NpcStrategyDirective directive = new(
            NpcStrategicPosture.Pressure,
            AttackBias: -1000,
            ApproachBias: -1000,
            OffensiveSkillBias: -1000,
            HealBias: -1000,
            FleeBias: -1000,
            RetreatBias: -1000,
            PreferredRange: 200,
            NpcPostureTransitionReason.Initial);

        NpcTacticalScore score = new TacticalActionEvaluator().Evaluate(
            perception,
            RangedProfile,
            strategy,
            in directive,
            targetDistance: 30,
            targetCollisionRadius: 0,
            diagnostics: null);

        score.Action.Should().Be(NpcTacticalAction.BasicAttack);
        score.Score.Should().Be(0,
            because: "score zero is minimum preference, not tactical ineligibility");
    }

    [Theory]
    [InlineData((NpcStrategicPosture)int.MaxValue, NpcPostureTransitionReason.Initial)]
    [InlineData(NpcStrategicPosture.Pressure, (NpcPostureTransitionReason)int.MaxValue)]
    public void Unknown_posture_or_reason_is_rejected(
        NpcStrategicPosture posture,
        NpcPostureTransitionReason reason)
    {
        Action act = () => StrategicDirectiveBuilder.Build(posture, 200, reason);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Directive_builder_and_policy_composition_do_not_allocate()
    {
        NpcStrategyState state = new(
            NpcStrategicPosture.Recover,
            postureEnteredWorldTick: 100,
            NpcStrategicPosture.Pressure,
            NpcPostureTransitionReason.LowHealth,
            strategicDecisionSequence: 7);
        NpcStrategyDecision strategy = Strategy(NpcStrategyProfileResolver.AggressivePressure, 200);
        _ = StrategicDirectiveBuilder.Build(in state, strategy.EffectivePreferredRange);

        long before = GC.GetAllocatedBytesForCurrentThread();
        int checksum = 0;
        for (int iteration = 0; iteration < 10_000; iteration++)
        {
            NpcStrategyDirective directive = StrategicDirectiveBuilder.Build(
                in state,
                strategy.EffectivePreferredRange);
            NpcTacticalPolicy policy = NpcTacticalPolicy.FromStrategy(strategy, in directive);
            checksum += directive.HealBias + policy.HealScore;
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        checksum.Should().Be(7_850_000);
        allocated.Should().Be(0);
    }

    private static NpcStrategyDecision Strategy(NpcStrategyProfile profile, int preferredRange) => new(
        profile,
        EffectiveFleeHpPercent: profile.FleeHpPercentOverride ?? 20,
        EffectivePreferredRange: preferredRange,
        NpcStrategyModifierFlags.None);
}
