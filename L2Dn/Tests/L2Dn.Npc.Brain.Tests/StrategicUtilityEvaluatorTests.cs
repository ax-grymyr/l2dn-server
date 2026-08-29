using FluentAssertions;
using L2Dn.NpcBrain;
using L2Dn.NpcContracts;

namespace L2Dn.Npc.Brain.Tests;

public sealed class StrategicUtilityEvaluatorTests
{
    [Fact]
    public void Utility_WeightedAverage_CorrectResult()
    {
        StrategicUtilityEvaluator evaluator = new();
        NpcStrategyEvaluationContext context = Context();
        NpcUtilityConsideration[] considerations =
        [
            ConstantConsideration(900, 1000),
            ConstantConsideration(800, 700),
            ConstantConsideration(700, 500)
        ];

        int utility = evaluator.Evaluate(650, in context, considerations);

        utility.Should().Be(768);
    }

    [Fact]
    public void Utility_NoActiveConsiderations_ReturnsPrior()
    {
        StrategicUtilityEvaluator evaluator = new();
        NpcStrategyEvaluationContext context = Context();
        NpcUtilityConsideration[] considerations =
        [
            ConstantConsideration(1000, 0),
            ConstantConsideration(0, 0)
        ];

        evaluator.Evaluate(437, in context, considerations).Should().Be(437);
        evaluator.Evaluate(437, in context, ReadOnlySpan<NpcUtilityConsideration>.Empty)
            .Should().Be(437);
    }

    [Fact]
    public void Utility_PriorWeightZero_ConfigRejected()
    {
        Action act = () => _ = new StrategicUtilityEvaluator(0);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1001)]
    public void Utility_PriorWeightOutsideRange_ConfigRejected(int priorWeight)
    {
        Action act = () => _ = new StrategicUtilityEvaluator(priorWeight);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1001)]
    public void Utility_rejects_prior_outside_fixed_point_range(int prior)
    {
        StrategicUtilityEvaluator evaluator = new();
        NpcStrategyEvaluationContext context = Context();

        Action act = () => evaluator.Evaluate(
            prior,
            in context,
            ReadOnlySpan<NpcUtilityConsideration>.Empty);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Utility_uses_long_accumulator_without_overflow()
    {
        StrategicUtilityEvaluator evaluator = new();
        NpcStrategyEvaluationContext context = Context();
        NpcUtilityConsideration consideration = ConstantConsideration(1000, 1000);
        NpcUtilityConsideration[] considerations = new NpcUtilityConsideration[10_000];
        Array.Fill(considerations, consideration);

        int utility = evaluator.Evaluate(1000, in context, considerations);

        utility.Should().Be(1000);
    }

    [Fact]
    public void Utility_NeverSaturates()
    {
        StrategicUtilityEvaluator evaluator = new();
        NpcStrategyEvaluationContext context = Context();
        NpcUtilityConsideration[] considerations = [ConstantConsideration(999, 1000)];

        int utility = evaluator.Evaluate(1000, in context, considerations);

        utility.Should().Be(999);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(1, 1000)]
    [InlineData(1000, 0)]
    [InlineData(1000, 1000)]
    public void Utility_DenominatorNeverZero(int priorWeight, int considerationWeight)
    {
        StrategicUtilityEvaluator evaluator = new(priorWeight);
        NpcStrategyEvaluationContext context = Context();
        NpcUtilityConsideration[] considerations =
            [ConstantConsideration(500, considerationWeight)];

        int utility = evaluator.Evaluate(500, in context, considerations);

        utility.Should().Be(500);
    }

    [Fact]
    public void UtilityScores_AlwaysInRange_0_1000()
    {
        StrategicUtilityEvaluator evaluator = new(1);
        NpcStrategyEvaluationContext context = Context();

        for (int prior = 0; prior <= 1000; prior += 25)
        {
            for (int output = 0; output <= 1000; output += 25)
            {
                NpcUtilityConsideration[] considerations =
                    [ConstantConsideration(output, (prior + output) % 1001)];

                evaluator.Evaluate(prior, in context, considerations)
                    .Should().BeInRange(0, 1000);
            }
        }
    }

    [Fact]
    public void Utility_is_exactly_deterministic_for_identical_inputs()
    {
        StrategicUtilityEvaluator evaluator = new(733);
        NpcStrategyEvaluationContext context = Context(hp: 347);
        NpcUtilityConsideration[] considerations =
        [
            new NpcUtilityConsideration(SelectHp, LinearCurve(), 619),
            ConstantConsideration(812, 337)
        ];
        int expected = evaluator.Evaluate(421, in context, considerations);

        for (int iteration = 0; iteration < 1000; iteration++)
        {
            evaluator.Evaluate(421, in context, considerations).Should().Be(expected);
        }
    }

    [Fact]
    public void Utility_hot_path_does_not_allocate()
    {
        StrategicUtilityEvaluator evaluator = new();
        NpcStrategyEvaluationContext context = Context(hp: 625);
        NpcUtilityConsideration[] considerations =
        [
            new NpcUtilityConsideration(SelectHp, LinearCurve(), 750),
            ConstantConsideration(800, 500)
        ];
        _ = evaluator.Evaluate(500, in context, considerations); // JIT warmup

        long before = GC.GetAllocatedBytesForCurrentThread();
        int checksum = 0;
        for (int iteration = 0; iteration < 10_000; iteration++)
        {
            checksum += evaluator.Evaluate(500, in context, considerations);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        checksum.Should().BeGreaterThan(0);
        allocated.Should().Be(0);
    }

    [Fact]
    public void Weights_AreIntegers()
    {
        typeof(NpcUtilityConsideration).GetProperty(nameof(NpcUtilityConsideration.Weight))!
            .PropertyType.Should().Be(typeof(int));
        typeof(StrategicUtilityEvaluator).GetProperty(nameof(StrategicUtilityEvaluator.PriorWeight))!
            .PropertyType.Should().Be(typeof(int));
    }

    private static NpcUtilityConsideration ConstantConsideration(int utility, int weight) => new(
        SelectHp,
        new NpcUtilityCurve(
            new NpcUtilityCurvePoint(0, utility),
            new NpcUtilityCurvePoint(1000, utility)),
        weight);

    private static NpcUtilityCurve LinearCurve() => new(
        new NpcUtilityCurvePoint(0, 0),
        new NpcUtilityCurvePoint(1000, 1000));

    private static int SelectHp(in NpcStrategyEvaluationContext context) => context.SelfHpRatio;

    private static NpcStrategyEvaluationContext Context(int hp = 1000) => new(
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
