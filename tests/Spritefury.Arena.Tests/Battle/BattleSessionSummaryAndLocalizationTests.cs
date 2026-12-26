using Spritefury.Arena.Godot.Tower;

namespace Spritefury.Arena.Tests;

public sealed class BattleSessionSummaryAndLocalizationTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"spritefury-arena-summary-{Guid.NewGuid():N}");

    public BattleSessionSummaryAndLocalizationTests()
    {
        Directory.CreateDirectory(root);
    }

    [Fact]
    public void CreateTowerBattleSummary_reports_exact_completed_turn_count()
    {
        WriteTestPack();
        var pack = new PackLoadService().Load(root, "es");
        var session = BattleSession.Start(pack, "hero", "rival", seed: 10);

        Assert.Equal(0, session.CreateTowerBattleSummary(TowerBattleOutcome.Forfeit).TurnCount);

        session.ChooseCommand(BattleCommand.UseTechnique("jab"));
        Assert.Equal(1, session.CreateTowerBattleSummary(TowerBattleOutcome.Victory).TurnCount);

        session.ChooseCommand(BattleCommand.UseTechnique("jab"));
        session.ChooseCommand(BattleCommand.UseTechnique("jab"));
        Assert.Equal(3, session.CreateTowerBattleSummary(TowerBattleOutcome.Victory).TurnCount);
    }

    [Fact]
    public void Spanish_move_effect_lines_use_al_and_del_contractions()
    {
        WriteTestPack();
        var pack = new PackLoadService().Load(root, "es");
        var session = BattleSession.Start(pack, "hero", "rival", seed: 10);

        var effectsByMove = session.ScreenState.Actions
            .Where(a => a.Kind == BattleActionKind.Technique && a.MoveDetails is not null)
            .ToDictionary(a => a.TechniqueId!, a => a.MoveDetails!.EffectLines, StringComparer.OrdinalIgnoreCase);

        var hexEffects = effectsByMove["hex-strike"];
        Assert.Contains(hexEffects, line => line.Contains("al objetivo", StringComparison.Ordinal));
        Assert.Contains(hexEffects, line => line.Contains("del objetivo", StringComparison.Ordinal));
        Assert.DoesNotContain(hexEffects, line => line.Contains("a el ", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(hexEffects, line => line.Contains("de el ", StringComparison.OrdinalIgnoreCase));

        var mendEffects = effectsByMove["mend"];
        Assert.Contains(mendEffects, line => line.Contains("Cura al usuario", StringComparison.Ordinal));
        Assert.DoesNotContain(mendEffects, line => line.Contains("a el ", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void TowerSavedGame_formats_spanish_singular_and_plural_nouns()
    {
        Assert.Equal("0 monedas", TowerSavedGame.FormatCoins(0));
        Assert.Equal("1 moneda", TowerSavedGame.FormatCoins(1));
        Assert.Equal("5 monedas", TowerSavedGame.FormatCoins(5));

        Assert.Equal("0 turnos", TowerSavedGame.FormatTurns(0));
        Assert.Equal("1 turno", TowerSavedGame.FormatTurns(1));
        Assert.Equal("4 turnos", TowerSavedGame.FormatTurns(4));

        Assert.Equal("1 ronda", TowerSavedGame.FormatRounds(1));
        Assert.Equal("3 rondas", TowerSavedGame.FormatRounds(3));

        Assert.Equal("1 combate", TowerSavedGame.FormatCombats(1));
        Assert.Equal("12 combates", TowerSavedGame.FormatCombats(12));
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private void WriteTestPack()
    {
        File.WriteAllText(Path.Combine(root, "pack.json"), """
        {
          "id": "summary-test-pack",
          "ruleset": {
            "id": "summary-test-rules",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "default": "defense" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "affinities": [ { "id": "neutral" } ],
            "tokens": [
              { "id": "burn", "scope": "combatant", "displayNames": { "es": "Quemadura", "en": "Burn" } }
            ],
            "techniques": [
              { "id": "jab", "displayName": "Jab", "affinityId": "neutral", "categoryId": "physical", "power": 5, "accuracy": 100 },
              {
                "id": "hex-strike",
                "displayName": "Hex Strike",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 10,
                "accuracy": 100,
                "effects": [
                  { "phase": "afterAction", "kind": "applyToken", "target": "target", "tokenId": "burn", "duration": 2 },
                  { "phase": "afterAction", "kind": "clearToken", "target": "target", "tokenId": "burn" },
                  { "phase": "afterAction", "kind": "dealDamage", "target": "target", "amount": 5 }
                ]
              },
              {
                "id": "mend",
                "displayName": "Mend",
                "affinityId": "neutral",
                "categoryId": "status",
                "power": 0,
                "accuracy": 100,
                "targeting": "self",
                "effects": [
                  { "phase": "afterAction", "kind": "heal", "target": "user", "amount": 20 }
                ]
              }
            ],
            "combatants": [
              {
                "id": "hero",
                "displayName": "Hero",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 500, "attack": 5, "defense": 0, "speed": 20 },
                "techniqueIds": [ "jab", "hex-strike", "mend" ]
              },
              {
                "id": "rival",
                "displayName": "Rival",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 500, "attack": 5, "defense": 0, "speed": 10 },
                "techniqueIds": [ "jab" ]
              }
            ]
          }
        }
        """);
    }
}
