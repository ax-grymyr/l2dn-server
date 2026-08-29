using FluentAssertions;
using L2Dn.NpcBrain;
using L2Dn.NpcContracts;

namespace L2Dn.Npc.Brain.Tests;

public sealed class NpcUtilityModelsTests
{
    [Fact]
    public void Curve_interpolates_piecewise_with_integer_math_and_clamps_to_endpoints()
    {
        NpcUtilityCurve curve = new(
            new NpcUtilityCurvePoint(0, 1000),
            new NpcUtilityCurvePoint(500, 500),
            new NpcUtilityCurvePoint(1000, 0));

        curve.Evaluate(-1).Should().Be(1000);
        curve.Evaluate(0).Should().Be(1000);
        curve.Evaluate(250).Should().Be(750);
        curve.Evaluate(500).Should().Be(500);
        curve.Evaluate(750).Should().Be(250);
        curve.Evaluate(1000).Should().Be(0);
        curve.Evaluate(1001).Should().Be(0);
    }

    [Fact]
    public void Curve_constructor_defensively_copies_points()
    {
        NpcUtilityCurvePoint[] points =
        [
            new NpcUtilityCurvePoint(0, 0),
            new NpcUtilityCurvePoint(1000, 1000)
        ];
        NpcUtilityCurve curve = new(points);

        points[1] = new NpcUtilityCurvePoint(1000, 0);

        curve.Evaluate(1000).Should().Be(1000);
    }

    [Fact]
    public void Curve_DuplicateInput_RejectedAtStartup()
    {
        Action act = () => _ = new NpcUtilityCurve(
            new NpcUtilityCurvePoint(500, 200),
            new NpcUtilityCurvePoint(500, 600));

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Curve_UnorderedInput_RejectedAtStartup()
    {
        Action act = () => _ = new NpcUtilityCurve(
            new NpcUtilityCurvePoint(300, 800),
            new NpcUtilityCurvePoint(200, 400));

        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1001)]
    public void Curve_UtilityOutOfRange_RejectedAtStartup(int utility)
    {
        Action act = () => _ = new NpcUtilityCurve(
            new NpcUtilityCurvePoint(0, utility),
            new NpcUtilityCurvePoint(1000, 500));

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Curve_LessThanTwoPoints_RejectedAtStartup()
    {
        Action act = () => _ = new NpcUtilityCurve(new NpcUtilityCurvePoint(500, 200));

        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1001)]
    public void Consideration_rejects_weight_outside_fixed_point_range(int weight)
    {
        NpcUtilityCurve curve = LinearCurve();

        Action act = () => _ = new NpcUtilityConsideration(SelectHp, curve, weight);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Consideration_evaluates_selected_context_fact_without_mutation()
    {
        NpcUtilityConsideration consideration = new(SelectHp, LinearCurve(), 750);
        NpcStrategyEvaluationContext context = ContextWithHp(625);

        consideration.Evaluate(in context).Should().Be(625);
        consideration.Weight.Should().Be(750);
    }

    [Fact]
    public void Consideration_hot_path_does_not_allocate()
    {
        NpcUtilityConsideration consideration = new(SelectHp, LinearCurve(), 750);
        NpcStrategyEvaluationContext context = ContextWithHp(625);
        _ = consideration.Evaluate(in context); // JIT warmup

        long before = GC.GetAllocatedBytesForCurrentThread();
        int checksum = 0;
        for (int iteration = 0; iteration < 10_000; iteration++)
        {
            checksum += consideration.Evaluate(in context);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        checksum.Should().Be(6_250_000);
        allocated.Should().Be(0);
    }

    [Theory]
    [InlineData(NpcStrategyArchetype.Balanced, 500, 500, 400, 250)]
    [InlineData(NpcStrategyArchetype.AggressivePressure, 650, 350, 250, 100)]
    [InlineData(NpcStrategyArchetype.RangedControl, 400, 700, 300, 200)]
    [InlineData(NpcStrategyArchetype.Survival, 300, 350, 600, 450)]
    public void Prior_table_contains_frozen_style_priors(
        NpcStrategyArchetype style,
        int pressure,
        int controlRange,
        int recover,
        int disengage)
    {
        NpcPosturePriorTable priors = NpcPosturePriorTable.Resolve(style);

        priors.Pressure.Should().Be(pressure);
        priors.ControlRange.Should().Be(controlRange);
        priors.Recover.Should().Be(recover);
        priors.Disengage.Should().Be(disengage);
        priors.GetPrior(NpcStrategicPosture.Pressure).Should().Be(pressure);
        priors.GetPrior(NpcStrategicPosture.ControlRange).Should().Be(controlRange);
        priors.GetPrior(NpcStrategicPosture.Recover).Should().Be(recover);
        priors.GetPrior(NpcStrategicPosture.Disengage).Should().Be(disengage);
    }

    [Fact]
    public void Prior_table_excludes_neutral_from_utility_competition()
    {
        Action act = () => NpcPosturePriorTable.Balanced.GetPrior(NpcStrategicPosture.Neutral);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1001)]
    public void Prior_table_rejects_values_outside_fixed_point_range(int prior)
    {
        Action act = () => _ = new NpcPosturePriorTable(prior, 500, 500, 500);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Utility_algorithm_types_remain_internal_to_brain()
    {
        typeof(NpcUtilityCurve).IsNotPublic.Should().BeTrue();
        typeof(NpcUtilityConsideration).IsNotPublic.Should().BeTrue();
        typeof(NpcPosturePriorTable).IsNotPublic.Should().BeTrue();
    }

    private static NpcUtilityCurve LinearCurve() => new(
        new NpcUtilityCurvePoint(0, 0),
        new NpcUtilityCurvePoint(1000, 1000));

    private static int SelectHp(in NpcStrategyEvaluationContext context) => context.SelfHpRatio;

    private static NpcStrategyEvaluationContext ContextWithHp(int hp) => new(
        SelfHpRatio: hp,
        SelfMpRatio: 1000,
        InCombat: true,
        CombatDurationTicks: 0,
        HasTarget: true,
        TargetDistance: 100,
        PreferredRange: 100,
        TargetWithinRange: true,
        TargetClose: false,
        TargetFar: false,
        OffensiveSkillReady: true,
        HealReady: false,
        CanFlee: true,
        VisibleHostileCount: 1,
        NearbyAllyCount: 0,
        CurrentPosture: NpcStrategicPosture.Pressure,
        TimeInPostureTicks: 0);
}
