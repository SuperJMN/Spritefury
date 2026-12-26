using SuppaBattle.Core;

namespace Spritefury.Arena.Tests;

public sealed class BattleNarrationBuilderTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"spritefury-arena-narration-{Guid.NewGuid():N}");

    public BattleNarrationBuilderTests()
    {
        Directory.CreateDirectory(root);
    }

    [Fact]
    public async Task Turn_playback_uses_localized_narration_and_explains_damage_context()
    {
        WriteLocalizedPack(root);
        var loaded = new PackLoadService().Load(root, "es-ES");
        var session = BattleSession.Start(
            loaded,
            "spark-kit",
            "stone-bulwark",
            new FixedOpponentStrategy(BattleCommand.UseTechnique("brace")));

        var playback = session.ChooseAction("flare");

        var used = Assert.Single(playback.PresentationSteps, x =>
            x.EventKind == BattleEventKind.TechniqueUsed &&
            x.SourceId == "flare");
        var usedNarration = Assert.IsType<BattleNarrationLine>(used.Narration);
        Assert.Equal("Chispa usa Llama.", usedNarration.Text);

        var damage = Assert.Single(playback.PresentationSteps, x =>
            x.Kind == BattleTimelineStepKind.Damage &&
            x.SourceId == "flare");
        var damageNarration = Assert.IsType<BattleNarrationLine>(damage.Narration);
        Assert.Equal("¡Es muy eficaz!", damageNarration.Text);
        var explanation = Assert.IsType<string>(damageNarration.Explanation);
        Assert.Contains("Eléctrico", explanation, StringComparison.Ordinal);
        Assert.Contains("Roca", explanation, StringComparison.Ordinal);
        Assert.Contains("eficaz", explanation, StringComparison.OrdinalIgnoreCase);
        Assert.True(damageNarration.ReadDelayMilliseconds >= 1200);

        var damageFrame = Assert.Single(playback.PlaybackFrames, frame =>
            frame.State.CurrentNarration?.EventKind == BattleEventKind.DamageApplied &&
            frame.State.CurrentNarration.SourceId == "flare");
        Assert.Equal(damageNarration, damageFrame.State.CurrentNarration);
        Assert.Contains(damageNarration, damageFrame.State.Narration);
    }

    [Fact]
    public void Damage_narration_describes_only_contributing_affinities_and_uses_natural_same_affinity_text()
    {
        WriteMultiAffinityPack(root);
        var loaded = new PackLoadService().Load(root, "es-ES");
        var session = BattleSession.Start(
            loaded,
            "spark-kit",
            "mixed-guard",
            new FixedOpponentStrategy(BattleCommand.UseTechnique("brace")));

        var playback = session.ChooseAction("spark-burst");

        var damage = Assert.Single(playback.PresentationSteps, x =>
            x.Kind == BattleTimelineStepKind.Damage &&
            x.SourceId == "spark-burst");
        var damageNarration = Assert.IsType<BattleNarrationLine>(damage.Narration);

        Assert.Equal("¡Es muy eficaz!", damageNarration.Text);
        Assert.Equal(
            "Eléctrico es eficaz contra Roca (x2). Chispa usa una técnica de su mismo tipo (x1.5).",
            damageNarration.Explanation);
    }

    [Theory]
    [InlineData("es-ES", "Chispa usa una técnica de su mismo tipo (x1.5).")]
    [InlineData("en-US", "Spark Kit uses a technique of its own type (x1.5).")]
    public void Same_affinity_text_names_the_rival_when_the_rival_attacks(string locale, string expectedText)
    {
        WriteMultiAffinityPack(root);
        var loaded = new PackLoadService().Load(root, locale);
        var session = BattleSession.Start(
            loaded,
            "mixed-guard",
            "spark-kit",
            new FixedOpponentStrategy(BattleCommand.UseTechnique("spark-burst")));

        var playback = session.ChooseAction("brace");

        var damage = Assert.Single(playback.PresentationSteps, x =>
            x.Kind == BattleTimelineStepKind.Damage &&
            x.SourceId == "spark-burst");
        Assert.EndsWith(expectedText, damage.Narration?.Explanation, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("es-ES", "speed", 2, "Spark Kit aumenta su velocidad en 2 niveles.", "Vel. +2")]
    [InlineData("en-US", "specialAttack", -1, "Spark Kit lowers its special attack by 1 stage.", "Sp. Atk -1")]
    public void Stat_stage_change_narration_uses_natural_stat_names(
        string locale,
        string statId,
        int amount,
        string expectedText,
        string compactBadgeText)
    {
        WriteStatStageNarrationPack(root, statId, amount);
        var loaded = new PackLoadService().Load(root, locale);
        var session = BattleSession.Start(
            loaded,
            "spark-kit",
            "stone-bulwark",
            new FixedOpponentStrategy(BattleCommand.UseTechnique("wait")));

        var playback = session.ChooseAction("focus");

        var narration = playback.PresentationSteps
            .Select(step => step.Narration?.Text)
            .OfType<string>()
            .ToArray();

        Assert.Contains(expectedText, narration);
        Assert.DoesNotContain(narration, text => text.Contains(compactBadgeText, StringComparison.Ordinal));
    }

    [Fact]
    public void Unsynced_action_failure_frame_uses_narration_read_delay()
    {
        WriteLocalizedPack(root);
        var loaded = new PackLoadService().Load(root);
        var session = BattleSession.Start(loaded, "spark-kit", "stone-bulwark");
        var narration = new BattleNarrationLine(
            "Chispa no puede actuar.",
            "parálisis impide la acción.",
            BattleNarrationKind.Problem,
            BattleEventKind.ActionFailed,
            SubjectId: "player-1",
            DetailId: "paralysis.block",
            ReadDelayMilliseconds: 2400);

        var frames = BattlePresentationBuilder.BuildPlaybackFrames(
            loaded,
            session.ScreenState,
            [
                new BattleTimelineStep(
                    BattleTimelineStepKind.ActionFailed,
                    narration.Text,
                    "player-1",
                    DetailId: "paralysis.block",
                    EventKind: BattleEventKind.ActionFailed,
                    Narration: narration),
            ],
            []);

        var frame = Assert.Single(frames, x => x.State.CurrentNarration == narration);
        Assert.True(frame.DelayMilliseconds >= narration.ReadDelayMilliseconds);
    }

    [Fact]
    public void Token_application_blocked_event_is_projected_as_problem_narration()
    {
        WriteTokenApplicationBlockPack(root);
        var loaded = new PackLoadService().Load(root, "es-ES");
        var session = BattleSession.Start(
            loaded,
            "spark-kit",
            "stone-bulwark",
            new FixedOpponentStrategy(BattleCommand.UseTechnique("drowse-dust")));

        var playback = session.ChooseAction("safeguard");

        Assert.DoesNotContain(session.ScreenState.Player.Tokens, token => token.Id == "sleep");
        var blocked = Assert.Single(playback.PresentationSteps, step =>
            step.EventKind == BattleEventKind.TokenApplicationBlocked &&
            step.SourceId == "drowse-dust" &&
            step.DetailId == "sleep");
        Assert.Equal(BattleTimelineStepKind.NoEffect, blocked.Kind);

        var narration = Assert.IsType<BattleNarrationLine>(blocked.Narration);
        Assert.Equal("Chispa evita Sueño.", narration.Text);
        Assert.Equal(BattleNarrationKind.Problem, narration.Kind);
        Assert.Contains(playback.ScreenState.Log, x => x == "Chispa evita Sueño.");
    }

    [Fact]
    public void Continuation_release_damage_is_narrated_with_target_and_damage_value()
    {
        WriteContinuationPack(root);
        var loaded = new PackLoadService().Load(root, "es-ES");
        var session = BattleSession.Start(
            loaded,
            "phase-digger",
            "stone-bulwark",
            new FixedOpponentStrategy(BattleCommand.UseTechnique("wait")));

        session.ChooseAction("phase-strike");
        var playback = session.ChooseAction("phase-strike");

        Assert.Contains(playback.TurnResult.Messages, x =>
            x.Kind == BattleEventKind.DamageApplied
            && x.SubjectId == "rival-1"
            && x.SourceId == "phase-strike"
            && x.Value == 50);

        var damage = Assert.Single(playback.PresentationSteps, x =>
            x.EventKind == BattleEventKind.DamageApplied
            && x.SubjectId == "rival-1"
            && x.SourceId == "phase-strike");

        var narration = Assert.IsType<BattleNarrationLine>(damage.Narration);
        Assert.Equal("Baluarte recibe 50 de daño.", narration.Text);
        Assert.Contains(playback.ScreenState.Log, x => x == "Baluarte recibe 50 de daño.");
        Assert.Contains(playback.ScreenState.Narration, x => x == narration);
    }

    [Fact]
    public void NarrationLineReportsWhetherItHasExplanationText()
    {
        var explained = new BattleNarrationLine(
            "Spark Kit usa Jab.",
            "Hace dano directo.",
            BattleNarrationKind.Action);
        var plain = new BattleNarrationLine(
            "Spark Kit usa Jab.",
            " ",
            BattleNarrationKind.Action);

        Assert.True(explained.HasExplanation);
        Assert.False(plain.HasExplanation);
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void WriteLocalizedPack(string directory)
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
              { "id": "spark", "displayNames": { "en": "Electric", "es": "Eléctrico" } },
              { "id": "shell", "displayNames": { "en": "Rock", "es": "Roca" } }
            ],
            "affinityChart": {
              "spark": { "shell": 2.0 }
            },
            "techniques": [
              {
                "id": "flare",
                "displayName": "Flare",
                "displayNames": { "en": "Flare", "es": "Llama" },
                "affinityId": "spark",
                "categoryId": "physical",
                "power": 20,
                "accuracy": 100
              },
              {
                "id": "brace",
                "displayName": "Brace",
                "displayNames": { "en": "Brace", "es": "Guardia" },
                "affinityId": "shell",
                "categoryId": "physical",
                "power": 0,
                "accuracy": 100,
                "targeting": "self"
              }
            ],
            "combatants": [
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "displayNames": { "en": "Spark Kit", "es": "Chispa" },
                "affinityIds": [ "spark" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 30 },
                "techniqueIds": [ "flare" ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "displayNames": { "en": "Stone Bulwark", "es": "Muralla" },
                "affinityIds": [ "shell" ],
                "stats": { "hp": 120, "attack": 10, "defense": 10, "speed": 1 },
                "techniqueIds": [ "brace" ]
              }
            ]
          }
        }
        """);
    }

    private static void WriteTokenApplicationBlockPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "token-application-block-pack",
          "ruleset": {
            "id": "token-application-block-rules",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "utility": "attack", "default": "attack" },
              "defenseByCategory": { "utility": "defense", "default": "defense" }
            },
            "tokens": [
              {
                "id": "safeguard",
                "displayNames": { "en": "Safeguard", "es": "Velo Sagrado" },
                "scope": "side",
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "blockTokenApplication",
                    "target": "targetSide",
                    "tokenTag": "major-status"
                  }
                ]
              },
              {
                "id": "sleep",
                "displayNames": { "en": "Sleep", "es": "Sueño" },
                "scope": "combatant",
                "tags": [ "major-status" ]
              }
            ],
            "techniques": [
              {
                "id": "safeguard",
                "displayNames": { "en": "Safeguard", "es": "Velo Sagrado" },
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "targeting": "self",
                "effects": [
                  { "phase": "afterAction", "kind": "applyToken", "target": "userSide", "tokenId": "safeguard", "duration": 5 }
                ]
              },
              {
                "id": "drowse-dust",
                "displayNames": { "en": "Drowse Dust", "es": "Somnífero" },
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  { "phase": "afterAction", "kind": "applyToken", "target": "target", "tokenId": "sleep" }
                ]
              }
            ],
            "combatants": [
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "displayNames": { "en": "Spark Kit", "es": "Chispa" },
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 30 },
                "techniqueIds": [ "safeguard" ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "displayNames": { "en": "Stone Bulwark", "es": "Baluarte" },
                "stats": { "hp": 120, "attack": 10, "defense": 10, "speed": 10 },
                "techniqueIds": [ "drowse-dust" ]
              }
            ]
          }
        }
        """);
    }

    private static void WriteContinuationPack(string directory)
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
              { "id": "neutral", "displayNames": { "en": "Neutral", "es": "Neutral" } }
            ],
            "techniques": [
              {
                "id": "phase-strike",
                "displayName": "Phase Strike",
                "displayNames": { "en": "Phase Strike", "es": "Golpe de fase" },
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 30,
                "accuracy": 100,
                "effects": [
                  {
                    "phase": "beforeAction",
                    "kind": "queueContinuation",
                    "detailId": "phase-strike.charge",
                    "continuationTechniqueId": "phase-strike",
                    "when": {
                      "kind": "not",
                      "child": { "kind": "isContinuationRelease" }
                    }
                  }
                ]
              },
              {
                "id": "wait",
                "displayName": "Wait",
                "displayNames": { "en": "Wait", "es": "Esperar" },
                "affinityId": "neutral",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "targeting": "self"
              }
            ],
            "combatants": [
              {
                "id": "phase-digger",
                "displayName": "Phase Digger",
                "displayNames": { "en": "Phase Digger", "es": "Excavador" },
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 30 },
                "techniqueIds": [ "phase-strike" ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "displayNames": { "en": "Stone Bulwark", "es": "Baluarte" },
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 120, "attack": 10, "defense": 10, "speed": 1 },
                "techniqueIds": [ "wait" ]
              }
            ]
          }
        }
        """);
    }

    private static void WriteStatStageNarrationPack(string directory, string statId, int amount)
    {
        WritePack(directory, """
        {
          "id": "stat-stage-narration-pack",
          "ruleset": {
            "id": "stat-stage-narration-pack",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "special": "specialAttack", "status": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "special": "specialDefense", "status": "defense", "default": "defense" }
            },
            "affinities": [
              { "id": "neutral", "displayNames": { "en": "Neutral", "es": "Neutro" } }
            ],
            "techniques": [
              {
                "id": "focus",
                "displayName": "Focus",
                "affinityId": "neutral",
                "categoryId": "status",
                "power": 0,
                "accuracy": 100,
                "targeting": "self",
                "effects": [
                  { "phase": "afterAction", "kind": "modifyStatStage", "target": "user", "statId": "__STAT_ID__", "amount": __AMOUNT__ }
                ]
              },
              {
                "id": "wait",
                "displayName": "Wait",
                "affinityId": "neutral",
                "categoryId": "status",
                "power": 0,
                "accuracy": 100,
                "targeting": "self"
              }
            ],
            "combatants": [
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "specialAttack": 40, "specialDefense": 25, "speed": 25 },
                "techniqueIds": [ "focus" ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 20, "defense": 15, "specialAttack": 20, "specialDefense": 15, "speed": 10 },
                "techniqueIds": [ "wait" ]
              }
            ]
          }
        }
        """.Replace("__STAT_ID__", statId, StringComparison.Ordinal)
            .Replace("__AMOUNT__", amount.ToString(), StringComparison.Ordinal));
    }

    private static void WriteMultiAffinityPack(string directory)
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
            "damageModel": {
              "kind": "levelScaled",
              "criticalMultiplier": 1.5,
              "sameAffinityMultiplier": 1.5,
              "defaultLevel": 50,
              "levelStatId": "level"
            },
            "affinities": [
              { "id": "spark", "displayNames": { "en": "Electric", "es": "Eléctrico" } },
              { "id": "leaf", "displayNames": { "en": "Leaf", "es": "Hoja" } },
              { "id": "stone", "displayNames": { "en": "Rock", "es": "Roca" } }
            ],
            "affinityChart": {
              "spark": { "stone": 2.0 }
            },
            "techniques": [
              {
                "id": "spark-burst",
                "displayName": "Spark Burst",
                "displayNames": { "en": "Spark Burst", "es": "Descarga" },
                "affinityId": "spark",
                "categoryId": "physical",
                "power": 40,
                "accuracy": 100
              },
              {
                "id": "brace",
                "displayName": "Brace",
                "displayNames": { "en": "Brace", "es": "Guardia" },
                "affinityId": "stone",
                "categoryId": "physical",
                "power": 0,
                "accuracy": 100,
                "targeting": "self"
              }
            ],
            "combatants": [
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "displayNames": { "en": "Spark Kit", "es": "Chispa" },
                "affinityIds": [ "spark" ],
                "stats": { "hp": 120, "attack": 40, "defense": 20, "speed": 30, "level": 50 },
                "techniqueIds": [ "spark-burst" ]
              },
              {
                "id": "mixed-guard",
                "displayName": "Mixed Guard",
                "displayNames": { "en": "Mixed Guard", "es": "Guardián Mixto" },
                "affinityIds": [ "leaf", "stone" ],
                "stats": { "hp": 140, "attack": 10, "defense": 30, "speed": 1, "level": 50 },
                "techniqueIds": [ "brace" ]
              }
            ]
          }
        }
        """);
    }

    private static void WritePack(string directory, string json)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "pack.json"), json);
    }

    private sealed class FixedOpponentStrategy(BattleCommand command) : IBattleOpponentStrategy
    {
        public BattleCommand ChooseCommand(BattleDecisionContext context) => command;

        public string ChooseReplacement(BattleDecisionContext context) => string.Empty;
    }
}
