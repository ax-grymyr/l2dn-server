using L2Dn.NpcContracts;

namespace L2Dn.NpcBrain;

/// <summary>Closed, bounded reasons why a combat posture cannot participate.</summary>
internal enum NpcPostureIneligibilityReason
{
    FleeNotAllowed = 0,
    NoTarget = 1,
    NoRecoveryOption = 2
}

/// <summary>Hard-constraint result kept separate from soft utility.</summary>
internal readonly record struct NpcPostureEligibilityResult(
    bool Eligible,
    NpcPostureIneligibilityReason? IneligibilityReason)
{
    public static NpcPostureEligibilityResult Allowed { get; } = new(true, null);

    public static NpcPostureEligibilityResult Rejected(NpcPostureIneligibilityReason reason) =>
        new(false, reason);
}

/// <summary>One immutable strategic posture candidate.</summary>
internal readonly record struct NpcPostureCandidate
{
    public NpcStrategicPosture Posture { get; }
    public int Utility { get; }
    public bool Eligible { get; }
    public NpcPostureIneligibilityReason? IneligibilityReason { get; }

    public NpcPostureCandidate(
        NpcStrategicPosture posture,
        int utility,
        bool eligible,
        NpcPostureIneligibilityReason? ineligibilityReason)
    {
        if (posture is NpcStrategicPosture.Neutral ||
            !Enum.IsDefined(posture))
        {
            throw new ArgumentOutOfRangeException(nameof(posture), posture,
                "Only combat postures can be utility candidates.");
        }

        if (utility is < NpcUtilityCurve.MinimumUtility or > NpcUtilityCurve.MaximumUtility)
        {
            throw new ArgumentOutOfRangeException(nameof(utility), utility,
                $"Candidate utility must be between {NpcUtilityCurve.MinimumUtility} and " +
                $"{NpcUtilityCurve.MaximumUtility}.");
        }

        if (eligible && ineligibilityReason is not null)
        {
            throw new ArgumentException("An eligible candidate cannot have an ineligibility reason.",
                nameof(ineligibilityReason));
        }

        if (!eligible && ineligibilityReason is null)
        {
            throw new ArgumentException("An ineligible candidate requires an explicit reason.",
                nameof(ineligibilityReason));
        }

        Posture = posture;
        Utility = utility;
        Eligible = eligible;
        IneligibilityReason = ineligibilityReason;
    }
}

/// <summary>
/// Fixed-size candidate set for the four combat postures. No collection is allocated in Think.
/// Neutral is intentionally absent and Pressure is guaranteed as the deterministic fallback.
/// </summary>
internal readonly record struct NpcPostureCandidateSet
{
    public NpcPostureCandidate Pressure { get; }
    public NpcPostureCandidate ControlRange { get; }
    public NpcPostureCandidate Recover { get; }
    public NpcPostureCandidate Disengage { get; }

    public NpcPostureCandidateSet(
        NpcPostureCandidate pressure,
        NpcPostureCandidate controlRange,
        NpcPostureCandidate recover,
        NpcPostureCandidate disengage)
    {
        ValidatePosture(pressure, NpcStrategicPosture.Pressure, nameof(pressure));
        ValidatePosture(controlRange, NpcStrategicPosture.ControlRange, nameof(controlRange));
        ValidatePosture(recover, NpcStrategicPosture.Recover, nameof(recover));
        ValidatePosture(disengage, NpcStrategicPosture.Disengage, nameof(disengage));

        if (!pressure.Eligible)
        {
            throw new ArgumentException("Pressure must remain the always-eligible fallback.", nameof(pressure));
        }

        Pressure = pressure;
        ControlRange = controlRange;
        Recover = recover;
        Disengage = disengage;
    }

    public NpcPostureCandidate GetCandidate(NpcStrategicPosture posture) => posture switch
    {
        NpcStrategicPosture.Pressure => Pressure,
        NpcStrategicPosture.ControlRange => ControlRange,
        NpcStrategicPosture.Recover => Recover,
        NpcStrategicPosture.Disengage => Disengage,
        NpcStrategicPosture.Neutral => throw new ArgumentOutOfRangeException(nameof(posture), posture,
            "Neutral does not participate in utility evaluation."),
        _ => throw new ArgumentOutOfRangeException(nameof(posture), posture, "Unknown strategic posture.")
    };

    /// <summary>
    /// Returns the highest-utility eligible posture. Equal utilities use the declared stable
    /// order Pressure, ControlRange, Recover, Disengage; tactical tie policy remains a later issue.
    /// </summary>
    public NpcPostureCandidate SelectHighestEligible()
    {
        NpcPostureCandidate winner = Pressure;
        Consider(ref winner, ControlRange);
        Consider(ref winner, Recover);
        Consider(ref winner, Disengage);
        return winner;
    }

    private static void Consider(ref NpcPostureCandidate winner, NpcPostureCandidate challenger)
    {
        if (challenger.Eligible && challenger.Utility > winner.Utility)
        {
            winner = challenger;
        }
    }

    private static void ValidatePosture(
        NpcPostureCandidate candidate,
        NpcStrategicPosture expected,
        string parameterName)
    {
        if (candidate.Posture != expected)
        {
            throw new ArgumentException($"Candidate must represent {expected}.", parameterName);
        }
    }
}

/// <summary>Evaluates only hard posture constraints; it never changes utility scores.</summary>
internal static class PostureEligibilityEvaluator
{
    public static NpcPostureEligibilityResult Evaluate(
        NpcStrategicPosture posture,
        in NpcStrategyEvaluationContext context) => posture switch
    {
        NpcStrategicPosture.Pressure => NpcPostureEligibilityResult.Allowed,
        NpcStrategicPosture.ControlRange => context.HasTarget
            ? NpcPostureEligibilityResult.Allowed
            : NpcPostureEligibilityResult.Rejected(NpcPostureIneligibilityReason.NoTarget),
        NpcStrategicPosture.Recover => context.HealReady || context.CanFlee
            ? NpcPostureEligibilityResult.Allowed
            : NpcPostureEligibilityResult.Rejected(NpcPostureIneligibilityReason.NoRecoveryOption),
        NpcStrategicPosture.Disengage => context.CanFlee
            ? NpcPostureEligibilityResult.Allowed
            : NpcPostureEligibilityResult.Rejected(NpcPostureIneligibilityReason.FleeNotAllowed),
        NpcStrategicPosture.Neutral => throw new ArgumentOutOfRangeException(nameof(posture), posture,
            "Neutral does not participate in combat posture eligibility."),
        _ => throw new ArgumentOutOfRangeException(nameof(posture), posture, "Unknown strategic posture.")
    };

    public static NpcPostureCandidateSet BuildCandidateSet(
        in NpcStrategyEvaluationContext context,
        in NpcPostureUtilities utilities) => new(
        CreateCandidate(NpcStrategicPosture.Pressure, utilities.Pressure, in context),
        CreateCandidate(NpcStrategicPosture.ControlRange, utilities.ControlRange, in context),
        CreateCandidate(NpcStrategicPosture.Recover, utilities.Recover, in context),
        CreateCandidate(NpcStrategicPosture.Disengage, utilities.Disengage, in context));

    private static NpcPostureCandidate CreateCandidate(
        NpcStrategicPosture posture,
        int utility,
        in NpcStrategyEvaluationContext context)
    {
        NpcPostureEligibilityResult eligibility = Evaluate(posture, in context);
        return new NpcPostureCandidate(
            posture,
            utility,
            eligibility.Eligible,
            eligibility.IneligibilityReason);
    }
}
