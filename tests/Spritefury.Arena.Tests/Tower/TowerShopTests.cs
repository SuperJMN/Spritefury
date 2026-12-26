using SuppaBattle.Core;

namespace Spritefury.Arena.Tests;

public sealed class TowerShopTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"spritefury-arena-shop-{Guid.NewGuid():N}");

    public TowerShopTests()
    {
        Directory.CreateDirectory(root);
    }

    [Fact]
    public void Offers_include_repeatable_level_ups_and_teachable_pool_techniques_for_the_current_roster()
    {
        var run = StartTowerRun();

        var offers = TowerShopService.GetOffers(run);

        Assert.Contains(offers, offer =>
            offer.Kind == TowerShopOfferKind.LevelUp
            && offer.ArchetypeId == "spark-kit"
            && offer.Cost == TowerShopService.LevelUpCost
            && offer.CurrentLevel == 50
            && offer.NextLevel == 52);
        Assert.Contains(offers, offer =>
            offer.Kind == TowerShopOfferKind.TeachTechnique
            && offer.ArchetypeId == "spark-kit"
            && offer.TechniqueId == "spark-bolt"
            && offer.Cost == TowerShopService.TeachTechniqueCost);
        Assert.DoesNotContain(offers, offer => offer.TechniqueId == "jab");
    }

    [Fact]
    public void Purchase_rejects_insufficient_coins_without_mutating_the_run()
    {
        var run = StartTowerRun();
        var offer = TowerShopService.GetOffers(run).First(x => x.Kind == TowerShopOfferKind.LevelUp);

        Assert.False(TowerShopService.CanPurchase(run, offer));
        var exception = Assert.Throws<InvalidOperationException>(() => TowerShopService.Purchase(run, offer));

        Assert.Contains("Not enough coins", exception.Message);
        Assert.Equal(0, run.Coins);
        Assert.Equal(50, TowerShopService.GetCurrentLevel(run, run.PlayerTeam.Members[0]));
    }

    [Fact]
    public void Level_up_purchase_spends_coins_and_updates_the_roster_level_override_for_later_battles()
    {
        var run = StartTowerRun() with { Coins = TowerShopService.LevelUpCost };
        var offer = TowerShopService.GetOffers(run).Single(x =>
            x.Kind == TowerShopOfferKind.LevelUp
            && x.ArchetypeId == "spark-kit");

        var purchase = TowerShopService.Purchase(run, offer);
        var encounter = TowerRunService.BeginEncounter(purchase.Run, encounterSeed: 11);
        var setup = NormalBattleService.Create(
            encounter.Run.Session,
            encounter.PlayerTeam,
            encounter.RivalTeam,
            seed: encounter.Seed);

        Assert.Equal(0, purchase.Run.Coins);
        Assert.Equal(52, purchase.Run.PlayerTeam.Members[0].LevelOverride);
        Assert.Equal(52, setup.State.GetCombatant("player-1").GetStat("level"));
    }

    [Fact]
    public void Teach_technique_purchase_spends_coins_and_adds_the_technique_for_later_battles()
    {
        var run = StartTowerRun() with { Coins = TowerShopService.TeachTechniqueCost };
        var offer = TowerShopService.GetOffers(run).Single(x =>
            x.Kind == TowerShopOfferKind.TeachTechnique
            && x.ArchetypeId == "spark-kit"
            && x.TechniqueId == "spark-bolt");

        var purchase = TowerShopService.Purchase(run, offer);
        var encounter = TowerRunService.BeginEncounter(purchase.Run, encounterSeed: 11);
        var session = BattleSession.Start(
            encounter.Run.Session,
            encounter.PlayerTeam,
            encounter.RivalTeam,
            seed: encounter.Seed);

        Assert.Equal(0, purchase.Run.Coins);
        Assert.Contains("spark-bolt", purchase.Run.PlayerTeam.Members[0].SelectedTechniqueIds);
        Assert.Contains(session.ScreenState.Actions, action => action.TechniqueId == "spark-bolt");
    }

    [Fact]
    public void Presetless_combatant_with_base_stats_gets_level_up_offer_and_gains_real_battle_stats()
    {
        WriteTowerShopRulesPack(root);
        WritePresetlessCombatantRosterPack(Path.Combine(root, "roster"));
        var session = new PackLoadService().Load(root);
        var playerTeam = new BattleTeamSetup(
            "player",
            [
                new BattleTeamMemberSetup("iron-herald"),
                new BattleTeamMemberSetup("ember-moth", "default"),
                new BattleTeamMemberSetup("glass-wisp", "default"),
            ],
            "iron-herald");
        var run = TowerRunService.Start(session, playerTeam, seed: 4) with { Coins = TowerShopService.LevelUpCost * 2 };

        var baselineSetup = NormalBattleService.Create(
            session,
            run.PlayerTeam,
            new BattleTeamSetup("rival", [new BattleTeamMemberSetup("hammer-lynx", "default")], "hammer-lynx"));
        var baseline = baselineSetup.State.GetCombatant("player-1");

        var offer = Assert.Single(TowerShopService.GetOffers(run), x =>
            x.Kind == TowerShopOfferKind.LevelUp
            && x.ArchetypeId == "iron-herald");
        Assert.Equal(50, offer.CurrentLevel);
        Assert.Equal(52, offer.NextLevel);
        Assert.Equal(TowerShopService.LevelUpCost, offer.Cost);

        var purchase = TowerShopService.Purchase(run, offer);
        var upgradedSetup = NormalBattleService.Create(
            session,
            purchase.Run.PlayerTeam,
            new BattleTeamSetup("rival", [new BattleTeamMemberSetup("hammer-lynx", "default")], "hammer-lynx"));
        var upgraded = upgradedSetup.State.GetCombatant("player-1");

        Assert.Equal(52, purchase.Run.PlayerTeam.Members[0].LevelOverride);
        Assert.Equal(52, upgraded.GetStat("level"));
        Assert.True(upgraded.GetStat("hp") > baseline.GetStat("hp"));
        Assert.True(upgraded.GetStat("attack") > baseline.GetStat("attack"));
        Assert.True(upgraded.GetStat("specialAttack") > baseline.GetStat("specialAttack"));
        Assert.True(upgraded.GetStat("speed") > baseline.GetStat("speed"));
    }

    [Fact]
    public void Presetless_combatant_without_base_stats_scales_fixed_stats_cleanly_on_level_up()
    {
        WriteTowerShopRulesPack(root);
        WritePresetlessCombatantRosterPack(Path.Combine(root, "roster"));
        var session = new PackLoadService().Load(root);
        var playerTeam = new BattleTeamSetup(
            "player",
            [
                new BattleTeamMemberSetup("fixed-golem"),
                new BattleTeamMemberSetup("ember-moth", "default"),
                new BattleTeamMemberSetup("glass-wisp", "default"),
            ],
            "fixed-golem");
        var run = TowerRunService.Start(session, playerTeam, seed: 4) with { Coins = TowerShopService.LevelUpCost };

        var offer = Assert.Single(TowerShopService.GetOffers(run), x =>
            x.Kind == TowerShopOfferKind.LevelUp
            && x.ArchetypeId == "fixed-golem");
        var purchase = TowerShopService.Purchase(run, offer);

        var setup = NormalBattleService.Create(
            session,
            purchase.Run.PlayerTeam,
            new BattleTeamSetup("rival", [new BattleTeamMemberSetup("hammer-lynx", "default")], "hammer-lynx"));
        var upgraded = setup.State.GetCombatant("player-1");

        Assert.Equal(52, upgraded.GetStat("level"));
        Assert.Equal(156, upgraded.GetStat("hp"));
        Assert.Equal(104, upgraded.GetStat("attack"));
    }

    [Fact]
    public void Shop_hides_strictly_obsolete_techniques_while_keeping_utility_priority_healing_and_accurate_moves()
    {
        WriteSmartFilterRulesPack(root);
        WriteSmartFilterRosterPack(Path.Combine(root, "roster"));
        var session = new PackLoadService().Load(root);
        var playerTeam = new BattleTeamSetup(
            "player",
            [new BattleTeamMemberSetup("flame-drake", "default")],
            "flame-drake");
        var run = TowerRunService.Start(session, playerTeam, seed: 4);

        var teachableIds = TowerShopService.GetOffers(run)
            .Where(x => x.Kind == TowerShopOfferKind.TeachTechnique)
            .Select(x => x.TechniqueId)
            .ToArray();

        // Obsolete: ember (40 fire special, 100 acc, 10% burn) is strictly dominated by blaze-stream (90 fire special, 100 acc, 10% burn)
        // Obsolete: scratch (40 normal physical, 100 acc, crit 1) is strictly dominated by slash (70 normal physical, 100 acc, crit 2)
        Assert.DoesNotContain("ember", teachableIds);
        Assert.DoesNotContain("scratch", teachableIds);

        // Kept: priority move, healing move, status move, and 100%-acc move when equipped stronger move is only 80% acc
        Assert.Contains("quick-attack", teachableIds);
        Assert.Contains("drain-flame", teachableIds);
        Assert.Contains("ghost-flame", teachableIds);
        Assert.Contains("surf", teachableIds);
    }

    [Fact]
    public void Teaching_a_fifth_technique_requires_replacing_an_equipped_technique()
    {
        WriteSmartFilterRulesPack(root);
        WriteSmartFilterRosterPack(Path.Combine(root, "roster"));
        var session = new PackLoadService().Load(root);
        var playerTeam = new BattleTeamSetup(
            "player",
            [
                new BattleTeamMemberSetup(
                    "flame-drake",
                    "default",
                    selectedTechniqueIds: ["blaze-stream", "slash", "torrent-burst", "ghost-flame"]),
            ],
            "flame-drake");
        var run = TowerRunService.Start(session, playerTeam, seed: 4) with { Coins = TowerShopService.TeachTechniqueCost };
        var offer = TowerShopService.GetOffers(run).Single(x =>
            x.Kind == TowerShopOfferKind.TeachTechnique
            && x.TechniqueId == "quick-attack");

        Assert.True(TowerShopService.RequiresTechniqueReplacement(run, offer));
        Assert.Throws<InvalidOperationException>(() => TowerShopService.Purchase(run, offer));
        Assert.Throws<InvalidOperationException>(() => TowerShopService.Purchase(run, offer, replaceTechniqueId: "surf"));

        var purchase = TowerShopService.Purchase(run, offer, replaceTechniqueId: "slash");
        var equipped = purchase.Run.PlayerTeam.Members[0].SelectedTechniqueIds;
        var encounter = TowerRunService.BeginEncounter(purchase.Run, encounterSeed: 7);
        var battle = BattleSession.Start(encounter.Run.Session, encounter.PlayerTeam, encounter.RivalTeam, seed: encounter.Seed);

        Assert.Equal(0, purchase.Run.Coins);
        Assert.Equal(TowerShopService.MaxEquippedTechniques, equipped.Count);
        Assert.Equal(["blaze-stream", "quick-attack", "torrent-burst", "ghost-flame"], equipped);
        Assert.Contains(battle.ScreenState.Actions, a => a.TechniqueId == "quick-attack");
        Assert.DoesNotContain(battle.ScreenState.Actions, a => a.TechniqueId == "slash");
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private TowerRunState StartTowerRun()
    {
        WriteTowerShopRulesPack(root);
        WriteTowerShopRosterPack(Path.Combine(root, "roster"));
        var session = new PackLoadService().Load(root);
        var playerTeam = new BattleTeamSetup(
            "player",
            [
                new BattleTeamMemberSetup("spark-kit", "default"),
                new BattleTeamMemberSetup("ember-moth", "default"),
                new BattleTeamMemberSetup("glass-wisp", "default"),
            ],
            "spark-kit");

        return TowerRunService.Start(session, playerTeam, seed: 4);
    }

    private static void WritePack(string directory, string json)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "pack.json"), json);
    }

    private static void WriteTowerShopRulesPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "arena-rules",
          "ruleset": {
            "id": "arena-rules",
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
              },
              {
                "id": "spark-bolt",
                "displayName": "Spark Bolt",
                "affinityId": "neutral",
                "categoryId": "special",
                "power": 90,
                "accuracy": 100
              },
              {
                "id": "guard",
                "displayName": "Guard",
                "affinityId": "neutral",
                "categoryId": "default",
                "power": 0,
                "accuracy": 100
              }
            ]
          }
        }
        """);
    }

    private static void WriteTowerShopRosterPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "arena-roster",
          "ruleset": {
            "id": "arena-roster",
            "combatants": [
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "affinityIds": [ "neutral" ],
                "stats": { "level": 50, "hp": 100, "attack": 120, "defense": 50, "specialAttack": 120, "specialDefense": 50, "speed": 30 },
                "baseStats": { "hp": 35, "attack": 55, "defense": 40, "specialAttack": 50, "specialDefense": 50, "speed": 90 },
                "techniqueIds": [ "jab" ],
                "techniquePoolIds": [ "jab", "spark-bolt", "guard" ],
                "presets": [
                  { "id": "default", "displayName": "Default", "techniqueIds": [ "jab" ], "level": 50 }
                ]
              },
              {
                "id": "ember-moth",
                "displayName": "Ember Moth",
                "affinityIds": [ "neutral" ],
                "stats": { "level": 50, "hp": 100, "attack": 120, "defense": 50, "specialAttack": 120, "specialDefense": 50, "speed": 29 },
                "baseStats": { "hp": 35, "attack": 55, "defense": 40, "specialAttack": 50, "specialDefense": 50, "speed": 90 },
                "techniqueIds": [ "jab" ],
                "techniquePoolIds": [ "jab" ],
                "presets": [
                  { "id": "default", "displayName": "Default", "techniqueIds": [ "jab" ], "level": 50 }
                ]
              },
              {
                "id": "glass-wisp",
                "displayName": "Glass Wisp",
                "affinityIds": [ "neutral" ],
                "stats": { "level": 50, "hp": 100, "attack": 120, "defense": 50, "specialAttack": 120, "specialDefense": 50, "speed": 28 },
                "baseStats": { "hp": 35, "attack": 55, "defense": 40, "specialAttack": 50, "specialDefense": 50, "speed": 90 },
                "techniqueIds": [ "jab" ],
                "techniquePoolIds": [ "jab" ],
                "presets": [
                  { "id": "default", "displayName": "Default", "techniqueIds": [ "jab" ], "level": 50 }
                ]
              },
              {
                "id": "hammer-lynx",
                "displayName": "Hammer Lynx",
                "affinityIds": [ "neutral" ],
                "stats": { "level": 50, "hp": 20, "attack": 1, "defense": 0, "specialAttack": 1, "specialDefense": 0, "speed": 3 },
                "baseStats": { "hp": 20, "attack": 1, "defense": 1, "specialAttack": 1, "specialDefense": 1, "speed": 1 },
                "techniqueIds": [ "jab" ],
                "presets": [
                  { "id": "default", "displayName": "Default", "techniqueIds": [ "jab" ], "level": 50 }
                ]
              },
              {
                "id": "moss-orb",
                "displayName": "Moss Orb",
                "affinityIds": [ "neutral" ],
                "stats": { "level": 50, "hp": 20, "attack": 1, "defense": 0, "specialAttack": 1, "specialDefense": 0, "speed": 2 },
                "baseStats": { "hp": 20, "attack": 1, "defense": 1, "specialAttack": 1, "specialDefense": 1, "speed": 1 },
                "techniqueIds": [ "jab" ],
                "presets": [
                  { "id": "default", "displayName": "Default", "techniqueIds": [ "jab" ], "level": 50 }
                ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "affinityIds": [ "neutral" ],
                "stats": { "level": 50, "hp": 20, "attack": 1, "defense": 0, "specialAttack": 1, "specialDefense": 0, "speed": 1 },
                "baseStats": { "hp": 20, "attack": 1, "defense": 1, "specialAttack": 1, "specialDefense": 1, "speed": 1 },
                "techniqueIds": [ "jab" ],
                "presets": [
                  { "id": "default", "displayName": "Default", "techniqueIds": [ "jab" ], "level": 50 }
                ]
              }
            ]
          }
        }
        """);
    }

    private static void WritePresetlessCombatantRosterPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "arena-presetless-roster",
          "ruleset": {
            "id": "arena-presetless-roster",
            "combatants": [
              {
                "id": "iron-herald",
                "displayName": "Iron Herald",
                "affinityIds": [ "neutral" ],
                "stats": { "level": 50, "hp": 150, "attack": 95, "defense": 95, "specialAttack": 120, "specialDefense": 90, "speed": 105 },
                "baseStats": { "hp": 75, "attack": 75, "defense": 75, "specialAttack": 100, "specialDefense": 70, "speed": 85 },
                "techniqueIds": [ "jab" ],
                "techniquePoolIds": [ "jab", "spark-bolt" ]
              },
              {
                "id": "fixed-golem",
                "displayName": "Fixed Golem",
                "affinityIds": [ "neutral" ],
                "stats": { "level": 50, "hp": 150, "attack": 100, "defense": 100, "specialAttack": 80, "specialDefense": 80, "speed": 50 },
                "techniqueIds": [ "jab" ]
              },
              {
                "id": "ember-moth",
                "displayName": "Ember Moth",
                "affinityIds": [ "neutral" ],
                "stats": { "level": 50, "hp": 100, "attack": 120, "defense": 50, "specialAttack": 120, "specialDefense": 50, "speed": 29 },
                "baseStats": { "hp": 35, "attack": 55, "defense": 40, "specialAttack": 50, "specialDefense": 50, "speed": 90 },
                "techniqueIds": [ "jab" ],
                "presets": [ { "id": "default", "displayName": "Default", "techniqueIds": [ "jab" ], "level": 50 } ]
              },
              {
                "id": "glass-wisp",
                "displayName": "Glass Wisp",
                "affinityIds": [ "neutral" ],
                "stats": { "level": 50, "hp": 100, "attack": 120, "defense": 50, "specialAttack": 120, "specialDefense": 50, "speed": 28 },
                "baseStats": { "hp": 35, "attack": 55, "defense": 40, "specialAttack": 50, "specialDefense": 50, "speed": 90 },
                "techniqueIds": [ "jab" ],
                "presets": [ { "id": "default", "displayName": "Default", "techniqueIds": [ "jab" ], "level": 50 } ]
              },
              {
                "id": "hammer-lynx",
                "displayName": "Hammer Lynx",
                "affinityIds": [ "neutral" ],
                "stats": { "level": 50, "hp": 20, "attack": 1, "defense": 0, "specialAttack": 1, "specialDefense": 0, "speed": 3 },
                "baseStats": { "hp": 20, "attack": 1, "defense": 1, "specialAttack": 1, "specialDefense": 1, "speed": 1 },
                "techniqueIds": [ "jab" ],
                "presets": [ { "id": "default", "displayName": "Default", "techniqueIds": [ "jab" ], "level": 50 } ]
              },
              {
                "id": "moss-orb",
                "displayName": "Moss Orb",
                "affinityIds": [ "neutral" ],
                "stats": { "level": 50, "hp": 20, "attack": 1, "defense": 0, "specialAttack": 1, "specialDefense": 0, "speed": 2 },
                "baseStats": { "hp": 20, "attack": 1, "defense": 1, "specialAttack": 1, "specialDefense": 1, "speed": 1 },
                "techniqueIds": [ "jab" ],
                "presets": [ { "id": "default", "displayName": "Default", "techniqueIds": [ "jab" ], "level": 50 } ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "affinityIds": [ "neutral" ],
                "stats": { "level": 50, "hp": 20, "attack": 1, "defense": 0, "specialAttack": 1, "specialDefense": 0, "speed": 1 },
                "baseStats": { "hp": 20, "attack": 1, "defense": 1, "specialAttack": 1, "specialDefense": 1, "speed": 1 },
                "techniqueIds": [ "jab" ],
                "presets": [ { "id": "default", "displayName": "Default", "techniqueIds": [ "jab" ], "level": 50 } ]
              }
            ]
          }
        }
        """);
    }

    private static void WriteSmartFilterRulesPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "smart-filter-rules",
          "ruleset": {
            "id": "smart-filter-rules",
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
            "affinities": [
              { "id": "fire" },
              { "id": "water" },
              { "id": "normal" }
            ],
            "tokens": [
              { "id": "burn", "scope": "combatant" }
            ],
            "techniques": [
              {
                "id": "ember",
                "displayName": "Ember",
                "affinityId": "fire",
                "categoryId": "special",
                "power": 40,
                "accuracy": 100,
                "effects": [
                  { "phase": "beforeAction", "kind": "modifyCriticalStage", "amount": 1 },
                  { "phase": "afterAction", "kind": "applyToken", "target": "target", "tokenId": "burn", "chancePercent": 10 }
                ]
              },
              {
                "id": "blaze-stream",
                "displayName": "Blaze Stream",
                "affinityId": "fire",
                "categoryId": "special",
                "power": 90,
                "accuracy": 100,
                "effects": [
                  { "phase": "beforeAction", "kind": "modifyCriticalStage", "amount": 1 },
                  { "phase": "afterAction", "kind": "applyToken", "target": "target", "tokenId": "burn", "chancePercent": 10 }
                ]
              },
              {
                "id": "drain-flame",
                "displayName": "Drain Flame",
                "affinityId": "fire",
                "categoryId": "special",
                "power": 60,
                "accuracy": 100,
                "effects": [
                  { "phase": "afterAction", "kind": "heal", "target": "user", "amount": 20 }
                ]
              },
              {
                "id": "ghost-flame",
                "displayName": "Ghost Flame",
                "affinityId": "fire",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 85,
                "effects": [
                  { "phase": "afterAction", "kind": "applyToken", "target": "target", "tokenId": "burn", "chancePercent": 100 }
                ]
              },
              {
                "id": "scratch",
                "displayName": "Scratch",
                "affinityId": "normal",
                "categoryId": "physical",
                "power": 40,
                "accuracy": 100,
                "effects": [
                  { "phase": "beforeAction", "kind": "modifyCriticalStage", "amount": 1 }
                ]
              },
              {
                "id": "slash",
                "displayName": "Slash",
                "affinityId": "normal",
                "categoryId": "physical",
                "power": 70,
                "accuracy": 100,
                "effects": [
                  { "phase": "beforeAction", "kind": "modifyCriticalStage", "amount": 2 }
                ]
              },
              {
                "id": "quick-attack",
                "displayName": "Quick Attack",
                "affinityId": "normal",
                "categoryId": "physical",
                "power": 40,
                "accuracy": 100,
                "priority": 1,
                "effects": [
                  { "phase": "beforeAction", "kind": "modifyCriticalStage", "amount": 1 }
                ]
              },
              {
                "id": "surf",
                "displayName": "Surf",
                "affinityId": "water",
                "categoryId": "special",
                "power": 90,
                "accuracy": 100
              },
              {
                "id": "torrent-burst",
                "displayName": "Torrent Burst",
                "affinityId": "water",
                "categoryId": "special",
                "power": 110,
                "accuracy": 80
              }
            ]
          }
        }
        """);
    }

    private static void WriteSmartFilterRosterPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "smart-filter-roster",
          "ruleset": {
            "id": "smart-filter-roster",
            "combatants": [
              {
                "id": "flame-drake",
                "displayName": "Flame Drake",
                "affinityIds": [ "fire" ],
                "stats": { "level": 50, "hp": 120, "attack": 90, "defense": 80, "specialAttack": 110, "specialDefense": 85, "speed": 95 },
                "baseStats": { "hp": 78, "attack": 84, "defense": 78, "specialAttack": 109, "specialDefense": 85, "speed": 100 },
                "techniqueIds": [ "blaze-stream", "slash", "torrent-burst" ],
                "techniquePoolIds": [ "ember", "blaze-stream", "drain-flame", "ghost-flame", "scratch", "slash", "quick-attack", "surf", "torrent-burst" ],
                "presets": [
                  { "id": "default", "displayName": "Default", "techniqueIds": [ "blaze-stream", "slash", "torrent-burst" ], "level": 50 }
                ]
              },
              {
                "id": "target-dummy",
                "displayName": "Target Dummy",
                "affinityIds": [ "normal" ],
                "stats": { "level": 50, "hp": 100, "attack": 20, "defense": 20, "specialAttack": 20, "specialDefense": 20, "speed": 10 },
                "baseStats": { "hp": 40, "attack": 20, "defense": 20, "specialAttack": 20, "specialDefense": 20, "speed": 10 },
                "techniqueIds": [ "scratch" ],
                "presets": [
                  { "id": "default", "displayName": "Default", "techniqueIds": [ "scratch" ], "level": 50 }
                ]
              }
            ]
          }
        }
        """);
    }
}
