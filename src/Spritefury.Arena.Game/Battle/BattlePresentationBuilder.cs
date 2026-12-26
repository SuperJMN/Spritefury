using SuppaBattle.Core;
using SuppaBattle.Presentation;

namespace Spritefury.Arena.Game.Battle;

public static class BattlePresentationBuilder
{
    private const string ImpactFallbackAnimationId = "fallback-impact";
    private const string FocusFallbackAnimationId = "fallback-focus";
    private const string HitNormalSoundId = "hit-normal";
    private const string HitMutedSoundId = "hit-muted";
    private const string HitSurgedSoundId = "hit-surged";
    private const string AffinityMultiplierLabel = "affinity.multiplier";

    public static IReadOnlyList<BattleTimelineStep> Build(LoadedPackSession session, TurnResult result)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(result);

        var steps = new List<BattleTimelineStep>();
        for (var index = 0; index < result.Messages.Count; index++)
        {
            var battleEvent = result.Messages[index];
            if (!ShouldIncludeEvent(session, battleEvent))
            {
                continue;
            }

            if (ShouldIncludeFailedTechniqueLeadIn(session, result, battleEvent, index))
            {
                steps.Add(BuildTechniqueLeadInStep(session, result, battleEvent));
            }

            steps.Add(BuildStep(session, result, battleEvent));
        }

        return steps;
    }

    public static IReadOnlyList<BattlePresentationFrame> BuildPlaybackFrames(
        LoadedPackSession session,
        BattleScreenState initialState,
        IReadOnlyList<BattleTimelineStep> steps,
        IReadOnlyList<CalculationTrace> calculations,
        BattleScreenState? resolvedState = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(initialState);
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(calculations);

        var syncTimings = BuildSyncTimings(session, steps);
        var targetState = resolvedState ?? initialState;
        var frames = new List<BattlePresentationFrame>
        {
            new(initialState, BattlePresentationTimings.IntroDelayMilliseconds)
        };
        var state = initialState;
        var timeline = new List<BattleTimelineStep>();
        var currentTurnLog = new List<string>();
        var currentTurnNarration = new List<BattleNarrationLine>();
        var previousLog = initialState.Log;
        var previousNarration = initialState.Narration;

        for (var index = 0; index < steps.Count; index++)
        {
            var step = steps[index];
            timeline.Add(step);
            if (step.IsNarrated)
            {
                currentTurnLog.Add(step.Narration?.Text ?? step.Text);
                if (step.Narration is { } narration)
                {
                    currentTurnNarration.Add(narration);
                }
            }

            state = state with
            {
                Timeline = timeline.ToArray(),
                Log = currentTurnLog.Concat(previousLog).Take(40).ToArray(),
                Narration = currentTurnNarration.Concat(previousNarration).Take(40).ToArray(),
                CurrentNarration = step.IsNarrated ? step.Narration : state.CurrentNarration,
            };
            state = ApplyNonHealthStateUpdate(session, state, targetState, step);

            foreach (var frame in BuildFrames(session, state, steps, index, calculations, syncTimings))
            {
                frames.Add(frame);
                state = frame.HealthAnimation is { } animation
                    ? frame.State.WithDisplayedHealthPercent(animation.CombatantId, null)
                    : frame.State;
            }
        }

        return frames;
    }

    private static BattleTimelineStep BuildStep(LoadedPackSession session, TurnResult result, BattleEvent battleEvent)
    {
        var visibility = VisibilityFor(session, result, battleEvent);
        var narration = visibility == BattleTimelineStepVisibility.Narrated
            ? BattleNarrationBuilder.BuildLine(session, result, battleEvent, session.Locale)
            : null;
        var text = narration?.Text ?? battleEvent.Kind.ToString();

        return battleEvent.Kind switch
        {
            BattleEventKind.TechniqueUsed => new BattleTimelineStep(
                BattleTimelineStepKind.TechniqueUsed,
                text,
                battleEvent.SubjectId,
                battleEvent.TargetId,
                battleEvent.SourceId,
                DetailId: battleEvent.DetailId,
                EventKind: battleEvent.Kind,
                Narration: narration,
                Visibility: visibility),

            BattleEventKind.ResourceFallbackUsed => new BattleTimelineStep(
                BattleTimelineStepKind.ResourceFallback,
                text,
                battleEvent.SubjectId,
                battleEvent.TargetId,
                battleEvent.SourceId,
                DetailId: battleEvent.DetailId,
                EventKind: battleEvent.Kind,
                Narration: narration,
                Visibility: visibility),

            BattleEventKind.TechniqueMissed => new BattleTimelineStep(
                BattleTimelineStepKind.Miss,
                text,
                battleEvent.SubjectId,
                battleEvent.TargetId,
                battleEvent.SourceId,
                DetailId: battleEvent.DetailId,
                EventKind: battleEvent.Kind,
                Narration: narration,
                Visibility: visibility),

            BattleEventKind.TechniqueHadNoEffect => new BattleTimelineStep(
                BattleTimelineStepKind.NoEffect,
                text,
                battleEvent.SubjectId,
                battleEvent.TargetId,
                battleEvent.SourceId,
                DetailId: battleEvent.DetailId,
                EventKind: battleEvent.Kind,
                Narration: narration,
                Visibility: visibility),

            BattleEventKind.ActionFailed => new BattleTimelineStep(
                BattleTimelineStepKind.ActionFailed,
                text,
                battleEvent.SubjectId,
                battleEvent.TargetId,
                battleEvent.SourceId,
                DetailId: battleEvent.DetailId,
                EventKind: battleEvent.Kind,
                Narration: narration,
                Visibility: visibility),

            BattleEventKind.DamageApplied => BuildDamageStep(result, battleEvent, narration),

            BattleEventKind.HealingApplied => new BattleTimelineStep(
                BattleTimelineStepKind.Healing,
                text,
                battleEvent.SubjectId,
                battleEvent.TargetId,
                battleEvent.SourceId,
                battleEvent.Value,
                DetailId: battleEvent.DetailId,
                EventKind: battleEvent.Kind,
                Narration: narration,
                Visibility: visibility),

            BattleEventKind.CombatantDefeated => new BattleTimelineStep(
                BattleTimelineStepKind.Knockout,
                text,
                battleEvent.SubjectId,
                battleEvent.TargetId,
                battleEvent.SourceId,
                DetailId: battleEvent.DetailId,
                EventKind: battleEvent.Kind,
                Narration: narration,
                Visibility: visibility),

            BattleEventKind.CombatantSwitched => new BattleTimelineStep(
                BattleTimelineStepKind.Switch,
                text,
                battleEvent.SubjectId,
                battleEvent.TargetId,
                battleEvent.SourceId,
                DetailId: battleEvent.DetailId,
                EventKind: battleEvent.Kind,
                Narration: narration,
                Visibility: visibility),

            BattleEventKind.TokenApplied => new BattleTimelineStep(
                BattleTimelineStepKind.Token,
                text,
                battleEvent.SubjectId,
                battleEvent.TargetId,
                battleEvent.SourceId,
                DetailId: battleEvent.DetailId,
                EventKind: battleEvent.Kind,
                Narration: narration,
                Visibility: visibility),

            BattleEventKind.TokenApplicationBlocked => new BattleTimelineStep(
                BattleTimelineStepKind.NoEffect,
                text,
                battleEvent.SubjectId,
                battleEvent.TargetId,
                battleEvent.SourceId,
                DetailId: battleEvent.DetailId,
                EventKind: battleEvent.Kind,
                Narration: narration,
                Visibility: visibility),

            BattleEventKind.TokenCleared => new BattleTimelineStep(
                BattleTimelineStepKind.Token,
                text,
                battleEvent.SubjectId,
                battleEvent.TargetId,
                battleEvent.SourceId,
                DetailId: battleEvent.DetailId,
                EventKind: battleEvent.Kind,
                Narration: narration,
                Visibility: visibility),

            BattleEventKind.TraitActivated => new BattleTimelineStep(
                BattleTimelineStepKind.Trait,
                text,
                battleEvent.SubjectId,
                battleEvent.TargetId,
                battleEvent.SourceId,
                DetailId: battleEvent.DetailId,
                EventKind: battleEvent.Kind,
                Narration: narration,
                Visibility: visibility),

            BattleEventKind.StatStageChanged => new BattleTimelineStep(
                BattleTimelineStepKind.StatStage,
                text,
                battleEvent.SubjectId,
                battleEvent.TargetId,
                battleEvent.SourceId,
                battleEvent.Value,
                DetailId: battleEvent.DetailId,
                EventKind: battleEvent.Kind,
                Narration: narration,
                Visibility: visibility),

            BattleEventKind.ChanceFailed => new BattleTimelineStep(
                BattleTimelineStepKind.ActionFailed,
                text,
                battleEvent.SubjectId,
                battleEvent.TargetId,
                battleEvent.SourceId,
                DetailId: battleEvent.DetailId,
                EventKind: battleEvent.Kind,
                Narration: narration,
                Visibility: visibility),

            _ => new BattleTimelineStep(
                BattleTimelineStepKind.Info,
                text,
                battleEvent.SubjectId,
                battleEvent.TargetId,
                battleEvent.SourceId,
                DetailId: battleEvent.DetailId,
                EventKind: battleEvent.Kind,
                Narration: narration,
                Visibility: visibility),
        };
    }

    private static bool ShouldIncludeEvent(LoadedPackSession session, BattleEvent battleEvent)
    {
        return battleEvent.Kind != BattleEventKind.ChanceFailed
               || HasExplicitFailureText(session, battleEvent.DetailId);
    }

    private static BattleTimelineStepVisibility VisibilityFor(
        LoadedPackSession session,
        TurnResult result,
        BattleEvent battleEvent)
    {
        return battleEvent.Kind switch
        {
            BattleEventKind.TechniqueUsed => BattlePresentationVisibilityPolicy.IsTechniqueHidden(session.Pack.Ruleset, battleEvent.SourceId)
                ? BattleTimelineStepVisibility.Silent
                : BattleTimelineStepVisibility.Narrated,
            BattleEventKind.DamageApplied => IsTechniqueDamage(session, battleEvent)
                                             || BattleNarrationBuilder.DamageSourceName(session, battleEvent, session.Locale) is not null
                                             || HasNotableDamageCallout(result, battleEvent)
                                             || HasRelatedHealing(result, battleEvent)
                ? BattleTimelineStepVisibility.Narrated
                : BattleTimelineStepVisibility.Silent,
            BattleEventKind.HealingApplied => BattleTimelineStepVisibility.Narrated,
            BattleEventKind.TokenApplied => BattlePresentationVisibilityPolicy.IsTokenHidden(session.Pack.Ruleset, battleEvent.DetailId)
                || !TokenPersistsInFinalState(session, result, battleEvent)
                    ? BattleTimelineStepVisibility.Silent
                    : BattleTimelineStepVisibility.Narrated,
            BattleEventKind.TokenCleared => BattlePresentationVisibilityPolicy.IsTokenHidden(session.Pack.Ruleset, battleEvent.DetailId)
                || HasMatchingTokenEvent(result, battleEvent, BattleEventKind.TokenApplied)
                    ? BattleTimelineStepVisibility.Silent
                    : BattleTimelineStepVisibility.Narrated,
            _ => BattleTimelineStepVisibility.Narrated,
        };
    }

    private static bool ShouldIncludeFailedTechniqueLeadIn(
        LoadedPackSession session,
        TurnResult result,
        BattleEvent battleEvent,
        int eventIndex)
    {
        return battleEvent.Kind == BattleEventKind.ActionFailed
               && !string.IsNullOrWhiteSpace(battleEvent.SourceId)
               && !string.IsNullOrWhiteSpace(battleEvent.DetailId)
               && !BattlePresentationVisibilityPolicy.IsTechniqueHidden(session.Pack.Ruleset, battleEvent.SourceId)
               && HasExplicitFailureText(session, battleEvent.DetailId)
               && !HasPreviousTechniqueUsed(result.Messages, battleEvent, eventIndex);
    }

    private static BattleTimelineStep BuildTechniqueLeadInStep(
        LoadedPackSession session,
        TurnResult result,
        BattleEvent failedEvent)
    {
        var leadIn = new BattleEvent(
            BattleEventKind.TechniqueUsed,
            failedEvent.SubjectId,
            failedEvent.TargetId,
            failedEvent.SourceId);
        return BuildStep(session, result, leadIn);
    }

    private static bool HasExplicitFailureText(LoadedPackSession session, string? detailId)
    {
        return !string.IsNullOrWhiteSpace(detailId)
               && session.Pack.Presentation.BattleText is { } battleText
               && battleText.Failures.TryGetValue(detailId, out var failureText)
               && failureText.Values.Any(x => !string.IsNullOrWhiteSpace(x));
    }

    private static bool HasPreviousTechniqueUsed(
        IReadOnlyList<BattleEvent> messages,
        BattleEvent battleEvent,
        int eventIndex)
    {
        for (var index = 0; index < eventIndex; index++)
        {
            var previous = messages[index];
            if (previous.Kind == BattleEventKind.TechniqueUsed
                && string.Equals(previous.SubjectId, battleEvent.SubjectId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(previous.TargetId, battleEvent.TargetId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(previous.SourceId, battleEvent.SourceId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasNotableDamageCallout(TurnResult result, BattleEvent battleEvent)
    {
        var calculation = FindDamageCalculation(result.Calculations, battleEvent);
        return calculation?.Modifiers.Any(IsNotableDamageModifier) == true;
    }

    private static bool IsTechniqueDamage(LoadedPackSession session, BattleEvent battleEvent)
    {
        return battleEvent.Value is > 0
               && !string.IsNullOrWhiteSpace(battleEvent.SourceId)
               && session.Pack.Ruleset.TryGetTechnique(battleEvent.SourceId, out _);
    }

    private static bool IsNotableDamageModifier(CalculationModifier modifier)
    {
        if (string.Equals(modifier.Label, "critical.multiplier", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.Equals(modifier.Label, AffinityMultiplierLabel, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var multiplier = modifier.Operand ?? modifier.ResultValue;
        return multiplier != 1m;
    }

    private static bool HasRelatedHealing(TurnResult result, BattleEvent battleEvent)
    {
        return !string.IsNullOrWhiteSpace(battleEvent.SourceId)
               && result.Messages.Any(x =>
                   x.Kind == BattleEventKind.HealingApplied
                   && string.Equals(x.SourceId, battleEvent.SourceId, StringComparison.OrdinalIgnoreCase));
    }

    private static bool TokenPersistsInFinalState(
        LoadedPackSession session,
        TurnResult result,
        BattleEvent battleEvent)
    {
        if (string.IsNullOrWhiteSpace(battleEvent.DetailId) || string.IsNullOrWhiteSpace(battleEvent.SubjectId))
        {
            return false;
        }

        var tokenId = battleEvent.DetailId;
        var scope = session.Pack.Ruleset.FindToken(tokenId)?.Scope ?? TokenScope.Combatant;
        return scope switch
        {
            TokenScope.Combatant => result.State.Combatants.FirstOrDefault(x =>
                    string.Equals(x.Id, battleEvent.SubjectId, StringComparison.OrdinalIgnoreCase))
                ?.Tokens.Any(x => string.Equals(x.Id, tokenId, StringComparison.OrdinalIgnoreCase)) == true,
            TokenScope.Side => result.State.Combatants.FirstOrDefault(x =>
                    string.Equals(x.Id, battleEvent.SubjectId, StringComparison.OrdinalIgnoreCase)) is { } combatant
                && result.State.GetSide(combatant.SideId).HasToken(tokenId),
            TokenScope.Field or TokenScope.Battle => result.State.FieldTokens.Any(x =>
                string.Equals(x.Id, tokenId, StringComparison.OrdinalIgnoreCase)),
            _ => false,
        };
    }

    private static bool HasMatchingTokenEvent(TurnResult result, BattleEvent battleEvent, BattleEventKind kind)
    {
        return result.Messages.Any(x =>
            x.Kind == kind
            && string.Equals(x.SubjectId, battleEvent.SubjectId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(x.DetailId, battleEvent.DetailId, StringComparison.OrdinalIgnoreCase));
    }

    private static IReadOnlyList<BattlePresentationFrame> BuildFrames(
        LoadedPackSession session,
        BattleScreenState state,
        IReadOnlyList<BattleTimelineStep> steps,
        int stepIndex,
        IReadOnlyList<CalculationTrace> calculations,
        IReadOnlyDictionary<int, FrameSyncTiming> syncTimings)
    {
        var step = steps[stepIndex];
        if (step.Kind == BattleTimelineStepKind.Switch
            && !string.IsNullOrWhiteSpace(step.SubjectId)
            && !string.IsNullOrWhiteSpace(step.TargetId))
        {
            return BuildSwitchFrames(session, state, step, calculations);
        }

        return [BuildFrame(session, state, steps, stepIndex, calculations, syncTimings)];
    }

    private static BattlePresentationFrame BuildFrame(
        LoadedPackSession session,
        BattleScreenState state,
        IReadOnlyList<BattleTimelineStep> steps,
        int stepIndex,
        IReadOnlyList<CalculationTrace> calculations,
        IReadOnlyDictionary<int, FrameSyncTiming> syncTimings)
    {
        var step = steps[stepIndex];
        var frame = step.Kind switch
        {
            BattleTimelineStepKind.TechniqueUsed => BuildTechniqueFrame(session, state, steps, stepIndex, calculations),
            BattleTimelineStepKind.ActionFailed => BuildFailFrame(session, state, step, calculations),
            BattleTimelineStepKind.Damage => BuildHealthFrame(session, state, step, calculations, isHealing: false),
            BattleTimelineStepKind.Healing => BuildHealthFrame(session, state, step, calculations, isHealing: true),
            BattleTimelineStepKind.Knockout => BuildFaintFrame(session, state, step, calculations),
            _ => new BattlePresentationFrame(state, ReadDelay(step, BattlePresentationTimings.EventDelayMilliseconds)),
        };

        return syncTimings.TryGetValue(stepIndex, out var timing)
            ? ApplySyncTiming(frame, timing)
            : frame;
    }

    private static IReadOnlyList<BattlePresentationFrame> BuildSwitchFrames(
        LoadedPackSession session,
        BattleScreenState state,
        BattleTimelineStep step,
        IReadOnlyList<CalculationTrace> calculations)
    {
        var outgoing = state.GetCombatant(step.SubjectId!);
        var incomingState = state.SwitchActiveCombatant(step.SubjectId!, step.TargetId!);
        var incoming = incomingState.GetCombatant(step.TargetId!);
        var switchIn = BattleSpecialAnimationCatalog.ResolveSwitchIn(session, incoming.ArchetypeId);

        if (outgoing.IsDefeated || string.Equals(step.SourceId, "replacement", StringComparison.OrdinalIgnoreCase))
        {
            return
            [
                new BattlePresentationFrame(
                    incomingState,
                    ReadDelay(step, BattlePresentationTimings.EventDelayMilliseconds),
                    VisualCue: CreateVisualCue(switchIn, incomingState, step.TargetId, null, session.Assets, calculations)),
            ];
        }

        var switchOut = BattleSpecialAnimationCatalog.ResolveSwitchOut(session, outgoing.ArchetypeId);
        return
        [
            new BattlePresentationFrame(
                state,
                ReadDelay(step, BattlePresentationTimings.EventDelayMilliseconds),
                VisualCue: CreateVisualCue(switchOut, state, step.SubjectId, null, session.Assets, calculations)),
            new BattlePresentationFrame(
                incomingState,
                ReadDelay(step, BattlePresentationTimings.EventDelayMilliseconds),
                VisualCue: CreateVisualCue(switchIn, incomingState, step.TargetId, null, session.Assets, calculations)),
        ];
    }

    private static BattlePresentationFrame BuildTechniqueFrame(
        LoadedPackSession session,
        BattleScreenState state,
        IReadOnlyList<BattleTimelineStep> steps,
        int stepIndex,
        IReadOnlyList<CalculationTrace> calculations)
    {
        var step = steps[stepIndex];
        var visualCue = FindTechniqueAnimation(session, step.SourceId) is { } animation
                      && !ShouldSuppressHiddenTechniqueAnimation(session, animation.Root, steps, stepIndex)
            ? CreateVisualCue(animation.Root, state, step.SubjectId, step.TargetId, step.SourceId, session.Assets, calculations)
            : null;
        var delay = visualCue is null && !step.IsNarrated
            ? 0
            : ReadDelay(step, BattlePresentationTimings.EventDelayMilliseconds);

        return new BattlePresentationFrame(
            state,
            delay,
            VisualCue: visualCue);
    }

    private static bool ShouldSuppressHiddenTechniqueAnimation(
        LoadedPackSession session,
        AnimationStep root,
        IReadOnlyList<BattleTimelineStep> steps,
        int stepIndex)
    {
        var step = steps[stepIndex];
        return BattlePresentationVisibilityPolicy.IsTechniqueHidden(session.Pack.Ruleset, step.SourceId)
               && root.BattleEventSyncs().Any()
               && !FindSyncMatches(root, steps, stepIndex).Any();
    }

    private static BattlePresentationFrame BuildFaintFrame(
        LoadedPackSession session,
        BattleScreenState state,
        BattleTimelineStep step,
        IReadOnlyList<CalculationTrace> calculations)
    {
        if (string.IsNullOrWhiteSpace(step.SubjectId))
        {
            return new BattlePresentationFrame(state, ReadDelay(step, BattlePresentationTimings.EventDelayMilliseconds));
        }

        var combatant = state.GetCombatant(step.SubjectId);
        var animation = IsSideDefeated(state, combatant.BattleId)
            ? BattleSpecialAnimationCatalog.ResolveKnockout(session, combatant.ArchetypeId)
            : BattleSpecialAnimationCatalog.ResolveFaint(session, combatant.ArchetypeId);
        var visualCue = CreateVisualCue(animation, state, step.SubjectId, step.TargetId, session.Assets, calculations);

        return new BattlePresentationFrame(
            state,
            ReadDelay(step, BattlePresentationTimings.EventDelayMilliseconds),
            VisualCue: visualCue);
    }

    private static BattlePresentationFrame BuildFailFrame(
        LoadedPackSession session,
        BattleScreenState state,
        BattleTimelineStep step,
        IReadOnlyList<CalculationTrace> calculations)
    {
        if (string.IsNullOrWhiteSpace(step.SubjectId))
        {
            return new BattlePresentationFrame(state, ReadDelay(step, BattlePresentationTimings.EventDelayMilliseconds));
        }

        var combatant = state.GetCombatant(step.SubjectId);
        var animation = FindAnimation(session, step.DetailId)
                        ?? BattleSpecialAnimationCatalog.ResolveFail(session, combatant.ArchetypeId);
        var visualCue = CreateVisualCue(animation, state, step.SubjectId, step.TargetId, session.Assets, calculations);

        return new BattlePresentationFrame(
            state,
            ReadDelay(step, BattlePresentationTimings.EventDelayMilliseconds),
            VisualCue: visualCue);
    }

    private static IReadOnlyDictionary<int, FrameSyncTiming> BuildSyncTimings(
        LoadedPackSession session,
        IReadOnlyList<BattleTimelineStep> steps)
    {
        var timings = new Dictionary<int, FrameSyncTiming>();

        for (var techniqueIndex = 0; techniqueIndex < steps.Count; techniqueIndex++)
        {
            var techniqueStep = steps[techniqueIndex];
            if (techniqueStep.Kind != BattleTimelineStepKind.TechniqueUsed
                || FindTechniqueAnimation(session, techniqueStep.SourceId) is not { } animation)
            {
                continue;
            }

            var matches = FindSyncMatches(animation.Root, steps, techniqueIndex)
                .OrderBy(match => match.OffsetMilliseconds)
                .ThenBy(match => match.StepIndex)
                .ToArray();
            if (matches.Length == 0)
            {
                continue;
            }

            timings[techniqueIndex] = new FrameSyncTiming(matches[0].OffsetMilliseconds, ContinueVisualCueAfterDelay: true);

            for (var matchIndex = 0; matchIndex < matches.Length - 1; matchIndex++)
            {
                var current = matches[matchIndex];
                var next = matches[matchIndex + 1];
                timings[current.StepIndex] = new FrameSyncTiming(
                    Math.Max(0, next.OffsetMilliseconds - current.OffsetMilliseconds),
                    ContinueVisualCueAfterDelay: true);
            }
        }

        return timings;
    }

    private static IEnumerable<SyncMatch> FindSyncMatches(
        AnimationStep root,
        IReadOnlyList<BattleTimelineStep> steps,
        int currentIndex)
    {
        foreach (var sync in root.BattleEventSyncs())
        {
            var remainingOccurrences = sync.Occurrence;
            for (var index = currentIndex + 1; index < steps.Count; index++)
            {
                if (!MatchesSync(steps[index], sync))
                {
                    continue;
                }

                remainingOccurrences--;
                if (remainingOccurrences != 0)
                {
                    continue;
                }

                if (DelayBeforeSync(root, sync) is { } offset)
                {
                    yield return new SyncMatch(index, offset);
                }

                break;
            }
        }
    }

    private static BattlePresentationFrame ApplySyncTiming(BattlePresentationFrame frame, FrameSyncTiming timing)
    {
        return frame with
        {
            DelayMilliseconds = timing.DelayMilliseconds,
            ContinueVisualCueAfterDelay = frame.ContinueVisualCueAfterDelay || timing.ContinueVisualCueAfterDelay,
        };
    }

    private static BattleScreenState ApplyNonHealthStateUpdate(
        LoadedPackSession session,
        BattleScreenState state,
        BattleScreenState resolvedState,
        BattleTimelineStep step)
    {
        if (step.Kind != BattleTimelineStepKind.Token
            || string.IsNullOrWhiteSpace(step.DetailId)
            || string.IsNullOrWhiteSpace(step.SubjectId))
        {
            return state;
        }

        var scope = session.Pack.Ruleset.FindToken(step.DetailId)?.Scope ?? TokenScope.Combatant;
        return scope switch
        {
            TokenScope.Combatant => state.WithCombatantTokens(
                step.SubjectId,
                MergeToken(state.GetCombatant(step.SubjectId).Tokens, resolvedState.GetCombatant(step.SubjectId).Tokens, step.DetailId)),
            TokenScope.Side => ApplySideTokenState(state, resolvedState, step.SubjectId, step.DetailId),
            TokenScope.Field or TokenScope.Battle => state with
            {
                FieldTokens = MergeToken(state.FieldTokens, resolvedState.FieldTokens, step.DetailId),
            },
            _ => state,
        };
    }

    private static BattleScreenState ApplySideTokenState(
        BattleScreenState state,
        BattleScreenState resolvedState,
        string subjectId,
        string tokenId)
    {
        var side = SideForCombatant(state, subjectId);
        var resolvedSide = SideForCombatant(resolvedState, subjectId);
        if (side is null || resolvedSide is null)
        {
            return state;
        }

        return state.WithSideTokens(side.SideId, MergeToken(side.Tokens, resolvedSide.Tokens, tokenId));
    }

    private static BattleSideScreenState? SideForCombatant(BattleScreenState state, string combatantId)
    {
        if (state.PlayerSide.Team.Any(x => string.Equals(x.BattleId, combatantId, StringComparison.OrdinalIgnoreCase)))
        {
            return state.PlayerSide;
        }

        return state.EnemySide.Team.Any(x => string.Equals(x.BattleId, combatantId, StringComparison.OrdinalIgnoreCase))
            ? state.EnemySide
            : null;
    }

    private static IReadOnlyList<BattleScreenToken> MergeToken(
        IReadOnlyList<BattleScreenToken> currentTokens,
        IReadOnlyList<BattleScreenToken> resolvedTokens,
        string tokenId)
    {
        var tokens = currentTokens
            .Where(token => !string.Equals(token.Id, tokenId, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var resolvedToken = resolvedTokens.FirstOrDefault(token =>
            string.Equals(token.Id, tokenId, StringComparison.OrdinalIgnoreCase));

        if (resolvedToken is not null)
        {
            tokens.Add(resolvedToken);
        }

        return tokens.ToArray();
    }

    private static bool MatchesSync(BattleTimelineStep step, SyncBattleEventStep sync)
    {
        return (step.EventKind ?? ToBattleEventKind(step.Kind)) == sync.EventKind
               && (string.IsNullOrWhiteSpace(sync.SourceId) || string.Equals(step.SourceId, sync.SourceId, StringComparison.OrdinalIgnoreCase))
               && (string.IsNullOrWhiteSpace(sync.DetailId) || string.Equals(step.DetailId, sync.DetailId, StringComparison.OrdinalIgnoreCase));
    }

    private static BattleEventKind? ToBattleEventKind(BattleTimelineStepKind kind)
    {
        return kind switch
        {
            BattleTimelineStepKind.TechniqueUsed => BattleEventKind.TechniqueUsed,
            BattleTimelineStepKind.ResourceFallback => BattleEventKind.ResourceFallbackUsed,
            BattleTimelineStepKind.Miss => BattleEventKind.TechniqueMissed,
            BattleTimelineStepKind.NoEffect => BattleEventKind.TechniqueHadNoEffect,
            BattleTimelineStepKind.ActionFailed => BattleEventKind.ActionFailed,
            BattleTimelineStepKind.Damage => BattleEventKind.DamageApplied,
            BattleTimelineStepKind.Healing => BattleEventKind.HealingApplied,
            BattleTimelineStepKind.Knockout => BattleEventKind.CombatantDefeated,
            BattleTimelineStepKind.Switch => BattleEventKind.CombatantSwitched,
            BattleTimelineStepKind.Trait => BattleEventKind.TraitActivated,
            BattleTimelineStepKind.StatStage => BattleEventKind.StatStageChanged,
            BattleTimelineStepKind.Token => null,
            _ => null,
        };
    }

    private static int? DelayBeforeSync(AnimationStep step, SyncBattleEventStep targetSync)
    {
        return FindSyncOffset(step, targetSync, 0);
    }

    private static int? FindSyncOffset(AnimationStep step, SyncBattleEventStep targetSync, int elapsedMilliseconds)
    {
        switch (step)
        {
            case SyncBattleEventStep sync when ReferenceEquals(sync, targetSync):
                return elapsedMilliseconds;

            case SequenceStep sequence:
                var sequenceElapsed = elapsedMilliseconds;
                foreach (var child in sequence.Steps)
                {
                    if (FindSyncOffset(child, targetSync, sequenceElapsed) is { } offset)
                    {
                        return offset;
                    }

                    sequenceElapsed += StepDurationMilliseconds(child);
                }

                return null;

            case ParallelStep parallel:
                int? bestOffset = null;
                foreach (var child in parallel.Steps)
                {
                    if (FindSyncOffset(child, targetSync, elapsedMilliseconds) is not { } offset)
                    {
                        continue;
                    }

                    bestOffset = bestOffset is null ? offset : Math.Min(bestOffset.Value, offset);
                }

                return bestOffset;

            case RepeatStep repeat:
                return FindSyncOffset(repeat.Step, targetSync, elapsedMilliseconds);

            case FeatureGateStep gate:
                return FindSyncOffset(gate.Step, targetSync, elapsedMilliseconds)
                       ?? (gate.Fallback is null ? null : FindSyncOffset(gate.Fallback, targetSync, elapsedMilliseconds));

            default:
                return null;
        }
    }

    private static int StepDurationMilliseconds(AnimationStep step)
    {
        return step switch
        {
            SequenceStep sequence => sequence.Steps.Sum(StepDurationMilliseconds),
            ParallelStep parallel => parallel.Steps.Select(StepDurationMilliseconds).DefaultIfEmpty(0).Max(),
            RepeatStep repeat => StepDurationMilliseconds(repeat.Step) * repeat.Count,
            FeatureGateStep gate => Math.Max(
                StepDurationMilliseconds(gate.Step),
                gate.Fallback is null ? 0 : StepDurationMilliseconds(gate.Fallback)),
            WaitStep wait => wait.DurationMs,
            PlaySoundStep sound => sound.DelayMs,
            PlayActorSoundStep sound => sound.DelayMs,
            LungeActorStep lunge => lunge.DurationMs,
            ShiftActorStep shift => shift.DurationMs,
            ReturnActorStep returnActor => returnActor.DurationMs,
            FadeActorStep fade => fade.DurationMs,
            ScaleActorStep scale => scale.DurationMs,
            RotateActorStep rotate => rotate.DurationMs,
            BlinkActorStep blink => blink.DurationMs,
            SetActorVisibilityStep => 0,
            SetActorAnimationPausedStep => 0,
            BurrowActorStep burrow => burrow.DurationMs,
            EmergeActorStep emerge => emerge.DurationMs,
            ShakeActorStep shake => shake.DurationMs,
            TintActorStep tint => tint.FadeInMs + tint.DurationMs + tint.FadeOutMs,
            SpawnProjectileStep projectile => projectile.DurationMs,
            ProjectileBarrageStep barrage => barrage.TravelDurationMs + (Math.Max(0, barrage.Count - 1) * barrage.StaggerDelayMs),
            ArcProjectileStep arcProjectile => arcProjectile.DurationMs,
            ArcProjectileBarrageStep arcBarrage => arcBarrage.LaunchWindowMs + arcBarrage.TravelDurationMs,
            ProjectileFlockStep flock => flock.LaunchWindowMs + flock.TravelDurationMs,
            ShowSpriteFrameStep spriteFrame => spriteFrame.DurationMs,
            PlaySpriteAnimationStep spriteAnimation => Math.Max(1, spriteAnimation.FrameCount) * Math.Max(1, spriteAnimation.FrameDurationMs),
            ConvergeSpritePairStep pair => pair.DurationMs,
            SyncBattleEventStep sync => sync.PauseMs,
            ShakeCameraStep shakeCamera => shakeCamera.DurationMs,
            ZoomCameraStep zoomCamera => zoomCamera.DurationMs * 2,
            ShowTokenOverlayStep overlay => overlay.DurationMs,
            EmitParticlesStep particles => Math.Max(particles.DurationMs, particles.ParticleLifetimeMs),
            SparkleBurstStep sparkle => sparkle.DurationMs + (Math.Max(0, sparkle.Count - 1) * sparkle.StaggerDelayMs),
            RisingParticlesStep rising => rising.DurationMs + (Math.Max(0, rising.Count - 1) * rising.StaggerDelayMs),
            FallingSpritesStep falling => falling.DurationMs + (Math.Max(0, falling.Count - 1) * falling.StaggerDelayMs),
            OrbitSpritesStep orbit => orbit.DurationMs,
            BeamStep beam => beam.DurationMs,
            TrailStep trail => trail.DurationMs,
            ShaderEffectStep shaderEffect => shaderEffect.DurationMs,
            ScreenTintStep screenTint => screenTint.FadeInMs + screenTint.HoldMs + screenTint.FadeOutMs,
            FlashStep flash => flash.DurationMs,
            CalculationSwitchStep calculationSwitch => Math.Max(
                calculationSwitch.Branches.Select(branch => StepDurationMilliseconds(branch.Step)).DefaultIfEmpty(0).Max(),
                calculationSwitch.Default is null ? 0 : StepDurationMilliseconds(calculationSwitch.Default)),
            _ => 0,
        };
    }

    private static AnimationDefinition? FindTechniqueAnimation(LoadedPackSession session, string? techniqueId)
    {
        if (FindAnimation(session, techniqueId) is { } exactAnimation)
        {
            return exactAnimation;
        }

        if (string.IsNullOrWhiteSpace(techniqueId)
            || !session.Pack.Ruleset.TryGetTechnique(techniqueId, out var technique))
        {
            return null;
        }

        return FindAnimation(session, technique.StrikesOpponent
            ? ImpactFallbackAnimationId
            : FocusFallbackAnimationId);
    }

    private static AnimationDefinition? FindAnimation(LoadedPackSession session, string? animationId)
    {
        if (string.IsNullOrWhiteSpace(animationId))
        {
            return null;
        }

        return session.Pack.Presentation.Animations.FirstOrDefault(x =>
            string.Equals(x.Id, animationId, StringComparison.OrdinalIgnoreCase));
    }

    private static BattleVisualCue CreateVisualCue(
        AnimationDefinition animation,
        BattleScreenState state,
        string? subjectId,
        string? targetId,
        IReadOnlyDictionary<string, PackAssetReference> assets,
        IReadOnlyList<CalculationTrace> calculations)
    {
        return CreateVisualCue(animation.Root, state, subjectId, targetId, animation.Id, assets, calculations);
    }

    private static BattleVisualCue CreateVisualCue(
        AnimationStep root,
        BattleScreenState state,
        string? subjectId,
        string? targetId,
        string? sourceId,
        IReadOnlyDictionary<string, PackAssetReference> assets,
        IReadOnlyList<CalculationTrace> calculations)
    {
        return new BattleVisualCue(
            root,
            subjectId,
            targetId,
            sourceId,
            assets,
            calculations,
            TryGetArchetypeId(state, subjectId),
            TryGetArchetypeId(state, targetId));
    }

    private static string? TryGetArchetypeId(BattleScreenState state, string? combatantId)
    {
        return string.IsNullOrWhiteSpace(combatantId)
            ? null
            : state.PlayerSide.Team.Concat(state.EnemySide.Team)
                .FirstOrDefault(x => string.Equals(x.BattleId, combatantId, StringComparison.OrdinalIgnoreCase))
                ?.ArchetypeId;
    }

    private static bool IsSideDefeated(BattleScreenState state, string combatantId)
    {
        var side = state.PlayerSide.Team.Any(x => string.Equals(x.BattleId, combatantId, StringComparison.OrdinalIgnoreCase))
            ? state.PlayerSide
            : state.EnemySide;

        return side.Team.All(x => x.IsDefeated);
    }

    private static BattlePresentationFrame BuildHealthFrame(
        LoadedPackSession session,
        BattleScreenState state,
        BattleTimelineStep step,
        IReadOnlyList<CalculationTrace> calculations,
        bool isHealing)
    {
        if (string.IsNullOrWhiteSpace(step.SubjectId) || step.Value is not > 0)
        {
            return new BattlePresentationFrame(state, ReadDelay(step, BattlePresentationTimings.EventDelayMilliseconds));
        }

        var combatant = state.GetCombatant(step.SubjectId);
        var fromHealth = combatant.CurrentHealth;
        var toHealth = isHealing
            ? Math.Min(combatant.MaxHealth, fromHealth + step.Value.Value)
            : Math.Max(0, fromHealth - step.Value.Value);
        var animationDuration = BattlePresentationTimings.CalculateHealthAnimationDurationMilliseconds(
            fromHealth,
            toHealth,
            combatant.MaxHealth);
        var frameState = state.WithCombatantHealth(step.SubjectId, toHealth, combatant.DisplayedHealthPercent);

        return new BattlePresentationFrame(
            frameState,
            Math.Max(
                BattlePresentationTimings.PostAnimationDelayMilliseconds,
                ReadDelay(step, BattlePresentationTimings.PostAnimationDelayMilliseconds) - animationDuration),
            HealthAnimation: new BattleHealthAnimation(step.SubjectId, animationDuration),
            AudioCue: isHealing ? null : CreateDamageAudioCue(session, state, step, calculations));
    }

    private static BattleVisualCue? CreateDamageAudioCue(
        LoadedPackSession session,
        BattleScreenState state,
        BattleTimelineStep step,
        IReadOnlyList<CalculationTrace> calculations)
    {
        if (string.IsNullOrWhiteSpace(step.SubjectId))
        {
            return null;
        }

        var calculation = FindDamageCalculation(calculations, step);
        if (calculation is null)
        {
            return null;
        }

        var soundId = ResolveDamageHitSoundId(calculation);
        if (!session.Assets.ContainsKey(soundId))
        {
            soundId = HitNormalSoundId;
        }

        return session.Assets.ContainsKey(soundId)
            ? CreateVisualCue(
                new PlaySoundStep(soundId),
                state,
                calculation?.SubjectId,
                step.SubjectId,
                step.SourceId,
                session.Assets,
                calculations)
            : null;
    }

    private static CalculationTrace? FindDamageCalculation(
        IReadOnlyList<CalculationTrace> calculations,
        BattleTimelineStep step)
    {
        return calculations.FirstOrDefault(calculation =>
            calculation.Kind == CalculationKind.Damage
            && MatchesOptionalId(calculation.TargetId, step.SubjectId)
            && MatchesOptionalId(calculation.SourceId, step.SourceId));
    }

    private static CalculationTrace? FindDamageCalculation(
        IReadOnlyList<CalculationTrace> calculations,
        BattleEvent battleEvent)
    {
        return calculations.FirstOrDefault(calculation =>
            calculation.Kind == CalculationKind.Damage
            && MatchesOptionalId(calculation.TargetId, battleEvent.SubjectId)
            && MatchesOptionalId(calculation.SourceId, battleEvent.SourceId));
    }

    private static string ResolveDamageHitSoundId(CalculationTrace? calculation)
    {
        var modifier = calculation?.Modifiers.FirstOrDefault(modifier =>
            string.Equals(modifier.Label, AffinityMultiplierLabel, StringComparison.OrdinalIgnoreCase));
        var multiplier = modifier?.Operand ?? modifier?.ResultValue;

        return multiplier switch
        {
            < 1m => HitMutedSoundId,
            > 1m => HitSurgedSoundId,
            _ => HitNormalSoundId,
        };
    }

    private static bool MatchesOptionalId(string? value, string? expected)
    {
        return string.IsNullOrWhiteSpace(expected)
               || string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);
    }

    private static BattleTimelineStep BuildDamageStep(TurnResult result, BattleEvent battleEvent, BattleNarrationLine? narration)
    {
        var damageTrace = FindDamageCalculation(result.Calculations, battleEvent);

        return new BattleTimelineStep(
            BattleTimelineStepKind.Damage,
            narration?.Text ?? BattleEventKind.DamageApplied.ToString(),
            battleEvent.SubjectId,
            battleEvent.TargetId,
            battleEvent.SourceId,
            battleEvent.Value,
            damageTrace is null ? null : (int)Math.Round(damageTrace.BaseValue),
            damageTrace is null ? battleEvent.Value : (int)Math.Round(damageTrace.FinalValue),
            battleEvent.DetailId,
            battleEvent.Kind,
            narration,
            narration is null ? BattleTimelineStepVisibility.Silent : BattleTimelineStepVisibility.Narrated);
    }

    private static int ReadDelay(BattleTimelineStep step, int fallbackMilliseconds)
    {
        return step.IsNarrated
            ? Math.Max(fallbackMilliseconds, step.Narration?.ReadDelayMilliseconds ?? fallbackMilliseconds)
            : fallbackMilliseconds;
    }

    private static string NameOfCombatant(BattleState state, string? battleId)
    {
        if (string.IsNullOrWhiteSpace(battleId))
        {
            return "Someone";
        }

        return state.Combatants.FirstOrDefault(x => string.Equals(x.Id, battleId, StringComparison.OrdinalIgnoreCase))?.DisplayName
               ?? battleId;
    }

    private static string NameOfTechnique(LoadedPackSession session, string? techniqueId)
    {
        if (string.IsNullOrWhiteSpace(techniqueId))
        {
            return "an action";
        }

        return session.Techniques.FirstOrDefault(x => string.Equals(x.Id, techniqueId, StringComparison.OrdinalIgnoreCase))?.DisplayName
               ?? techniqueId;
    }

    private sealed record FrameSyncTiming(int DelayMilliseconds, bool ContinueVisualCueAfterDelay);

    private sealed record SyncMatch(int StepIndex, int OffsetMilliseconds);
}
