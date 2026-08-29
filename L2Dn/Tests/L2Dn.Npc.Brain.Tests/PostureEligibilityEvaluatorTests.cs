using FluentAssertions;
using L2Dn.NpcBrain;
using L2Dn.NpcContracts;

namespace L2Dn.Npc.Brain.Tests;

public sealed class PostureEligibilityEvaluatorTests
{
    [Fact]
    public void Pressure_is_always_eligible()
    {
        NpcStrategyEvaluationContext context = Context(hasTarget: false, healReady: false, canFlee: false);

        NpcPostureEligibilityResult result =
            PostureEligibilityEvaluator.Evaluate(NpcStrategicPosture.Pressure, in context);

        result.Eligible.Should().BeTrue();
        result.IneligibilityReason.Should().BeNull();
    }

    [Fact]
    public void ControlRange_without_target_is_ineligible_with_reason()
    {
        NpcStrategyEvaluationContext context = Context(hasTarget: false);

        NpcPostureEligibilityResult result =
            PostureEligibilityEvaluator.Evaluate(NpcStrategicPosture.ControlRange, in context);

        result.Eligible.Should().BeFalse();
        result.IneligibilityReason.Should().Be(NpcPostureIneligibilityReason.NoTarget);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Recover_is_eligible_with_heal_or_flee(bool healReady, bool canFlee)
    {
        NpcStrategyEvaluationContext context = Context(healReady: healReady, canFlee: canFlee);

        NpcPostureEligibilityResult result =
            PostureEligibilityEvaluator.Evaluate(NpcStrategicPosture.Recover, in context);

        result.Eligible.Should().BeTrue();
        result.IneligibilityReason.Should().BeNull();
    }

    [Fact]
    public void Recover_without_heal_or_flee_is_ineligible_with_reason()
    {
        NpcStrategyEvaluationContext context = Context(healReady: false, canFlee: false);

        NpcPostureEligibilityResult result =
            PostureEligibilityEvaluator.Evaluate(NpcStrategicPosture.Recover, in context);

        result.Eligible.Should().BeFalse();
        result.IneligibilityReason.Should().Be(NpcPostureIneligibilityReason.NoRecoveryOption);
    }

    [Fact]
    public void Disengage_Ineligible_FleeNotAllowed()
    {
        NpcStrategyEvaluationContext context = Context(canFlee: false);

        NpcPostureEligibilityResult result =
            PostureEligibilityEvaluator.Evaluate(NpcStrategicPosture.Disengage, in context);

        result.Eligible.Should().BeFalse();
        result.IneligibilityReason.Should().Be(NpcPostureIneligibilityReason.FleeNotAllowed);
    }

    [Fact]
    public void PostureCandidate_HasEligibilityAndUtility()
    {
        NpcStrategyEvaluationContext context = Context(hasTarget: true, healReady: false, canFlee: false);
        NpcPostureUtilities utilities = new(610, 720, 830, 940);

        NpcPostureCandidateSet candidates =
            PostureEligibilityEvaluator.BuildCandidateSet(in context, in utilities);

        candidates.Pressure.Should().Be(new NpcPostureCandidate(
            NpcStrategicPosture.Pressure, 610, true, null));
        candidates.ControlRange.Should().Be(new NpcPostureCandidate(
            NpcStrategicPosture.ControlRange, 720, true, null));
        candidates.Recover.Should().Be(new NpcPostureCandidate(
            NpcStrategicPosture.Recover, 830, false,
            NpcPostureIneligibilityReason.NoRecoveryOption));
        candidates.Disengage.Should().Be(new NpcPostureCandidate(
            NpcStrategicPosture.Disengage, 940, false,
            NpcPostureIneligibilityReason.FleeNotAllowed));
    }

    [Fact]
    public void Ineligible_NeverSelected()
    {
        NpcStrategyEvaluationContext context = Context(hasTarget: false, healReady: false, canFlee: false);
        NpcPostureUtilities utilities = new(
            Pressure: 100,
            ControlRange: 800,
            Recover: 900,
            Disengage: 1000);
        NpcPostureCandidateSet candidates =
            PostureEligibilityEvaluator.BuildCandidateSet(in context, in utilities);

        NpcPostureCandidate selected = candidates.SelectHighestEligible();

        selected.Posture.Should().Be(NpcStrategicPosture.Pressure);
        selected.Eligible.Should().BeTrue();
        selected.Utility.Should().Be(100);
    }

    [Fact]
    public void Selection_uses_next_highest_eligible_candidate()
    {
        NpcStrategyEvaluationContext context = Context(hasTarget: true, healReady: false, canFlee: false);
        NpcPostureUtilities utilities = new(100, 800, 900, 1000);
        NpcPostureCandidateSet candidates =
            PostureEligibilityEvaluator.BuildCandidateSet(in context, in utilities);

        candidates.SelectHighestEligible().Posture.Should().Be(NpcStrategicPosture.ControlRange);
    }

    [Fact]
    public void Equal_utilities_use_declared_stable_posture_order()
    {
        NpcStrategyEvaluationContext context = Context(hasTarget: true, healReady: true, canFlee: true);
        NpcPostureUtilities utilities = new(700, 700, 700, 700);
        NpcPostureCandidateSet candidates =
            PostureEligibilityEvaluator.BuildCandidateSet(in context, in utilities);

        candidates.SelectHighestEligible().Posture.Should().Be(NpcStrategicPosture.Pressure);
    }

    [Fact]
    public void Neutral_NeverComputedAsUtility()
    {
        NpcStrategyEvaluationContext context = Context();
        NpcPostureUtilities utilities = new(500, 500, 500, 500);
        NpcPostureCandidateSet candidates =
            PostureEligibilityEvaluator.BuildCandidateSet(in context, in utilities);

        Action getNeutral = () => candidates.GetCandidate(NpcStrategicPosture.Neutral);
        Action evaluateNeutral = () =>
            PostureEligibilityEvaluator.Evaluate(NpcStrategicPosture.Neutral, in context);

        getNeutral.Should().Throw<ArgumentOutOfRangeException>();
        evaluateNeutral.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1001)]
    public void Candidate_rejects_utility_outside_fixed_point_range(int utility)
    {
        Action act = () => _ = new NpcPostureCandidate(
            NpcStrategicPosture.Pressure,
            utility,
            true,
            null);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Candidate_requires_eligibility_reason_consistency()
    {
        Action eligibleWithReason = () => _ = new NpcPostureCandidate(
            NpcStrategicPosture.Pressure,
            500,
            true,
            NpcPostureIneligibilityReason.NoTarget);
        Action ineligibleWithoutReason = () => _ = new NpcPostureCandidate(
            NpcStrategicPosture.ControlRange,
            500,
            false,
            null);

        eligibleWithReason.Should().Throw<ArgumentException>();
        ineligibleWithoutReason.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void CandidateSet_hot_path_does_not_allocate()
    {
        NpcStrategyEvaluationContext context = Context(hasTarget: true, healReady: true, canFlee: true);
        NpcPostureUtilities utilities = new(650, 500, 400, 250);
        _ = PostureEligibilityEvaluator.BuildCandidateSet(in context, in utilities)
            .SelectHighestEligible(); // JIT warmup

        long before = GC.GetAllocatedBytesForCurrentThread();
        int checksum = 0;
        for (int iteration = 0; iteration < 10_000; iteration++)
        {
            NpcPostureCandidateSet candidates =
                PostureEligibilityEvaluator.BuildCandidateSet(in context, in utilities);
            checksum += (int)candidates.SelectHighestEligible().Posture;
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        checksum.Should().Be(10_000);
        allocated.Should().Be(0);
    }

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
