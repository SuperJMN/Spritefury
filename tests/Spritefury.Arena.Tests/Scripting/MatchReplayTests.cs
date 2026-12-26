using SuppaBattle.Core;

namespace Spritefury.Arena.Tests;

/// <summary>
/// A whole match played through <see cref="BattleSession"/> (rounds, replacements of defeated actives and host
/// post-turn effects) is captured once and replays step by step in a freshly loaded session.
/// </summary>
public sealed class MatchReplayTests
{
    private static readonly string ReferencePacksRoot = Path.Combine(FindRepositoryRoot(), "external", "SuppaBattle", "packs");

    [Fact]
    public void Scripted_match_with_replacements_replays_without_drift_in_a_fresh_session()
    {
        var recordingSession = new PackLoadService().Load(ReferencePacksRoot);
        var battle = StartScriptedMatch(recordingSession);
        var playbacks = PlayEnabledActionsInTurn(battle);
        var replay = battle.CaptureReplay();
        var replaySession = new PackLoadService().Load(ReferencePacksRoot);

        var result = NormalBattleService.RunMatchReplay(replaySession, replay);

        Assert.Contains(replay.Steps, x => x.Manifest.StepKind == BattleReplayStepKind.Replacement);
        Assert.Contains(playbacks.SelectMany(x => x.TurnResult.Messages), x => x.Kind == BattleEventKind.FormCopied);
        Assert.True(result.MatchesManifest, Describe(result));
        Assert.Equal(Snapshot(playbacks[^1].TurnResult.State), Snapshot(result.FinalState));
    }

    [Fact]
    public void Captured_match_records_every_round_and_replacement_in_the_order_they_were_played()
    {
        var session = new PackLoadService().Load(ReferencePacksRoot);
        var battle = StartScriptedMatch(session);
        var playbacks = PlayEnabledActionsInTurn(battle);

        var replay = battle.CaptureReplay();

        var playedReplacements = playbacks
            .SelectMany(x => x.TurnResult.Messages)
            .Where(x => x.Kind == BattleEventKind.CombatantSwitched && x.SourceId == "replacement")
            .Select(x => TurnChoice.Switch(x.SubjectId!, x.TargetId!))
            .ToArray();
        var recordedReplacements = replay.Steps
            .Where(x => x.Manifest.StepKind == BattleReplayStepKind.Replacement)
            .Select(x => Assert.Single(x.Manifest.Choices))
            .ToArray();
        Assert.Contains(playedReplacements, x => x.UserId.StartsWith("player-", StringComparison.Ordinal));
        Assert.Contains(playedReplacements, x => x.UserId.StartsWith("rival-", StringComparison.Ordinal));
        Assert.Equal(playedReplacements, recordedReplacements);
        var rivalReplacements = playedReplacements.Count(x => x.UserId.StartsWith("rival-", StringComparison.Ordinal));
        Assert.Equal(playbacks.Count + rivalReplacements, replay.Steps.Count);
    }

    [Fact]
    public void Match_steps_record_the_session_replay_identity()
    {
        var session = new PackLoadService().Load(ReferencePacksRoot);
        var battle = StartScriptedMatch(session);
        PlayEnabledActionsInTurn(battle);

        var replay = battle.CaptureReplay();

        Assert.All(replay.Steps, step => Assert.Equal(
            (session.ReplayRulesetVersion, session.Pack.ContentHash, session.ScriptRuntime!.Identity),
            (step.Manifest.RulesetVersion, step.Manifest.ContentHash, step.Manifest.CustomEffectRuntimeIdentity)));
    }

    [Fact]
    public void Tampered_replacement_reports_drift_at_that_step_and_stops_the_replay()
    {
        var session = new PackLoadService().Load(ReferencePacksRoot);
        var battle = StartScriptedMatch(session);
        PlayEnabledActionsInTurn(battle);
        var replay = battle.CaptureReplay();
        var index = replay.Steps.ToList().FindIndex(x => x.Manifest.StepKind == BattleReplayStepKind.Replacement);
        Assert.InRange(index, 0, replay.Steps.Count - 2);
        var tampered = replay with
        {
            Steps = replay.Steps.Select((step, i) => i == index ? step with { Manifest = step.Manifest with { EventLogHash = "stale" } } : step).ToArray(),
        };

        var result = NormalBattleService.RunMatchReplay(new PackLoadService().Load(ReferencePacksRoot), tampered);

        Assert.False(result.MatchesManifest);
        Assert.Equal(index + 1, result.Steps.Count);
        Assert.Equal([BattleReplayMismatchKind.EventLogHash], result.Steps[^1].Mismatches.Select(x => x.Kind).ToArray());
    }

    [Fact]
    public void Identity_drift_alone_is_reported_without_stopping_the_replay()
    {
        var session = new PackLoadService().Load(ReferencePacksRoot);
        var battle = StartScriptedMatch(session);
        PlayEnabledActionsInTurn(battle);
        var replay = battle.CaptureReplay();
        var tampered = replay with
        {
            Steps = replay.Steps.Select((step, i) => i == 0 ? step with { Manifest = step.Manifest with { ContentHash = "other-content" } } : step).ToArray(),
        };

        var result = NormalBattleService.RunMatchReplay(new PackLoadService().Load(ReferencePacksRoot), tampered);

        Assert.False(result.MatchesManifest);
        Assert.Equal(replay.Steps.Count, result.Steps.Count);
        Assert.Equal([BattleReplayMismatchKind.ContentHash], result.Steps[0].Mismatches.Select(x => x.Kind).ToArray());
        Assert.All(result.Steps.Skip(1), x => Assert.Empty(x.Mismatches));
    }

    [Fact]
    public void Match_replayed_without_scripts_reports_runtime_drift()
    {
        var session = new PackLoadService().Load(ReferencePacksRoot);
        var battle = StartScriptedMatch(session);
        PlayEnabledActionsInTurn(battle);
        var replay = battle.CaptureReplay();
        var unscripted = new PackLoadService().Load(ReferencePacksRoot) with { ScriptRuntime = NoOpCustomEffectRuntime.Instance };

        var result = NormalBattleService.RunMatchReplay(unscripted, replay);

        Assert.False(result.MatchesManifest);
        Assert.Contains(BattleReplayMismatchKind.CustomEffectRuntime, result.Steps[0].Mismatches.Select(x => x.Kind));
    }

    [Fact]
    public void Match_with_post_turn_effects_replays_them_after_the_same_steps()
    {
        var session = new PackLoadService().Load(ReferencePacksRoot);
        var battle = StartRecoveryMatch(session);
        var afterHit = battle.ChooseCommand(BattleCommand.UseTechnique("thorn-jab")).TurnResult.State;
        var afterSwitch = battle.ChooseCommand(BattleCommand.SwitchTo("player-2")).TurnResult.State;
        var final = battle.ChooseCommand(BattleCommand.UseTechnique("thorn-jab")).TurnResult.State;
        var replay = battle.CaptureReplay();

        var result = NormalBattleService.RunMatchReplay(
            new PackLoadService().Load(ReferencePacksRoot),
            replay);

        Assert.True(afterHit.GetCombatant("player-1").CurrentHealth < afterHit.GetCombatant("player-1").MaxHealth("vitality"));
        Assert.True(final.GetCombatant("player-1").CurrentHealth > afterSwitch.GetCombatant("player-1").CurrentHealth);
        Assert.Equal([true, true, true], replay.Steps.Select(x => x.AppliesPostTurnEffects).ToArray());
        Assert.True(result.MatchesManifest, Describe(result));
        Assert.Equal(Snapshot(final), Snapshot(result.FinalState));
    }

    [Fact]
    public void Match_with_post_turn_effects_replays_them_only_after_the_steps_that_recorded_them()
    {
        var session = new PackLoadService().Load(ReferencePacksRoot);
        var battle = BattleSession.Start(
            session,
            new BattleTeamSetup("player", ["shade-weaver", "bulwark-seed"], "shade-weaver"),
            new BattleTeamSetup("rival", ["sky-glider", "relay-moth"], "sky-glider"),
            new FixedCommandStrategy(BattleCommand.UseTechnique("thorn-jab")),
            seed: 11,
            postTurnEffects: [TowerTrainingReserveRecoveryEffect.Instance]);
        battle.ChooseCommand(BattleCommand.UseTechnique("thorn-jab"));
        battle.ChooseCommand(BattleCommand.UseTechnique("thorn-jab"));
        battle.ChooseCommand(BattleCommand.SwitchTo("player-2"));
        battle.ChooseCommand(BattleCommand.UseTechnique("thorn-jab"));
        var final = battle.ChooseCommand(BattleCommand.UseTechnique("thorn-jab")).TurnResult.State;
        var replay = battle.CaptureReplay();

        var result = NormalBattleService.RunMatchReplay(
            new PackLoadService().Load(ReferencePacksRoot),
            replay);

        Assert.Equal("rival-2", final.GetSide("rival").ActiveCombatantId);
        Assert.Equal(
            (BattleReplayStepKind.Round, false, BattleReplayStepKind.Replacement, true),
            (replay.Steps[^2].Manifest.StepKind, replay.Steps[^2].AppliesPostTurnEffects, replay.Steps[^1].Manifest.StepKind, replay.Steps[^1].AppliesPostTurnEffects));
        Assert.InRange(final.GetCombatant("player-1").CurrentHealth, 1, final.GetCombatant("player-1").MaxHealth("vitality") - 10);
        Assert.True(result.MatchesManifest, Describe(result));
        Assert.Equal(Snapshot(final), Snapshot(result.FinalState));
    }

    [Fact]
    public void Match_without_commands_replays_to_its_initial_state()
    {
        var session = new PackLoadService().Load(ReferencePacksRoot);
        var battle = StartScriptedMatch(session);
        var replay = battle.CaptureReplay();

        var result = NormalBattleService.RunMatchReplay(session, replay);

        Assert.Empty(replay.Steps);
        Assert.True(result.MatchesManifest);
        Assert.Equal(Snapshot(StartingState(session)), Snapshot(result.FinalState));
    }

    [Fact]
    public void Captured_configuration_is_the_one_the_match_started_with()
    {
        var session = new PackLoadService().Load(ReferencePacksRoot);
        var battle = StartScriptedMatch(session);
        PlayEnabledActionsInTurn(battle);

        var configuration = battle.CaptureReplay().Configuration;

        Assert.Equal(
            ("player", "shade-weaver,echo-mime,sky-glider", "shade-weaver", "rival", "cinder-kit,relay-moth,spark-imp", "cinder-kit", 31),
            (configuration.Player.SideId, string.Join(',', configuration.Player.ArchetypeIds), configuration.Player.InitialArchetypeId,
                configuration.Rival.SideId, string.Join(',', configuration.Rival.ArchetypeIds), configuration.Rival.InitialArchetypeId, configuration.Seed));
        Assert.Null(configuration.PlayerCarryover);
    }

    [Fact]
    public void Unscripted_match_with_replacements_replays_without_drift_and_without_runtime_identity()
    {
        var session = new PackLoadService().Load(Path.Combine(ReferencePacksRoot, "aether-circuit"), "en-US");
        var ids = session.Combatants.Select(x => x.Id).ToArray();
        var battle = BattleSession.Start(
            session,
            new BattleTeamSetup("player", [ids[0], ids[1], ids[2]], ids[0]),
            new BattleTeamSetup("rival", [ids[3], ids[4], ids[5]], ids[3]),
            new TacticalBattleOpponentStrategy(BattleAiProfile.Casual),
            seed: 900);
        var playbacks = PlayEnabledActionsInTurn(battle);
        var replay = battle.CaptureReplay();

        var result = NormalBattleService.RunMatchReplay(new PackLoadService().Load(Path.Combine(ReferencePacksRoot, "aether-circuit"), "en-US"), replay);

        Assert.Contains(replay.Steps, x => x.Manifest.StepKind == BattleReplayStepKind.Replacement);
        Assert.All(replay.Steps, x => Assert.Null(x.Manifest.CustomEffectRuntimeIdentity));
        Assert.True(result.MatchesManifest, Describe(result));
        Assert.Equal(Snapshot(playbacks[^1].TurnResult.State), Snapshot(result.FinalState));
    }

    private static BattleSession StartScriptedMatch(LoadedPackSession session)
    {
        return BattleSession.Start(
            session,
            new BattleTeamSetup("player", ["shade-weaver", "echo-mime", "sky-glider"], "shade-weaver"),
            new BattleTeamSetup("rival", ["cinder-kit", "relay-moth", "spark-imp"], "cinder-kit"),
            new TacticalBattleOpponentStrategy(BattleAiProfile.Casual),
            seed: 31);
    }

    private static BattleState StartingState(LoadedPackSession session)
    {
        return NormalBattleService.Create(
            session,
            new BattleTeamSetup("player", ["shade-weaver", "echo-mime", "sky-glider"], "shade-weaver"),
            new BattleTeamSetup("rival", ["cinder-kit", "relay-moth", "spark-imp"], "cinder-kit"),
            seed: 31).State;
    }

    private static BattleSession StartRecoveryMatch(LoadedPackSession session)
    {
        return BattleSession.Start(
            session,
            new BattleTeamSetup("player", ["shade-weaver", "bulwark-seed"], "shade-weaver"),
            new BattleTeamSetup("rival", ["bulwark-seed"], "bulwark-seed"),
            new FixedCommandStrategy(BattleCommand.UseTechnique("thorn-jab")),
            seed: 11,
            postTurnEffects: [TowerTrainingReserveRecoveryEffect.Instance]);
    }

    /// <summary>Plays the match to its end, cycling through the enabled technique and replacement actions.</summary>
    private static List<BattleTurnPlayback> PlayEnabledActionsInTurn(BattleSession battle)
    {
        var playbacks = new List<BattleTurnPlayback>();
        while (playbacks.Count < 80 && battle.ScreenState.Outcome.Kind == BattleOutcomeKind.InProgress)
        {
            var actions = battle.ScreenState.Actions.Where(x => x.IsEnabled && x.Kind is BattleActionKind.Technique or BattleActionKind.Replacement).ToArray();
            var action = actions[playbacks.Count % actions.Length];
            var command = action.Kind == BattleActionKind.Replacement
                ? BattleCommand.ReplaceWith(action.IncomingCombatantId!)
                : BattleCommand.UseTechnique(action.TechniqueId!);
            playbacks.Add(battle.ChooseCommand(command));
        }

        Assert.NotEqual(BattleOutcomeKind.InProgress, battle.ScreenState.Outcome.Kind);
        return playbacks;
    }

    private static string Snapshot(BattleState state)
    {
        var combatants = state.Combatants
            .OrderBy(x => x.Id, StringComparer.Ordinal)
            .Select(x => $"{x.Id}:{x.ArchetypeId}:{x.CurrentHealth}:{string.Join('+', x.Tokens.Select(t => $"{t.Id}/{t.Stacks}/{t.Duration}").Order(StringComparer.Ordinal))}");
        var actives = state.Sides.OrderBy(x => x.Id, StringComparer.Ordinal).Select(x => $"{x.Id}>{x.ActiveCombatantId}");
        var field = state.FieldTokens.Select(t => $"{t.Id}/{t.Stacks}/{t.Duration}").Order(StringComparer.Ordinal);
        return $"round {state.RoundNumber}; field {string.Join('+', field)}; {string.Join("; ", actives)}; {string.Join("; ", combatants)}";
    }

    private static string Describe(NormalBattleMatchReplayResult result)
    {
        return string.Join(", ", result.Steps.SelectMany((x, i) => x.Mismatches.Select(m => $"{i}:{m.Kind}")));
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Spritefury.Arena.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not find Spritefury.Arena.slnx.");
    }

    private sealed class FixedCommandStrategy(BattleCommand command) : IBattleOpponentStrategy
    {
        public BattleCommand ChooseCommand(BattleDecisionContext context) => command;

        public string ChooseReplacement(BattleDecisionContext context) => string.Empty;
    }
}
