using FluentAssertions;
using L2Dn.NpcBrain;
using L2Dn.NpcContracts;

namespace L2Dn.Npc.Brain.Tests;

public sealed class PostureStabilityGateTests
{
    private static readonly EntityKey Player = new(9001, 0, EntityKind.Player);

    private static readonly NpcIntelligenceProfile RangedProfile = new(
        NpcIntelligenceArchetype.BasicCasterMob,
        ReflexEnabled: true,
        TacticalEnabled: true,
        AcquireVisibleHostiles: true,
        FleeAllowed: true,
        FleeHpPercent: 20,
        PreferredRange: 600,
        LeashDistance: 200);

    [Fact]
    public void Initial_state_is_neutral_and_contains_no_utilities()
    {
        NpcStrategyState state = NpcStrategyState.Initial(100);

        state.CurrentPosture.Should().Be(NpcStrategicPosture.Neutral);
        state.PreviousPosture.Should().Be(NpcStrategicPosture.Neutral);
        state.PostureEnteredWorldTick.Should().Be(100);
        state.LastTransitionReason.Should().Be(NpcPostureTransitionReason.Initial);
        state.StrategicDecisionSequence.Should().Be(0);
        typeof(NpcStrategyState).GetProperties().Select(property => property.Name)
            .Should().NotContain(name => name.Contains("Utility", StringComparison.Ordinal));
    }

    [Fact]
    public void Combat_start_selects_best_eligible_posture_without_commitment_delay()
    {
        PostureStabilityGate gate = new(minimumPostureDurationTicks: 20);
        NpcStrategyState state = NpcStrategyState.Initial(100);
        NpcPostureCandidateSet candidates = Candidates(600, 700, 800, 900);

        NpcPostureStabilityResult result = gate.Evaluate(
            in state,
            in candidates,
            worldTick: 101,
            inCombat: true,
            NpcPostureTransitionReason.Initial);

        result.Transitioned.Should().BeTrue();
        result.Outcome.Should().Be(NpcPostureStabilityOutcome.CombatStarted);
        result.State.CurrentPosture.Should().Be(NpcStrategicPosture.Disengage);
        result.State.PreviousPosture.Should().Be(NpcStrategicPosture.Neutral);
        result.State.LastTransitionReason.Should().Be(NpcPostureTransitionReason.CombatStarted);
        result.State.PostureEnteredWorldTick.Should().Be(101);
        result.State.StrategicDecisionSequence.Should().Be(1);
    }

    [Fact]
    public void Combat_end_returns_to_neutral_with_reason()
    {
        PostureStabilityGate gate = new(minimumPostureDurationTicks: 20);
        NpcStrategyState state = State(NpcStrategicPosture.Pressure, enteredTick: 100);
        NpcPostureCandidateSet candidates = Candidates(900, 300, 200, 100);

        NpcPostureStabilityResult result = gate.Evaluate(
            in state,
            in candidates,
            worldTick: 101,
            inCombat: false,
            NpcPostureTransitionReason.Initial);

        result.Transitioned.Should().BeTrue();
        result.Outcome.Should().Be(NpcPostureStabilityOutcome.CombatEnded);
        result.State.CurrentPosture.Should().Be(NpcStrategicPosture.Neutral);
        result.State.PreviousPosture.Should().Be(NpcStrategicPosture.Pressure);
        result.State.LastTransitionReason.Should().Be(NpcPostureTransitionReason.CombatEnded);
    }

    [Fact]
    public void Hysteresis_rejects_challenger_at_or_below_required_margin()
    {
        PostureStabilityGate gate = new(minimumPostureDurationTicks: 0, switchMargin: 100);
        NpcStrategyState state = State(NpcStrategicPosture.Pressure, enteredTick: 0);

        NpcPostureCandidateSet below = Candidates(700, 400, 799, 100);
        NpcPostureStabilityResult belowResult = gate.Evaluate(
            in state, in below, 100, true, NpcPostureTransitionReason.LowHealth);

        NpcPostureCandidateSet exact = Candidates(700, 400, 800, 100);
        NpcPostureStabilityResult exactResult = gate.Evaluate(
            in state, in exact, 100, true, NpcPostureTransitionReason.LowHealth);

        belowResult.Outcome.Should().Be(NpcPostureStabilityOutcome.SuppressedByHysteresis);
        exactResult.Outcome.Should().Be(NpcPostureStabilityOutcome.SuppressedByHysteresis);
        belowResult.State.CurrentPosture.Should().Be(NpcStrategicPosture.Pressure);
        exactResult.State.CurrentPosture.Should().Be(NpcStrategicPosture.Pressure);
    }

    [Fact]
    public void Challenger_above_switch_margin_transitions_with_reason()
    {
        PostureStabilityGate gate = new(minimumPostureDurationTicks: 0, switchMargin: 100);
        NpcStrategyState state = State(NpcStrategicPosture.Pressure, enteredTick: 0);
        NpcPostureCandidateSet candidates = Candidates(700, 400, 801, 100);

        NpcPostureStabilityResult result = gate.Evaluate(
            in state, in candidates, 100, true, NpcPostureTransitionReason.LowHealth);

        result.Transitioned.Should().BeTrue();
        result.State.CurrentPosture.Should().Be(NpcStrategicPosture.Recover);
        result.State.PreviousPosture.Should().Be(NpcStrategicPosture.Pressure);
        result.State.LastTransitionReason.Should().Be(NpcPostureTransitionReason.LowHealth);
        result.UtilityMargin.Should().Be(101);
    }

    [Fact]
    public void Commitment_MinDuration_Respected()
    {
        PostureStabilityGate gate = new(minimumPostureDurationTicks: 20, switchMargin: 100);
        NpcStrategyState state = State(NpcStrategicPosture.Recover, enteredTick: 100);
        NpcPostureCandidateSet candidates = Candidates(900, 400, 200, 100);

        NpcPostureStabilityResult result = gate.Evaluate(
            in state, in candidates, 119, true, NpcPostureTransitionReason.HealthRecovered);

        result.Transitioned.Should().BeFalse();
        result.Suppressed.Should().BeTrue();
        result.Outcome.Should().Be(NpcPostureStabilityOutcome.SuppressedByCommitment);
        result.State.CurrentPosture.Should().Be(NpcStrategicPosture.Recover);
        result.State.PostureEnteredWorldTick.Should().Be(100);
        result.State.LastTransitionReason.Should().Be(NpcPostureTransitionReason.LowHealth);
    }

    [Fact]
    public void Commitment_expiry_allows_transition()
    {
        PostureStabilityGate gate = new(minimumPostureDurationTicks: 20, switchMargin: 100);
        NpcStrategyState state = State(NpcStrategicPosture.Recover, enteredTick: 100);
        NpcPostureCandidateSet candidates = Candidates(900, 400, 200, 100);

        NpcPostureStabilityResult result = gate.Evaluate(
            in state, in candidates, 120, true, NpcPostureTransitionReason.HealthRecovered);

        result.Transitioned.Should().BeTrue();
        result.State.CurrentPosture.Should().Be(NpcStrategicPosture.Pressure);
        result.State.LastTransitionReason.Should().Be(NpcPostureTransitionReason.HealthRecovered);
    }

    [Fact]
    public void Current_ineligible_posture_bypasses_commitment_and_hysteresis()
    {
        PostureStabilityGate gate = new(minimumPostureDurationTicks: 100, switchMargin: 1000);
        NpcStrategyState state = State(NpcStrategicPosture.Disengage, enteredTick: 100);
        NpcStrategyEvaluationContext context = Context(canFlee: false);
        NpcPostureUtilities utilities = new(100, 50, 40, 1000);
        NpcPostureCandidateSet candidates =
            PostureEligibilityEvaluator.BuildCandidateSet(in context, in utilities);

        NpcPostureStabilityResult result = gate.Evaluate(
            in state, in candidates, 101, true, NpcPostureTransitionReason.FleeCondition);

        result.Transitioned.Should().BeTrue();
        result.Outcome.Should().Be(NpcPostureStabilityOutcome.CurrentPostureIneligible);
        result.State.CurrentPosture.Should().Be(NpcStrategicPosture.Pressure);
    }

    [Fact]
    public void Commitment_ReflexEmergencyOverrides()
    {
        PostureStabilityGate gate = new(minimumPostureDurationTicks: 100, switchMargin: 1000);
        NpcStrategyState state = State(NpcStrategicPosture.Recover, enteredTick: 100);
        NpcPostureCandidateSet candidates = Candidates(1000, 900, 100, 800);

        NpcPostureStabilityResult result = gate.Evaluate(
            in state,
            in candidates,
            worldTick: 101,
            inCombat: true,
            NpcPostureTransitionReason.FleeCondition,
            reflexEmergency: true);

        result.Outcome.Should().Be(NpcPostureStabilityOutcome.ReflexEmergencyBypass);
        result.Suppressed.Should().BeFalse();
        result.State.CurrentPosture.Should().Be(NpcStrategicPosture.Recover,
            because: "Reflex acts immediately without Strategy inventing a posture transition");
        result.State.StrategicDecisionSequence.Should().Be(2);
    }

    [Fact]
    public void Hysteresis_OscillatingHp_StablePosture()
    {
        PostureStabilityGate gate = new(minimumPostureDurationTicks: 0, switchMargin: 100);
        NpcStrategyState state = State(NpcStrategicPosture.Pressure, enteredTick: 0);
        int transitions = 0;

        for (int index = 0; index < 8; index++)
        {
            bool lowerHp = index % 2 == 0;
            NpcPostureCandidateSet candidates = lowerHp
                ? Candidates(620, 300, 680, 100)
                : Candidates(680, 300, 620, 100);
            NpcPostureStabilityResult result = gate.Evaluate(
                in state,
                in candidates,
                worldTick: index + 1,
                inCombat: true,
                lowerHp ? NpcPostureTransitionReason.LowHealth :
                    NpcPostureTransitionReason.HealthRecovered);
            transitions += result.Transitioned ? 1 : 0;
            state = result.State;
        }

        transitions.Should().Be(0);
        state.CurrentPosture.Should().Be(NpcStrategicPosture.Pressure);
    }

    [Fact]
    public void RangeTolerance_NoOscillation()
    {
        PostureStabilityGate gate = new(minimumPostureDurationTicks: 0, rangeTolerance: 60);
        int[] distances = [590, 610, 595, 605];

        foreach (int distance in distances)
        {
            NpcPerceptionSnapshot perception = NpcScenarioBuilder.CreateArcher()
                .WithCurrentTarget(Player)
                .WithHostileAt(Player, distance2D: distance)
                .Build();
            NpcStrategyEvaluationContext context = StrategyContextBuilder.Build(
                perception,
                RangedProfile,
                rangeTolerance: gate.RangeTolerance);

            context.TargetWithinRange.Should().BeTrue();
            context.TargetClose.Should().BeFalse();
            context.TargetFar.Should().BeFalse();
        }
    }

    [Fact]
    public void Context_builder_derives_posture_time_from_strategy_state()
    {
        NpcPerceptionSnapshot baseline = NpcScenarioBuilder.CreateArcher().Build();
        NpcPerceptionSnapshot perception = baseline with
        {
            Envelope = baseline.Envelope with { StateRevision = 150, WorldTick = 150 },
        };
        NpcStrategyState state = State(NpcStrategicPosture.ControlRange, enteredTick: 100);

        NpcStrategyEvaluationContext context = StrategyContextBuilder.Build(
            perception,
            RangedProfile,
            in state);

        context.CurrentPosture.Should().Be(NpcStrategicPosture.ControlRange);
        context.TimeInPostureTicks.Should().Be(50);
    }

    [Theory]
    [InlineData(-1, 100, 60)]
    [InlineData(0, -1, 60)]
    [InlineData(0, 100, -1)]
    public void Stability_configuration_rejects_negative_values(
        int minimumDuration,
        int switchMargin,
        int rangeTolerance)
    {
        Action act = () => _ = new PostureStabilityGate(
            minimumDuration,
            switchMargin,
            rangeTolerance);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Stability_gate_hot_path_does_not_allocate()
    {
        PostureStabilityGate gate = new(minimumPostureDurationTicks: 0);
        NpcStrategyState state = State(NpcStrategicPosture.Pressure, enteredTick: 0);
        NpcPostureCandidateSet candidates = Candidates(700, 400, 600, 100);
        _ = gate.Evaluate(in state, in candidates, 1, true, NpcPostureTransitionReason.Initial);

        long before = GC.GetAllocatedBytesForCurrentThread();
        int checksum = 0;
        for (int iteration = 0; iteration < 10_000; iteration++)
        {
            NpcPostureStabilityResult result = gate.Evaluate(
                in state,
                in candidates,
                iteration + 1,
                true,
                NpcPostureTransitionReason.Initial);
            checksum += result.State.StrategicDecisionSequence;
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        checksum.Should().Be(20_000);
        allocated.Should().Be(0);
    }

    private static NpcPostureCandidateSet Candidates(
        int pressure,
        int controlRange,
        int recover,
        int disengage)
    {
        NpcStrategyEvaluationContext context = Context();
        NpcPostureUtilities utilities = new(pressure, controlRange, recover, disengage);
        return PostureEligibilityEvaluator.BuildCandidateSet(in context, in utilities);
    }

    private static NpcStrategyState State(NpcStrategicPosture posture, long enteredTick) => new(
        posture,
        enteredTick,
        NpcStrategicPosture.Neutral,
        posture == NpcStrategicPosture.Recover
            ? NpcPostureTransitionReason.LowHealth
            : NpcPostureTransitionReason.CombatStarted,
        strategicDecisionSequence: 1);

    private static NpcStrategyEvaluationContext Context(
        bool hasTarget = true,
        bool healReady = true,
        bool canFlee = true) => new(
        SelfHpRatio: 1000,
        SelfMpRatio: 1000,
        InCombat: true,
        CombatDurationTicks: 0,
        HasTarget: hasTarget,
        TargetDistance: 100,
        PreferredRange: 100,
        TargetWithinRange: true,
        TargetClose: false,
        TargetFar: false,
        OffensiveSkillReady: true,
        HealReady: healReady,
        CanFlee: canFlee,
        VisibleHostileCount: 1,
        NearbyAllyCount: 0,
        CurrentPosture: NpcStrategicPosture.Pressure,
        TimeInPostureTicks: 0);
}
