using System.Globalization;
using SuppaBattle.Core;
using SuppaBattle.Presentation;

namespace Spritefury.Arena.Game.Battle;

public sealed class BattleSession
{
    private readonly LoadedPackSession session;
    private readonly IBattleOpponentStrategy opponentStrategy;
    private readonly BattleSceneAssetReference? battleBackground;
    private readonly IReadOnlyList<IBattleTurnStateEffect> postTurnEffects;
    private readonly IReadOnlyList<string> postTurnEffectIdentities;
    private NormalBattleSetup setup;
    private IReadOnlyList<string> log = [];
    private IReadOnlyList<BattleNarrationLine> narration = [];
    private BattleNarrationLine? currentNarration;
    private BattleAiMemory aiMemory = BattleAiMemory.Empty;
    private bool isChoosingPlayerReplacement;
    private readonly HashSet<string> contributingCombatantIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly NormalBattleMatchConfiguration configuration;
    private readonly List<NormalBattleMatchReplayStep> replaySteps = [];

    private BattleSession(
        LoadedPackSession session,
        BattleTeamSetup playerTeam,
        BattleTeamSetup rivalTeam,
        IBattleOpponentStrategy? opponentStrategy,
        int seed,
        BattleSceneAssetReference? battleBackground,
        BattleTeamCarryover? playerCarryover,
        IReadOnlyList<IBattleTurnStateEffect>? postTurnEffects)
    {
        this.session = session;
        this.opponentStrategy = opponentStrategy ?? TacticalBattleOpponentStrategy.FairTense;
        this.battleBackground = battleBackground ?? ToSceneAsset(session.BattleBackground);
        this.postTurnEffects = (postTurnEffects ?? []).ToArray();
        postTurnEffectIdentities = this.postTurnEffects
            .Select(effect => BattleTurnStateEffectCatalog.RequireIdentity(effect, nameof(postTurnEffects)))
            .ToArray();
        configuration = new NormalBattleMatchConfiguration(playerTeam, rivalTeam, seed, playerCarryover);
        setup = NormalBattleService.CreateInitialSetup(session, configuration);
        ScreenState = CreateScreenState(setup.State, [], isPlaybackLocked: false);
        OpeningPlayback = PlayOpening();
    }

    public BattleScreenState ScreenState { get; private set; }

    /// <summary>
    /// The entry effects of the combatants that start the battle, already applied to <see cref="ScreenState"/>, or null when
    /// they have none.
    /// </summary>
    public BattleTurnPlayback? OpeningPlayback { get; }

    /// <summary>
    /// Captures the match played so far (the configuration it started from, then every round and every replacement of a
    /// defeated active, player and rival, in the order they were applied) for
    /// <see cref="NormalBattleService.RunMatchReplay"/>. Each step records the identities of the post-turn effects that ran
    /// after it, so the replay resolves them itself.
    /// </summary>
    public NormalBattleMatchReplay CaptureReplay()
    {
        return new NormalBattleMatchReplay(configuration, replaySteps.ToArray());
    }

    public TowerBattleSummary CreateTowerBattleSummary(TowerBattleOutcome outcome)
    {
        var participants = ScreenState.PlayerSide.Team.Select(x => ToTowerParticipantSummary(x, TowerBattleSide.Player))
            .Concat(ScreenState.EnemySide.Team.Select(x => ToTowerParticipantSummary(x, TowerBattleSide.Rival)))
            .ToArray();
        var completedTurns = Math.Max(0, ScreenState.TurnNumber - 1);
        return new TowerBattleSummary(outcome, completedTurns, participants);
    }

    public static BattleSession Start(
        LoadedPackSession session,
        string playerArchetypeId,
        string enemyArchetypeId,
        IBattleOpponentStrategy? opponentStrategy = null,
        int seed = 0,
        BattleSceneAssetReference? battleBackground = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(playerArchetypeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(enemyArchetypeId);

        return Start(
            session,
            new BattleTeamSetup("player", [playerArchetypeId], playerArchetypeId),
            new BattleTeamSetup("rival", [enemyArchetypeId], enemyArchetypeId),
            opponentStrategy,
            seed,
            battleBackground);
    }

    public static BattleSession Start(
        LoadedPackSession session,
        BattleTeamSetup playerTeam,
        BattleTeamSetup rivalTeam,
        IBattleOpponentStrategy? opponentStrategy = null,
        int seed = 0,
        BattleSceneAssetReference? battleBackground = null,
        BattleTeamCarryover? playerCarryover = null,
        IReadOnlyList<IBattleTurnStateEffect>? postTurnEffects = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(playerTeam);
        ArgumentNullException.ThrowIfNull(rivalTeam);

        return new BattleSession(session, playerTeam, rivalTeam, opponentStrategy, seed, battleBackground, playerCarryover, postTurnEffects);
    }

    public BattleTeamCarryover CapturePlayerTeamCarryover(string tokenCarryoverTag)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenCarryoverTag);
        var ruleset = session.Pack.Ruleset;
        var healthStat = ruleset.StatSchema.Health;
        var activeArchetypeId = setup.State.GetActiveCombatant(setup.Player.SideId).ArchetypeId;
        return new BattleTeamCarryover(
            setup.Player.CombatantIds
                .Select(id => ToCarryover(setup.State.GetCombatant(id), ruleset, healthStat, tokenCarryoverTag))
                .ToArray(),
            activeArchetypeId);
    }

    public BattleTurnPlayback ChooseAction(string techniqueId, CancellationToken cancellationToken = default)
    {
        return ChooseCommand(BattleCommand.UseTechnique(techniqueId), cancellationToken);
    }

    public BattleTurnPlayback ChooseCommand(BattleCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();

        if (ScreenState.IsPlaybackLocked)
        {
            throw new InvalidOperationException("Battle playback is already running.");
        }

        if (ScreenState.Outcome.Kind != BattleOutcomeKind.InProgress)
        {
            throw new InvalidOperationException("The battle has already finished.");
        }

        if (isChoosingPlayerReplacement && command.Kind != BattleCommandKind.Replacement)
        {
            throw new InvalidOperationException("A replacement combatant must be chosen before taking another action.");
        }

        if (!isChoosingPlayerReplacement && command.Kind == BattleCommandKind.Replacement)
        {
            throw new InvalidOperationException("Replacement is only available after the active combatant is defeated.");
        }

        var playbackInitialState = CreateScreenState(setup.State, [], isPlaybackLocked: true);
        ScreenState = playbackInitialState;

        return ResolveCommand(command, playbackInitialState, cancellationToken);
    }

    private BattleTurnPlayback ResolveCommand(
        BattleCommand command,
        BattleScreenState playbackInitialState,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var messages = new List<BattleEvent>();
        var calculations = new List<CalculationTrace>();
        var steps = new List<BattleTimelineStep>();

        if (command.Kind == BattleCommandKind.Replacement)
        {
            ApplyReplacement(NormalBattleService.ReplaceDefeatedActiveDetailed(
                session,
                setup,
                setup.Player.SideId,
                command.IncomingCombatantId ?? throw new InvalidOperationException("Replacement command is missing an incoming combatant.")));
        }
        else
        {
            var round = NormalBattleService.ExecuteRoundDetailed(session, setup, command, opponentStrategy, aiMemory);
            aiMemory = aiMemory.RecordPlayerCommand(round.PlayerCommand ?? command, session.Pack.Ruleset);
            if (round.RivalCommand is { } rivalCommand)
            {
                aiMemory = aiMemory.RecordRivalCommand(rivalCommand, session.Pack.Ruleset);
            }

            replaySteps.Add(new NormalBattleMatchReplayStep(NormalBattleService.CaptureReplay(session, round)));
            ApplyResult(round.Result);
        }

        ApplyAutomaticRivalReplacements();
        if (command.Kind != BattleCommandKind.Replacement)
        {
            ApplyPostTurnEffects();
        }

        aiMemory = aiMemory.RecordState(setup.State);

        var outcome = DetermineOutcome(setup.State);
        isChoosingPlayerReplacement = outcome.Kind == BattleOutcomeKind.InProgress
                                     && setup.State.GetActiveCombatant(setup.Player.SideId).IsDefeated
                                     && TryGetFirstLivingReserve(setup.Player, setup.State, out _);

        return CreatePlayback(playbackInitialState, steps, new TurnResult(setup.State, messages, calculations));

        void ApplyResult(TurnResult result)
        {
            setup = setup with { State = result.State };
            messages.AddRange(result.Messages);
            foreach (var message in result.Messages)
            {
                if (message.Kind is BattleEventKind.TechniqueUsed or BattleEventKind.ResourceFallbackUsed
                    && !string.IsNullOrWhiteSpace(message.SubjectId))
                {
                    contributingCombatantIds.Add(message.SubjectId);
                }
            }

            calculations.AddRange(result.Calculations);
            steps.AddRange(BattlePresentationBuilder.Build(session, result));
        }

        void ApplyReplacement(NormalBattleReplacementResult replacement)
        {
            replaySteps.Add(new NormalBattleMatchReplayStep(NormalBattleService.CaptureReplay(session, replacement)));
            ApplyResult(replacement.Result);
        }

        void ApplyAutomaticRivalReplacements()
        {
            while (DetermineOutcome(setup.State).Kind == BattleOutcomeKind.InProgress
                   && setup.State.GetActiveCombatant(setup.Rival.SideId).IsDefeated
                   && TryGetFirstLivingReserve(setup.Rival, setup.State, out var incomingCombatantId))
            {
                var replacementContext = new BattleDecisionContext(
                    session,
                    setup,
                    setup.Rival,
                    setup.Player,
                    setup.State.RoundNumber,
                    aiMemory);
                var selectedReplacement = opponentStrategy.ChooseReplacement(replacementContext);
                if (IsLivingReserve(setup.Rival, setup.State, selectedReplacement))
                {
                    incomingCombatantId = selectedReplacement;
                }

                ApplyReplacement(NormalBattleService.ReplaceDefeatedActiveDetailed(session, setup, setup.Rival.SideId, incomingCombatantId));
                aiMemory = aiMemory.RecordRivalCommand(BattleCommand.SwitchTo(incomingCombatantId), session.Pack.Ruleset)
                    .RecordState(setup.State);
            }
        }

        void ApplyPostTurnEffects()
        {
            if (postTurnEffects.Count == 0 || DetermineOutcome(setup.State).Kind != BattleOutcomeKind.InProgress)
            {
                return;
            }

            foreach (var effect in postTurnEffects)
            {
                effect.Apply(session, setup);
            }

            replaySteps[^1] = replaySteps[^1] with { PostTurnEffectIdentities = postTurnEffectIdentities };
        }
    }

    private BattleTurnPlayback? PlayOpening()
    {
        var initialState = CreateScreenState(setup.State, [], isPlaybackLocked: true);
        var opening = NormalBattleService.PlayOpening(session, setup);
        setup = setup with { State = opening.State };
        var steps = BattlePresentationBuilder.Build(session, opening);
        return steps.Count == 0 ? null : CreatePlayback(initialState, steps, opening);
    }

    private BattleTurnPlayback CreatePlayback(BattleScreenState initialState, IReadOnlyList<BattleTimelineStep> steps, TurnResult result)
    {
        var narratedSteps = steps.Where(x => x.IsNarrated).ToArray();
        var turnNarration = narratedSteps.Select(x => x.Narration).OfType<BattleNarrationLine>().ToArray();
        log = narratedSteps.Select(x => x.Narration?.Text ?? x.Text).Concat(log).Take(40).ToArray();
        narration = turnNarration.Concat(narration).Take(40).ToArray();
        currentNarration = turnNarration.LastOrDefault() ?? currentNarration;
        var finalState = CreateScreenState(setup.State, steps, isPlaybackLocked: true);
        var frames = BattlePresentationBuilder.BuildPlaybackFrames(session, initialState, steps, result.Calculations, finalState);
        ScreenState = CreateScreenState(setup.State, steps, isPlaybackLocked: false);
        return new BattleTurnPlayback(ScreenState, steps, frames, result);
    }

    private BattleScreenState CreateScreenState(BattleState state, IReadOnlyList<BattleTimelineStep> timeline, bool isPlaybackLocked)
    {
        var healthStat = session.Pack.Ruleset.StatSchema.Health;
        var playerSide = ToSideScreenState(setup.Player, state, healthStat);
        var enemySide = ToSideScreenState(setup.Rival, state, healthStat);
        var outcome = DetermineOutcome(state);

        return new BattleScreenState(
            playerSide,
            enemySide,
            BuildActions(playerSide, outcome, isPlaybackLocked, isChoosingPlayerReplacement),
            timeline,
            log,
            narration,
            timeline.Where(x => x.IsNarrated).Select(x => x.Narration).OfType<BattleNarrationLine>().LastOrDefault() ?? currentNarration,
            state.FieldTokens.Where(IsVisibleToken).Select(ToScreenToken).ToArray(),
            outcome,
            isPlaybackLocked,
            state.RoundNumber,
            isChoosingPlayerReplacement,
            battleBackground);
    }

    private static BattleCombatantCarryover ToCarryover(
        CombatantState combatant,
        RulesetDefinition ruleset,
        string healthStat,
        string tokenCarryoverTag)
    {
        return new BattleCombatantCarryover(
            combatant.ArchetypeId,
            combatant.CurrentHealth,
            combatant.MaxHealth(healthStat),
            combatant.TechniqueResources,
            combatant.Tokens
                .Where(token => ruleset.FindToken(token.Id)?.Tags.Contains(tokenCarryoverTag, StringComparer.OrdinalIgnoreCase) == true)
                .Select(ToCarryoverToken)
                .ToArray(),
            combatant.StatStages);
    }

    private static BattleCarryoverToken ToCarryoverToken(StateToken token)
    {
        return new BattleCarryoverToken(token.Id, token.Stacks, token.Duration, token.SourceOwnerId);
    }

    private IReadOnlyList<BattleActionScreenState> BuildActions(
        BattleSideScreenState playerSide,
        BattleOutcome outcome,
        bool isPlaybackLocked,
        bool choosingReplacement)
    {
        if (outcome.Kind != BattleOutcomeKind.InProgress)
        {
            return [];
        }

        var isEnabled = !isPlaybackLocked;

        if (choosingReplacement)
        {
            return playerSide.Reserves
                .Where(x => !x.IsDefeated)
                .Select(x => new BattleActionScreenState(
                    BattleActionKind.Replacement,
                    $"replacement:{x.BattleId}",
                    $"{Localized("Send out", session.Locale)} {x.DisplayName}",
                    x.HealthText,
                    isEnabled,
                    IncomingCombatantId: x.BattleId))
                .ToArray();
        }

        if (playerSide.Active.IsDefeated)
        {
            return [];
        }

        var player = setup.State.GetCombatant(playerSide.Active.BattleId);
        var actions = BattleCommandPlanner.GetLegalTurnCommands(setup.State, setup.Player, session.Pack.Ruleset)
            .Select(command => ToAction(command, playerSide, player, isEnabled))
            .ToList();
        if (string.IsNullOrWhiteSpace(player.PendingTechniqueId))
        {
            AddLockedTechniques(actions, player);
        }

        return actions;
    }

    private void AddLockedTechniques(List<BattleActionScreenState> actions, CombatantState player)
    {
        var lockedIds = BattleCommandPlanner.GetLockedTechniqueIds(setup.State, player, session.Pack.Ruleset);
        if (lockedIds.Count == 0)
        {
            return;
        }

        var offered = actions.ToDictionary(x => x.CommandId, StringComparer.OrdinalIgnoreCase);
        var techniques = player.TechniqueIds
            .Select(id => offered.TryGetValue($"technique:{id}", out var action)
                ? action
                : lockedIds.Contains(id)
                    ? ToTechniqueAction(player, id, isEnabled: false) with { BlockedReason = LockReason(player) }
                    : null)
            .OfType<BattleActionScreenState>()
            .ToArray();
        actions.RemoveAll(x => x.Kind == BattleActionKind.Technique);
        actions.InsertRange(0, techniques);
    }

    private string LockReason(CombatantState combatant)
    {
        var names = combatant.TechniqueLocks.Values
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(id => session.Pack.Ruleset.TryGetTechnique(id, out var technique) ? technique.GetDisplayName(session.Locale) : id);
        return $"{Localized("Can only use", session.Locale)} {string.Join(", ", names)}";
    }

    private BattleActionScreenState ToAction(
        BattleCommand command,
        BattleSideScreenState playerSide,
        CombatantState active,
        bool isEnabled)
    {
        return command.Kind switch
        {
            BattleCommandKind.UseTechnique => ToTechniqueAction(
                active,
                command.TechniqueId ?? throw new InvalidOperationException("Technique action is missing a technique id."),
                isEnabled),
            BattleCommandKind.Switch => ToSwitchAction(
                playerSide,
                command.IncomingCombatantId ?? throw new InvalidOperationException("Switch action is missing an incoming combatant."),
                isEnabled),
            _ => throw new InvalidOperationException($"Unsupported battle action '{command.Kind}'."),
        };
    }

    private BattleActionScreenState ToSwitchAction(BattleSideScreenState playerSide, string incomingCombatantId, bool isEnabled)
    {
        var reserve = playerSide.Reserves.Single(x => string.Equals(x.BattleId, incomingCombatantId, StringComparison.OrdinalIgnoreCase));
        return new BattleActionScreenState(
            BattleActionKind.Switch,
            $"switch:{reserve.BattleId}",
            reserve.DisplayName,
            reserve.HealthText,
            isEnabled,
            IncomingCombatantId: reserve.BattleId);
    }

    private BattleActionScreenState ToTechniqueAction(CombatantState combatant, string techniqueId, bool isEnabled)
    {
        var technique = session.Techniques.FirstOrDefault(x => string.Equals(x.Id, techniqueId, StringComparison.OrdinalIgnoreCase));
        var hasDefinition = session.Pack.Ruleset.TryGetTechnique(techniqueId, out var definition);
        var resource = hasDefinition
            ? ToActionResourceState(combatant, definition)
            : null;
        return new BattleActionScreenState(
            techniqueId,
            technique?.DisplayName ?? techniqueId,
            technique?.Summary ?? "No summary",
            isEnabled,
            ToActionVisualStyle(technique),
            resource,
            hasDefinition ? ToMoveDetails(definition, technique, resource) : null);
    }

    private BattleActionResourceState? ToActionResourceState(CombatantState combatant, TechniqueDefinition technique)
    {
        if (technique.BaseResource is null || technique.ResourceCost <= 0)
        {
            return null;
        }

        var maximum = Math.Max(0, technique.BaseResource.Value);
        var current = combatant.GetTechniqueResource(technique.Id) ?? maximum;
        var label = session.Pack.Presentation.TechniqueResourceStyle?.GetShortName(session.Locale) ?? Localized("Uses", session.Locale);

        return new BattleActionResourceState(
            label,
            Math.Clamp(current, 0, maximum),
            maximum,
            technique.ResourceCost);
    }

    private BattleMoveDetailScreenState ToMoveDetails(
        TechniqueDefinition definition,
        TechniqueOption? option,
        BattleActionResourceState? resource)
    {
        var displayName = option?.DisplayName ?? definition.GetDisplayName(session.Locale);
        var summary = option?.Summary ?? FormatTechniqueSummary(definition);
        var lines = new List<BattleMoveDetailLineScreenState>
        {
            new(Localized("Power", session.Locale), definition.Power.ToString(CultureInfo.InvariantCulture)),
            new(
                Localized("Accuracy", session.Locale),
                definition.BypassAccuracyCheck
                    ? Localized("Never misses", session.Locale)
                    : definition.Accuracy.ToString(CultureInfo.InvariantCulture)),
            new(Localized("Category", session.Locale), LocalizeCategory(definition.CategoryId, session.Locale)),
            new(Localized("Affinity", session.Locale), FormatTechniqueAffinity(definition)),
        };

        if (resource is not null)
        {
            lines.Add(new BattleMoveDetailLineScreenState(resource.Label, $"{resource.RemainingUses}/{resource.MaximumUses}"));
        }

        if (definition.Priority != 0)
        {
            lines.Add(new BattleMoveDetailLineScreenState(Localized("Priority", session.Locale), FormatSigned(definition.Priority)));
        }

        if (definition.Targeting != TargetPolicy.Opponent)
        {
            lines.Add(new BattleMoveDetailLineScreenState(Localized("Target", session.Locale), LocalizeTarget(definition.Targeting, session.Locale)));
        }

        var effects = definition.Effects
            .Select(effect => FormatEffectLine(effect, session.Locale))
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!)
            .ToArray();

        return new BattleMoveDetailScreenState(
            definition.Id,
            displayName,
            definition.GetDescription(session.Locale),
            summary,
            lines,
            effects);
    }

    private string FormatTechniqueSummary(TechniqueDefinition technique)
    {
        var parts = new[]
            {
                $"{Localized("Power", session.Locale)} {technique.Power}",
                $"{Localized("Accuracy", session.Locale)} {technique.Accuracy}",
                LocalizeCategory(technique.CategoryId, session.Locale),
                string.IsNullOrWhiteSpace(technique.AffinityId)
                    ? null
                    : session.Pack.Ruleset.FindAffinity(technique.AffinityId)?.GetDisplayName(session.Locale) ?? technique.AffinityId,
            }
            .Where(x => !string.IsNullOrWhiteSpace(x));

        return string.Join(" | ", parts);
    }

    private string FormatTechniqueAffinity(TechniqueDefinition technique)
    {
        return string.IsNullOrWhiteSpace(technique.AffinityId)
            ? Localized("None", session.Locale)
            : session.Pack.Ruleset.FindAffinity(technique.AffinityId)?.GetDisplayName(session.Locale) ?? technique.AffinityId;
    }

    private string? FormatEffectLine(EffectAtom effect, string locale)
    {
        if (!CanPresentFormula(effect.Amount)
            || !CanPresentChance(effect.ChancePercent))
        {
            return null;
        }

        var chancePrefix = FormatChancePrefix(effect.ChancePercent, locale);
        var target = LocalizeActor(effect.Target, locale);

        return effect.Kind switch
        {
            AtomKind.ApplyToken when TryGetVisibleTokenName(effect.TokenId, locale, out var tokenName) =>
                $"{chancePrefix}{Localized("Applies", locale)} {tokenName} {FormatPrepositionActor("to", target, locale)}{FormatDuration(effect.Duration, locale)}.",
            AtomKind.ClearToken when TryGetVisibleTokenName(effect.TokenId, locale, out var tokenName) =>
                $"{chancePrefix}{Localized("Clears", locale)} {tokenName} {FormatPrepositionActor("from", target, locale)}.",
            AtomKind.ModifyStatStage when !string.IsNullOrWhiteSpace(effect.StatId) && effect.Amount is not null =>
                $"{chancePrefix}{Localized("Modifies", locale)} {BattleStatStageText.DetailName(effect.StatId, locale)} {FormatFormula(effect.Amount, locale)} {Localized("on", locale)} {target}.",
            AtomKind.Heal when effect.Amount is not null =>
                $"{chancePrefix}{FormatHealsTarget(target, locale)} ({FormatFormula(effect.Amount, locale)}).",
            AtomKind.DealDamage when effect.Amount is not null =>
                $"{chancePrefix}{FormatExtraDamageTarget(target, locale)} ({FormatFormula(effect.Amount, locale)}).",
            AtomKind.ModifyPriority when effect.Amount is not null =>
                $"{chancePrefix}{Localized("Modifies priority", locale)} {FormatFormula(effect.Amount, locale)}.",
            AtomKind.ModifyAccuracy when effect.Amount is not null =>
                $"{chancePrefix}{Localized("Modifies accuracy", locale)} {FormatFormula(effect.Amount, locale)}.",
            AtomKind.SetHitCount when effect.Amount is not null =>
                $"{chancePrefix}{Localized("Hit count", locale)} {FormatFormula(effect.Amount, locale)}.",
            AtomKind.ModifyCriticalStage when effect.Amount is not null =>
                $"{chancePrefix}{FormatCriticalStage(effect.Amount, locale)}.",
            AtomKind.QueueContinuation when TryGetVisibleTechniqueName(effect.ContinuationTechniqueId, locale, out var techniqueName) =>
                $"{chancePrefix}{Localized("Continues with", locale)} {techniqueName}.",
            AtomKind.SwitchActive =>
                $"{chancePrefix}{Localized("Switches active combatant", locale)}.",
            AtomKind.ForceSwitch =>
                $"{chancePrefix}{FormatForceSwitchTarget(target, locale)}.",
            AtomKind.SelfFaint =>
                $"{chancePrefix}{Localized("User faints", locale)}.",
            _ => null,
        };
    }

    private static string FormatPrepositionActor(string englishPreposition, string actorText, string locale)
    {
        if (!locale.StartsWith("es", StringComparison.OrdinalIgnoreCase))
        {
            return $"{englishPreposition} {actorText}";
        }

        var spanishPreposition = Localized(englishPreposition, locale);
        return ContractSpanishPreposition(spanishPreposition, actorText);
    }

    private static string FormatHealsTarget(string actorText, string locale)
    {
        return locale.StartsWith("es", StringComparison.OrdinalIgnoreCase)
            ? $"Cura {ContractSpanishPreposition("a", actorText)}"
            : $"Heals {actorText}";
    }

    private static string FormatExtraDamageTarget(string actorText, string locale)
    {
        return locale.StartsWith("es", StringComparison.OrdinalIgnoreCase)
            ? $"Inflige daño adicional {ContractSpanishPreposition("a", actorText)}"
            : $"Deals extra damage to {actorText}";
    }

    private static string FormatForceSwitchTarget(string actorText, string locale)
    {
        return locale.StartsWith("es", StringComparison.OrdinalIgnoreCase)
            ? $"Cambia forzosamente {ContractSpanishPreposition("a", actorText)}"
            : $"Forcibly switches {actorText}";
    }

    private static string ContractSpanishPreposition(string preposition, string target)
    {
        if (target.StartsWith("el ", StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(preposition, "a", StringComparison.OrdinalIgnoreCase))
            {
                return $"al {target[3..]}";
            }

            if (string.Equals(preposition, "de", StringComparison.OrdinalIgnoreCase))
            {
                return $"del {target[3..]}";
            }
        }

        return $"{preposition} {target}";
    }

    private bool CanPresentFormula(FormulaExpression? formula)
    {
        if (formula is null)
        {
            return true;
        }

        return formula.Kind switch
        {
            FormulaKind.Constant or FormulaKind.MaxHealth or FormulaKind.DamageDealt => true,
            FormulaKind.TokenStacks => IsVisibleTokenId(formula.TokenId),
            FormulaKind.Divide or FormulaKind.Pow or FormulaKind.Max => CanPresentFormula(formula.Left) && CanPresentFormula(formula.Right),
            _ => false,
        };
    }

    private static bool CanPresentChance(FormulaExpression? chancePercent)
    {
        return chancePercent is null || chancePercent.Kind == FormulaKind.Constant;
    }

    private string FormatChancePrefix(FormulaExpression? chancePercent, string locale)
    {
        return chancePercent is null
            ? string.Empty
            : $"{FormatFormula(chancePercent, locale)}%: ";
    }

    private string FormatCriticalStage(FormulaExpression amount, string locale)
    {
        if (amount.Kind == FormulaKind.Constant)
        {
            var signed = FormatSignedDecimal(amount.Value);
            var key = amount.Value > 0
                ? "Raises critical chance"
                : amount.Value < 0
                    ? "Lowers critical chance"
                    : "Modifies critical chance";

            return $"{Localized(key, locale)} ({signed})";
        }

        return $"{Localized("Modifies critical chance", locale)} {FormatFormula(amount, locale)}";
    }

    private static BattleActionVisualStyle? ToActionVisualStyle(TechniqueOption? technique)
    {
        if (string.IsNullOrWhiteSpace(technique?.AccentColor))
        {
            return null;
        }

        return new BattleActionVisualStyle(
            technique.AccentColor,
            technique.ForegroundColor);
    }

    private BattleSideScreenState ToSideScreenState(NormalBattleSideSetup side, BattleState state, string healthStat)
    {
        var showHealthText = string.Equals(side.SideId, setup.Player.SideId, StringComparison.OrdinalIgnoreCase);
        var team = side.CombatantIds
            .Select(id => ToCombatantScreenState(state.GetCombatant(id), healthStat, showHealthText))
            .ToArray();
        var active = ToCombatantScreenState(state.GetActiveCombatant(side.SideId), healthStat, showHealthText);
        return new BattleSideScreenState(
            side.SideId,
            active,
            team,
            state.GetSide(side.SideId).Tokens.Where(IsVisibleToken).Select(ToScreenToken).ToArray());
    }

    private BattleCombatantScreenState ToCombatantScreenState(CombatantState combatant, string healthStat, bool showHealthText)
    {
        var option = session.Combatants.FirstOrDefault(x => string.Equals(x.Id, combatant.ArchetypeId, StringComparison.OrdinalIgnoreCase));
        var affinities = ToScreenAffinities(combatant.AffinityIds);
        return new BattleCombatantScreenState(
            combatant.Id,
            combatant.ArchetypeId,
            option?.DisplayName ?? combatant.DisplayName,
            FormatAffinitySummary(affinities),
            affinities,
            combatant.CurrentHealth,
            combatant.MaxHealth(healthStat),
            ToAsset(option, "Front"),
            ToAsset(option, "Back"),
            ToAsset(option, "Portrait"),
            combatant.Tokens.Where(IsVisibleToken).Select(ToScreenToken).ToArray(),
            ToScreenStatStages(combatant.StatStages),
            IconAsset: ToAsset(option?.IconPreview),
            Level: ToScreenLevel(combatant),
            LevelLabel: Localized("Lv.", session.Locale),
            ShowHealthText: showHealthText);
    }

    private int? ToScreenLevel(CombatantState combatant)
    {
        foreach (var statId in LevelStatIds())
        {
            var level = combatant.GetStat(statId);
            if (level > 0)
            {
                return level;
            }
        }

        return null;
    }

    private IEnumerable<string> LevelStatIds()
    {
        var ruleset = session.Pack.Ruleset;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var statId in new[]
            {
                ruleset.StatDerivation?.LevelStatId,
                ruleset.DamageModel.LevelStatId,
                "level",
            })
        {
            if (!string.IsNullOrWhiteSpace(statId) && seen.Add(statId))
            {
                yield return statId;
            }
        }
    }

    private bool IsVisibleToken(StateToken token)
    {
        return BattlePresentationVisibilityPolicy.IsTokenVisible(session.Pack.Ruleset, token);
    }

    private BattleScreenToken ToScreenToken(StateToken token)
    {
        var displayName = session.Pack.Ruleset.FindToken(token.Id)?.GetDisplayName(session.Locale) ?? token.Id;
        return new BattleScreenToken(token.Id, displayName, token.Stacks, token.Duration - token.RoundsActive);
    }

    private BattleAffinityScreenState[] ToScreenAffinities(IReadOnlyList<string> affinityIds)
    {
        var ids = affinityIds
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .ToArray();

        return ids
            .Select((id, index) =>
            {
                var style = FindAffinityStyle(id);
                var displayName = session.Pack.Ruleset.FindAffinity(id)?.GetDisplayName(session.Locale) ?? id;
                var separator = index < ids.Length - 1 ? "/" : string.Empty;
                return new BattleAffinityScreenState(id, displayName, style?.AccentColor ?? string.Empty, style?.ForegroundColor ?? string.Empty, separator);
            })
            .ToArray();
    }

    private static string FormatAffinitySummary(IReadOnlyList<BattleAffinityScreenState> affinities)
    {
        return string.Join(" / ", affinities.Select(x => x.DisplayName));
    }

    private AffinityStyleDefinition? FindAffinityStyle(string affinityId)
    {
        return session.Pack.Presentation.AffinityStyles.FirstOrDefault(x =>
            string.Equals(x.AffinityId, affinityId, StringComparison.OrdinalIgnoreCase));
    }

    private BattleStatStageScreenState[] ToScreenStatStages(IReadOnlyDictionary<string, int> statStages)
    {
        return statStages
            .Where(x => x.Value != 0)
            .OrderBy(x => BattleStatStageText.Order(x.Key))
            .ThenBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .Select(x => new BattleStatStageScreenState(x.Key, BattleStatStageText.DisplayName(x.Key, session.Locale), x.Value))
            .ToArray();
    }

    private bool TryGetVisibleTokenName(string? tokenId, string locale, out string tokenName)
    {
        tokenName = string.Empty;
        if (!IsVisibleTokenId(tokenId))
        {
            return false;
        }

        tokenName = session.Pack.Ruleset.FindToken(tokenId!)?.GetDisplayName(locale) ?? tokenId!;
        return true;
    }

    private bool IsVisibleTokenId(string? tokenId)
    {
        return !string.IsNullOrWhiteSpace(tokenId)
               && !BattlePresentationVisibilityPolicy.IsTokenHidden(session.Pack.Ruleset, tokenId);
    }

    private bool TryGetVisibleTechniqueName(string? techniqueId, string locale, out string techniqueName)
    {
        techniqueName = string.Empty;
        if (string.IsNullOrWhiteSpace(techniqueId)
            || BattlePresentationVisibilityPolicy.IsTechniqueHidden(session.Pack.Ruleset, techniqueId)
            || !session.Pack.Ruleset.TryGetTechnique(techniqueId, out var technique))
        {
            return false;
        }

        techniqueName = technique.GetDisplayName(locale);
        return true;
    }

    private static string FormatDuration(int? duration, string locale)
    {
        return duration is null or <= 0
            ? string.Empty
            : $" ({duration.Value} {Localized(duration.Value == 1 ? "turn" : "turns", locale)})";
    }

    private string FormatFormula(FormulaExpression formula, string locale)
    {
        return formula.Kind switch
        {
            FormulaKind.Constant => FormatDecimal(formula.Value),
            FormulaKind.MaxHealth => Localized("maximum health", locale),
            FormulaKind.TokenStacks when TryGetVisibleTokenName(formula.TokenId, locale, out var tokenName) => $"{Localized("stacks of", locale)} {tokenName}",
            FormulaKind.DamageDealt => Localized("damage dealt", locale),
            FormulaKind.Divide when formula.Left is not null && formula.Right is not null =>
                $"{FormatFormula(formula.Left, locale)}/{FormatFormula(formula.Right, locale)}",
            FormulaKind.Pow when formula.Left is not null && formula.Right is not null =>
                $"{FormatFormula(formula.Left, locale)}^{FormatFormula(formula.Right, locale)}",
            FormulaKind.Max when formula.Left is not null && formula.Right is not null =>
                $"max({FormatFormula(formula.Left, locale)}, {FormatFormula(formula.Right, locale)})",
            _ => string.Empty,
        };
    }

    private static string FormatDecimal(decimal value)
    {
        return decimal.Truncate(value) == value
            ? value.ToString("0", CultureInfo.InvariantCulture)
            : value.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private static string FormatSigned(int value)
    {
        return value > 0
            ? $"+{value.ToString(CultureInfo.InvariantCulture)}"
            : value.ToString(CultureInfo.InvariantCulture);
    }

    private static string FormatSignedDecimal(decimal value)
    {
        return value > 0
            ? $"+{FormatDecimal(value)}"
            : FormatDecimal(value);
    }

    private static string LocalizeCategory(string categoryId, string locale)
    {
        if (!locale.StartsWith("es", StringComparison.OrdinalIgnoreCase))
        {
            return categoryId;
        }

        return categoryId.ToLowerInvariant() switch
        {
            "physical" => "Físico",
            "special" => "Especial",
            "status" or "utility" => "Estado",
            "default" => "Base",
            _ => categoryId,
        };
    }

    private static string LocalizeTarget(TargetPolicy target, string locale)
    {
        return target switch
        {
            TargetPolicy.Self => Localized("Self", locale),
            TargetPolicy.OpposingSide => Localized("Opposing side", locale),
            TargetPolicy.AnyCombatant => Localized("Any combatant", locale),
            _ => Localized("Opponent", locale),
        };
    }

    private static string LocalizeActor(ActorSelector actor, string locale)
    {
        return actor switch
        {
            ActorSelector.User => Localized("the user", locale),
            ActorSelector.Target => Localized("the target", locale),
            ActorSelector.Incoming => Localized("the incoming combatant", locale),
            ActorSelector.SourceOwner => Localized("the source owner", locale),
            ActorSelector.TokenSource => Localized("the token source", locale),
            ActorSelector.OpponentActive => Localized("the opposing active combatant", locale),
            ActorSelector.UserSide => Localized("the user side", locale),
            ActorSelector.TargetSide => Localized("the target side", locale),
            ActorSelector.Field => Localized("the field", locale),
            _ => actor.ToString(),
        };
    }

    private static string Localized(string text, string locale)
    {
        if (!locale.StartsWith("es", StringComparison.OrdinalIgnoreCase))
        {
            return text;
        }

        return text switch
        {
            "Accuracy" => "Precisión",
            "Affinity" => "Afinidad",
            "Any combatant" => "Cualquier combatiente",
            "Applies" => "Aplica",
            "Can only use" => "Solo puede usar",
            "Category" => "Categoría",
            "Clears" => "Elimina",
            "Continues with" => "Continúa con",
            "damage dealt" => "daño infligido",
            "Deals extra damage to" => "Inflige daño adicional a",
            "Forcibly switches" => "Cambia forzosamente",
            "from" => "de",
            "Heals" => "Cura a",
            "Hit count" => "Número de golpes",
            "maximum health" => "salud máxima",
            "Modifies" => "Modifica",
            "Modifies accuracy" => "Modifica la precisión",
            "Modifies critical chance" => "Modifica la probabilidad de crítico",
            "Modifies priority" => "Modifica la prioridad",
            "Never misses" => "No falla",
            "None" => "Ninguna",
            "on" => "en",
            "Opponent" => "Rival",
            "Opposing side" => "Bando rival",
            "Power" => "Potencia",
            "Priority" => "Prioridad",
            "Raises critical chance" => "Aumenta la probabilidad de crítico",
            "Self" => "Usuario",
            "Send out" => "Enviar a",
            "stacks of" => "acumulaciones de",
            "Switch to" => "Cambiar a",
            "Switches active combatant" => "Cambia el combatiente activo",
            "Target" => "Objetivo",
            "the field" => "el campo",
            "the incoming combatant" => "el combatiente entrante",
            "the opposing active combatant" => "el combatiente rival activo",
            "the source owner" => "el propietario del origen",
            "the target" => "el objetivo",
            "the target side" => "el bando objetivo",
            "the token source" => "el origen del estado",
            "the user" => "el usuario",
            "the user side" => "el bando del usuario",
            "to" => "a",
            "turn" => "turno",
            "turns" => "turnos",
            "Lowers critical chance" => "Reduce la probabilidad de crítico",
            "User faints" => "El usuario cae derrotado",
            "Uses" => "Usos",
            "Lv." => "Nv.",
            _ => text,
        };
    }

    private static CombatantAssetReference? ToAsset(CombatantOption? option, string label)
    {
        var asset = option?.AssetPreviews.FirstOrDefault(x => IsPreviewLabel(x.Label, label));
        return asset is null
            ? null
            : new CombatantAssetReference(asset.AssetId, asset.SourcePath, asset.Kind, asset.IsAnimated);
    }

    private static bool IsPreviewLabel(string actual, string expected)
    {
        return string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)
               || expected switch
               {
                   "Back" => string.Equals(actual, "Espalda", StringComparison.OrdinalIgnoreCase),
                   "Front" => string.Equals(actual, "Frente", StringComparison.OrdinalIgnoreCase),
                   "Icon" => string.Equals(actual, "Icono", StringComparison.OrdinalIgnoreCase),
                   "Portrait" => string.Equals(actual, "Retrato", StringComparison.OrdinalIgnoreCase),
                   _ => false,
               };
    }

    private static CombatantAssetReference? ToAsset(CombatantAssetPreview? asset)
    {
        return asset is null
            ? null
            : new CombatantAssetReference(asset.AssetId, asset.SourcePath, asset.Kind, asset.IsAnimated);
    }

    private static BattleSceneAssetReference? ToSceneAsset(PackAssetReference? asset)
    {
        return asset is null
            ? null
            : new BattleSceneAssetReference(asset.Id, asset.SourcePath, asset.Kind, IsAnimated(asset));
    }

    private static bool IsAnimated(PackAssetReference asset)
    {
        return string.Equals(asset.Kind, "spriteSheetAnimation", StringComparison.OrdinalIgnoreCase)
               || string.Equals(asset.Kind, "animatedSprite", StringComparison.OrdinalIgnoreCase)
               || string.Equals(Path.GetExtension(asset.SourcePath), ".gif", StringComparison.OrdinalIgnoreCase);
    }

    private BattleOutcome DetermineOutcome(BattleState state)
    {
        var playerAlive = HasLivingCombatant(setup.Player, state);
        var enemyAlive = HasLivingCombatant(setup.Rival, state);

        return (playerAlive, enemyAlive) switch
        {
            (false, false) => BattleOutcome.Draw,
            (false, true) => BattleOutcome.EnemyWon,
            (true, false) => BattleOutcome.PlayerWon,
            _ => BattleOutcome.InProgress,
        };
    }

    private static bool HasLivingCombatant(NormalBattleSideSetup side, BattleState state)
    {
        return side.CombatantIds.Any(id => !state.GetCombatant(id).IsDefeated);
    }

    private static bool TryGetFirstLivingReserve(NormalBattleSideSetup side, BattleState state, out string combatantId)
    {
        var activeId = state.GetSide(side.SideId).ActiveCombatantId;
        combatantId = side.CombatantIds.FirstOrDefault(id =>
            !string.Equals(id, activeId, StringComparison.OrdinalIgnoreCase)
            && !state.GetCombatant(id).IsDefeated) ?? string.Empty;
        return combatantId.Length > 0;
    }

    private static bool IsLivingReserve(NormalBattleSideSetup side, BattleState state, string? combatantId)
    {
        if (string.IsNullOrWhiteSpace(combatantId))
        {
            return false;
        }

        var activeId = state.GetSide(side.SideId).ActiveCombatantId;
        return !string.Equals(combatantId, activeId, StringComparison.OrdinalIgnoreCase)
               && side.CombatantIds.Contains(combatantId, StringComparer.OrdinalIgnoreCase)
               && !state.GetCombatant(combatantId).IsDefeated;
    }

    private TowerBattleParticipantSummary ToTowerParticipantSummary(
        BattleCombatantScreenState combatant,
        TowerBattleSide side)
    {
        return new TowerBattleParticipantSummary(
            combatant.ArchetypeId,
            combatant.DisplayName,
            side,
            combatant.IsDefeated,
            combatant.CurrentHealth,
            combatant.MaxHealth,
            Contributed: contributingCombatantIds.Contains(combatant.BattleId));
    }
}

public sealed record BattleTurnPlayback(
    BattleScreenState ScreenState,
    IReadOnlyList<BattleTimelineStep> PresentationSteps,
    IReadOnlyList<BattlePresentationFrame> PlaybackFrames,
    TurnResult TurnResult);
