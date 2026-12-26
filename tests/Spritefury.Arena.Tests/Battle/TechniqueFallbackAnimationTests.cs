using SuppaBattle.Core;

namespace Spritefury.Arena.Tests;

public sealed class TechniqueFallbackAnimationTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"spritefury-arena-fallback-{Guid.NewGuid():N}");

    public TechniqueFallbackAnimationTests()
    {
        Directory.CreateDirectory(root);
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("body-check", "fallback-impact")]
    [InlineData("fixed-strike", "fallback-impact")]
    [InlineData("level-strike", "fallback-impact")]
    [InlineData("checked-strike", "fallback-impact")]
    [InlineData("rising-strike", "fallback-impact")]
    [InlineData("quick-stance", "fallback-focus")]
    [InlineData("life-tithe", "fallback-focus")]
    [InlineData("charged-utility", "fallback-focus")]
    [InlineData("side-strike", "fallback-focus")]
    public void Technique_without_own_animation_uses_fallback_matching_whether_it_strikes_the_opponent(
        string techniqueId,
        string expectedFallbackAnimationId)
    {
        var loaded = LoadFallbackPacks();
        Assert.DoesNotContain(loaded.ValidationIssues, x => x.Severity == SuppaBattle.Content.ContentPackValidationSeverity.Error);
        var expectedRoot = loaded.Pack.Presentation.Animations.Single(x => x.Id == expectedFallbackAnimationId).Root;

        var cue = TechniqueCue(loaded, techniqueId);

        Assert.Equal(techniqueId, cue.SourceId);
        Assert.Equal(expectedRoot, cue.Root);
    }

    private static BattleVisualCue TechniqueCue(LoadedPackSession loaded, string techniqueId)
    {
        var session = BattleSession.Start(loaded, "spark-kit", "stone-bulwark");
        var player = loaded.Pack.Ruleset.CreateCombatant("player-1", "player", "spark-kit");
        var enemy = loaded.Pack.Ruleset.CreateCombatant("rival-1", "rival", "stone-bulwark");
        var state = BattleState.Create([player, enemy], ["player", "rival"]);
        var turnResult = new TurnResult(
            state,
            [new BattleEvent(BattleEventKind.TechniqueUsed, "player-1", "rival-1", techniqueId)],
            []);

        var steps = BattlePresentationBuilder.Build(loaded, turnResult);
        var frames = BattlePresentationBuilder.BuildPlaybackFrames(loaded, session.ScreenState, steps, [], session.ScreenState);
        return Assert.Single(frames, frame => frame.VisualCue is not null).VisualCue!;
    }

    private LoadedPackSession LoadFallbackPacks()
    {
        WritePack(root, """
        {
          "id": "fallback-rules",
          "ruleset": {
            "id": "fallback-rules",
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
                "id": "body-check",
                "displayName": "Body Check",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 20,
                "accuracy": 100
              },
              {
                "id": "fixed-strike",
                "displayName": "Fixed Strike",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  { "phase": "afterAction", "kind": "dealDamage", "target": "target", "amount": 20, "when": { "kind": "actionHit" } }
                ]
              },
              {
                "id": "level-strike",
                "displayName": "Level Strike",
                "affinityId": "neutral",
                "categoryId": "special",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  { "phase": "afterAction", "kind": "dealDamage", "target": "opponentActive", "amount": { "kind": "level", "actor": "user" } }
                ]
              },
              {
                "id": "checked-strike",
                "displayName": "Checked Strike",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  { "phase": "afterAction", "kind": "damageAndFailAction", "target": "target", "amount": 10, "detailId": "checked-strike.stopped" }
                ]
              },
              {
                "id": "rising-strike",
                "displayName": "Rising Strike",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  { "phase": "beforeAction", "kind": "modifyBasePower", "amount": 40 }
                ]
              },
              {
                "id": "side-strike",
                "displayName": "Side Strike",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  { "phase": "afterAction", "kind": "dealDamage", "target": "targetSide", "amount": 20 }
                ]
              },
              {
                "id": "quick-stance",
                "displayName": "Quick Stance",
                "affinityId": "neutral",
                "power": 0,
                "accuracy": 100,
                "targeting": "self"
              },
              {
                "id": "life-tithe",
                "displayName": "Life Tithe",
                "affinityId": "neutral",
                "categoryId": "status",
                "power": 0,
                "accuracy": 100,
                "targeting": "self",
                "effects": [
                  { "phase": "afterAction", "kind": "dealDamage", "target": "user", "amount": 10 }
                ]
              },
              {
                "id": "charged-utility",
                "displayName": "Charged Utility",
                "affinityId": "neutral",
                "categoryId": "utility",
                "power": 30,
                "accuracy": 100
              }
            ]
          }
        }
        """);
        WritePack(Path.Combine(root, "animations"), """
        {
          "id": "fallback-animations",
          "presentation": {
            "animations": [
              {
                "id": "fallback-impact",
                "root": { "kind": "shakeActor", "target": "target", "amplitude": 4, "durationMs": 120 }
              },
              {
                "id": "fallback-focus",
                "root": { "kind": "flash", "target": "user", "color": "#DDF8FF", "durationMs": 140 }
              }
            ]
          }
        }
        """);
        WritePack(Path.Combine(root, "roster"), """
        {
          "id": "fallback-roster",
          "ruleset": {
            "id": "fallback-roster",
            "combatants": [
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 25 },
                "techniqueIds": [ "body-check", "fixed-strike", "level-strike", "checked-strike", "rising-strike", "side-strike" ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 20, "defense": 15, "speed": 10 },
                "techniqueIds": [ "quick-stance", "life-tithe", "charged-utility" ]
              }
            ]
          }
        }
        """);

        return new PackLoadService().Load(root);
    }

    private static void WritePack(string directory, string json)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "pack.json"), json);
    }
}
