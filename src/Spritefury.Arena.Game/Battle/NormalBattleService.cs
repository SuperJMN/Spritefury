using SuppaBattle.Core;

namespace Spritefury.Arena.Game.Battle;

public sealed record NormalBattleSetup(
    NormalBattleSideSetup Player,
    NormalBattleSideSetup Rival,
    BattleState State,
    int Seed = 0)
{
    public string PlayerArchetypeId => Player.Team.InitialArchetypeId;

    public string EnemyArchetypeId => Rival.Team.InitialArchetypeId;
}

public sealed record NormalBattleTurnResult(TurnResult Result, BattleCommand? RivalCommand, BattleCommand? PlayerCommand = null)
{
    /// <summary>Seed of the random source that played the round.</summary>
    public int Seed { get; init; }

    /// <summary>Turn choices in the order the engine received them.</summary>
    public IReadOnlyList<TurnChoice> Choices { get; init; } = [];
}

/// <summary>Replacement of a defeated active combatant played by <see cref="NormalBattleService.ReplaceDefeatedActiveDetailed"/>.</summary>
public sealed record NormalBattleReplacementResult(
    TurnResult Result,
    string SideId,
    string OutgoingCombatantId,
    string IncomingCombatantId)
{
    /// <summary>Seed of the random source that played the replacement.</summary>
    public int Seed { get; init; }
}

/// <summary>
/// One recorded step of a match: a round or a replacement manifest, and the identities
/// (<see cref="IBattleTurnStateEffect.Identity"/>) of the host's post-turn effects that ran after it, in the order they ran
/// (empty when none ran).
/// </summary>
public sealed record NormalBattleMatchReplayStep
{
    private readonly IReadOnlyList<string> postTurnEffectIdentities = [];

    public NormalBattleMatchReplayStep(BattleReplayManifest manifest, IReadOnlyList<string>? postTurnEffectIdentities = null)
    {
        Manifest = manifest;
        PostTurnEffectIdentities = postTurnEffectIdentities ?? [];
    }

    public BattleReplayManifest Manifest { get; init; }

    /// <summary>Identities of the post-turn effects that ran after the step, in order (a copy of the list given).</summary>
    public IReadOnlyList<string> PostTurnEffectIdentities
    {
        get => postTurnEffectIdentities;
        init => postTurnEffectIdentities = (value ?? throw new ArgumentNullException(nameof(value))).ToArray();
    }

    /// <summary>Post-turn effects ran after this step.</summary>
    public bool AppliesPostTurnEffects => PostTurnEffectIdentities.Count > 0;
}

/// <summary>
/// The inputs a match was created from: exactly what <see cref="BattleSession"/> passes to
/// <see cref="NormalBattleService.Create(LoadedPackSession, BattleTeamSetup, BattleTeamSetup, int, BattleTeamCarryover?, BattleTeamCarryover?)"/>.
/// Replays rebuild the initial state from it with <see cref="NormalBattleService.CreateInitialSetup"/>.
/// </summary>
public sealed record NormalBattleMatchConfiguration(
    BattleTeamSetup Player,
    BattleTeamSetup Rival,
    int Seed = 0,
    BattleTeamCarryover? PlayerCarryover = null);

/// <summary>
/// A whole match: the configuration it started from and every round and replacement in the order they were played.
/// Captured by <see cref="BattleSession.CaptureReplay"/>, persisted with <see cref="NormalBattleMatchReplayJson"/> and
/// replayed by <see cref="NormalBattleService.RunMatchReplay"/>.
/// </summary>
public sealed record NormalBattleMatchReplay(NormalBattleMatchConfiguration Configuration, IReadOnlyList<NormalBattleMatchReplayStep> Steps);

/// <summary>
/// A post-turn effect a match replay recorded after step <paramref name="StepIndex"/> that the replay's
/// <see cref="BattleTurnStateEffectCatalog"/> does not know under <paramref name="Identity"/>: the effect is absent or now
/// has different parameters.
/// </summary>
public sealed record NormalBattleMatchPostTurnEffectDrift(int StepIndex, string Identity);

/// <summary>
/// Outcome of <see cref="NormalBattleService.RunMatchReplay"/>: the replayed steps (the replay stops after the first step
/// whose event log drifts or whose post-turn effects cannot be resolved) and the state after the last replayed step,
/// including any post-turn effects that followed it. When no post-turn effects followed the last step,
/// <see cref="FinalState"/> is that step's result state.
/// </summary>
public sealed record NormalBattleMatchReplayResult(
    IReadOnlyList<BattleReplayRunResult> Steps,
    BattleState FinalState,
    int RecordedStepCount)
{
    /// <summary>Post-turn effects recorded by the replay that could not be resolved.</summary>
    public IReadOnlyList<NormalBattleMatchPostTurnEffectDrift> PostTurnEffectDrifts { get; init; } = [];

    /// <summary>Every recorded step and post-turn effect was replayed without any drift.</summary>
    public bool MatchesManifest => Steps.Count == RecordedStepCount
                                   && Steps.All(x => x.MatchesManifest)
                                   && PostTurnEffectDrifts.Count == 0;
}

public static class NormalBattleService
{
    public static NormalBattleSetup Create(LoadedPackSession session, string playerArchetypeId, string enemyArchetypeId, int seed = 0)
    {
        return Create(
            session,
            new BattleTeamSetup("player", [playerArchetypeId], playerArchetypeId),
            new BattleTeamSetup("rival", [enemyArchetypeId], enemyArchetypeId),
            seed);
    }

    public static NormalBattleSetup Create(
        LoadedPackSession session,
        BattleTeamSetup playerTeam,
        BattleTeamSetup rivalTeam,
        int seed = 0,
        BattleTeamCarryover? playerCarryover = null,
        BattleTeamCarryover? rivalCarryover = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(playerTeam);
        ArgumentNullException.ThrowIfNull(rivalTeam);
        EnsurePlayable(session);

        if (string.Equals(playerTeam.SideId, rivalTeam.SideId, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Player and rival sides must be different.");
        }

        var ruleset = session.Pack.Ruleset;
        var playerSide = CreateSide(ruleset, playerTeam, playerCarryover);
        var rivalSide = CreateSide(ruleset, rivalTeam, rivalCarryover);
        var combatants = OrderForInitialActivation(playerSide, playerTeam.InitialArchetypeId)
            .Concat(OrderForInitialActivation(rivalSide, rivalTeam.InitialArchetypeId))
            .ToArray();
        var state = BattleState.Create(combatants, [playerTeam.SideId, rivalTeam.SideId]);
        return new NormalBattleSetup(
            new NormalBattleSideSetup(playerTeam, playerSide.Select(x => x.Id).ToArray()),
            new NormalBattleSideSetup(rivalTeam, rivalSide.Select(x => x.Id).ToArray()),
            state,
            seed);
    }

    public static TurnResult ExecuteRound(LoadedPackSession session, NormalBattleSetup setup, string techniqueId)
    {
        return ExecuteRound(session, setup, BattleCommand.UseTechnique(techniqueId));
    }

    public static TurnResult ExecuteRound(
        LoadedPackSession session,
        NormalBattleSetup setup,
        BattleCommand command,
        IBattleOpponentStrategy? opponentStrategy = null,
        BattleAiMemory? memory = null)
    {
        return ExecuteRoundDetailed(session, setup, command, opponentStrategy, memory).Result;
    }

    public static NormalBattleTurnResult ExecuteRoundDetailed(
        LoadedPackSession session,
        NormalBattleSetup setup,
        BattleCommand command,
        IBattleOpponentStrategy? opponentStrategy = null,
        BattleAiMemory? memory = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(command);

        var choices = new List<TurnChoice>();
        if (command.Kind == BattleCommandKind.Replacement)
        {
            throw new InvalidOperationException("Replacement commands must be resolved outside normal turn execution.");
        }

        var legalPlayerCommands = BattleCommandPlanner.GetLegalTurnCommands(setup.State, setup.Player, session.Pack.Ruleset);
        var selectedPlayerCommand = NormalizePlayerTurnCommand(
            command,
            legalPlayerCommands,
            setup.State.GetActiveCombatant(setup.Player.SideId));
        choices.Add(BattleCommandPlanner.ToTurnChoice(selectedPlayerCommand, setup.State, setup.Player, setup.Rival));

        BattleCommand? selectedRivalCommand = null;
        var legalRivalCommands = BattleCommandPlanner.GetLegalTurnCommands(setup.State, setup.Rival, session.Pack.Ruleset);
        if (legalRivalCommands.Count > 0)
        {
            var context = new BattleDecisionContext(
                session,
                setup,
                setup.Rival,
                setup.Player,
                setup.State.RoundNumber,
                memory ?? BattleAiMemory.Empty);
            var rivalCommand = opponentStrategy ?? TacticalBattleOpponentStrategy.FairTense;
            var selected = rivalCommand.ChooseCommand(context);
            selected = NormalizeTurnCommand(selected, legalRivalCommands);

            selectedRivalCommand = selected;
            choices.Add(BattleCommandPlanner.ToTurnChoice(selected, setup.State, setup.Rival, setup.Player));
        }

        var seed = RandomSeedFor(setup);
        var turnChoices = OrderChoices(choices, seed);
        var result = session.CreateBattleEngine(new SeededRandomSource(seed)).ExecuteRound(setup.State, turnChoices);
        return new NormalBattleTurnResult(result, selectedRivalCommand, selectedPlayerCommand)
        {
            Seed = seed,
            Choices = turnChoices,
        };
    }

    /// <summary>
    /// Captures a replay manifest for a round played by <see cref="ExecuteRoundDetailed"/>. The manifest records the
    /// session's <see cref="LoadedPackSession.ReplayRulesetVersion"/>, the composed pack <c>ContentHash</c> and the
    /// identity of <see cref="LoadedPackSession.ScriptRuntime"/> (or none for unscripted packs).
    /// </summary>
    public static BattleReplayManifest CaptureReplay(LoadedPackSession session, NormalBattleTurnResult turn)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(turn);

        return BattleReplayManifest.Capture(
            session.ReplayRulesetVersion,
            session.Pack.ContentHash,
            turn.Seed,
            turn.Choices,
            turn.Result,
            customEffectRuntime: session.ScriptRuntime);
    }

    /// <summary>
    /// Captures a <see cref="BattleReplayStepKind.Replacement"/> manifest for a replacement played by
    /// <see cref="ReplaceDefeatedActiveDetailed"/>, with the same identity as <see cref="CaptureReplay(LoadedPackSession, NormalBattleTurnResult)"/>.
    /// </summary>
    public static BattleReplayManifest CaptureReplay(LoadedPackSession session, NormalBattleReplacementResult replacement)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(replacement);

        return BattleReplayManifest.CaptureReplacement(
            session.ReplayRulesetVersion,
            session.Pack.ContentHash,
            replacement.Seed,
            replacement.OutgoingCombatantId,
            replacement.IncomingCombatantId,
            replacement.Result,
            customEffectRuntime: session.ScriptRuntime);
    }

    /// <summary>
    /// Replays <paramref name="manifest"/> from <paramref name="initialState"/> (the state before the recorded round) with
    /// the session's script runtime and reports any drift against it.
    /// </summary>
    public static BattleReplayRunResult RunReplay(LoadedPackSession session, BattleState initialState, BattleReplayManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(initialState);
        ArgumentNullException.ThrowIfNull(manifest);

        return BattleReplayRunner.Run(
            session.Pack.Ruleset,
            initialState,
            manifest,
            session.ReplayRulesetVersion,
            session.Pack.ContentHash,
            engineVersion: null,
            session.ScriptRuntime);
    }

    /// <summary>
    /// Creates, in <paramref name="session"/>, the setup a match started from.
    /// </summary>
    public static NormalBattleSetup CreateInitialSetup(LoadedPackSession session, NormalBattleMatchConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(configuration);

        return Create(session, configuration.Player, configuration.Rival, configuration.Seed, configuration.PlayerCarryover);
    }

    /// <summary>
    /// Plays the entry effects of the combatants that start the battle, before the first round. It depends only on the
    /// setup and its seed, so match replays play it again instead of recording it.
    /// </summary>
    public static TurnResult PlayOpening(LoadedPackSession session, NormalBattleSetup setup)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(setup);

        var random = new SeededRandomSource(DeriveSeed(RandomSeedFor(setup), 0x4F50454E));
        return session.CreateBattleEngine(random).StartBattle(setup.State);
    }

    /// <summary>
    /// Replays a whole match in <paramref name="session"/>: the initial setup is created from the replay's configuration
    /// and opened with <see cref="PlayOpening"/>, each step starts from the state the previous one left, and the post-turn effects recorded after a step are resolved
    /// from <paramref name="postTurnEffects"/> (<see cref="BattleTurnStateEffectCatalog.Default"/> when omitted) and run
    /// again in the recorded order. The replay stops after the first step whose event log drifts or that recorded an
    /// effect identity the catalog does not know (reported in
    /// <see cref="NormalBattleMatchReplayResult.PostTurnEffectDrifts"/>; none of that step's effects run), since later steps
    /// would start from a different state. Identity drift alone (engine, ruleset, content or runtime) is reported on every
    /// step without stopping it.
    /// </summary>
    /// <remarks>
    /// The initial setup is rebuilt from the configuration with the session's content. When that content can no longer
    /// build it (for example a team names an archetype, preset or technique the pack no longer defines), there is no state
    /// to replay from, so the replay throws instead of reporting drift. A replay without steps records no manifest, so it
    /// has no content identity to compare.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// The session cannot create the recorded configuration; the message names the recorded and current content hashes.
    /// </exception>
    /// <exception cref="ArgumentException">A team, a step or a recorded post-turn effect identity is null.</exception>
    public static NormalBattleMatchReplayResult RunMatchReplay(
        LoadedPackSession session,
        NormalBattleMatchReplay replay,
        BattleTurnStateEffectCatalog? postTurnEffects = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(replay);
        ArgumentNullException.ThrowIfNull(replay.Configuration);
        ArgumentNullException.ThrowIfNull(replay.Configuration.Player, nameof(replay));
        ArgumentNullException.ThrowIfNull(replay.Configuration.Rival, nameof(replay));
        ArgumentNullException.ThrowIfNull(replay.Steps);

        var catalog = postTurnEffects ?? BattleTurnStateEffectCatalog.Default;
        NormalBattleSetup setup;
        try
        {
            setup = CreateInitialSetup(session, replay.Configuration);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            var recordedContentHash = replay.Steps.FirstOrDefault()?.Manifest?.ContentHash ?? "none";
            throw new InvalidOperationException(
                $"The match configuration cannot be created with the current content (recorded content hash '{recordedContentHash}', current '{session.Pack.ContentHash}'): {exception.Message}",
                exception);
        }

        setup = setup with { State = PlayOpening(session, setup).State };
        var results = new List<BattleReplayRunResult>(replay.Steps.Count);
        var drifts = new List<NormalBattleMatchPostTurnEffectDrift>();
        for (var index = 0; index < replay.Steps.Count; index++)
        {
            var step = replay.Steps[index];
            ArgumentNullException.ThrowIfNull(step, nameof(replay));
            if (step.PostTurnEffectIdentities.Any(x => x is null))
            {
                throw new ArgumentException($"Step {index} records a null post-turn effect identity.", nameof(replay));
            }

            var result = RunReplay(session, setup.State, step.Manifest);
            results.Add(result);
            setup = setup with { State = result.Result.State };
            if (result.Mismatches.Any(x => x.Kind == BattleReplayMismatchKind.EventLogHash))
            {
                break;
            }

            var effects = new List<IBattleTurnStateEffect>(step.PostTurnEffectIdentities.Count);
            foreach (var identity in step.PostTurnEffectIdentities)
            {
                if (catalog.TryResolve(identity, out var effect))
                {
                    effects.Add(effect);
                }
                else
                {
                    drifts.Add(new NormalBattleMatchPostTurnEffectDrift(index, identity));
                }
            }

            if (drifts.Count > 0)
            {
                break;
            }

            if (effects.Count > 0)
            {
                // Effects mutate the state in place; keep the step's engine result as the engine produced it.
                setup = setup with { State = setup.State.Clone() };
                foreach (var effect in effects)
                {
                    effect.Apply(session, setup);
                }
            }
        }

        return new NormalBattleMatchReplayResult(results, setup.State, replay.Steps.Count)
        {
            PostTurnEffectDrifts = drifts,
        };
    }

    private static BattleCommand NormalizePlayerTurnCommand(
        BattleCommand command,
        IReadOnlyList<BattleCommand> legalCommands,
        CombatantState active)
    {
        if (legalCommands.Contains(command))
        {
            return command;
        }

        if (command.Kind == BattleCommandKind.UseTechnique && !string.IsNullOrWhiteSpace(active.PendingTechniqueId))
        {
            var continuation = BattleCommand.UseTechnique(active.PendingTechniqueId);
            if (legalCommands.Contains(continuation))
            {
                return continuation;
            }
        }

        throw new InvalidOperationException($"Battle command '{Describe(command)}' is not legal for the current turn.");
    }

    private static BattleCommand NormalizeTurnCommand(BattleCommand command, IReadOnlyList<BattleCommand> legalCommands)
    {
        return legalCommands.Contains(command) ? command : legalCommands[0];
    }

    private static string Describe(BattleCommand command)
    {
        return command.Kind switch
        {
            BattleCommandKind.UseTechnique => $"technique:{command.TechniqueId}",
            BattleCommandKind.Switch => $"switch:{command.IncomingCombatantId}",
            BattleCommandKind.Replacement => $"replacement:{command.IncomingCombatantId}",
            _ => command.Kind.ToString(),
        };
    }

    public static TurnResult ReplaceDefeatedActive(LoadedPackSession session, NormalBattleSetup setup, string sideId, string incomingCombatantId)
    {
        return ReplaceDefeatedActiveDetailed(session, setup, sideId, incomingCombatantId).Result;
    }

    /// <summary>
    /// Replaces the defeated active combatant of <paramref name="sideId"/> like <see cref="ReplaceDefeatedActive"/> and
    /// reports the seed and combatants so the replacement can be captured with
    /// <see cref="CaptureReplay(LoadedPackSession, NormalBattleReplacementResult)"/>.
    /// </summary>
    public static NormalBattleReplacementResult ReplaceDefeatedActiveDetailed(
        LoadedPackSession session,
        NormalBattleSetup setup,
        string sideId,
        string incomingCombatantId)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentException.ThrowIfNullOrWhiteSpace(sideId);
        ArgumentException.ThrowIfNullOrWhiteSpace(incomingCombatantId);

        var outgoingCombatantId = setup.State.GetSide(sideId).ActiveCombatantId;
        var seed = RandomSeedFor(setup);
        var result = session.CreateBattleEngine(new SeededRandomSource(seed))
            .ReplaceDefeatedActiveCombatant(setup.State, sideId, incomingCombatantId);
        return new NormalBattleReplacementResult(result, sideId, outgoingCombatantId, incomingCombatantId)
        {
            Seed = seed,
        };
    }

    /// <summary>
    /// The engine resolves equal priority and action stat in the order it receives the choices, so that order is drawn from
    /// the round seed. The replay manifest records the choices as they are sent.
    /// </summary>
    private static TurnChoice[] OrderChoices(IReadOnlyList<TurnChoice> choices, int roundSeed)
    {
        return new SeededRandomSource(DeriveSeed(roundSeed, 0x54494553)).Next(2) == 0
            ? choices.ToArray()
            : choices.Reverse().ToArray();
    }

    // Independent of the seed it comes from, so that these draws do not follow the ones of the round.
    private static int DeriveSeed(int seed, uint purpose)
    {
        unchecked
        {
            var value = (uint)seed ^ purpose;
            value = (value ^ (value >> 16)) * 0x85EBCA6Bu;
            value = (value ^ (value >> 13)) * 0xC2B2AE35u;
            return (int)(value ^ (value >> 16));
        }
    }

    private static int RandomSeedFor(NormalBattleSetup setup)
    {
        if (setup.Seed == 0)
        {
            return setup.State.RoundNumber;
        }

        unchecked
        {
            return (setup.Seed * 397) ^ setup.State.RoundNumber;
        }
    }

    private static IReadOnlyList<CombatantState> CreateSide(
        RulesetDefinition ruleset,
        BattleTeamSetup team,
        BattleTeamCarryover? carryover = null)
    {
        return team.Members
            .Select((member, index) =>
            {
                var combatant = CreateCombatant(ruleset, team.SideId, index, member);
                return ApplyCarryover(ruleset, combatant, carryover?.Find(member.ArchetypeId));
            })
            .ToArray();
    }

    private static CombatantState CreateCombatant(RulesetDefinition ruleset, string sideId, int index, BattleTeamMemberSetup member)
    {
        var id = $"{sideId}-{index + 1}";
        CombatantState combatant;
        if (member.PresetId is null)
        {
            combatant = member.SelectedTechniqueIds.Count > 0
                ? ruleset.CreateCombatant(id, sideId, member.ArchetypeId, member.SelectedTechniqueIds)
                : ruleset.CreateCombatant(id, sideId, member.ArchetypeId);

            if (member.LevelOverride is { } levelOverride)
            {
                combatant = ApplyLevelOverrideWithoutPreset(ruleset, combatant, levelOverride);
            }
        }
        else
        {
            combatant = ruleset.CreateCombatant(
                id,
                sideId,
                member.ArchetypeId,
                member.PresetId,
                member.LevelOverride,
                member.SelectedTechniqueIds.Count > 0 ? member.SelectedTechniqueIds : null);
        }

        return member.MasteryPoints > 0
            ? ApplyMasteryPotential(ruleset, combatant, member)
            : combatant;
    }

    private static CombatantState ApplyMasteryPotential(
        RulesetDefinition ruleset,
        CombatantState combatant,
        BattleTeamMemberSetup member)
    {
        var archetype = ruleset.GetCombatantArchetype(combatant.ArchetypeId);
        var baseStats = TowerPotentialCalculator.ExtractBaseStats(ruleset, archetype);
        var effectiveBaseStats = TowerPotentialCalculator.CalculateEffectiveBaseStats(baseStats, member.MasteryPoints);
        if (TowerPotentialCalculator.GetBst(effectiveBaseStats) <= TowerPotentialCalculator.GetBst(baseStats))
        {
            return combatant;
        }

        var healthStat = ruleset.StatSchema.Health;
        var hasExplicitBaseStats = TowerPotentialCalculator.HasExplicitBaseStats(archetype)
                                   && archetype.BaseStats.ContainsKey(healthStat);

        IReadOnlyDictionary<string, int> boostedStats;
        if (ruleset.StatDerivation is { } derivation && hasExplicitBaseStats)
        {
            var effectiveArchetype = archetype with { BaseStats = effectiveBaseStats };
            CombatantPresetDefinition effectivePreset;
            StatProfileDefinition? profile = null;

            if (member.PresetId is not null
                && archetype.Presets.FirstOrDefault(x => string.Equals(x.Id, member.PresetId, StringComparison.OrdinalIgnoreCase)) is { } preset)
            {
                effectivePreset = member.LevelOverride is { } level
                    ? preset with { Level = level }
                    : preset;
                profile = effectivePreset.StatProfileId is null ? null : ruleset.FindStatProfile(effectivePreset.StatProfileId);
            }
            else
            {
                var level = member.LevelOverride ?? TowerPotentialCalculator.ResolveArchetypeLevel(archetype, derivation);
                effectivePreset = new CombatantPresetDefinition("__mastery-potential", "Mastery Potential", combatant.TechniqueIds)
                {
                    Level = level,
                };
            }

            var derived = derivation.DeriveStats(ruleset.StatSchema, effectiveArchetype, effectivePreset, profile);
            var merged = new Dictionary<string, int>(combatant.Stats, StringComparer.OrdinalIgnoreCase);
            foreach (var (statId, value) in derived)
            {
                merged[statId] = value;
            }

            boostedStats = merged;
        }
        else if (ruleset.StatDerivation is { } derivationWithoutBase)
        {
            var targetLevel = member.LevelOverride ?? TowerPotentialCalculator.ResolveArchetypeLevel(archetype, derivationWithoutBase);
            var syntheticPreset = new CombatantPresetDefinition("__mastery-potential", "Mastery Potential", combatant.TechniqueIds)
            {
                Level = targetLevel,
            };
            var baseDerived = derivationWithoutBase.DeriveStats(
                ruleset.StatSchema,
                archetype with { BaseStats = baseStats },
                syntheticPreset,
                profile: null);
            var effectiveDerived = derivationWithoutBase.DeriveStats(
                ruleset.StatSchema,
                archetype with { BaseStats = effectiveBaseStats },
                syntheticPreset,
                profile: null);

            var merged = new Dictionary<string, int>(combatant.Stats, StringComparer.OrdinalIgnoreCase);
            foreach (var (statId, effectiveVal) in effectiveDerived)
            {
                if (string.Equals(statId, derivationWithoutBase.LevelStatId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var delta = Math.Max(0, effectiveVal - baseDerived.GetValueOrDefault(statId, effectiveVal));
                if (delta > 0)
                {
                    merged[statId] = merged.GetValueOrDefault(statId, 0) + delta;
                }
            }

            boostedStats = merged;
        }
        else
        {
            var levelStatId = ruleset.DamageModel.LevelStatId ?? "level";
            var baseLevel = archetype.Stats.TryGetValue(levelStatId, out var existingLevel) && existingLevel > 0
                ? existingLevel
                : ruleset.DamageModel.DefaultLevel;
            var scale = member.LevelOverride is { } levelOverride && baseLevel > 0
                ? (double)levelOverride / baseLevel
                : 1.0;

            var merged = new Dictionary<string, int>(combatant.Stats, StringComparer.OrdinalIgnoreCase);
            foreach (var (statId, effectiveVal) in effectiveBaseStats)
            {
                var baseDelta = Math.Max(0, effectiveVal - baseStats.GetValueOrDefault(statId, effectiveVal));
                if (baseDelta <= 0)
                {
                    continue;
                }

                var scaledDelta = Math.Max(1, (int)Math.Round(baseDelta * scale, MidpointRounding.AwayFromZero));
                merged[statId] = merged.GetValueOrDefault(statId, 0) + scaledDelta;
            }

            boostedStats = merged;
        }

        var maxHealth = boostedStats.TryGetValue(healthStat, out var hp) ? hp : combatant.CurrentHealth;
        return new CombatantState(
            combatant.Id,
            combatant.ArchetypeId,
            combatant.DisplayName,
            combatant.SideId,
            combatant.AffinityIds,
            boostedStats,
            maxHealth,
            combatant.TechniqueIds,
            combatant.TraitsBySlot,
            combatant.TechniquePoolIds,
            combatant.TechniqueResources,
            combatant.TechniqueLocks,
            combatant.StatStages);
    }

    private static CombatantState ApplyLevelOverrideWithoutPreset(
        RulesetDefinition ruleset,
        CombatantState combatant,
        int levelOverride)
    {
        var archetype = ruleset.GetCombatantArchetype(combatant.ArchetypeId);
        var healthStat = ruleset.StatSchema.Health;
        IReadOnlyDictionary<string, int> scaledStats;

        if (ruleset.StatDerivation is { } derivation
            && !ReferenceEquals(archetype.BaseStats, archetype.Stats)
            && archetype.BaseStats.ContainsKey(healthStat))
        {
            var syntheticPreset = new CombatantPresetDefinition("__level-override", "Level Override", combatant.TechniqueIds)
            {
                Level = levelOverride,
            };
            var derived = derivation.DeriveStats(ruleset.StatSchema, archetype, syntheticPreset, profile: null);
            var merged = new Dictionary<string, int>(combatant.Stats, StringComparer.OrdinalIgnoreCase);
            foreach (var (statId, value) in derived)
            {
                merged[statId] = value;
            }

            scaledStats = merged;
        }
        else
        {
            var levelStatId = ruleset.StatDerivation?.LevelStatId
                              ?? ruleset.DamageModel.LevelStatId
                              ?? "level";
            var baseLevel = combatant.Stats.TryGetValue(levelStatId, out var existingLevel) && existingLevel > 0
                ? existingLevel
                : (ruleset.StatDerivation?.DefaultLevel ?? 50);

            var scaled = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var (statId, value) in combatant.Stats)
            {
                if (string.Equals(statId, levelStatId, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(statId, "level", StringComparison.OrdinalIgnoreCase))
                {
                    scaled[statId] = levelOverride;
                }
                else
                {
                    scaled[statId] = Math.Max(1, (int)Math.Round(value * (double)levelOverride / baseLevel, MidpointRounding.AwayFromZero));
                }
            }

            scaled[levelStatId] = levelOverride;
            scaledStats = scaled;
        }

        var maxHealth = scaledStats.TryGetValue(healthStat, out var hp) ? hp : combatant.CurrentHealth;
        return new CombatantState(
            combatant.Id,
            combatant.ArchetypeId,
            combatant.DisplayName,
            combatant.SideId,
            combatant.AffinityIds,
            scaledStats,
            maxHealth,
            combatant.TechniqueIds,
            combatant.TraitsBySlot,
            combatant.TechniquePoolIds,
            combatant.TechniqueResources,
            combatant.TechniqueLocks,
            combatant.StatStages);
    }

    private static CombatantState ApplyCarryover(
        RulesetDefinition ruleset,
        CombatantState combatant,
        BattleCombatantCarryover? carryover)
    {
        if (carryover is null)
        {
            return combatant;
        }

        var healthStat = ruleset.StatSchema.Health;
        var currentHealth = Math.Clamp(carryover.CurrentHealth, 0, combatant.MaxHealth(healthStat));
        var applied = new CombatantState(
            combatant.Id,
            combatant.ArchetypeId,
            combatant.DisplayName,
            combatant.SideId,
            combatant.AffinityIds,
            combatant.Stats,
            currentHealth,
            combatant.TechniqueIds,
            combatant.TraitsBySlot,
            combatant.TechniquePoolIds,
            FilterTechniqueResources(combatant, carryover.TechniqueResources),
            TechniqueLocks: null,
            FilterStatStages(carryover.StatStages));
        applied.Tokens.AddRange(carryover.Tokens.Select(token => token.ToStateToken()));
        return applied;
    }

    private static IReadOnlyDictionary<string, int> FilterTechniqueResources(
        CombatantState combatant,
        IReadOnlyDictionary<string, int> resources)
    {
        var known = combatant.TechniquePoolIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return resources
            .Where(x => known.Contains(x.Key))
            .ToDictionary(x => x.Key, x => Math.Max(0, x.Value), StringComparer.OrdinalIgnoreCase);
    }

    private static IReadOnlyDictionary<string, int> FilterStatStages(IReadOnlyDictionary<string, int> statStages)
    {
        return statStages
            .Where(x => x.Value != 0)
            .ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase);
    }

    private static IEnumerable<CombatantState> OrderForInitialActivation(IReadOnlyList<CombatantState> combatants, string initialArchetypeId)
    {
        var indexed = combatants.Select((combatant, index) => new { combatant, index });
        return indexed
            .OrderByDescending(x => string.Equals(x.combatant.ArchetypeId, initialArchetypeId, StringComparison.OrdinalIgnoreCase))
            .ThenBy(x => x.index)
            .Select(x => x.combatant);
    }

    private static void EnsurePlayable(LoadedPackSession session)
    {
        if (!session.IsPlayable)
        {
            throw new InvalidOperationException("Loaded pack session is not playable.");
        }
    }
}
