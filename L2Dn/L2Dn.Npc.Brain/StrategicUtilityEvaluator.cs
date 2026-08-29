namespace L2Dn.NpcBrain;

/// <summary>
/// Computes one posture utility as a normalized fixed-point weighted average.
/// Construction validates startup configuration; Evaluate performs no allocation or I/O.
/// </summary>
internal sealed class StrategicUtilityEvaluator
{
    public const int DefaultPriorWeight = 1000;
    public const int MinimumPriorWeight = 1;
    public const int MaximumPriorWeight = 1000;

    public int PriorWeight { get; }

    public StrategicUtilityEvaluator(int priorWeight = DefaultPriorWeight)
    {
        if (priorWeight is < MinimumPriorWeight or > MaximumPriorWeight)
        {
            throw new ArgumentOutOfRangeException(nameof(priorWeight), priorWeight,
                $"Prior weight must be between {MinimumPriorWeight} and {MaximumPriorWeight}.");
        }

        PriorWeight = priorWeight;
    }

    public int Evaluate(
        int prior,
        in NpcStrategyEvaluationContext context,
        ReadOnlySpan<NpcUtilityConsideration> considerations)
    {
        if (prior is < NpcUtilityCurve.MinimumUtility or > NpcUtilityCurve.MaximumUtility)
        {
            throw new ArgumentOutOfRangeException(nameof(prior), prior,
                $"Posture prior must be between {NpcUtilityCurve.MinimumUtility} and " +
                $"{NpcUtilityCurve.MaximumUtility}.");
        }

        long numerator = (long)prior * PriorWeight;
        long denominator = PriorWeight;

        for (int index = 0; index < considerations.Length; index++)
        {
            ref readonly NpcUtilityConsideration consideration = ref considerations[index];
            int weight = consideration.Weight;
            if (weight == 0)
            {
                continue;
            }

            int curveOutput = consideration.Evaluate(in context);
            numerator += (long)curveOutput * weight;
            denominator += weight;
        }

        // Defensive invariant: startup validation keeps this positive, but a future caller
        // cannot turn invalid configuration into a divide-by-zero failure in the Think path.
        if (denominator <= 0)
        {
            return prior;
        }

        return (int)(numerator / denominator);
    }
}
