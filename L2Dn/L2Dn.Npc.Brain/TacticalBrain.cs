using L2Dn.NpcContracts;

namespace L2Dn.NpcBrain;

public sealed class TacticalBrain
{
    private readonly TacticalActionEvaluator _evaluator;

    public TacticalBrain(TacticalActionEvaluator? evaluator = null) =>
        _evaluator = evaluator ?? new TacticalActionEvaluator();

    internal NpcIntent? Decide(NpcPerceptionSnapshot perception, NpcIntelligenceProfile profile,
        NpcBrainState state, long decisionSequence) =>
        DecideCore(perception, profile, null, state, decisionSequence, null);

    internal NpcIntent? Decide(NpcPerceptionSnapshot perception, NpcIntelligenceProfile profile,
        NpcStrategyDecision strategy, NpcBrainState state, long decisionSequence) =>
        DecideCore(perception, profile, strategy, state, decisionSequence, null);

    internal NpcIntent? Decide(NpcPerceptionSnapshot perception, NpcIntelligenceProfile profile,
        NpcStrategyDecision strategy, NpcBrainState state, long decisionSequence,
        NpcStrategyDiagnosticsCollector diagnostics) =>
        DecideCore(perception, profile, strategy, state, decisionSequence, diagnostics);

    internal NpcIntent? Decide(NpcPerceptionSnapshot perception, NpcIntelligenceProfile profile,
        NpcStrategyDecision strategy, in NpcStrategyDirective directive, NpcBrainState state,
        long decisionSequence, NpcStrategyDiagnosticsCollector? diagnostics = null) =>
        DecideCore(perception, profile, strategy, state, decisionSequence, diagnostics,
            directive: directive);

    /// <summary>
    /// Test/diagnostic seam: exercises the TacticalBrain → RetreatIntent mapping with scores
    /// injected directly. Production adaptive callers obtain the same inputs from NpcStrategyDirective.
    /// </summary>
    internal NpcIntent? Decide(NpcPerceptionSnapshot perception, NpcIntelligenceProfile profile,
        NpcBrainState state, long decisionSequence,
        int suggestedRetreatRange, int maintainRangeScore, int retreatScore) =>
        DecideCore(perception, profile, null, state, decisionSequence, null,
            suggestedRetreatRange, maintainRangeScore, retreatScore);

    private NpcIntent? DecideCore(NpcPerceptionSnapshot perception, NpcIntelligenceProfile profile,
        NpcStrategyDecision? strategy, NpcBrainState state, long decisionSequence,
        NpcStrategyDiagnosticsCollector? diagnostics,
        int? suggestedRetreatRange = null, int maintainRangeScore = 0, int retreatScore = 0,
        NpcStrategyDirective? directive = null)
    {
        if (!profile.TacticalEnabled || !NpcPerceptionFacts.IsActorOperational(perception) ||
            perception.State.Combat.Flags.HasFlag(NpcCombatFlags.Casting) ||
            perception.State.Combat.CurrentTarget is not { } target ||
            !NpcPerceptionFacts.TryGetValidTarget(perception, target, out VisibleEntity visibleTarget,
                out double distance))
        {
            return null;
        }

        double targetCollisionRadius = visibleTarget.Entity == target ? visibleTarget.CollisionRadius : 0;
        double physicalReach = Math.Max(1, perception.State.Combat.PhysicalAttackRange) +
            perception.State.Physical.CollisionRadius + targetCollisionRadius;
        bool repeatedMeleeCast = state.LastDecision == NpcIntentType.CastSkill && distance <= physicalReach;
        bool readyPhysicalMeleeSkillInReach = distance <= physicalReach &&
            HasReadyPhysicalMeleeSkill(perception, perception.State.Combat.PhysicalAttackRange);
        // Legacy FIGHTER templates use ranged skills opportunistically, then close for their physical attack.
        // Physical point-blank/melee skills remain legal and compete by score; only ranged/magic repetition
        // yields to the physical attack. MAGE/HEALER templates keep ranged spell preference. Actor movement
        // is observed state, not new memory.
        bool continuingPhysicalApproach = state.LastDecision == NpcIntentType.ApproachTarget &&
            perception.State.Physical.Flags.HasFlag(NpcPhysicalFlags.Moving);
        bool fighterPhysicalPreference = perception.State.Identity.LegacyAiType == LegacyNpcAiType.Fighter &&
            !readyPhysicalMeleeSkillInReach &&
            (distance <= physicalReach || continuingPhysicalApproach || state.LastDecision == NpcIntentType.CastSkill);
        NpcStrategyCandidateEligibility? offensiveSkillSuppression = repeatedMeleeCast
            ? NpcStrategyCandidateEligibility.RepeatedActionSuppressed
            : fighterPhysicalPreference
                ? NpcStrategyCandidateEligibility.TacticalPreferenceSuppressed
                : null;
        NpcTacticalScore score = directive is { } adaptiveDirective && strategy.HasValue
            ? _evaluator.Evaluate(perception, profile, strategy.Value, in adaptiveDirective,
                distance, targetCollisionRadius, diagnostics, offensiveSkillSuppression)
            : suggestedRetreatRange.HasValue
            ? _evaluator.Evaluate(perception, profile, distance, targetCollisionRadius,
                suggestedRetreatRange.Value, maintainRangeScore, retreatScore)
            : strategy.HasValue
                ? _evaluator.Evaluate(perception, profile, strategy.Value, distance,
                    targetCollisionRadius, diagnostics, offensiveSkillSuppression)
                : _evaluator.Evaluate(perception, profile, distance, targetCollisionRadius,
                    offensiveSkillSuppression);
        NpcPerceptionEnvelope snapshot = perception.Envelope;
        bool movementDisabled = perception.State.Physical.Flags.HasFlag(NpcPhysicalFlags.MovementDisabled);
        bool defensiveReturn = state.ReturnState == NpcReturnEngagementState.DefensiveReturn;
        if (defensiveReturn && score.Action == NpcTacticalAction.Flee)
        {
            if (state.ReturnMovementIssued)
            {
                return null;
            }

            state.ReturnMovementIssued = true;
            return new ReturnHomeIntent(Envelope(snapshot, decisionSequence, NpcIntentType.ReturnHome),
                NpcReturnHomeMode.PreserveThreat);
        }

        if (defensiveReturn && score.Action == NpcTacticalAction.Approach)
        {
            if (movementDisabled)
            {
                return null; // rooted — cannot move even during defensive return
            }

            if (perception.State.Environment.SpawnPosition is not { } spawn ||
                !NpcPerceptionFacts.TryGetVisibleEntity(perception, target, out VisibleEntity visible) ||
                NpcPerceptionFacts.Distance2D(visible.Position, spawn) >
                NpcPerceptionFacts.Distance2D(perception.State.Physical.Position, spawn))
            {
                if (state.ReturnMovementIssued)
                {
                    return null;
                }

                state.ReturnMovementIssued = true;
                return new ReturnHomeIntent(Envelope(snapshot, decisionSequence, NpcIntentType.ReturnHome),
                    NpcReturnHomeMode.PreserveThreat);
            }

            state.ReturnMovementIssued = false;
            return new ApproachTargetIntent(
                Envelope(snapshot, decisionSequence, NpcIntentType.ApproachTarget), target,
                score.DesiredRange > 0 ? score.DesiredRange : perception.State.Combat.PhysicalAttackRange,
                NpcApproachConstraint.TowardSpawnOnly);
        }

        if (defensiveReturn)
        {
            state.ReturnMovementIssued = false;
        }

        return score.Action switch
        {
            NpcTacticalAction.BasicAttack => new BasicAttackIntent(
                Envelope(snapshot, decisionSequence, NpcIntentType.BasicAttack), target),
            NpcTacticalAction.Approach when !movementDisabled => new ApproachTargetIntent(
                Envelope(snapshot, decisionSequence, NpcIntentType.ApproachTarget), target,
                score.DesiredRange > 0 ? score.DesiredRange : perception.State.Combat.PhysicalAttackRange),
            NpcTacticalAction.Approach => null, // rooted — cannot move
            NpcTacticalAction.Flee => new FleeIntent(
                Envelope(snapshot, decisionSequence, NpcIntentType.Flee), target),
            NpcTacticalAction.MaintainRange when !movementDisabled => new RetreatIntent(
                Envelope(snapshot, decisionSequence, NpcIntentType.Retreat), target,
                score.DesiredRange > 0 ? score.DesiredRange : perception.State.Combat.PhysicalAttackRange),
            NpcTacticalAction.MaintainRange => null, // rooted — cannot retreat
            NpcTacticalAction.Retreat when !movementDisabled => new RetreatIntent(
                Envelope(snapshot, decisionSequence, NpcIntentType.Retreat), target,
                score.DesiredRange > 0 ? score.DesiredRange : perception.State.Combat.PhysicalAttackRange),
            NpcTacticalAction.Retreat => null,        // rooted — cannot retreat
            NpcTacticalAction.CastSkill when score.Skill is { } skill => new CastSkillIntent(
                Envelope(snapshot, decisionSequence, NpcIntentType.CastSkill), skill.SkillId, skill.Level,
                skill.Category is NpcSkillCategory.Heal or NpcSkillCategory.Buff
                    ? new EntityKey(snapshot.Npc.ObjectId, snapshot.Npc.Generation, EntityKind.Npc)
                    : target),
            _ => null
        };
    }

    private static NpcIntentEnvelope Envelope(NpcPerceptionEnvelope snapshot, long sequence, NpcIntentType type) =>
        new(NpcIntent.CurrentSchemaVersion, snapshot.Npc, snapshot.StateRevision, sequence, type);

    private static bool HasReadyPhysicalMeleeSkill(NpcPerceptionSnapshot perception, int physicalAttackRange) =>
        perception.State.Skills.Any(skill =>
            skill.Category is NpcSkillCategory.Offensive or NpcSkillCategory.Debuff or NpcSkillCategory.Control &&
            skill.Flags.HasFlag(NpcSkillObservationFlags.Ready) &&
            !skill.Flags.HasFlag(NpcSkillObservationFlags.Magic) &&
            skill.Range <= Math.Max(1, physicalAttackRange));
}
