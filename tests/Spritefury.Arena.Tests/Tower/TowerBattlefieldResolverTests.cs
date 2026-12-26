
namespace Spritefury.Arena.Tests;

public sealed class TowerBattlefieldResolverTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"spritefury-arena-tower-fields-{Guid.NewGuid():N}");

    public TowerBattlefieldResolverTests()
    {
        Directory.CreateDirectory(root);
    }

    [Fact]
    public void Resolve_uses_tower_floor_background_order_by_floor_number()
    {
        WriteTowerBattlefieldPack(root);
        var loaded = new PackLoadService().Load(root);

        var firstFloor = TowerBattlefieldResolver.Resolve(loaded, floor: 1);
        var secondFloor = TowerBattlefieldResolver.Resolve(loaded, floor: 2);
        var thirdFloor = TowerBattlefieldResolver.Resolve(loaded, floor: 3);

        Assert.Equal("tower-floor-00-meadow", firstFloor?.AssetId);
        Assert.Equal(Path.Combine(root, "background/tower-floor-00-meadow.png"), firstFloor?.SourcePath);
        Assert.Equal("tower-floor-01-hive", secondFloor?.AssetId);
        Assert.Equal("tower-floor-02-storm", thirdFloor?.AssetId);
    }

    [Fact]
    public void Resolve_falls_back_to_session_default_when_no_floor_background_exists()
    {
        WriteDefaultBattlefieldPack(root);
        var loaded = new PackLoadService().Load(root);

        var fallback = TowerBattlefieldResolver.Resolve(loaded, floor: 1);
        var invalidFloor = TowerBattlefieldResolver.Resolve(loaded, floor: 0);
        var trainingFallback = TowerBattlefieldResolver.ResolveTraining(loaded);

        Assert.Equal("battle-field", fallback?.AssetId);
        Assert.Equal(Path.Combine(root, "background/field.png"), fallback?.SourcePath);
        Assert.Equal(fallback, invalidFloor);
        Assert.Equal(fallback, trainingFallback);
    }

    [Fact]
    public void ResolveTraining_uses_pack_authored_training_background()
    {
        WriteTrainingBattlefieldPack(root);
        var loaded = new PackLoadService().Load(root);

        var training = TowerBattlefieldResolver.ResolveTraining(loaded);
        var tower = TowerBattlefieldResolver.Resolve(loaded, floor: 2);

        Assert.Equal("tower-training-background", training?.AssetId);
        Assert.Equal(Path.Combine(root, "background/gym.png"), training?.SourcePath);
        Assert.Equal("tower-floor-01-hive", tower?.AssetId);
    }

    [Fact]
    public void ResolveTraining_falls_back_without_using_candidate_floor()
    {
        WriteTowerOnlyBattlefieldPack(root);
        var loaded = new PackLoadService().Load(root);

        var training = TowerBattlefieldResolver.ResolveTraining(loaded);

        Assert.Equal("tower-floor-00-meadow", training?.AssetId);
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void WriteDefaultBattlefieldPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "arena-fields",
          "ruleset": {
            "id": "arena-fields",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "default": "defense" }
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
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 25 },
                "techniqueIds": [ "jab" ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 20, "defense": 15, "speed": 10 },
                "techniqueIds": [ "jab" ]
              }
            ]
          },
          "presentation": {
            "battleBackgroundAssetId": "battle-field",
            "assets": [
              { "id": "battle-field", "path": "background/field.png", "kind": "background" }
            ]
          }
        }
        """);
    }

    private static void WriteTrainingBattlefieldPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "arena-fields",
          "ruleset": {
            "id": "arena-fields",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "default": "defense" }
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
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 25 },
                "techniqueIds": [ "jab" ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 20, "defense": 15, "speed": 10 },
                "techniqueIds": [ "jab" ]
              }
            ]
          },
          "presentation": {
            "battleBackgroundAssetId": "battle-field",
            "assets": [
              { "id": "battle-field", "path": "background/field.png", "kind": "background" },
              { "id": "tower-training-background", "path": "background/gym.png", "kind": "background" },
              { "id": "tower-floor-00-meadow", "path": "background/tower-floor-00-meadow.png", "kind": "background" },
              { "id": "tower-floor-01-hive", "path": "background/tower-floor-01-hive.png", "kind": "background" }
            ]
          }
        }
        """);
    }

    private static void WriteTowerOnlyBattlefieldPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "arena-fields",
          "ruleset": {
            "id": "arena-fields",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "default": "defense" }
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
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 25 },
                "techniqueIds": [ "jab" ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 20, "defense": 15, "speed": 10 },
                "techniqueIds": [ "jab" ]
              }
            ]
          },
          "presentation": {
            "assets": [
              { "id": "tower-floor-00-meadow", "path": "background/tower-floor-00-meadow.png", "kind": "background" },
              { "id": "tower-floor-01-hive", "path": "background/tower-floor-01-hive.png", "kind": "background" }
            ]
          }
        }
        """);
    }

    private static void WriteTowerBattlefieldPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "arena-fields",
          "ruleset": {
            "id": "arena-fields",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "default": "defense" }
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
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 25 },
                "techniqueIds": [ "jab" ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 20, "defense": 15, "speed": 10 },
                "techniqueIds": [ "jab" ]
              }
            ]
          },
          "presentation": {
            "battleBackgroundAssetId": "battle-field",
            "assets": [
              { "id": "battle-field", "path": "background/field.png", "kind": "background" },
              { "id": "tower-floor-02-storm", "path": "background/tower-floor-02-storm.png", "kind": "background" },
              { "id": "tower-floor-00-meadow", "path": "background/tower-floor-00-meadow.png", "kind": "background" },
              { "id": "tower-floor-01-hive", "path": "background/tower-floor-01-hive.png", "kind": "background" }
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
}
