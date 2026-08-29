using L2Dn.NpcContracts;

namespace L2Dn.NpcBrain;

/// <summary>
/// Deterministically translates one stable strategic posture into bounded tactical biases.
/// A directive is preference data only: it never changes action eligibility or emits an intent.
/// </summary>
internal static class StrategicDirectiveBuilder
{
    public const int MinimumBias = -1000;
    public const int MaximumBias = 1000;
    public const int MinimumTacticalScore = 0;
    public const int MaximumTacticalScore = 1000;

    public static NpcStrategyDirective Build(
        in NpcStrategyState state,
        int basePreferredRange) => Build(
        state.CurrentPosture,
        basePreferredRange,
        state.LastTransitionReason);

    public static NpcStrategyDirective Build(
        NpcStrategicPosture posture,
        int basePreferredRange,
        NpcPostureTransitionReason reason)
    {
        if (!Enum.IsDefined(posture))
        {
            throw new ArgumentOutOfRangeException(nameof(posture), posture,
                "Unknown strategic posture.");
        }

        if (!Enum.IsDefined(reason))
        {
            throw new ArgumentOutOfRangeException(nameof(reason), reason,
                "Unknown posture transition reason.");
        }

        int safeBaseRange = Math.Max(0, basePreferredRange);
        return posture switch
        {
            NpcStrategicPosture.Neutral => Directive(
                posture, 0, 0, 0, 0, 0, 0, safeBaseRange, reason),

            NpcStrategicPosture.Pressure => Directive(
                posture, 100, 150, 200, -100, -200, -150, 200, reason),

            NpcStrategicPosture.ControlRange => Directive(
                posture, 50, -100, 150, 0, 0, 100, safeBaseRange, reason),

            NpcStrategicPosture.Recover => Directive(
                posture, -150, -200, -100, 350, 250, 200, 500, reason),

            // Strategic Disengage remains advisory. Retreat receives the strongest preference;
            // Tactical eligibility and the Gateway still decide whether movement is legal.
            NpcStrategicPosture.Disengage => Directive(
                posture, -300, -400, -250, 100, 450, 500,
                Math.Max(500, safeBaseRange), reason),

            _ => throw new ArgumentOutOfRangeException(nameof(posture), posture,
                "Unknown strategic posture.")
        };
    }

    /// <summary>Applies one directive bias without allowing arithmetic overflow.</summary>
    public static int ApplyBias(int baseScore, int directiveBias)
    {
        long score = (long)baseScore + Math.Clamp(directiveBias, MinimumBias, MaximumBias);
        return (int)Math.Clamp(score, MinimumTacticalScore, MaximumTacticalScore);
    }

    private static NpcStrategyDirective Directive(
        NpcStrategicPosture posture,
        int attackBias,
        int approachBias,
        int offensiveSkillBias,
        int healBias,
        int fleeBias,
        int retreatBias,
        int preferredRange,
        NpcPostureTransitionReason reason) => new(
        posture,
        ClampBias(attackBias),
        ClampBias(approachBias),
        ClampBias(offensiveSkillBias),
        ClampBias(healBias),
        ClampBias(fleeBias),
        ClampBias(retreatBias),
        Math.Max(0, preferredRange),
        reason);

    private static int ClampBias(int bias) => Math.Clamp(bias, MinimumBias, MaximumBias);
}
