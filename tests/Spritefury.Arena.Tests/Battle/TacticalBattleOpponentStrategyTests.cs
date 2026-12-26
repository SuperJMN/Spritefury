
namespace Spritefury.Arena.Tests;

public sealed class TacticalBattleOpponentStrategyTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"spritefury-arena-ai-{Guid.NewGuid():N}");

    public TacticalBattleOpponentStrategyTests()
    {
        Directory.CreateDirectory(root);
    }

    [Fact]
    public async Task Rival_uses_finishing_technique_instead_of_first_technique()
    {
        WriteRulesPack("""
        [
          { "id": "brace", "displayName": "Brace", "affinityId": "neutral", "categoryId": "status", "power": 0, "accuracy": 100, "targeting": "self" },
          { "id": "weak-hit", "displayName": "Weak Hit", "affinityId": "neutral", "categoryId": "physical", "power": 1, "accuracy": 100 },
          { "id": "finisher", "displayName": "Finisher", "affinityId": "neutral", "categoryId": "physical", "power": 100, "accuracy": 100 }
        ]
        """);
        WriteRosterPack("""
        [
          {
            "id": "spark-kit",
            "displayName": "Spark Kit",
            "affinityIds": [ "neutral" ],
            "stats": { "hp": 70, "attack": 0, "defense": 0, "speed": 20 },
            "techniqueIds": [ "brace" ]
          },
          {
            "id": "stone-rival",
            "displayName": "Stone Rival",
            "affinityIds": [ "neutral" ],
            "stats": { "hp": 100, "attack": 10, "defense": 0, "speed": 10 },
            "techniqueIds": [ "weak-hit", "finisher" ]
          }
        ]
        """);
        var session = BattleSession.Start(new PackLoadService().Load(root), "spark-kit", "stone-rival");

        var playback = session.ChooseCommand(BattleCommand.UseTechnique("brace"));

        Assert.Equal(BattleOutcomeKind.EnemyWon, session.ScreenState.Outcome.Kind);
        Assert.Contains(playback.PresentationSteps, x =>
            x.Kind == BattleTimelineStepKind.TechniqueUsed &&
            x.SubjectId == "rival-1" &&
            x.SourceId == "finisher");
    }

    [Fact]
    public async Task Rival_skips_empty_resource_technique_when_a_payable_alternative_exists()
    {
        WriteRulesPack("""
        [
          { "id": "brace", "displayName": "Brace", "affinityId": "neutral", "categoryId": "status", "power": 0, "accuracy": 100, "targeting": "self" },
          { "id": "empty-blast", "displayName": "Empty Blast", "affinityId": "neutral", "categoryId": "physical", "power": 100, "accuracy": 100, "baseResource": 0, "resourceCost": 1 },
          { "id": "steady-hit", "displayName": "Steady Hit", "affinityId": "neutral", "categoryId": "physical", "power": 30, "accuracy": 100 }
        ]
        """);
        WriteRosterPack("""
        [
          {
            "id": "spark-kit",
            "displayName": "Spark Kit",
            "affinityIds": [ "neutral" ],
            "stats": { "hp": 100, "attack": 0, "defense": 0, "speed": 20 },
            "techniqueIds": [ "brace" ]
          },
          {
            "id": "resource-rival",
            "displayName": "Resource Rival",
            "affinityIds": [ "neutral" ],
            "stats": { "hp": 100, "attack": 10, "defense": 0, "speed": 10 },
            "techniqueIds": [ "empty-blast", "steady-hit" ]
          }
        ]
        """);
        var session = BattleSession.Start(new PackLoadService().Load(root), "spark-kit", "resource-rival");

        var playback = session.ChooseCommand(BattleCommand.UseTechnique("brace"));

        Assert.Equal(60, session.ScreenState.Player.CurrentHealth);
        Assert.Contains(playback.PresentationSteps, x =>
            x.Kind == BattleTimelineStepKind.TechniqueUsed &&
            x.SubjectId == "rival-1" &&
            x.SourceId == "steady-hit");
        Assert.DoesNotContain(playback.PresentationSteps, x => x.SourceId == "empty-blast");
    }

    [Fact]
    public async Task Rival_uses_pack_ai_hints_for_non_damage_strategy()
    {
        WriteRulesPack("""
        [
          { "id": "brace", "displayName": "Brace", "affinityId": "neutral", "categoryId": "status", "power": 0, "accuracy": 100, "targeting": "self" },
          { "id": "weak-hit", "displayName": "Weak Hit", "affinityId": "neutral", "categoryId": "physical", "power": 1, "accuracy": 100 },
          {
            "id": "battle-plan",
            "displayName": "Battle Plan",
            "affinityId": "neutral",
            "categoryId": "status",
            "power": 0,
            "accuracy": 100,
            "targeting": "self",
            "aiHints": {
              "roles": [ "setup" ],
              "weights": { "base": 60 }
            }
          }
        ]
        """);
        WriteRosterPack("""
        [
          {
            "id": "spark-kit",
            "displayName": "Spark Kit",
            "affinityIds": [ "neutral" ],
            "stats": { "hp": 100, "attack": 0, "defense": 0, "speed": 20 },
            "techniqueIds": [ "brace" ]
          },
          {
            "id": "planning-rival",
            "displayName": "Planning Rival",
            "affinityIds": [ "neutral" ],
            "stats": { "hp": 100, "attack": 0, "defense": 0, "speed": 10 },
            "techniqueIds": [ "weak-hit", "battle-plan" ]
          }
        ]
        """);
        var session = BattleSession.Start(new PackLoadService().Load(root), "spark-kit", "planning-rival");

        var playback = session.ChooseCommand(BattleCommand.UseTechnique("brace"));

        Assert.Contains(playback.PresentationSteps, x =>
            x.Kind == BattleTimelineStepKind.TechniqueUsed &&
            x.SubjectId == "rival-1" &&
            x.SourceId == "battle-plan");
    }

    [Fact]
    public async Task Expert_looks_ahead_and_sets_up_when_it_wins_the_next_exchange()
    {
        WriteRulesPack("""
        [
          { "id": "brace", "displayName": "Brace", "affinityId": "neutral", "categoryId": "status", "power": 0, "accuracy": 100, "targeting": "self" },
          {
            "id": "focus-charge",
            "displayName": "Focus Charge",
            "affinityId": "neutral",
            "categoryId": "status",
            "power": 0,
            "accuracy": 100,
            "targeting": "self",
            "effects": [
              { "phase": "afterAction", "kind": "modifyStatStage", "target": "user", "statId": "attack", "amount": 6 }
            ]
          },
          { "id": "closing-strike", "displayName": "Closing Strike", "affinityId": "neutral", "categoryId": "physical", "power": 1, "accuracy": 100 }
        ]
        """);
        WriteRosterPack("""
        [
          {
            "id": "spark-kit",
            "displayName": "Spark Kit",
            "affinityIds": [ "neutral" ],
            "stats": { "hp": 70, "attack": 0, "defense": 0, "speed": 20 },
            "techniqueIds": [ "brace" ]
          },
          {
            "id": "planner-rival",
            "displayName": "Planner Rival",
            "affinityIds": [ "neutral" ],
            "stats": { "hp": 100, "attack": 20, "defense": 0, "speed": 10 },
            "techniqueIds": [ "closing-strike", "focus-charge" ]
          }
        ]
        """);
        var session = BattleSession.Start(
            new PackLoadService().Load(root),
            "spark-kit",
            "planner-rival",
            new TacticalBattleOpponentStrategy(BattleAiProfile.Expert));

        var setupTurn = session.ChooseCommand(BattleCommand.UseTechnique("brace"));

        Assert.Contains(setupTurn.PresentationSteps, x =>
            x.Kind == BattleTimelineStepKind.TechniqueUsed &&
            x.SubjectId == "rival-1" &&
            x.SourceId == "focus-charge");

        var closingTurn = session.ChooseCommand(BattleCommand.UseTechnique("brace"));

        Assert.Equal(BattleOutcomeKind.EnemyWon, session.ScreenState.Outcome.Kind);
        Assert.Contains(closingTurn.PresentationSteps, x =>
            x.Kind == BattleTimelineStepKind.TechniqueUsed &&
            x.SubjectId == "rival-1" &&
            x.SourceId == "closing-strike");
    }

    [Fact]
    public async Task Rival_does_not_repeat_an_active_hazard_without_stack_or_refresh_value()
    {
        WritePack(root, """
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
            "tokens": [
              { "id": "caltrops", "scope": "side" }
            ],
            "techniques": [
              { "id": "brace", "displayName": "Brace", "affinityId": "neutral", "categoryId": "status", "power": 0, "accuracy": 100, "targeting": "self" },
              {
                "id": "scatter-caltrops",
                "displayName": "Scatter Caltrops",
                "affinityId": "neutral",
                "categoryId": "status",
                "power": 0,
                "accuracy": 100,
                "targeting": "opposingSide",
                "effects": [
                  { "phase": "afterAction", "kind": "applyToken", "target": "targetSide", "tokenId": "caltrops" }
                ],
                "aiHints": {
                  "roles": [ "hazard", "setup" ],
                  "weights": { "base": 80, "opponentHasReserves": 20 }
                }
              },
              { "id": "tap", "displayName": "Tap", "affinityId": "neutral", "categoryId": "physical", "power": 1, "accuracy": 100 }
            ]
          }
        }
        """);
        WriteRosterPack("""
        [
          {
            "id": "spark-kit",
            "displayName": "Spark Kit",
            "affinityIds": [ "neutral" ],
            "stats": { "hp": 100, "attack": 0, "defense": 0, "speed": 20 },
            "techniqueIds": [ "brace" ]
          },
          {
            "id": "reserve-kit",
            "displayName": "Reserve Kit",
            "affinityIds": [ "neutral" ],
            "stats": { "hp": 100, "attack": 0, "defense": 0, "speed": 20 },
            "techniqueIds": [ "brace" ]
          },
          {
            "id": "hazard-rival",
            "displayName": "Hazard Rival",
            "affinityIds": [ "neutral" ],
            "stats": { "hp": 100, "attack": 10, "defense": 0, "speed": 10 },
            "techniqueIds": [ "scatter-caltrops", "tap" ]
          }
        ]
        """);
        var session = BattleSession.Start(
            new PackLoadService().Load(root),
            new BattleTeamSetup("player", ["spark-kit", "reserve-kit"], "spark-kit"),
            new BattleTeamSetup("rival", ["hazard-rival"], "hazard-rival"));

        var firstTurn = session.ChooseCommand(BattleCommand.UseTechnique("brace"));

        Assert.Contains(firstTurn.PresentationSteps, x =>
            x.Kind == BattleTimelineStepKind.TechniqueUsed &&
            x.SubjectId == "rival-1" &&
            x.SourceId == "scatter-caltrops");
        Assert.Contains(session.ScreenState.PlayerSide.Tokens, x => x.Id == "caltrops");

        var secondTurn = session.ChooseCommand(BattleCommand.UseTechnique("brace"));

        Assert.DoesNotContain(secondTurn.PresentationSteps, x =>
            x.Kind == BattleTimelineStepKind.TechniqueUsed &&
            x.SubjectId == "rival-1" &&
            x.SourceId == "scatter-caltrops");
        Assert.Contains(secondTurn.PresentationSteps, x =>
            x.Kind == BattleTimelineStepKind.TechniqueUsed &&
            x.SubjectId == "rival-1" &&
            x.SourceId == "tap");
    }

    [Fact]
    public void Battle_ai_memory_records_player_patterns_and_recent_rival_switches()
    {
        WriteRulesPack("""
        [
          { "id": "ember", "displayName": "Ember", "affinityId": "fire", "categoryId": "physical", "power": 20, "accuracy": 100 },
          { "id": "water-swap", "displayName": "Water Swap", "affinityId": "water", "categoryId": "physical", "power": 20, "accuracy": 100 }
        ]
        """, """
        [
          { "id": "neutral" },
          { "id": "fire" },
          { "id": "water" }
        ]
        """);
        var ruleset = new PackLoadService().Load(root).Pack.Ruleset;

        var memory = BattleAiMemory.Empty
            .RecordPlayerCommand(BattleCommand.UseTechnique("ember"), ruleset)
            .RecordPlayerCommand(BattleCommand.UseTechnique("ember"), ruleset)
            .RecordRivalCommand(BattleCommand.SwitchTo("rival-2"), ruleset);

        Assert.Equal(2, memory.PlayerTechniqueUseCounts["ember"]);
        Assert.Equal(2, memory.PlayerAffinityUseCounts["fire"]);
        Assert.Equal(["technique:ember", "technique:ember"], memory.RecentPlayerCommandKeys);
        Assert.Equal(["rival-2"], memory.RecentRivalSwitchIds);
    }

    [Fact]
    public async Task Rival_switches_when_active_combatant_would_be_defeated()
    {
        WriteRulesPack("""
        [
          { "id": "jab", "displayName": "Jab", "affinityId": "neutral", "categoryId": "physical", "power": 40, "accuracy": 100 },
          { "id": "weak-hit", "displayName": "Weak Hit", "affinityId": "neutral", "categoryId": "physical", "power": 1, "accuracy": 100 },
          { "id": "heavy-hit", "displayName": "Heavy Hit", "affinityId": "neutral", "categoryId": "physical", "power": 60, "accuracy": 100 }
        ]
        """);
        WriteRosterPack("""
        [
          {
            "id": "spark-kit",
            "displayName": "Spark Kit",
            "affinityIds": [ "neutral" ],
            "stats": { "hp": 100, "attack": 50, "defense": 0, "speed": 10 },
            "techniqueIds": [ "jab" ]
          },
          {
            "id": "fragile-decoy",
            "displayName": "Fragile Decoy",
            "affinityIds": [ "neutral" ],
            "stats": { "hp": 20, "attack": 0, "defense": 0, "speed": 1 },
            "techniqueIds": [ "weak-hit" ]
          },
          {
            "id": "stone-guard",
            "displayName": "Stone Guard",
            "affinityIds": [ "neutral" ],
            "stats": { "hp": 200, "attack": 40, "defense": 100, "speed": 5 },
            "techniqueIds": [ "heavy-hit" ]
          }
        ]
        """);
        var session = BattleSession.Start(
            new PackLoadService().Load(root),
            new BattleTeamSetup("player", ["spark-kit"], "spark-kit"),
            new BattleTeamSetup("rival", ["fragile-decoy", "stone-guard"], "fragile-decoy"));

        session.ChooseCommand(BattleCommand.UseTechnique("jab"));

        Assert.Equal("Stone Guard", session.ScreenState.Enemy.DisplayName);
        Assert.Equal(20, session.ScreenState.EnemySide.Team.Single(x => x.ArchetypeId == "fragile-decoy").CurrentHealth);
        Assert.Contains(session.ScreenState.Timeline, x =>
            x.Kind == BattleTimelineStepKind.Switch &&
            x.SubjectId == "rival-1" &&
            x.TargetId == "rival-2" &&
            x.SourceId == "switch");
        Assert.DoesNotContain(session.ScreenState.Timeline, x =>
            x.Kind == BattleTimelineStepKind.Knockout &&
            x.SubjectId == "rival-1");
    }

    [Fact]
    public void Tower_difficulty_presets_map_to_four_distinct_ordered_ai_profiles()
    {
        var profiles = Spritefury.Arena.Godot.Tower.TowerDifficultyOption.Presets
            .Select(option => Assert.IsType<TacticalBattleOpponentStrategy>(option.CreateStrategy()).Profile)
            .ToArray();

        Assert.Equal(4, profiles.Length);
        Assert.Equal(4, profiles.Distinct().Count());
        Assert.Equal(BattleAiProfile.Casual, profiles[0]);
        Assert.Equal(BattleAiProfile.FairTense, profiles[1]);
        Assert.Equal(BattleAiProfile.Tactical, profiles[2]);
        Assert.Equal(BattleAiProfile.Expert, profiles[3]);

        // Strictness progresses monotonically from Easy -> Normal -> Hard -> Expert.
        Assert.True(profiles[0].NearBestTolerance > profiles[1].NearBestTolerance);
        Assert.True(profiles[1].NearBestTolerance > profiles[2].NearBestTolerance);
        Assert.True(profiles[2].NearBestTolerance > profiles[3].NearBestTolerance);
        Assert.True(profiles[2].SimulationSeeds < profiles[3].SimulationSeeds);
    }

    [Fact]
    public void Expert_rejects_suboptimal_moves_that_fall_within_tactical_tolerance()
    {
        WriteRulesPack("""
        [
          { "id": "brace", "displayName": "Brace", "affinityId": "neutral", "categoryId": "status", "power": 0, "accuracy": 100, "targeting": "self" },
          { "id": "slightly-weaker", "displayName": "Slightly Weaker", "affinityId": "neutral", "categoryId": "physical", "power": 28, "accuracy": 100 },
          { "id": "optimal-strike", "displayName": "Optimal Strike", "affinityId": "neutral", "categoryId": "physical", "power": 30, "accuracy": 100 }
        ]
        """);
        WriteRosterPack("""
        [
          {
            "id": "spark-kit",
            "displayName": "Spark Kit",
            "affinityIds": [ "neutral" ],
            "stats": { "hp": 1000, "attack": 0, "defense": 0, "speed": 20 },
            "techniqueIds": [ "brace" ]
          },
          {
            "id": "precision-rival",
            "displayName": "Precision Rival",
            "affinityIds": [ "neutral" ],
            "stats": { "hp": 1000, "attack": 10, "defense": 0, "speed": 10 },
            "techniqueIds": [ "slightly-weaker", "optimal-strike" ]
          }
        ]
        """);
        var pack = new PackLoadService().Load(root);
        var expertSession = BattleSession.Start(pack, "spark-kit", "precision-rival", new TacticalBattleOpponentStrategy(BattleAiProfile.Expert), seed: 1);
        var tacticalSession = BattleSession.Start(pack, "spark-kit", "precision-rival", new TacticalBattleOpponentStrategy(BattleAiProfile.Tactical), seed: 1);

        // Across 12 rounds (varying RoundNumber seed), Expert strictly chooses optimal-strike
        // every round (score delta 2.4 > 0.5 tolerance), while Tactical's 4.0 tolerance mixes in slightly-weaker.
        var tacticalPickedSuboptimal = false;
        for (var round = 0; round < 12; round++)
        {
            var expertPlayback = expertSession.ChooseCommand(BattleCommand.UseTechnique("brace"));
            Assert.Contains(expertPlayback.PresentationSteps, x =>
                x.Kind == BattleTimelineStepKind.TechniqueUsed &&
                x.SubjectId == "rival-1" &&
                x.SourceId == "optimal-strike");

            var tacticalPlayback = tacticalSession.ChooseCommand(BattleCommand.UseTechnique("brace"));
            if (tacticalPlayback.PresentationSteps.Any(x =>
                    x.Kind == BattleTimelineStepKind.TechniqueUsed &&
                    x.SubjectId == "rival-1" &&
                    x.SourceId == "slightly-weaker"))
            {
                tacticalPickedSuboptimal = true;
            }
        }

        Assert.True(tacticalPickedSuboptimal);
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private void WriteRulesPack(string techniquesJson, string? affinitiesJson = null)
    {
        WritePack(root, $$"""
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
            "affinities": {{affinitiesJson ?? """[ { "id": "neutral" } ]"""}},
            "techniques": {{techniquesJson}}
          }
        }
        """);
    }

    private void WriteRosterPack(string combatantsJson)
    {
        WritePack(Path.Combine(root, "roster"), $$"""
        {
          "id": "arena-roster",
          "ruleset": {
            "id": "arena-roster",
            "combatants": {{combatantsJson}}
          }
        }
        """);
    }

    private static void WritePack(string directory, string json)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "pack.json"), json);
    }
}
