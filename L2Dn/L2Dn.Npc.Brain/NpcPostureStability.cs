using L2Dn.NpcContracts;

namespace L2Dn.NpcBrain;

/// <summary>
/// Longitudinal adaptive strategy state. Utility scores are deliberately absent: they are
/// point-in-time diagnostics and must never contaminate the next decision.
/// </summary>
internal readonly record struct NpcStrategyState
{
    public NpcStrategicPosture CurrentPosture { get; }
    public long PostureEnteredWorldTick { get; }
    public NpcStrategicPosture PreviousPosture { get; }
    public NpcPostureTransitionReason LastTransitionReason { get; }
    public int StrategicDecisionSequence { get; }

    public NpcStrategyState(
        NpcStrategicPosture currentPosture,
        long postureEnteredWorldTick,
        NpcStrategicPosture previousPosture,
        NpcPostureTransitionReason lastTransitionReason,
        int strategicDecisionSequence)
    {
        if (!Enum.IsDefined(currentPosture))
        {
            throw new ArgumentOutOfRangeException(nameof(currentPosture), currentPosture,
                "Unknown current posture.");
        }

        if (!Enum.IsDefined(previousPosture))
        {
            throw new ArgumentOutOfRangeException(nameof(previousPosture), previousPosture,
                "Unknown previous posture.");
        }

        if (!Enum.IsDefined(lastTransitionReason))
        {
            throw new ArgumentOutOfRangeException(nameof(lastTransitionReason), lastTransitionReason,
                "Unknown posture transition reason.");
        }

        if (strategicDecisionSequence < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(strategicDecisionSequence), strategicDecisionSequence,
                "Strategic decision sequence cannot be negative.");
        }

        CurrentPosture = currentPosture;
        PostureEnteredWorldTick = postureEnteredWorldTick;
        PreviousPosture = previousPosture;
        LastTransitionReason = lastTransitionReason;
        StrategicDecisionSequence = strategicDecisionSequence;
    }

    public static NpcStrategyState Initial(long worldTick = 0) => new(
        NpcStrategicPosture.Neutral,
        worldTick,
        NpcStrategicPosture.Neutral,
        NpcPostureTransitionReason.Initial,
        0);

    public int GetTimeInPostureTicks(long worldTick)
    {
        if (worldTick <= PostureEnteredWorldTick)
        {
            return 0;
        }

        long elapsed = worldTick - PostureEnteredWorldTick;
        return elapsed >= int.MaxValue ? int.MaxValue : (int)elapsed;
    }

    public NpcStrategyState AdvanceDecisionSequence()
    {
        int nextSequence = StrategicDecisionSequence == int.MaxValue
            ? int.MaxValue
            : StrategicDecisionSequence + 1;

        return new NpcStrategyState(
            CurrentPosture,
            PostureEnteredWorldTick,
            PreviousPosture,
            LastTransitionReason,
            nextSequence);
    }

    public NpcStrategyState TransitionTo(
        NpcStrategicPosture posture,
        long worldTick,
        NpcPostureTransitionReason reason) => new(
        posture,
        worldTick,
        CurrentPosture,
        reason,
        StrategicDecisionSequence);
}

internal enum NpcPostureStabilityOutcome
{
    Retained = 0,
    Transitioned = 1,
    SuppressedByHysteresis = 2,
    SuppressedByCommitment = 3,
    CurrentPostureIneligible = 4,
    CombatStarted = 5,
    CombatEnded = 6,
    ReflexEmergencyBypass = 7
}

/// <summary>Traceable result of one stability evaluation.</summary>
internal readonly record struct NpcPostureStabilityResult(
    NpcStrategyState State,
    NpcPostureCandidate? SelectedCandidate,
    NpcPostureStabilityOutcome Outcome,
    int UtilityMargin)
{
    public bool Transitioned => Outcome is
        NpcPostureStabilityOutcome.Transitioned or
        NpcPostureStabilityOutcome.CurrentPostureIneligible or
        NpcPostureStabilityOutcome.CombatStarted or
        NpcPostureStabilityOutcome.CombatEnded;

    public bool Suppressed => Outcome is
        NpcPostureStabilityOutcome.SuppressedByHysteresis or
        NpcPostureStabilityOutcome.SuppressedByCommitment;
}

/// <summary>
/// Applies commitment and hysteresis to an already eligible posture candidate set.
/// It produces state only; it never emits an intent or authorizes gameplay.
/// </summary>
internal sealed class PostureStabilityGate
{
    public const int DefaultSwitchMargin = 100;
    public const int DefaultRangeTolerance = StrategyContextBuilder.DefaultRangeTolerance;

    public int SwitchMargin { get; }
    public int MinimumPostureDurationTicks { get; }
    public int RangeTolerance { get; }

    public PostureStabilityGate(
        int minimumPostureDurationTicks,
        int switchMargin = DefaultSwitchMargin,
        int rangeTolerance = DefaultRangeTolerance)
    {
        if (minimumPostureDurationTicks < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(minimumPostureDurationTicks),
                minimumPostureDurationTicks, "Minimum posture duration cannot be negative.");
        }

        if (switchMargin < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(switchMargin), switchMargin,
                "Switch margin cannot be negative.");
        }

        if (rangeTolerance < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rangeTolerance), rangeTolerance,
                "Range tolerance cannot be negative.");
        }

        MinimumPostureDurationTicks = minimumPostureDurationTicks;
        SwitchMargin = switchMargin;
        RangeTolerance = rangeTolerance;
    }

    public NpcPostureStabilityResult Evaluate(
        in NpcStrategyState state,
        in NpcPostureCandidateSet candidates,
        long worldTick,
        bool inCombat,
        NpcPostureTransitionReason transitionReason,
        bool reflexEmergency = false)
    {
        NpcStrategyState advanced = state.AdvanceDecisionSequence();

        if (reflexEmergency)
        {
            NpcPostureCandidate? current = state.CurrentPosture == NpcStrategicPosture.Neutral
                ? null
                : candidates.GetCandidate(state.CurrentPosture);
            return new NpcPostureStabilityResult(
                advanced,
                current,
                NpcPostureStabilityOutcome.ReflexEmergencyBypass,
                0);
        }

        if (!inCombat)
        {
            if (state.CurrentPosture == NpcStrategicPosture.Neutral)
            {
                return new NpcPostureStabilityResult(
                    advanced,
                    null,
                    NpcPostureStabilityOutcome.Retained,
                    0);
            }

            NpcStrategyState ended = advanced.TransitionTo(
                NpcStrategicPosture.Neutral,
                worldTick,
                NpcPostureTransitionReason.CombatEnded);
            return new NpcPostureStabilityResult(
                ended,
                null,
                NpcPostureStabilityOutcome.CombatEnded,
                0);
        }

        NpcPostureCandidate challenger = candidates.SelectHighestEligible();
        if (state.CurrentPosture == NpcStrategicPosture.Neutral)
        {
            NpcStrategyState started = advanced.TransitionTo(
                challenger.Posture,
                worldTick,
                NpcPostureTransitionReason.CombatStarted);
            return new NpcPostureStabilityResult(
                started,
                challenger,
                NpcPostureStabilityOutcome.CombatStarted,
                challenger.Utility);
        }

        NpcPostureCandidate currentCandidate = candidates.GetCandidate(state.CurrentPosture);
        int utilityMargin = challenger.Utility - currentCandidate.Utility;

        if (!currentCandidate.Eligible)
        {
            return Transition(
                advanced,
                challenger,
                worldTick,
                transitionReason,
                NpcPostureStabilityOutcome.CurrentPostureIneligible,
                utilityMargin);
        }

        if (challenger.Posture == currentCandidate.Posture)
        {
            return new NpcPostureStabilityResult(
                advanced,
                currentCandidate,
                NpcPostureStabilityOutcome.Retained,
                0);
        }

        if (state.GetTimeInPostureTicks(worldTick) < MinimumPostureDurationTicks)
        {
            return new NpcPostureStabilityResult(
                advanced,
                currentCandidate,
                NpcPostureStabilityOutcome.SuppressedByCommitment,
                utilityMargin);
        }

        long requiredUtility = (long)currentCandidate.Utility + SwitchMargin;
        if (challenger.Utility <= requiredUtility)
        {
            return new NpcPostureStabilityResult(
                advanced,
                currentCandidate,
                NpcPostureStabilityOutcome.SuppressedByHysteresis,
                utilityMargin);
        }

        return Transition(
            advanced,
            challenger,
            worldTick,
            transitionReason,
            NpcPostureStabilityOutcome.Transitioned,
            utilityMargin);
    }

    private static NpcPostureStabilityResult Transition(
        in NpcStrategyState advanced,
        NpcPostureCandidate challenger,
        long worldTick,
        NpcPostureTransitionReason reason,
        NpcPostureStabilityOutcome outcome,
        int utilityMargin)
    {
        NpcStrategyState transitioned = advanced.TransitionTo(challenger.Posture, worldTick, reason);
        return new NpcPostureStabilityResult(
            transitioned,
            challenger,
            outcome,
            utilityMargin);
    }
}
