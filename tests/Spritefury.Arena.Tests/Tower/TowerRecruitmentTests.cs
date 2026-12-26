
namespace Spritefury.Arena.Tests;

public sealed class TowerRecruitmentTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"spritefury-arena-recruitment-{Guid.NewGuid():N}");

    public TowerRecruitmentTests()
    {
        Directory.CreateDirectory(root);
    }

    [Fact]
    public void Recruitment_rejects_candidate_that_would_make_next_encounter_unplayable()
    {
        var run = StartTowerRun(minimalRoster: true);

        Assert.Equal(3, run.Opponents.Count);
        Assert.True(TowerRunService.CanBeginEncounter(run));

        var encounter = TowerRunService.BeginEncounter(run, encounterSeed: 11);
        var resolved = TowerRunService.ResolveBattle(encounter, TowerBattleOutcome.Victory).Run;
        var fundedRun = resolved with { Coins = TowerRecruitmentService.RecruitCost };
        var candidate = TowerRecruitmentService.GetCandidates(fundedRun)[0];
        var playerTeamBefore = fundedRun.PlayerTeam;
        var reserveBefore = fundedRun.ReserveMembers.ToArray();
        var opponentsBefore = fundedRun.Opponents.ToArray();

        Assert.Equal(3, encounter.RivalTeam.Members.Count);
        Assert.False(TowerRecruitmentService.CanRecruit(fundedRun, candidate));
        var exception = Assert.Throws<InvalidOperationException>(() => TowerRecruitmentService.Recruit(fundedRun, candidate));

        Assert.Contains("rival", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Same(playerTeamBefore, fundedRun.PlayerTeam);
        Assert.Equal(reserveBefore, fundedRun.ReserveMembers);
        Assert.Equal(opponentsBefore, fundedRun.Opponents);
        Assert.True(TowerRunService.CanBeginEncounter(fundedRun));
    }

    [Fact]
    public void Candidates_come_from_defeated_rivals_and_exclude_owned_roster_members()
    {
        var run = StartTowerRun();

        Assert.Empty(TowerRecruitmentService.GetCandidates(run));

        var encounter = TowerRunService.BeginEncounter(run, encounterSeed: 11);
        // Entering battle alone must NOT unlock any recruit candidates before defeating them.
        Assert.Empty(TowerRecruitmentService.GetCandidates(encounter.Run));

        var resolvedRun = TowerRunService.ResolveBattle(encounter, TowerBattleOutcome.Victory).Run;
        var candidates = TowerRecruitmentService.GetCandidates(resolvedRun);

        Assert.Equal(
            encounter.RivalTeam.ArchetypeIds.Order(StringComparer.OrdinalIgnoreCase).ToArray(),
            candidates.Select(x => x.ArchetypeId).Order(StringComparer.OrdinalIgnoreCase).ToArray());
        Assert.All(candidates, candidate =>
        {
            Assert.Equal(encounter.Run.Floor, candidate.SourceFloor);
            Assert.Equal(encounter.Run.StepNumber, candidate.SourceStepNumber);
            Assert.Equal(TowerRecruitmentService.RecruitCost, candidate.Cost);
        });

        var recruited = candidates[0];
        var purchase = TowerRecruitmentService.Recruit(
            resolvedRun with { Coins = TowerRecruitmentService.RecruitCost },
            recruited);

        Assert.DoesNotContain(
            TowerRecruitmentService.GetCandidates(purchase.Run),
            candidate => string.Equals(candidate.ArchetypeId, recruited.ArchetypeId, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(
            purchase.Run.ReserveMembers,
            member => string.Equals(member.ArchetypeId, recruited.ArchetypeId, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(
            purchase.Run.PlayerTeam.Members,
            member => string.Equals(member.ArchetypeId, recruited.ArchetypeId, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Forfeit_and_zero_ko_defeat_do_not_record_rivals_while_partial_ko_defeat_records_only_defeated_rivals()
    {
        var run = StartTowerRun();

        var forfeitEncounter = TowerRunService.BeginEncounter(run, encounterSeed: 11);
        var forfeitSummary = new TowerBattleSummary(
            TowerBattleOutcome.Forfeit,
            TurnCount: 1,
            [
                new TowerBattleParticipantSummary(
                    forfeitEncounter.RivalTeam.ArchetypeIds[0],
                    "Rival 1",
                    TowerBattleSide.Rival,
                    IsDefeated: true,
                    CurrentHealth: 0,
                    MaximumHealth: 20),
            ]);
        var afterForfeit = TowerRunService.ResolveBattle(forfeitEncounter, forfeitSummary).Run;
        Assert.Empty(afterForfeit.EncounteredRivals);
        Assert.Empty(TowerRecruitmentService.GetCandidates(afterForfeit));

        var zeroKoEncounter = TowerRunService.BeginEncounter(afterForfeit, encounterSeed: 12);
        var zeroKoSummary = new TowerBattleSummary(
            TowerBattleOutcome.Defeat,
            TurnCount: 2,
            zeroKoEncounter.RivalTeam.ArchetypeIds
                .Select(id => new TowerBattleParticipantSummary(id, id, TowerBattleSide.Rival, IsDefeated: false, CurrentHealth: 20, MaximumHealth: 20))
                .ToArray());
        var afterZeroKoDefeat = TowerRunService.ResolveBattle(zeroKoEncounter, zeroKoSummary).Run;
        Assert.Empty(afterZeroKoDefeat.EncounteredRivals);
        Assert.Empty(TowerRecruitmentService.GetCandidates(afterZeroKoDefeat));

        var partialKoEncounter = TowerRunService.BeginEncounter(afterZeroKoDefeat, encounterSeed: 13);
        var defeatedRivalId = partialKoEncounter.RivalTeam.ArchetypeIds[0];
        var survivingRivalId = partialKoEncounter.RivalTeam.ArchetypeIds[1];
        var partialSummary = new TowerBattleSummary(
            TowerBattleOutcome.Defeat,
            TurnCount: 3,
            [
                new TowerBattleParticipantSummary(defeatedRivalId, defeatedRivalId, TowerBattleSide.Rival, IsDefeated: true, CurrentHealth: 0, MaximumHealth: 20),
                new TowerBattleParticipantSummary(survivingRivalId, survivingRivalId, TowerBattleSide.Rival, IsDefeated: false, CurrentHealth: 20, MaximumHealth: 20),
            ]);
        var afterPartialDefeat = TowerRunService.ResolveBattle(partialKoEncounter, partialSummary).Run;

        var candidate = Assert.Single(TowerRecruitmentService.GetCandidates(afterPartialDefeat));
        Assert.Equal(defeatedRivalId, candidate.ArchetypeId);
    }

    [Fact]
    public void Recruited_high_floor_rival_level_is_capped_at_active_team_average_while_low_floor_rival_keeps_its_level()
    {
        WriteScaledRecruitmentRulesPack(root);
        WriteScaledRecruitmentRosterPack(Path.Combine(root, "roster"));
        var session = new PackLoadService().Load(root);
        var playerTeam = new BattleTeamSetup(
            "player",
            [
                new BattleTeamMemberSetup("spark-kit", "default", levelOverride: 50),
                new BattleTeamMemberSetup("ember-moth", "default", levelOverride: 52),
                new BattleTeamMemberSetup("glass-wisp", "default", levelOverride: 54),
            ],
            "spark-kit");
        var run = TowerRunService.Start(session, playerTeam, seed: 4) with
        {
            Floor = 11,
            StepIndex = 1,
            Coins = TowerRecruitmentService.RecruitCost * 2,
        };

        var highFloorEncounter = TowerRunService.BeginEncounter(run, encounterSeed: 11);
        Assert.All(highFloorEncounter.RivalTeam.Members, member => Assert.True(member.LevelOverride > 70));
        var afterHighWin = TowerRunService.ResolveBattle(highFloorEncounter, TowerBattleOutcome.Victory).Run;
        var highCandidate = TowerRecruitmentService.GetCandidates(afterHighWin)[0];

        Assert.Equal(52, highCandidate.LevelOverride);
        var highPurchase = TowerRecruitmentService.Recruit(afterHighWin, highCandidate);
        Assert.Equal(52, highPurchase.Run.ReserveMembers.Single(m => m.ArchetypeId == highCandidate.ArchetypeId).LevelOverride);

        // Now check a low-floor rival (level 50) against a higher-level active team (avg 62) -> stays at 50 (not inflated).
        var strongerTeam = new BattleTeamSetup(
            "player",
            [
                new BattleTeamMemberSetup("spark-kit", "default", levelOverride: 60),
                new BattleTeamMemberSetup("ember-moth", "default", levelOverride: 62),
                new BattleTeamMemberSetup("glass-wisp", "default", levelOverride: 64),
            ],
            "spark-kit");
        var lowFloorRun = TowerRunService.Start(session, strongerTeam, seed: 4) with
        {
            Floor = 1,
            StepIndex = 0,
            Coins = TowerRecruitmentService.RecruitCost,
        };
        var lowFloorEncounter = TowerRunService.BeginEncounter(lowFloorRun, encounterSeed: 15);
        var afterLowWin = TowerRunService.ResolveBattle(lowFloorEncounter, TowerBattleOutcome.Victory).Run;
        var lowCandidate = TowerRecruitmentService.GetCandidates(afterLowWin)[0];

        Assert.Equal(50, lowCandidate.LevelOverride);
    }

    [Fact]
    public void Recruitment_rejects_insufficient_coins_without_mutating_the_run()
    {
        var run = StartTowerRun();
        var encounter = TowerRunService.BeginEncounter(run, encounterSeed: 11);
        var resolved = TowerRunService.ResolveBattle(encounter, TowerBattleOutcome.Victory).Run;
        var candidate = TowerRecruitmentService.GetCandidates(resolved)[0];
        var underfundedRun = resolved with { Coins = TowerRecruitmentService.RecruitCost - 1 };

        Assert.False(TowerRecruitmentService.CanRecruit(underfundedRun, candidate));
        var exception = Assert.Throws<InvalidOperationException>(() => TowerRecruitmentService.Recruit(underfundedRun, candidate));

        Assert.Contains("Not enough coins", exception.Message);
        Assert.Equal(TowerRecruitmentService.RecruitCost - 1, underfundedRun.Coins);
        Assert.Equal(3, underfundedRun.PlayerTeam.Members.Count);
        Assert.Empty(underfundedRun.ReserveMembers);
    }

    [Fact]
    public void Recruitment_spends_coins_and_adds_to_reserve_when_combat_team_is_full()
    {
        var run = StartTowerRun();
        var encounter = TowerRunService.BeginEncounter(run, encounterSeed: 11);
        var resolved = TowerRunService.ResolveBattle(encounter, TowerBattleOutcome.Victory).Run;
        var candidate = TowerRecruitmentService.GetCandidates(resolved)[0];

        var purchase = TowerRecruitmentService.Recruit(
            resolved with { Coins = TowerRecruitmentService.RecruitCost },
            candidate);

        Assert.Equal(TowerRecruitmentPlacement.Reserve, purchase.Placement);
        Assert.Equal(0, purchase.Run.Coins);
        Assert.Equal(3, purchase.Run.PlayerTeam.Members.Count);
        Assert.Contains(
            purchase.Run.ReserveMembers,
            member => string.Equals(member.ArchetypeId, candidate.ArchetypeId, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(
            purchase.Run.Opponents,
            opponent => string.Equals(opponent.Id, candidate.ArchetypeId, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(
            TowerRecruitmentService.GetCandidates(purchase.Run),
            available => string.Equals(available.ArchetypeId, candidate.ArchetypeId, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Recruited_reserve_members_do_not_expand_later_tower_battles()
    {
        var run = StartTowerRun();
        var encounter = TowerRunService.BeginEncounter(run, encounterSeed: 11);
        var resolved = TowerRunService.ResolveBattle(encounter, TowerBattleOutcome.Victory).Run;
        var candidate = TowerRecruitmentService.GetCandidates(resolved)[0];
        var purchase = TowerRecruitmentService.Recruit(
            resolved with { Coins = TowerRecruitmentService.RecruitCost },
            candidate);

        Assert.True(TowerRunService.CanBeginEncounter(purchase.Run));
        var nextEncounter = TowerRunService.BeginEncounter(purchase.Run, encounterSeed: 12);
        var setup = NormalBattleService.Create(
            nextEncounter.Run.Session,
            nextEncounter.PlayerTeam,
            nextEncounter.RivalTeam,
            seed: nextEncounter.Seed);

        Assert.Contains(
            candidate.ArchetypeId,
            purchase.Run.ReserveMembers.Select(member => member.ArchetypeId),
            StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            candidate.ArchetypeId,
            nextEncounter.PlayerTeam.ArchetypeIds,
            StringComparer.OrdinalIgnoreCase);
        Assert.Equal(3, nextEncounter.PlayerTeam.Members.Count);
        Assert.Equal(3, nextEncounter.RivalTeam.Members.Count);
        Assert.Equal(3, setup.Player.CombatantIds.Count);
        Assert.DoesNotContain(
            setup.State.Combatants,
            combatant => string.Equals(combatant.ArchetypeId, candidate.ArchetypeId, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Tower_encounters_reject_active_rosters_larger_than_three()
    {
        var run = StartTowerRun();
        var oversizedRun = run with
        {
            PlayerTeam = new BattleTeamSetup(
                "player",
                run.PlayerTeam.Members
                    .Append(new BattleTeamMemberSetup(run.Opponents[0].Id))
                    .ToArray(),
                run.PlayerTeam.InitialArchetypeId),
        };

        Assert.False(TowerRunService.CanBeginEncounter(oversizedRun));
        Assert.Throws<InvalidOperationException>(() => TowerRunService.BeginEncounter(oversizedRun, encounterSeed: 12));
    }

    [Fact]
    public void Team_management_sets_the_next_battle_lead_without_changing_active_roster()
    {
        var run = StartTowerRun();

        var updated = TowerTeamManagementService.SetLead(run, "glass-wisp");
        var encounter = TowerRunService.BeginEncounter(updated, encounterSeed: 12);
        var setup = NormalBattleService.Create(
            encounter.Run.Session,
            encounter.PlayerTeam,
            encounter.RivalTeam,
            seed: encounter.Seed);

        Assert.Equal("glass-wisp", updated.PlayerTeam.InitialArchetypeId);
        Assert.Equal(["spark-kit", "ember-moth", "glass-wisp"], updated.PlayerTeam.ArchetypeIds);
        Assert.Equal("glass-wisp", encounter.PlayerTeam.InitialArchetypeId);
        Assert.Equal("glass-wisp", setup.State.GetActiveCombatant("player").ArchetypeId);
    }

    [Fact]
    public void Team_management_moves_active_members_to_reserve_and_back_to_active()
    {
        var run = StartTowerRun();

        var withReserve = TowerTeamManagementService.MoveToReserve(run, "spark-kit");

        Assert.Equal(["ember-moth", "glass-wisp"], withReserve.PlayerTeam.ArchetypeIds);
        Assert.Equal("ember-moth", withReserve.PlayerTeam.InitialArchetypeId);
        Assert.Contains(withReserve.ReserveMembers, member => member.ArchetypeId == "spark-kit");
        Assert.True(TowerTeamManagementService.CanMoveToActive(withReserve, "spark-kit"));

        var restored = TowerTeamManagementService.MoveToActive(withReserve, "spark-kit");

        Assert.Equal(["ember-moth", "glass-wisp", "spark-kit"], restored.PlayerTeam.ArchetypeIds);
        Assert.Equal("ember-moth", restored.PlayerTeam.InitialArchetypeId);
        Assert.Empty(restored.ReserveMembers);
        Assert.True(TowerRunService.CanBeginEncounter(restored));
    }

    [Fact]
    public void Team_management_does_not_move_reserves_into_a_full_combat_team()
    {
        var run = StartTowerRun() with
        {
            ReserveMembers = [new BattleTeamMemberSetup("hammer-lynx")],
        };

        Assert.False(TowerTeamManagementService.CanMoveToActive(run, "hammer-lynx"));
        Assert.Throws<InvalidOperationException>(() => TowerTeamManagementService.MoveToActive(run, "hammer-lynx"));
    }

    [Fact]
    public void Team_management_swaps_reserve_with_active_member_in_one_step_and_preserves_or_transfers_lead()
    {
        var run = StartTowerRun() with
        {
            ReserveMembers = [new BattleTeamMemberSetup("hammer-lynx")],
        };

        Assert.True(TowerTeamManagementService.CanSwapWithActive(run, "hammer-lynx", "ember-moth"));
        var swappedNonLead = TowerTeamManagementService.SwapWithActive(run, "hammer-lynx", "ember-moth");

        Assert.Equal(["spark-kit", "hammer-lynx", "glass-wisp"], swappedNonLead.PlayerTeam.ArchetypeIds);
        Assert.Equal("spark-kit", swappedNonLead.PlayerTeam.InitialArchetypeId);
        Assert.Equal(["ember-moth"], swappedNonLead.ReserveMembers.Select(x => x.ArchetypeId).ToArray());

        var swappedLead = TowerTeamManagementService.SwapWithActive(swappedNonLead, "ember-moth", "spark-kit");

        Assert.Equal(["ember-moth", "hammer-lynx", "glass-wisp"], swappedLead.PlayerTeam.ArchetypeIds);
        Assert.Equal("ember-moth", swappedLead.PlayerTeam.InitialArchetypeId);
        Assert.Equal(["spark-kit"], swappedLead.ReserveMembers.Select(x => x.ArchetypeId).ToArray());
    }

    [Fact]
    public void Team_management_does_not_allow_reserving_the_last_active_member()
    {
        var run = StartTowerRun() with
        {
            PlayerTeam = new BattleTeamSetup("player", [new BattleTeamMemberSetup("spark-kit")], "spark-kit"),
        };

        Assert.False(TowerTeamManagementService.CanMoveToReserve(run, "spark-kit"));
        Assert.Throws<InvalidOperationException>(() => TowerTeamManagementService.MoveToReserve(run, "spark-kit"));
    }

    [Fact]
    public void Recruitment_rejects_candidate_when_active_roster_is_already_larger_than_tower_combat_limit()
    {
        var run = StartTowerRun();
        var encounter = TowerRunService.BeginEncounter(run, encounterSeed: 11);
        var resolved = TowerRunService.ResolveBattle(encounter, TowerBattleOutcome.Victory).Run;
        var candidate = TowerRecruitmentService.GetCandidates(resolved)[0];
        var invalidRun = resolved with
        {
            Coins = TowerRecruitmentService.RecruitCost,
            PlayerTeam = new BattleTeamSetup(
                "player",
                resolved.PlayerTeam.Members
                    .Append(new BattleTeamMemberSetup(resolved.Opponents[0].Id))
                    .ToArray(),
                "spark-kit"),
        };
        var reserveBefore = invalidRun.ReserveMembers.ToArray();
        var opponentsBefore = invalidRun.Opponents.ToArray();

        Assert.Equal(TowerRunService.CombatTeamSize + 1, invalidRun.PlayerTeam.Members.Count);
        Assert.False(TowerRecruitmentService.CanRecruit(invalidRun, candidate));
        Assert.Throws<InvalidOperationException>(() => TowerRecruitmentService.Recruit(invalidRun, candidate));

        Assert.Equal(reserveBefore, invalidRun.ReserveMembers);
        Assert.Equal(opponentsBefore, invalidRun.Opponents);
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private TowerRunState StartTowerRun(bool minimalRoster = false)
    {
        WriteRecruitmentRulesPack(root);
        if (minimalRoster)
        {
            WriteMinimalRecruitmentRosterPack(Path.Combine(root, "roster"));
        }
        else
        {
            WriteRecruitmentRosterPack(Path.Combine(root, "roster"));
        }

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

    private static void WritePack(string directory, string json)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "pack.json"), json);
    }

    private static void WriteRecruitmentRulesPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "arena-rules",
          "ruleset": {
            "id": "arena-rules",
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
            ]
          }
        }
        """);
    }

    private static void WriteMinimalRecruitmentRosterPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "arena-roster",
          "ruleset": {
            "id": "arena-roster",
            "combatants": [
              { "id": "spark-kit", "displayName": "Spark Kit", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 120, "defense": 50, "speed": 30 }, "techniqueIds": [ "jab" ] },
              { "id": "ember-moth", "displayName": "Ember Moth", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 120, "defense": 50, "speed": 29 }, "techniqueIds": [ "jab" ] },
              { "id": "glass-wisp", "displayName": "Glass Wisp", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 120, "defense": 50, "speed": 28 }, "techniqueIds": [ "jab" ] },
              { "id": "hammer-lynx", "displayName": "Hammer Lynx", "affinityIds": [ "neutral" ], "stats": { "hp": 20, "attack": 1, "defense": 0, "speed": 7 }, "techniqueIds": [ "jab" ] },
              { "id": "moss-orb", "displayName": "Moss Orb", "affinityIds": [ "neutral" ], "stats": { "hp": 20, "attack": 1, "defense": 0, "speed": 6 }, "techniqueIds": [ "jab" ] },
              { "id": "stone-bulwark", "displayName": "Stone Bulwark", "affinityIds": [ "neutral" ], "stats": { "hp": 20, "attack": 1, "defense": 0, "speed": 5 }, "techniqueIds": [ "jab" ] }
            ]
          }
        }
        """);
    }

    private static void WriteRecruitmentRosterPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "arena-roster",
          "ruleset": {
            "id": "arena-roster",
            "combatants": [
              { "id": "spark-kit", "displayName": "Spark Kit", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 120, "defense": 50, "speed": 30 }, "techniqueIds": [ "jab" ] },
              { "id": "ember-moth", "displayName": "Ember Moth", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 120, "defense": 50, "speed": 29 }, "techniqueIds": [ "jab" ] },
              { "id": "glass-wisp", "displayName": "Glass Wisp", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 120, "defense": 50, "speed": 28 }, "techniqueIds": [ "jab" ] },
              { "id": "hammer-lynx", "displayName": "Hammer Lynx", "affinityIds": [ "neutral" ], "stats": { "hp": 20, "attack": 1, "defense": 0, "speed": 7 }, "techniqueIds": [ "jab" ] },
              { "id": "moss-orb", "displayName": "Moss Orb", "affinityIds": [ "neutral" ], "stats": { "hp": 20, "attack": 1, "defense": 0, "speed": 6 }, "techniqueIds": [ "jab" ] },
              { "id": "stone-bulwark", "displayName": "Stone Bulwark", "affinityIds": [ "neutral" ], "stats": { "hp": 20, "attack": 1, "defense": 0, "speed": 5 }, "techniqueIds": [ "jab" ] },
              { "id": "river-monk", "displayName": "River Monk", "affinityIds": [ "neutral" ], "stats": { "hp": 20, "attack": 1, "defense": 0, "speed": 4 }, "techniqueIds": [ "jab" ] },
              { "id": "wind-imp", "displayName": "Wind Imp", "affinityIds": [ "neutral" ], "stats": { "hp": 20, "attack": 1, "defense": 0, "speed": 3 }, "techniqueIds": [ "jab" ] },
              { "id": "cinder-bot", "displayName": "Cinder Bot", "affinityIds": [ "neutral" ], "stats": { "hp": 20, "attack": 1, "defense": 0, "speed": 2 }, "techniqueIds": [ "jab" ] },
              { "id": "shade-cat", "displayName": "Shade Cat", "affinityIds": [ "neutral" ], "stats": { "hp": 20, "attack": 1, "defense": 0, "speed": 1 }, "techniqueIds": [ "jab" ] }
            ]
          }
        }
        """);
    }

    private static void WriteScaledRecruitmentRulesPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "arena-scaled-recruitment-rules",
          "ruleset": {
            "id": "arena-scaled-recruitment-rules",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "default": "defense" }
            },
            "statDerivation": {
              "kind": "scaled",
              "levelStatId": "level",
              "defaultLevel": 50,
              "defaultIndividualValue": 31,
              "healthLevelBonus": 10,
              "otherStatBonus": 5
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "affinities": [ { "id": "neutral" } ],
            "techniques": [
              { "id": "jab", "displayName": "Jab", "affinityId": "neutral", "categoryId": "physical", "power": 20, "accuracy": 100 }
            ]
          }
        }
        """);
    }

    private static void WriteScaledRecruitmentRosterPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "arena-scaled-recruitment-roster",
          "ruleset": {
            "id": "arena-scaled-recruitment-roster",
            "combatants": [
              { "id": "spark-kit", "displayName": "Spark Kit", "affinityIds": [ "neutral" ], "stats": { "level": 50, "hp": 100, "attack": 120, "defense": 50, "speed": 30 }, "baseStats": { "hp": 50, "attack": 60, "defense": 40, "speed": 70 }, "techniqueIds": [ "jab" ], "presets": [ { "id": "default", "displayName": "Default", "techniqueIds": [ "jab" ], "level": 50 } ] },
              { "id": "ember-moth", "displayName": "Ember Moth", "affinityIds": [ "neutral" ], "stats": { "level": 50, "hp": 100, "attack": 120, "defense": 50, "speed": 29 }, "baseStats": { "hp": 50, "attack": 60, "defense": 40, "speed": 65 }, "techniqueIds": [ "jab" ], "presets": [ { "id": "default", "displayName": "Default", "techniqueIds": [ "jab" ], "level": 50 } ] },
              { "id": "glass-wisp", "displayName": "Glass Wisp", "affinityIds": [ "neutral" ], "stats": { "level": 50, "hp": 100, "attack": 120, "defense": 50, "speed": 28 }, "baseStats": { "hp": 50, "attack": 60, "defense": 40, "speed": 60 }, "techniqueIds": [ "jab" ], "presets": [ { "id": "default", "displayName": "Default", "techniqueIds": [ "jab" ], "level": 50 } ] },
              { "id": "hammer-lynx", "displayName": "Hammer Lynx", "affinityIds": [ "neutral" ], "stats": { "level": 50, "hp": 20, "attack": 10, "defense": 10, "speed": 7 }, "baseStats": { "hp": 40, "attack": 40, "defense": 40, "speed": 40 }, "techniqueIds": [ "jab" ], "presets": [ { "id": "default", "displayName": "Default", "techniqueIds": [ "jab" ], "level": 50 } ] },
              { "id": "moss-orb", "displayName": "Moss Orb", "affinityIds": [ "neutral" ], "stats": { "level": 50, "hp": 20, "attack": 10, "defense": 10, "speed": 6 }, "baseStats": { "hp": 40, "attack": 40, "defense": 40, "speed": 39 }, "techniqueIds": [ "jab" ], "presets": [ { "id": "default", "displayName": "Default", "techniqueIds": [ "jab" ], "level": 50 } ] },
              { "id": "stone-bulwark", "displayName": "Stone Bulwark", "affinityIds": [ "neutral" ], "stats": { "level": 50, "hp": 20, "attack": 10, "defense": 10, "speed": 5 }, "baseStats": { "hp": 40, "attack": 40, "defense": 40, "speed": 38 }, "techniqueIds": [ "jab" ], "presets": [ { "id": "default", "displayName": "Default", "techniqueIds": [ "jab" ], "level": 50 } ] },
              { "id": "river-monk", "displayName": "River Monk", "affinityIds": [ "neutral" ], "stats": { "level": 50, "hp": 20, "attack": 10, "defense": 10, "speed": 4 }, "baseStats": { "hp": 40, "attack": 40, "defense": 40, "speed": 37 }, "techniqueIds": [ "jab" ], "presets": [ { "id": "default", "displayName": "Default", "techniqueIds": [ "jab" ], "level": 50 } ] }
            ]
          }
        }
        """);
    }
}
