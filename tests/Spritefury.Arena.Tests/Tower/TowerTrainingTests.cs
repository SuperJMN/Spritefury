
namespace Spritefury.Arena.Tests;

public sealed class TowerTrainingTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"spritefury-arena-training-{Guid.NewGuid():N}");

    public TowerTrainingTests()
    {
        Directory.CreateDirectory(root);
    }

    [Fact]
    public void Training_is_locked_until_two_consecutive_defeats_on_the_current_node()
    {
        var run = StartTowerRun();

        Assert.False(TowerTrainingService.CanStartTraining(run));

        run = LoseCurrentNode(run, encounterSeed: 11);

        Assert.False(TowerTrainingService.CanStartTraining(run));
        Assert.Equal(1, run.ConsecutiveDefeatsAtCurrentNode);

        run = LoseCurrentNode(run, encounterSeed: 12);

        Assert.True(TowerTrainingService.CanStartTraining(run));
        Assert.Equal(2, run.ConsecutiveDefeatsAtCurrentNode);
    }

    [Fact]
    public void Victory_or_advance_resets_the_training_unlock()
    {
        var run = StartTowerRun();
        run = LoseCurrentNode(run, encounterSeed: 11);
        run = LoseCurrentNode(run, encounterSeed: 12);

        Assert.True(TowerTrainingService.CanStartTraining(run));

        var victory = TowerRunService.ResolveBattle(run, TowerBattleOutcome.Victory);

        Assert.False(TowerTrainingService.CanStartTraining(victory.Run));
        Assert.Equal(0, victory.Run.ConsecutiveDefeatsAtCurrentNode);
    }

    [Fact]
    public void Battle_resolution_preserves_structured_summary_for_rewards()
    {
        var run = StartTowerRun();
        var encounter = TowerRunService.BeginEncounter(run, encounterSeed: 11);
        var summary = new TowerBattleSummary(
            TowerBattleOutcome.Victory,
            TurnCount: 4,
            [
                new TowerBattleParticipantSummary("spark-kit", "Spark Kit", TowerBattleSide.Player, false, 32, 100),
                new TowerBattleParticipantSummary("ember-moth", "Ember Moth", TowerBattleSide.Player, false, 100, 100),
                new TowerBattleParticipantSummary("glass-wisp", "Glass Wisp", TowerBattleSide.Player, true, 0, 100),
                new TowerBattleParticipantSummary("stone-bulwark", "Stone Bulwark", TowerBattleSide.Rival, true, 0, 100),
            ]);

        var resolution = TowerRunService.ResolveBattle(encounter.Run, summary);

        Assert.Same(summary, resolution.Summary);
        Assert.Equal(TowerBattleOutcome.Victory, resolution.Outcome);
        Assert.Equal(["stone-bulwark"], resolution.Summary.DefeatedRivalArchetypeIds);
        Assert.Equal(2, resolution.Summary.SurvivingPlayerCount);
        Assert.Equal(1, resolution.Summary.DefeatedPlayerCount);
        Assert.Equal(4, resolution.Summary.TurnCount);
        Assert.Equal(TowerRunService.NormalVictoryCoins, resolution.BaseCoins);
    }

    [Fact]
    public void First_floor_training_uses_the_deterministic_baseline_opponent_pool()
    {
        var run = StartTowerRun();
        var expected = run.Opponents
            .Take(run.PlayerTeam.Members.Count)
            .Select(opponent => opponent.Id)
            .ToArray();
        run = LoseCurrentNode(run, encounterSeed: 11);
        run = LoseCurrentNode(run, encounterSeed: 12);

        var candidates = TowerTrainingService.GetCandidates(run);

        Assert.Equal(expected, candidates.Select(candidate => candidate.ArchetypeId).ToArray());
        Assert.All(candidates, candidate =>
        {
            Assert.True(candidate.IsFallback);
            Assert.Equal(1, candidate.SourceFloor);
        });
    }

    [Fact]
    public void First_floor_training_uses_pack_safe_pool_when_catalog_declares_it()
    {
        var run = StartTowerRunWithCatalog("""
        {
          "id": "safe-training-tower",
          "training": {
            "safePool": [ "hammer-lynx", "moss-orb", "stone-bulwark" ]
          },
          "floors": [
            {
              "floor": 1,
              "steps": [
                { "kind": "normal", "pool": [ "future-one", "future-two" ] }
              ]
            }
          ]
        }
        """);
        run = LoseCurrentNode(run, encounterSeed: 11);
        run = LoseCurrentNode(run, encounterSeed: 12);

        var candidates = TowerTrainingService.GetCandidates(run);

        Assert.Equal(["hammer-lynx", "moss-orb", "stone-bulwark"], candidates.Select(candidate => candidate.ArchetypeId).ToArray());
        Assert.All(candidates, candidate =>
        {
            Assert.True(candidate.IsFallback);
            Assert.Equal(1, candidate.SourceFloor);
        });
    }

    [Fact]
    public void First_floor_training_does_not_fall_back_to_future_catalog_entries_without_safe_pool()
    {
        var run = StartTowerRunWithCatalog("""
        {
          "id": "future-only-training-tower",
          "floors": [
            {
              "floor": 2,
              "steps": [
                { "kind": "normal", "pool": [ "future-one", "future-two" ] }
              ]
            }
          ]
        }
        """, new TowerConfiguration(floorCount: 2, stepsPerFloor: 1));
        run = LoseCurrentNode(run, encounterSeed: 11);
        run = LoseCurrentNode(run, encounterSeed: 12);

        Assert.False(TowerTrainingService.CanStartTraining(run));
        Assert.Empty(TowerTrainingService.GetCandidates(run));
    }

    [Fact]
    public void Later_floor_training_uses_combatants_encountered_on_the_previous_floor()
    {
        var run = StartTowerRun(new TowerConfiguration(floorCount: 3, stepsPerFloor: 1));
        var floorOneEncounter = TowerRunService.BeginEncounter(run, encounterSeed: 21);
        var previousFloorRivals = floorOneEncounter.RivalTeam.ArchetypeIds.ToArray();
        run = TowerRunService.ResolveBattle(floorOneEncounter.Run, TowerBattleOutcome.Victory).Run;

        Assert.Equal(2, run.Floor);

        run = LoseCurrentNode(run, encounterSeed: 22);
        run = LoseCurrentNode(run, encounterSeed: 23);

        var candidates = TowerTrainingService.GetCandidates(run);

        Assert.Equal(
            previousFloorRivals.Order(StringComparer.OrdinalIgnoreCase).ToArray(),
            candidates.Select(candidate => candidate.ArchetypeId).Order(StringComparer.OrdinalIgnoreCase).ToArray());
        Assert.All(candidates, candidate =>
        {
            Assert.False(candidate.IsFallback);
            Assert.Equal(1, candidate.SourceFloor);
        });
    }

    [Fact]
    public void Later_floor_training_uses_previous_floor_templates_and_excludes_future_only_catalog_entries()
    {
        var run = StartTowerRunWithCatalog("""
        {
          "id": "future-filter-training-tower",
          "training": {
            "safePool": [ "hammer-lynx" ]
          },
          "floors": [
            {
              "floor": 1,
              "steps": [
                { "kind": "normal", "pool": [ "moss-orb" ] },
                { "kind": "boss", "pool": [ "stone-bulwark" ] }
              ]
            },
            {
              "floor": 2,
              "steps": [
                { "kind": "normal", "pool": [ "future-one" ] }
              ]
            },
            {
              "floor": 3,
              "steps": [
                { "kind": "normal", "pool": [ "future-two" ] }
              ]
            }
          ]
        }
        """, new TowerConfiguration(floorCount: 3, stepsPerFloor: 2));
        run = TowerRunService.CompleteFloor(run);
        run = LoseCurrentNode(run, encounterSeed: 11);
        run = LoseCurrentNode(run, encounterSeed: 12);

        var candidates = TowerTrainingService.GetCandidates(run);

        Assert.Equal(["moss-orb", "stone-bulwark", "hammer-lynx"], candidates.Select(candidate => candidate.ArchetypeId).ToArray());
        Assert.DoesNotContain(candidates, candidate => candidate.ArchetypeId.StartsWith("future", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(candidates, candidate => !candidate.IsFallback && candidate.SourceFloor == 1);
    }

    [Fact]
    public void Training_session_seed_is_reproducible_per_session_but_changes_with_fresh_host_seed()
    {
        var run = StartTowerRunWithCatalog("""
        {
          "id": "seed-training-tower",
          "training": {
            "safePool": [ "hammer-lynx", "moss-orb", "stone-bulwark", "river-monk" ]
          },
          "floors": [
            { "floor": 1 }
          ]
        }
        """);
        run = LoseCurrentNode(run, encounterSeed: 11);
        run = LoseCurrentNode(run, encounterSeed: 12);

        var first = TowerTrainingService.StartSession(run, encounterSeed: 31);
        var repeat = TowerTrainingService.StartSession(run, encounterSeed: 31);
        var fresh = TowerTrainingService.StartSession(run, encounterSeed: 32);

        Assert.Equal(first.NodeSeed, repeat.NodeSeed);
        Assert.Equal(first.SessionSeed, repeat.SessionSeed);
        Assert.NotEqual(first.SessionSeed, fresh.SessionSeed);
        Assert.Equal(
            first.RivalAgenda.Select(candidate => candidate.ArchetypeId).ToArray(),
            repeat.RivalAgenda.Select(candidate => candidate.ArchetypeId).ToArray());
        Assert.NotEqual(
            first.RivalAgenda.Select(candidate => candidate.ArchetypeId).ToArray(),
            fresh.RivalAgenda.Select(candidate => candidate.ArchetypeId).ToArray());
        Assert.Equal(
            TowerTrainingService.BeginNextRound(first).RivalTeam.ArchetypeIds,
            TowerTrainingService.BeginNextRound(repeat).RivalTeam.ArchetypeIds);
    }

    [Fact]
    public void Training_agenda_avoids_repeating_the_cycle_boundary_rival_when_pool_has_alternatives()
    {
        var run = StartTowerRunWithCatalog("""
        {
          "id": "cycle-training-tower",
          "training": {
            "safePool": [ "hammer-lynx", "moss-orb" ]
          },
          "floors": [
            { "floor": 1 }
          ]
        }
        """);
        run = LoseCurrentNode(run, encounterSeed: 11);
        run = LoseCurrentNode(run, encounterSeed: 12);

        var session = TowerTrainingService.StartSession(run, encounterSeed: 31);
        var agenda = session.RivalAgenda.Select(candidate => candidate.ArchetypeId).ToArray();

        for (var i = 1; i < agenda.Length; i++)
        {
            Assert.False(
                string.Equals(agenda[i - 1], agenda[i], StringComparison.OrdinalIgnoreCase),
                $"Agenda repeated '{agenda[i]}' at index {i}.");
        }
    }

    [Fact]
    public void Training_round_uses_full_player_team_against_one_rival()
    {
        var run = StartTowerRun();
        run = LoseCurrentNode(run, encounterSeed: 11);
        run = LoseCurrentNode(run, encounterSeed: 12);
        var encounteredBefore = run.EncounteredRivals.ToArray();

        var training = TowerTrainingService.BeginTraining(run, encounterSeed: 31);

        Assert.Equal(["spark-kit", "ember-moth", "glass-wisp"], training.PlayerTeam.ArchetypeIds);
        var rival = Assert.Single(training.RivalTeam.Members);
        Assert.Equal(rival.ArchetypeId, training.RivalTeam.InitialArchetypeId);
        Assert.Equal(encounteredBefore, training.Run.EncounteredRivals);
    }

    [Fact]
    public void Training_session_uses_selected_tower_team_and_falls_back_to_run_team()
    {
        var run = StartTowerRun();
        run = LoseCurrentNode(run, encounterSeed: 11);
        run = LoseCurrentNode(run, encounterSeed: 12);
        var selectedTeam = new BattleTeamSetup(
            "player",
            [
                run.PlayerTeam.Members.Single(x => x.ArchetypeId == "ember-moth"),
                run.PlayerTeam.Members.Single(x => x.ArchetypeId == "glass-wisp"),
                run.PlayerTeam.Members.Single(x => x.ArchetypeId == "spark-kit"),
            ],
            "ember-moth");

        var selectedSession = TowerTrainingService.StartSession(run, encounterSeed: 31, selectedTeam);
        var fallbackSession = TowerTrainingService.StartSession(run, encounterSeed: 31);

        Assert.Equal(["ember-moth", "glass-wisp", "spark-kit"], selectedSession.PlayerTeam.ArchetypeIds);
        Assert.Equal("ember-moth", selectedSession.PlayerTeam.InitialArchetypeId);
        Assert.Equal(run.PlayerTeam.ArchetypeIds, fallbackSession.PlayerTeam.ArchetypeIds);
        Assert.Equal(run.PlayerTeam.InitialArchetypeId, fallbackSession.PlayerTeam.InitialArchetypeId);
    }

    [Fact]
    public void Training_rival_level_uses_selected_team_average_and_endurance_offsets()
    {
        var run = StartScaledTowerRun();
        run = LoseCurrentNode(run, encounterSeed: 11);
        run = LoseCurrentNode(run, encounterSeed: 12);
        var session = TowerTrainingService.StartSession(run, encounterSeed: 31);
        var expectedLevels = TowerTrainingService.RivalLevelOffsets
            .Select(offset => 52 + offset)
            .ToArray();

        for (var i = 0; i < TowerTrainingService.MaxVictories; i++)
        {
            var training = TowerTrainingService.BeginNextRound(session);
            var rival = Assert.Single(training.RivalTeam.Members);

            Assert.Equal(expectedLevels[i], rival.LevelOverride);
            var battle = BattleSession.Start(run.Session, training.PlayerTeam, training.RivalTeam, seed: training.Seed);
            Assert.Equal(expectedLevels[i], battle.ScreenState.Enemy.Level);

            session = TowerTrainingService.ResolveBattle(training.Session, TowerBattleOutcome.Victory).Session;
        }
    }

    [Fact]
    public void Training_carryover_heals_living_members_and_starts_next_round_with_next_living_lead()
    {
        var run = StartTowerRunWithCarryoverPack();
        run = LoseCurrentNode(run, encounterSeed: 11);
        run = LoseCurrentNode(run, encounterSeed: 12);
        var training = TowerTrainingService.BeginTraining(run, encounterSeed: 31);
        var carried = new BattleTeamCarryover([
            new BattleCombatantCarryover(
                "spark-kit",
                currentHealth: 0,
                maximumHealth: 100,
                techniqueResources: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                {
                    ["jab"] = 1,
                },
                tokens: [new BattleCarryoverToken("focus", stacks: 1, duration: 2)],
                statStages: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                {
                    ["attack"] = 4,
                }),
            new BattleCombatantCarryover(
                "ember-moth",
                currentHealth: 40,
                maximumHealth: 100,
                techniqueResources: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                {
                    ["jab"] = 2,
                },
                tokens:
                [
                    new BattleCarryoverToken("focus", stacks: 1, duration: 2),
                    new BattleCarryoverToken("guarded", stacks: 1, duration: 2),
                ],
                statStages: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                {
                    ["attack"] = 3,
                    ["speed"] = -3,
                }),
            new BattleCombatantCarryover(
                "glass-wisp",
                currentHealth: 100,
                maximumHealth: 100,
                techniqueResources: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                {
                    ["jab"] = 6,
                },
                tokens: [],
                statStages: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)),
        ]);

        var checkpoint = TowerTrainingService.ResolveBattle(training.Session, TowerBattleOutcome.Victory, carried);
        var nextRound = TowerTrainingService.BeginNextRound(checkpoint.Session);
        var battle = BattleSession.Start(
            run.Session,
            nextRound.PlayerTeam,
            nextRound.RivalTeam,
            seed: nextRound.Seed,
            playerCarryover: nextRound.Session.PlayerCarryover);

        Assert.Equal("ember-moth", nextRound.PlayerTeam.InitialArchetypeId);
        Assert.Equal("ember-moth", battle.ScreenState.Player.ArchetypeId);
        Assert.Equal(50, battle.ScreenState.Player.CurrentHealth);
        Assert.Contains(battle.ScreenState.Player.Tokens, token => token.Id == "focus" && token.Duration == 1);
        Assert.DoesNotContain(battle.ScreenState.Player.Tokens, token => token.Id == "guarded");
        Assert.Equal(
            ["attack:2", "speed:-2"],
            battle.ScreenState.Player.StatStages.Select(x => $"{x.StatId}:{x.Stage}").ToArray());
        var action = Assert.Single(battle.ScreenState.Actions, x => x.TechniqueId == "jab");
        Assert.Equal(3, action.Resource?.Current);
        Assert.Equal(0, battle.ScreenState.PlayerSide.Team.Single(x => x.ArchetypeId == "spark-kit").CurrentHealth);

        var secondCheckpoint = TowerTrainingService.ResolveBattle(
            nextRound.Session,
            TowerBattleOutcome.Victory,
            nextRound.Session.PlayerCarryover);

        Assert.Empty(secondCheckpoint.Session.PlayerCarryover.Find("ember-moth")?.Tokens ?? []);
    }

    [Fact]
    public void Training_next_round_keeps_the_currently_selected_living_player()
    {
        var run = StartTowerRun();
        run = LoseCurrentNode(run, encounterSeed: 11);
        run = LoseCurrentNode(run, encounterSeed: 12);
        var training = TowerTrainingService.BeginTraining(run, encounterSeed: 31);
        var battle = BattleSession.Start(
            run.Session,
            training.PlayerTeam,
            training.RivalTeam,
            seed: training.Seed,
            playerCarryover: training.Session.PlayerCarryover);
        var selected = battle.ScreenState.PlayerSide.Team.Single(x => x.ArchetypeId == "ember-moth");

        battle.ChooseCommand(BattleCommand.SwitchTo(selected.BattleId));
        battle.ChooseAction("jab");
        Assert.Equal(BattleOutcomeKind.PlayerWon, battle.ScreenState.Outcome.Kind);
        var checkpoint = TowerTrainingService.ResolveBattle(
            training.Session,
            TowerBattleOutcome.Victory,
            battle.CapturePlayerTeamCarryover(TowerTrainingCarryoverPolicy.CarryoverTokenTag));
        var nextRound = TowerTrainingService.BeginNextRound(checkpoint.Session);

        Assert.Equal("ember-moth", nextRound.PlayerTeam.InitialArchetypeId);
        var nextBattle = BattleSession.Start(
            run.Session,
            nextRound.PlayerTeam,
            nextRound.RivalTeam,
            seed: nextRound.Seed,
            playerCarryover: nextRound.Session.PlayerCarryover);
        Assert.Equal("ember-moth", nextBattle.ScreenState.Player.ArchetypeId);
    }

    [Fact]
    public void Training_battle_recovers_living_player_reserves_after_non_terminal_turns()
    {
        WriteReserveRecoveryPack(root);
        var session = new PackLoadService().Load(root);
        var playerTeam = new BattleTeamSetup(
            "player",
            [
                new BattleTeamMemberSetup("spark-kit"),
                new BattleTeamMemberSetup("ember-moth"),
                new BattleTeamMemberSetup("glass-wisp"),
            ],
            "spark-kit");
        var rivalTeam = new BattleTeamSetup("rival", [new BattleTeamMemberSetup("stone-bulwark")], "stone-bulwark");
        var carryover = new BattleTeamCarryover([
            new BattleCombatantCarryover("spark-kit", currentHealth: 100, maximumHealth: 100),
            new BattleCombatantCarryover("ember-moth", currentHealth: 40, maximumHealth: 100),
            new BattleCombatantCarryover("glass-wisp", currentHealth: 0, maximumHealth: 100),
        ]);
        var battle = BattleSession.Start(
            session,
            playerTeam,
            rivalTeam,
            seed: 7,
            playerCarryover: carryover,
            postTurnEffects: [TowerTrainingReserveRecoveryEffect.Instance]);

        battle.ChooseAction("jab");

        Assert.Equal(BattleOutcomeKind.InProgress, battle.ScreenState.Outcome.Kind);
        Assert.Equal(43, battle.ScreenState.PlayerSide.Team.Single(x => x.ArchetypeId == "ember-moth").CurrentHealth);
        Assert.Equal(0, battle.ScreenState.PlayerSide.Team.Single(x => x.ArchetypeId == "glass-wisp").CurrentHealth);
    }

    [Fact]
    public void Training_rewards_follow_the_endurance_sequence()
    {
        var rewards = Enumerable.Range(1, TowerTrainingService.MaxVictories)
            .Select(TowerTrainingService.GetRewardForVictory)
            .ToArray();

        Assert.Equal([3, 3, 4, 3, 3, 4, 3, 3, 4], rewards);
        Assert.Equal(30, rewards.Sum());
        Assert.Equal(15, TowerTrainingService.GetDefeatPayout(30));
    }

    [Fact]
    public void Training_victory_creates_checkpoint_without_paying_until_cash_out()
    {
        var run = StartTowerRun();
        run = LoseCurrentNode(run, encounterSeed: 11);
        run = LoseCurrentNode(run, encounterSeed: 12);
        var floorBefore = run.Floor;
        var stepBefore = run.StepIndex;
        var encounterCountBefore = run.EncounterCount;
        var coinsBefore = run.Coins;

        var training = TowerTrainingService.BeginTraining(run, encounterSeed: 31);
        var checkpoint = TowerTrainingService.ResolveBattle(training.Session, TowerBattleOutcome.Victory);

        Assert.Equal(floorBefore, training.Run.Floor);
        Assert.Equal(stepBefore, training.Run.StepIndex);
        Assert.Equal(encounterCountBefore, training.Run.EncounterCount);
        Assert.Equal(TowerTrainingEndReason.Checkpoint, checkpoint.EndReason);
        Assert.Equal(TowerBattleOutcome.Victory, checkpoint.Outcome);
        Assert.Equal(1, checkpoint.Victories);
        Assert.Equal(3, checkpoint.LastReward);
        Assert.Equal(3, checkpoint.Bank);
        Assert.Equal(0, checkpoint.CoinsPaid);
        Assert.Equal(0, checkpoint.CoinsAwarded);
        Assert.Equal(coinsBefore, checkpoint.Run.Coins);
        Assert.False(checkpoint.Session.IsFinished);

        var retired = TowerTrainingService.Retire(checkpoint.Session);

        Assert.Equal(TowerTrainingEndReason.Retired, retired.EndReason);
        Assert.Equal(3, retired.CoinsPaid);
        Assert.Equal(coinsBefore + 3, retired.Run.Coins);
        Assert.Equal(floorBefore, retired.Run.Floor);
        Assert.Equal(stepBefore, retired.Run.StepIndex);
        Assert.False(TowerTrainingService.CanStartTraining(retired.Run));
        Assert.Equal(1, retired.Run.ConsecutiveDefeatsAtCurrentNode);
        Assert.Equal(floorBefore, retired.Run.DefeatStreakFloor);
        Assert.Equal(stepBefore, retired.Run.DefeatStreakStepIndex);
    }

    [Fact]
    public void Finishing_training_requires_one_retry_defeat_to_reunlock_while_victory_resets_counter_to_zero()
    {
        var run = StartTowerRun();
        run = LoseCurrentNode(run, encounterSeed: 11);
        run = LoseCurrentNode(run, encounterSeed: 12);
        var training = TowerTrainingService.BeginTraining(run, encounterSeed: 31);
        var checkpoint = TowerTrainingService.ResolveBattle(training.Session, TowerBattleOutcome.Victory);
        var afterTraining = TowerTrainingService.Retire(checkpoint.Session).Run;

        Assert.False(TowerTrainingService.CanStartTraining(afterTraining));
        Assert.Equal(1, afterTraining.ConsecutiveDefeatsAtCurrentNode);

        // One legitimate retry defeat on the same node re-unlocks training
        var afterRetryDefeat = LoseCurrentNode(afterTraining, encounterSeed: 32);
        Assert.True(TowerTrainingService.CanStartTraining(afterRetryDefeat));
        Assert.Equal(2, afterRetryDefeat.ConsecutiveDefeatsAtCurrentNode);

        // Winning the node resets the defeat counter cleanly to 0
        var afterWin = TowerRunService.ResolveBattle(afterTraining, TowerBattleOutcome.Victory).Run;
        Assert.False(TowerTrainingService.CanStartTraining(afterWin));
        Assert.Equal(0, afterWin.ConsecutiveDefeatsAtCurrentNode);
    }

    [Fact]
    public void Training_defeat_pays_half_bank_without_advancing_tower_progress()
    {
        var run = StartTowerRun();
        run = LoseCurrentNode(run, encounterSeed: 11);
        run = LoseCurrentNode(run, encounterSeed: 12);
        var coinsBefore = run.Coins;
        var defeatCountBefore = run.DefeatCount;
        var floorBefore = run.Floor;
        var stepBefore = run.StepIndex;
        var encounterCountBefore = run.EncounterCount;

        var training = TowerTrainingService.BeginTraining(run, encounterSeed: 31);
        var checkpoint = TowerTrainingService.ResolveBattle(training.Session, TowerBattleOutcome.Victory);
        var defeat = TowerTrainingService.ResolveBattle(checkpoint.Session, TowerBattleOutcome.Defeat);

        Assert.Equal(TowerTrainingEndReason.Defeated, defeat.EndReason);
        Assert.Equal(TowerBattleOutcome.Defeat, defeat.Outcome);
        Assert.Equal(1, defeat.CoinsPaid);
        Assert.Equal(1, defeat.CoinsAwarded);
        Assert.Equal(3, defeat.Bank);
        Assert.Equal(coinsBefore + 1, defeat.Run.Coins);
        Assert.Equal(floorBefore, defeat.Run.Floor);
        Assert.Equal(stepBefore, defeat.Run.StepIndex);
        Assert.Equal(encounterCountBefore, defeat.Run.EncounterCount);
        Assert.Equal(defeatCountBefore, defeat.Run.DefeatCount);
        Assert.False(TowerTrainingService.CanStartTraining(defeat.Run));
    }

    [Fact]
    public void Perfect_training_run_pays_full_bank_and_prevents_a_tenth_round()
    {
        var run = StartTowerRun();
        run = LoseCurrentNode(run, encounterSeed: 11);
        run = LoseCurrentNode(run, encounterSeed: 12);
        var coinsBefore = run.Coins;
        var session = TowerTrainingService.StartSession(run, encounterSeed: 31);
        TowerTrainingResolution resolution = null!;

        for (var i = 0; i < TowerTrainingService.MaxVictories; i++)
        {
            var training = TowerTrainingService.BeginNextRound(session);
            resolution = TowerTrainingService.ResolveBattle(training.Session, TowerBattleOutcome.Victory);
            session = resolution.Session;
        }

        Assert.Equal(TowerTrainingEndReason.Completed, resolution.EndReason);
        Assert.True(resolution.Session.IsFinished);
        Assert.Equal(TowerTrainingService.MaxVictories, resolution.Victories);
        Assert.Equal(30, resolution.Bank);
        Assert.Equal(30, resolution.CoinsPaid);
        Assert.Equal(coinsBefore + 30, resolution.Run.Coins);
        Assert.False(TowerTrainingService.CanStartTraining(resolution.Run));
        Assert.Throws<InvalidOperationException>(() => TowerTrainingService.BeginNextRound(resolution.Session));
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private TowerRunState StartTowerRun(TowerConfiguration? configuration = null)
    {
        WriteTrainingPack(root);
        var session = new PackLoadService().Load(root);
        var playerTeam = new BattleTeamSetup(
            "player",
            [
                new BattleTeamMemberSetup("spark-kit"),
                new BattleTeamMemberSetup("ember-moth"),
                new BattleTeamMemberSetup("glass-wisp"),
            ],
            "spark-kit");

        return TowerRunService.Start(session, playerTeam, seed: 4, configuration);
    }

    private TowerRunState StartTowerRunWithCatalog(string catalogJson, TowerConfiguration? configuration = null)
    {
        WriteTrainingPack(root);
        WriteTowerCatalog(root, catalogJson);
        var session = new PackLoadService().Load(root);
        var playerTeam = new BattleTeamSetup(
            "player",
            [
                new BattleTeamMemberSetup("spark-kit"),
                new BattleTeamMemberSetup("ember-moth"),
                new BattleTeamMemberSetup("glass-wisp"),
            ],
            "spark-kit");

        return TowerRunService.Start(session, playerTeam, seed: 4, configuration);
    }

    private TowerRunState StartTowerRunWithCarryoverPack()
    {
        WriteCarryoverPack(root);
        var session = new PackLoadService().Load(root);
        var playerTeam = new BattleTeamSetup(
            "player",
            [
                new BattleTeamMemberSetup("spark-kit"),
                new BattleTeamMemberSetup("ember-moth"),
                new BattleTeamMemberSetup("glass-wisp"),
            ],
            "spark-kit");

        return TowerRunService.Start(session, playerTeam, seed: 4);
    }

    private TowerRunState StartScaledTowerRun()
    {
        WriteScaledTrainingPack(root);
        var session = new PackLoadService().Load(root);
        var playerTeam = new BattleTeamSetup(
            "player",
            [
                new BattleTeamMemberSetup("spark-kit", "default", levelOverride: 50),
                new BattleTeamMemberSetup("ember-moth", "default", levelOverride: 52),
                new BattleTeamMemberSetup("glass-wisp", "default", levelOverride: 54),
            ],
            "spark-kit");

        return TowerRunService.Start(session, playerTeam, seed: 4);
    }

    private static TowerRunState LoseCurrentNode(TowerRunState run, int encounterSeed)
    {
        var encounter = TowerRunService.BeginEncounter(run, encounterSeed);
        return TowerRunService.ResolveBattle(encounter.Run, TowerBattleOutcome.Defeat).Run;
    }

    private static void WritePack(string directory, string json)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "pack.json"), json);
    }

    private static void WriteTowerCatalog(string directory, string json)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "arena.tower.json"), json);
    }

    private static void WriteTrainingPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "arena-training",
          "ruleset": {
            "id": "arena-training",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "default": "defense" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "affinities": [
              { "id": "neutral" }
            ],
            "techniques": [
              {
                "id": "jab",
                "displayName": "Jab",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 20,
                "accuracy": 100
              }
            ],
            "combatants": [
              { "id": "spark-kit", "displayName": "Spark Kit", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 120, "defense": 50, "speed": 30 }, "techniqueIds": [ "jab" ] },
              { "id": "ember-moth", "displayName": "Ember Moth", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 120, "defense": 50, "speed": 29 }, "techniqueIds": [ "jab" ] },
              { "id": "glass-wisp", "displayName": "Glass Wisp", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 120, "defense": 50, "speed": 28 }, "techniqueIds": [ "jab" ] },
              { "id": "hammer-lynx", "displayName": "Hammer Lynx", "affinityIds": [ "neutral" ], "stats": { "hp": 20, "attack": 1, "defense": 0, "speed": 7 }, "techniqueIds": [ "jab" ] },
              { "id": "moss-orb", "displayName": "Moss Orb", "affinityIds": [ "neutral" ], "stats": { "hp": 20, "attack": 1, "defense": 0, "speed": 6 }, "techniqueIds": [ "jab" ] },
              { "id": "stone-bulwark", "displayName": "Stone Bulwark", "affinityIds": [ "neutral" ], "stats": { "hp": 20, "attack": 1, "defense": 0, "speed": 5 }, "techniqueIds": [ "jab" ] },
              { "id": "river-monk", "displayName": "River Monk", "affinityIds": [ "neutral" ], "stats": { "hp": 20, "attack": 1, "defense": 0, "speed": 4 }, "techniqueIds": [ "jab" ] },
              { "id": "wind-imp", "displayName": "Wind Imp", "affinityIds": [ "neutral" ], "stats": { "hp": 20, "attack": 1, "defense": 0, "speed": 3 }, "techniqueIds": [ "jab" ] },
              { "id": "cinder-bot", "displayName": "Cinder Bot", "affinityIds": [ "neutral" ], "stats": { "hp": 20, "attack": 1, "defense": 0, "speed": 2 }, "techniqueIds": [ "jab" ] }
            ]
          }
        }
        """);
    }

    private static void WriteScaledTrainingPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "arena-training-scaled",
          "ruleset": {
            "id": "arena-training-scaled",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "default": "defense" }
            },
            "damageModel": {
              "kind": "levelScaled",
              "defaultLevel": 50,
              "levelStatId": "level"
            },
            "statDerivation": {
              "kind": "scaled",
              "levelStatId": "level",
              "defaultLevel": 50,
              "defaultIndividualValue": 31,
              "healthLevelBonus": 10,
              "otherStatBonus": 5
            },
            "affinities": [
              { "id": "neutral" }
            ],
            "techniques": [
              {
                "id": "jab",
                "displayName": "Jab",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 20,
                "accuracy": 100
              }
            ],
            "combatants": [
              { "id": "spark-kit", "displayName": "Spark Kit", "affinityIds": [ "neutral" ], "stats": { "level": 50, "hp": 100, "attack": 30, "defense": 20, "speed": 25 }, "baseStats": { "hp": 35, "attack": 55, "defense": 40, "speed": 90 }, "techniqueIds": [ "jab" ], "presets": [ { "id": "default", "displayName": "Default", "techniqueIds": [ "jab" ], "level": 50 } ] },
              { "id": "ember-moth", "displayName": "Ember Moth", "affinityIds": [ "neutral" ], "stats": { "level": 50, "hp": 100, "attack": 30, "defense": 20, "speed": 24 }, "baseStats": { "hp": 35, "attack": 55, "defense": 40, "speed": 80 }, "techniqueIds": [ "jab" ], "presets": [ { "id": "default", "displayName": "Default", "techniqueIds": [ "jab" ], "level": 50 } ] },
              { "id": "glass-wisp", "displayName": "Glass Wisp", "affinityIds": [ "neutral" ], "stats": { "level": 50, "hp": 100, "attack": 30, "defense": 20, "speed": 23 }, "baseStats": { "hp": 35, "attack": 55, "defense": 40, "speed": 70 }, "techniqueIds": [ "jab" ], "presets": [ { "id": "default", "displayName": "Default", "techniqueIds": [ "jab" ], "level": 50 } ] },
              { "id": "hammer-lynx", "displayName": "Hammer Lynx", "affinityIds": [ "neutral" ], "stats": { "level": 50, "hp": 100, "attack": 20, "defense": 15, "speed": 10 }, "baseStats": { "hp": 70, "attack": 40, "defense": 65, "speed": 20 }, "techniqueIds": [ "jab" ], "presets": [ { "id": "default", "displayName": "Default", "techniqueIds": [ "jab" ], "level": 50 } ] },
              { "id": "moss-orb", "displayName": "Moss Orb", "affinityIds": [ "neutral" ], "stats": { "level": 50, "hp": 100, "attack": 20, "defense": 15, "speed": 9 }, "baseStats": { "hp": 70, "attack": 40, "defense": 65, "speed": 19 }, "techniqueIds": [ "jab" ], "presets": [ { "id": "default", "displayName": "Default", "techniqueIds": [ "jab" ], "level": 50 } ] },
              { "id": "stone-bulwark", "displayName": "Stone Bulwark", "affinityIds": [ "neutral" ], "stats": { "level": 50, "hp": 100, "attack": 20, "defense": 15, "speed": 8 }, "baseStats": { "hp": 70, "attack": 40, "defense": 65, "speed": 18 }, "techniqueIds": [ "jab" ], "presets": [ { "id": "default", "displayName": "Default", "techniqueIds": [ "jab" ], "level": 50 } ] }
            ]
          }
        }
        """);
    }

    private static void WriteCarryoverPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "arena-training-carryover",
          "ruleset": {
            "id": "arena-training-carryover",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "default": "defense" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "affinities": [
              { "id": "neutral" }
            ],
            "tokens": [
              { "id": "focus", "scope": "combatant", "tags": [ "training:carryover", "training:soften" ] },
              { "id": "guarded", "scope": "combatant", "tags": [ "volatile" ] }
            ],
            "techniques": [
              {
                "id": "jab",
                "displayName": "Jab",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 20,
                "accuracy": 100,
                "baseResource": 6,
                "resourceCost": 1
              }
            ],
            "combatants": [
              { "id": "spark-kit", "displayName": "Spark Kit", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 120, "defense": 50, "speed": 30 }, "techniqueIds": [ "jab" ] },
              { "id": "ember-moth", "displayName": "Ember Moth", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 120, "defense": 50, "speed": 29 }, "techniqueIds": [ "jab" ] },
              { "id": "glass-wisp", "displayName": "Glass Wisp", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 120, "defense": 50, "speed": 28 }, "techniqueIds": [ "jab" ] },
              { "id": "hammer-lynx", "displayName": "Hammer Lynx", "affinityIds": [ "neutral" ], "stats": { "hp": 20, "attack": 1, "defense": 0, "speed": 7 }, "techniqueIds": [ "jab" ] },
              { "id": "moss-orb", "displayName": "Moss Orb", "affinityIds": [ "neutral" ], "stats": { "hp": 20, "attack": 1, "defense": 0, "speed": 6 }, "techniqueIds": [ "jab" ] },
              { "id": "stone-bulwark", "displayName": "Stone Bulwark", "affinityIds": [ "neutral" ], "stats": { "hp": 20, "attack": 1, "defense": 0, "speed": 5 }, "techniqueIds": [ "jab" ] },
              { "id": "river-monk", "displayName": "River Monk", "affinityIds": [ "neutral" ], "stats": { "hp": 20, "attack": 1, "defense": 0, "speed": 4 }, "techniqueIds": [ "jab" ] },
              { "id": "wind-imp", "displayName": "Wind Imp", "affinityIds": [ "neutral" ], "stats": { "hp": 20, "attack": 1, "defense": 0, "speed": 3 }, "techniqueIds": [ "jab" ] },
              { "id": "cinder-bot", "displayName": "Cinder Bot", "affinityIds": [ "neutral" ], "stats": { "hp": 20, "attack": 1, "defense": 0, "speed": 2 }, "techniqueIds": [ "jab" ] }
            ]
          }
        }
        """);
    }

    private static void WriteReserveRecoveryPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "arena-training-reserve-recovery",
          "ruleset": {
            "id": "arena-training-reserve-recovery",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "default": "defense" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "affinities": [
              { "id": "neutral" }
            ],
            "techniques": [
              {
                "id": "jab",
                "displayName": "Jab",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 1,
                "accuracy": 100
              }
            ],
            "combatants": [
              { "id": "spark-kit", "displayName": "Spark Kit", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 1, "defense": 50, "speed": 30 }, "techniqueIds": [ "jab" ] },
              { "id": "ember-moth", "displayName": "Ember Moth", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 1, "defense": 50, "speed": 29 }, "techniqueIds": [ "jab" ] },
              { "id": "glass-wisp", "displayName": "Glass Wisp", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 1, "defense": 50, "speed": 28 }, "techniqueIds": [ "jab" ] },
              { "id": "stone-bulwark", "displayName": "Stone Bulwark", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 1, "defense": 50, "speed": 7 }, "techniqueIds": [ "jab" ] }
            ]
          }
        }
        """);
    }
}
