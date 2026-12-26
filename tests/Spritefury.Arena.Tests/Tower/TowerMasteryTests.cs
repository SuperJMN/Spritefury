using System.Text.Json;
using Spritefury.Arena.Godot.Tower;
using SuppaBattle.Core;

namespace Spritefury.Arena.Tests;

public sealed class TowerMasteryTests : IDisposable
{
    private readonly string tempDir = Path.Combine(Path.GetTempPath(), $"spritefury-arena-mastery-{Guid.NewGuid():N}");
    private readonly string packsRoot;

    public TowerMasteryTests()
    {
        Directory.CreateDirectory(tempDir);
        packsRoot = Path.Combine(tempDir, "packs");
        WritePack(packsRoot);
    }

    [Theory]
    [InlineData(0, 0, 2)]
    [InlineData(1, 0, 1)]
    [InlineData(2, 1, 3)]
    [InlineData(4, 1, 1)]
    [InlineData(5, 2, 4)]
    [InlineData(8, 2, 1)]
    [InlineData(9, 3, 5)]
    [InlineData(13, 3, 1)]
    [InlineData(14, 4, 6)]
    [InlineData(19, 4, 1)]
    [InlineData(20, 5, 8)]
    [InlineData(27, 5, 1)]
    [InlineData(28, 6, 0)]
    [InlineData(40, 6, 0)]
    public void Potential_rank_and_remaining_points_follow_exact_thresholds(int points, int expectedRank, int expectedRemaining)
    {
        Assert.Equal(expectedRank, TowerPotentialCalculator.GetPotentialRank(points));
        Assert.Equal(expectedRemaining, TowerPotentialCalculator.GetPointsToNextPotentialRank(points));
    }

    [Theory]
    [InlineData(0, 0, false, false, false)]
    [InlineData(1, 1, false, false, false)]
    [InlineData(2, 2, false, false, false)]
    [InlineData(4, 3, true, false, false)]
    [InlineData(6, 4, true, false, false)]
    [InlineData(9, 5, true, true, false)]
    [InlineData(12, 6, true, true, false)]
    [InlineData(16, 7, true, true, true)]
    [InlineData(20, 8, true, true, true)]
    [InlineData(24, 9, true, true, true)]
    [InlineData(28, 10, true, true, true)]
    public void Visual_mastery_rank_and_milestone_flags_follow_exact_thresholds(
        int points,
        int expectedVisualRank,
        bool expectedBadge,
        bool expectedRing,
        bool expectedAura)
    {
        Assert.Equal(expectedVisualRank, TowerPotentialCalculator.GetVisualRank(points));

        var profile = TowerPotentialCalculator.CreateVisualProfile(baseBst: 309, effectiveBst: 538, masteryPoints: points);
        Assert.Equal(expectedVisualRank, profile.VisualRank);
        Assert.Equal($"M{expectedVisualRank}", profile.BadgeText);
        Assert.Equal(expectedBadge, profile.ShowsBadge);
        Assert.Equal(expectedRing, profile.ShowsRing);
        Assert.Equal(expectedAura, profile.ShowsAura);
    }

    [Fact]
    public void Underdog_species_receive_large_bst_catchup_while_top_tier_stays_capped_at_target()
    {
        var cinderCubBase = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["hp"] = 39,
            ["attack"] = 52,
            ["defense"] = 43,
            ["specialAttack"] = 60,
            ["specialDefense"] = 50,
            ["speed"] = 65,
        };
        var mudOtterBase = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["hp"] = 59,
            ["attack"] = 45,
            ["defense"] = 40,
            ["specialAttack"] = 35,
            ["specialDefense"] = 40,
            ["speed"] = 31,
        };
        var stormDrakeBase = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["hp"] = 91,
            ["attack"] = 134,
            ["defense"] = 95,
            ["specialAttack"] = 100,
            ["specialDefense"] = 100,
            ["speed"] = 80,
        };

        var cinderCubP6 = TowerPotentialCalculator.CalculateEffectiveBaseStats(cinderCubBase, masteryPoints: 28);
        var mudOtterP6 = TowerPotentialCalculator.CalculateEffectiveBaseStats(mudOtterBase, masteryPoints: 28);
        var stormDrakeP6 = TowerPotentialCalculator.CalculateEffectiveBaseStats(stormDrakeBase, masteryPoints: 28);

        Assert.Equal(309, TowerPotentialCalculator.GetBst(cinderCubBase));
        Assert.Equal(538, TowerPotentialCalculator.GetBst(cinderCubP6));
        Assert.True(cinderCubP6["specialAttack"] - cinderCubBase["specialAttack"] > cinderCubP6["attack"] - cinderCubBase["attack"]);

        Assert.Equal(250, TowerPotentialCalculator.GetBst(mudOtterBase));
        Assert.Equal(582, TowerPotentialCalculator.GetBst(mudOtterP6));
        Assert.True(mudOtterP6["attack"] - mudOtterBase["attack"] > mudOtterP6["specialAttack"] - mudOtterBase["specialAttack"]);

        Assert.Equal(600, TowerPotentialCalculator.GetBst(stormDrakeBase));
        Assert.Equal(600, TowerPotentialCalculator.GetBst(stormDrakeP6));
        Assert.Equal(stormDrakeBase["attack"], stormDrakeP6["attack"]);
    }

    [Fact]
    public void Arbitrary_non_standard_stat_sets_allocate_potential_bonus_proportionally_with_exact_sum()
    {
        var customBase = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["vitality"] = 100,
            ["might"] = 150,
            ["agility"] = 50,
        };

        var effective = TowerPotentialCalculator.CalculateEffectiveBaseStats(customBase, masteryPoints: 28);
        var expectedBonus = TowerPotentialCalculator.CalculateBonusTotal(baseBst: 300, potentialRank: 6);

        Assert.Equal(300 + expectedBonus, TowerPotentialCalculator.GetBst(effective));
        Assert.True(effective["might"] - customBase["might"] > effective["vitality"] - customBase["vitality"]);
        Assert.True(effective["vitality"] - customBase["vitality"] > effective["agility"] - customBase["agility"]);
    }

    [Fact]
    public void NormalBattleService_applies_mastery_potential_to_both_preset_and_presetless_combatants()
    {
        var session = new PackLoadService().Load(packsRoot, "es");
        var cinderCubOpt = session.Combatants.Single(c => c.Id == "cinder-cub");
        var cinderCubPreset = cinderCubOpt.Presets[0].Id;

        var baselineTeam = new BattleTeamSetup(
            "player",
            [
                new BattleTeamMemberSetup("cinder-cub", cinderCubPreset, levelOverride: 55, masteryPoints: 0),
                new BattleTeamMemberSetup("volt-knight", presetId: null, levelOverride: 55, masteryPoints: 0),
            ],
            "cinder-cub");
        var masteredTeam = new BattleTeamSetup(
            "player",
            [
                new BattleTeamMemberSetup("cinder-cub", cinderCubPreset, levelOverride: 55, masteryPoints: 28),
                new BattleTeamMemberSetup("volt-knight", presetId: null, levelOverride: 55, masteryPoints: 28),
            ],
            "cinder-cub");
        var rivalTeam = new BattleTeamSetup("rival", [new BattleTeamMemberSetup("storm-drake", session.Combatants.Single(c => c.Id == "storm-drake").Presets[0].Id)], "storm-drake");

        var baselineSetup = NormalBattleService.Create(session, baselineTeam, rivalTeam, seed: 7);
        var masteredSetup = NormalBattleService.Create(session, masteredTeam, rivalTeam, seed: 7);

        var baseCinderCub = baselineSetup.State.GetCombatant("player-1");
        var masteredCinderCub = masteredSetup.State.GetCombatant("player-1");
        var baseVoltKnight = baselineSetup.State.GetCombatant("player-2");
        var masteredVoltKnight = masteredSetup.State.GetCombatant("player-2");

        Assert.Equal(55, masteredCinderCub.GetStat("level"));
        Assert.True(masteredCinderCub.GetStat("hp") > baseCinderCub.GetStat("hp"));
        Assert.True(masteredCinderCub.GetStat("specialAttack") > baseCinderCub.GetStat("specialAttack"));
        Assert.True(masteredCinderCub.GetStat("speed") > baseCinderCub.GetStat("speed"));
        Assert.Equal(masteredCinderCub.GetStat("hp"), masteredCinderCub.CurrentHealth);

        Assert.Equal(55, masteredVoltKnight.GetStat("level"));
        Assert.True(masteredVoltKnight.GetStat("hp") > baseVoltKnight.GetStat("hp"));
        Assert.True(masteredVoltKnight.GetStat("specialAttack") > baseVoltKnight.GetStat("specialAttack"));
        Assert.True(masteredVoltKnight.GetStat("speed") > baseVoltKnight.GetStat("speed"));
        Assert.Equal(masteredVoltKnight.GetStat("hp"), masteredVoltKnight.CurrentHealth);
    }

    [Fact]
    public void BattleSession_tracks_contribution_and_tower_victory_only_grants_mastery_to_contributors()
    {
        var session = new PackLoadService().Load(packsRoot, "es");
        var team = new BattleTeamSetup(
            "player",
            [
                new BattleTeamMemberSetup("cinder-cub", session.Combatants.Single(c => c.Id == "cinder-cub").Presets[0].Id, masteryPoints: 1),
                new BattleTeamMemberSetup("moss-fox", session.Combatants.Single(c => c.Id == "moss-fox").Presets[0].Id, masteryPoints: 0),
            ],
            "cinder-cub");
        var run = TowerRunService.Start(session, team, seed: 12);
        var encounter = TowerRunService.BeginEncounter(run, encounterSeed: 3);

        var battle = BattleSession.Start(session, encounter.PlayerTeam, encounter.RivalTeam, seed: encounter.Seed);
        var firstMove = battle.ScreenState.Actions.First(a => a.Kind == BattleActionKind.Technique && a.IsEnabled);
        battle.ChooseAction(firstMove.TechniqueId!);

        var summary = battle.CreateTowerBattleSummary(TowerBattleOutcome.Victory);
        var cinderCubParticipant = summary.PlayerParticipants.Single(p => p.ArchetypeId == "cinder-cub");
        var mossFoxParticipant = summary.PlayerParticipants.Single(p => p.ArchetypeId == "moss-fox");

        Assert.True(cinderCubParticipant.Contributed);
        Assert.False(mossFoxParticipant.Contributed);

        var resolution = TowerRunService.ResolveBattle(encounter, summary);
        var updatedCinderCub = resolution.Run.PlayerTeam.Members.Single(m => m.ArchetypeId == "cinder-cub");
        var updatedMossFox = resolution.Run.PlayerTeam.Members.Single(m => m.ArchetypeId == "moss-fox");

        Assert.Equal(2, updatedCinderCub.MasteryPoints);
        Assert.Equal(0, updatedMossFox.MasteryPoints);

        var progression = Assert.Single(resolution.MasteryProgressions);
        Assert.Equal("cinder-cub", progression.ArchetypeId);
        Assert.Equal(1, progression.PreviousMasteryPoints);
        Assert.Equal(2, progression.NewMasteryPoints);
        Assert.Equal(0, progression.PreviousPotentialRank);
        Assert.Equal(1, progression.NewPotentialRank);
        Assert.True(progression.PotentialRankIncreased);
        Assert.True(progression.HasTechniqueUnlock);
    }

    [Fact]
    public void Every_two_mastery_points_auto_equips_when_under_four_moves_and_unlocks_free_shop_offer_when_full()
    {
        var session = new PackLoadService().Load(packsRoot, "es");
        var cinderCubPreset = session.Pack.Ruleset.GetCombatantArchetype("cinder-cub").Presets[0];
        var twoMoves = cinderCubPreset.TechniqueIds.Take(2).ToArray();

        var team = new BattleTeamSetup(
            "player",
            [
                new BattleTeamMemberSetup("cinder-cub", cinderCubPreset.Id, selectedTechniqueIds: twoMoves, masteryPoints: 1),
                new BattleTeamMemberSetup("volt-knight", presetId: null, selectedTechniqueIds: ["pulse-shot", "disc-edge", "heat-ball", "frost-cut"], masteryPoints: 1),
            ],
            "cinder-cub");
        var run = TowerRunService.Start(session, team, seed: 5);
        var encounter = TowerRunService.BeginEncounter(run, encounterSeed: 2);

        var summary = new TowerBattleSummary(
            TowerBattleOutcome.Victory,
            TurnCount: 3,
            [
                new TowerBattleParticipantSummary("cinder-cub", "Cinder Cub", TowerBattleSide.Player, false, 100, 114, Contributed: true),
                new TowerBattleParticipantSummary("volt-knight", "Volt Knight", TowerBattleSide.Player, false, 140, 150, Contributed: true),
            ]);

        var resolution = TowerRunService.ResolveBattle(encounter, summary);
        var updatedCinderCub = resolution.Run.PlayerTeam.Members.Single(m => m.ArchetypeId == "cinder-cub");
        var updatedVoltKnight = resolution.Run.PlayerTeam.Members.Single(m => m.ArchetypeId == "volt-knight");

        var cinderCubProg = resolution.MasteryProgressions.Single(p => p.ArchetypeId == "cinder-cub");
        var voltKnightProg = resolution.MasteryProgressions.Single(p => p.ArchetypeId == "volt-knight");

        // Under 4 moves -> auto-equipped
        Assert.True(cinderCubProg.HasTechniqueUnlock);
        Assert.True(cinderCubProg.AutoEquipped);
        Assert.Equal(3, updatedCinderCub.SelectedTechniqueIds.Count);
        Assert.Contains(cinderCubProg.UnlockedTechniqueId!, updatedCinderCub.SelectedTechniqueIds);
        Assert.Empty(updatedCinderCub.UnlockedTechniqueIds);

        // Already at 4 moves -> unlocked free in shop
        Assert.True(voltKnightProg.HasTechniqueUnlock);
        Assert.False(voltKnightProg.AutoEquipped);
        Assert.Equal(4, updatedVoltKnight.SelectedTechniqueIds.Count);
        Assert.Contains(voltKnightProg.UnlockedTechniqueId!, updatedVoltKnight.UnlockedTechniqueIds);

        var freeOffer = TowerShopService.GetOffers(resolution.Run).Single(o =>
            o.Kind == TowerShopOfferKind.TeachTechnique
            && o.ArchetypeId == "volt-knight"
            && o.TechniqueId == voltKnightProg.UnlockedTechniqueId);
        Assert.True(freeOffer.IsMasteryUnlock);
        Assert.Equal(0, freeOffer.Cost);

        // Player with 0 coins can still claim the free Mastery unlock via move replacement
        var zeroCoinsRun = resolution.Run with { Coins = 0 };
        Assert.True(TowerShopService.CanPurchase(zeroCoinsRun, freeOffer));
        var purchase = TowerShopService.Purchase(zeroCoinsRun, freeOffer, replaceTechniqueId: "frost-cut");
        var afterClaim = purchase.Run.PlayerTeam.Members.Single(m => m.ArchetypeId == "volt-knight");

        Assert.Equal(0, purchase.Run.Coins);
        Assert.Equal(2, afterClaim.MasteryPoints);
        Assert.Contains(freeOffer.TechniqueId!, afterClaim.SelectedTechniqueIds);
        Assert.DoesNotContain("frost-cut", afterClaim.SelectedTechniqueIds);
        Assert.DoesNotContain(freeOffer.TechniqueId!, afterClaim.UnlockedTechniqueIds);
    }

    [Fact]
    public void Mastery_and_unlocked_techniques_survive_level_ups_team_swaps_and_save_reload_while_recruits_start_at_zero()
    {
        var session = new PackLoadService().Load(packsRoot, "es");
        var team = new BattleTeamSetup(
            "player",
            [
                new BattleTeamMemberSetup("volt-knight", levelOverride: 50, masteryPoints: 14, unlockedTechniqueIds: ["volt-beam"]),
                new BattleTeamMemberSetup("cinder-cub", session.Combatants.Single(c => c.Id == "cinder-cub").Presets[0].Id, masteryPoints: 6),
            ],
            "volt-knight");
        var run = TowerRunService.Start(session, team, seed: 21) with { Coins = 100 };

        // Level up preserves mastery & unlocked moves
        var levelOffer = TowerShopService.GetOffers(run).Single(o => o.Kind == TowerShopOfferKind.LevelUp && o.ArchetypeId == "volt-knight");
        run = TowerShopService.Purchase(run, levelOffer).Run;
        var afterLevel = run.PlayerTeam.Members.Single(m => m.ArchetypeId == "volt-knight");
        Assert.Equal(14, afterLevel.MasteryPoints);
        Assert.Contains("volt-beam", afterLevel.UnlockedTechniqueIds);

        // Move to reserve and back preserves mastery & unlocked moves
        run = TowerTeamManagementService.MoveToReserve(run, "volt-knight");
        Assert.Equal(14, run.ReserveMembers.Single(m => m.ArchetypeId == "volt-knight").MasteryPoints);
        run = TowerTeamManagementService.MoveToActive(run, "volt-knight");
        Assert.Equal(14, run.PlayerTeam.Members.Single(m => m.ArchetypeId == "volt-knight").MasteryPoints);

        // Defeating and recruiting a rival starts them at 0 Mastery
        var enc = TowerRunService.BeginEncounter(run, encounterSeed: 9);
        var winRes = TowerRunService.ResolveBattle(enc, TowerBattleOutcome.Victory);
        var recruitCandidate = TowerRecruitmentService.GetCandidates(winRes.Run).First();
        var recruitedRun = TowerRecruitmentService.Recruit(winRes.Run with { Coins = 100 }, recruitCandidate).Run;
        var recruitedMember = recruitedRun.PlayerTeam.Members.Concat(recruitedRun.ReserveMembers)
            .Single(m => m.ArchetypeId == recruitCandidate.ArchetypeId);
        Assert.Equal(0, recruitedMember.MasteryPoints);
        Assert.Empty(recruitedMember.UnlockedTechniqueIds);

        // Save and reload via TowerSaveStore preserves mastery and unlocked techniques
        var store = new TowerSaveStore(tempDir);
        var save = new TowerSavedGame("save-1", "Maestría Test", TowerDifficultyOption.Hard, recruitedRun, DateTimeOffset.UtcNow);
        store.Save(packsRoot, session, [save]);

        var reloaded = Assert.Single(store.Load(packsRoot, session));
        var reloadedVoltKnight = reloaded.Run.PlayerTeam.Members.Single(m => m.ArchetypeId == "volt-knight");
        Assert.Equal(14, reloadedVoltKnight.MasteryPoints);
        Assert.Contains("volt-beam", reloadedVoltKnight.UnlockedTechniqueIds);
    }

    [Fact]
    public void Legacy_json_v1_tower_save_without_mastery_fields_loads_cleanly_with_zero_mastery()
    {
        var session = new PackLoadService().Load(packsRoot, "es");
        var store = new TowerSaveStore(tempDir);
        var run = TowerRunService.Start(
            session,
            new BattleTeamSetup("player", [new BattleTeamMemberSetup("volt-knight")], "volt-knight"),
            seed: 99);
        var save = new TowerSavedGame("legacy-1", "Legacy Run", TowerDifficultyOption.Normal, run, DateTimeOffset.UtcNow);
        store.Save(packsRoot, session, [save]);

        // Strip masteryPoints and unlockedTechniqueIds from the saved JSON to simulate an older v1 save file
        var saveFile = Directory.GetFiles(tempDir, "*.json").Single();
        var rawJson = File.ReadAllText(saveFile);
        using var doc = JsonDocument.Parse(rawJson);
        var strippedJson = StripMasteryFields(rawJson);
        Assert.DoesNotContain("masteryPoints", strippedJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("unlockedTechniqueIds", strippedJson, StringComparison.OrdinalIgnoreCase);
        File.WriteAllText(saveFile, strippedJson);

        var loaded = Assert.Single(store.Load(packsRoot, session));
        Assert.True(loaded.IsAvailable);
        var loadedMember = Assert.Single(loaded.Run.PlayerTeam.Members);
        Assert.Equal("volt-knight", loadedMember.ArchetypeId);
        Assert.Equal(0, loadedMember.MasteryPoints);
        Assert.Empty(loadedMember.UnlockedTechniqueIds);
    }

    [Fact]
    public void Feedback_tuning_scales_static_and_motion_intensity_across_all_levels()
    {
        Assert.Equal(0.0, TowerMasteryFeedbackTuning.StaticIntensityMultiplier(MasteryFeedbackLevel.Off));
        Assert.False(TowerMasteryFeedbackTuning.AllowsMotion(MasteryFeedbackLevel.Off));

        Assert.True(TowerMasteryFeedbackTuning.StaticIntensityMultiplier(MasteryFeedbackLevel.Reduced) > 0.0);
        Assert.False(TowerMasteryFeedbackTuning.AllowsMotion(MasteryFeedbackLevel.Reduced));
        Assert.Equal(0.0, TowerMasteryFeedbackTuning.MotionIntensityMultiplier(MasteryFeedbackLevel.Reduced));

        Assert.Equal(1.0, TowerMasteryFeedbackTuning.StaticIntensityMultiplier(MasteryFeedbackLevel.Standard));
        Assert.True(TowerMasteryFeedbackTuning.AllowsMotion(MasteryFeedbackLevel.Standard));

        Assert.True(TowerMasteryFeedbackTuning.StaticIntensityMultiplier(MasteryFeedbackLevel.Enhanced) > 1.0);
        Assert.True(TowerMasteryFeedbackTuning.MotionIntensityMultiplier(MasteryFeedbackLevel.Enhanced) > 1.0);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempDir))
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static string StripMasteryFields(string json)
    {
        var lines = json.Split('\n')
            .Where(line => !line.Contains("\"masteryPoints\"", StringComparison.OrdinalIgnoreCase)
                           && !line.Contains("\"unlockedTechniqueIds\"", StringComparison.OrdinalIgnoreCase))
            .ToList();

        // Remove any trailing comma left before a closing brace
        for (var i = 0; i < lines.Count - 1; i++)
        {
            if (lines[i].TrimEnd().EndsWith(',') && lines[i + 1].TrimStart().StartsWith('}'))
            {
                lines[i] = lines[i].TrimEnd().TrimEnd(',');
            }
        }

        return string.Join('\n', lines);
    }

    /// <summary>
    /// Writes a pack with derived stats, combatants with a preset and one, volt-knight, that has none.
    /// </summary>
    private static void WritePack(string directory)
    {
        var presetCombatants = new (string Id, string Name, string BaseStats)[]
        {
            ("cinder-cub", "Cinder Cub", """{ "hp": 39, "attack": 52, "defense": 43, "specialAttack": 60, "specialDefense": 50, "speed": 65 }"""),
            ("moss-fox", "Moss Fox", """{ "hp": 40, "attack": 50, "defense": 40, "specialAttack": 50, "specialDefense": 50, "speed": 80 }"""),
            ("storm-drake", "Storm Drake", """{ "hp": 91, "attack": 134, "defense": 95, "specialAttack": 100, "specialDefense": 100, "speed": 80 }"""),
            ("mud-otter", "Mud Otter", """{ "hp": 59, "attack": 45, "defense": 40, "specialAttack": 35, "specialDefense": 40, "speed": 31 }"""),
            ("glass-wisp", "Glass Wisp", """{ "hp": 45, "attack": 40, "defense": 45, "specialAttack": 65, "specialDefense": 60, "speed": 70 }"""),
            ("hammer-lynx", "Hammer Lynx", """{ "hp": 60, "attack": 75, "defense": 55, "specialAttack": 35, "specialDefense": 50, "speed": 60 }"""),
        };
        const string Pool = """[ "jab", "spark-bolt", "pulse-shot", "disc-edge", "heat-ball", "frost-cut", "volt-beam", "gale-kick" ]""";
        const string Loadout = """[ "jab", "spark-bolt", "pulse-shot", "disc-edge" ]""";
        const string Stats = """{ "level": 50, "hp": 100, "attack": 60, "defense": 60, "specialAttack": 60, "specialDefense": 60, "speed": 60 }""";
        var combatants = presetCombatants.Select(x => $$"""
            {
              "id": "{{x.Id}}", "displayName": "{{x.Name}}", "affinityIds": [ "neutral" ],
              "stats": {{Stats}}, "baseStats": {{x.BaseStats}},
              "techniqueIds": {{Loadout}}, "techniquePoolIds": {{Pool}},
              "presets": [ { "id": "default", "displayName": "Default", "techniqueIds": {{Loadout}}, "level": 50 } ]
            }
            """).Append($$"""
            {
              "id": "volt-knight", "displayName": "Volt Knight", "affinityIds": [ "neutral" ],
              "stats": {{Stats}},
              "baseStats": { "hp": 75, "attack": 75, "defense": 75, "specialAttack": 100, "specialDefense": 70, "speed": 85 },
              "techniqueIds": [ "pulse-shot", "disc-edge", "heat-ball", "frost-cut" ], "techniquePoolIds": {{Pool}}
            }
            """);

        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "pack.json"), $$"""
        {
          "id": "mastery-pack",
          "ruleset": {
            "id": "mastery-pack",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "special": "specialAttack", "physical": "attack", "default": "attack" },
              "defenseByCategory": { "special": "specialDefense", "physical": "defense", "default": "defense" }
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
              { "id": "jab", "displayName": "Jab", "affinityId": "neutral", "categoryId": "physical", "power": 40, "accuracy": 100 },
              { "id": "spark-bolt", "displayName": "Spark Bolt", "affinityId": "neutral", "categoryId": "special", "power": 50, "accuracy": 100 },
              { "id": "pulse-shot", "displayName": "Pulse Shot", "affinityId": "neutral", "categoryId": "special", "power": 60, "accuracy": 100 },
              { "id": "disc-edge", "displayName": "Disc Edge", "affinityId": "neutral", "categoryId": "physical", "power": 65, "accuracy": 100 },
              { "id": "heat-ball", "displayName": "Heat Ball", "affinityId": "neutral", "categoryId": "special", "power": 70, "accuracy": 100 },
              { "id": "frost-cut", "displayName": "Frost Cut", "affinityId": "neutral", "categoryId": "physical", "power": 75, "accuracy": 100 },
              { "id": "volt-beam", "displayName": "Volt Beam", "affinityId": "neutral", "categoryId": "special", "power": 80, "accuracy": 100 },
              { "id": "gale-kick", "displayName": "Gale Kick", "affinityId": "neutral", "categoryId": "physical", "power": 85, "accuracy": 100 }
            ],
            "combatants": [
              {{string.Join(",\n", combatants)}}
            ]
          }
        }
        """);
    }
}
