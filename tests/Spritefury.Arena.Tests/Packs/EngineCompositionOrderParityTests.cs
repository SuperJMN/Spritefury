namespace Spritefury.Arena.Tests;

public sealed class EngineCompositionOrderParityTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"spritefury-arena-order-{Guid.NewGuid():N}");

    public EngineCompositionOrderParityTests()
    {
        Directory.CreateDirectory(root);
        WriteBasePack(Path.Combine(root, "base"));
        // Ordinal order would put "Beta-mod" before "alpha-mod"; the engine breaks ties case-insensitively first.
        WriteOverlay(Path.Combine(root, "overlay-1"), "Beta-mod", "Beta");
        WriteOverlay(Path.Combine(root, "overlay-2"), "alpha-mod", "Alpha");
    }

    [Theory]
    [InlineData("base", "overlay-1", "overlay-2")]
    [InlineData("overlay-2", "overlay-1", "base")]
    public void Load_orders_sources_like_the_engine_composition(string first, string second, string third)
    {
        var session = new PackLoadService().Load(RootsInOrder(first, second, third));

        Assert.True(session.IsPlayable);
        Assert.Equal(["z-base", "alpha-mod", "Beta-mod"], session.SourcePacks.Select(x => x.Id));
    }

    [Theory]
    [InlineData("base", "overlay-1", "overlay-2")]
    [InlineData("overlay-2", "overlay-1", "base")]
    public void Load_resolves_assets_and_tower_from_the_pack_whose_content_wins_composition(
        string first,
        string second,
        string third)
    {
        var session = new PackLoadService().Load(RootsInOrder(first, second, third));

        Assert.True(session.IsPlayable);
        Assert.Equal("Beta Jab", session.Pack.Ruleset.GetTechnique("jab").DisplayName);
        Assert.Equal(
            Path.Combine(root, "overlay-1", "sprites/Beta-front.png"),
            session.Assets["spark-kit-front"].SourcePath);
        Assert.Equal("Beta Floor", session.TowerCatalog?.FindFloor(1)?.Name);
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private string[] RootsInOrder(params string[] folders)
    {
        return folders.Select(folder => Path.Combine(root, folder)).ToArray();
    }

    private static void WriteBasePack(string directory)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "pack.json"), """
        {
          "id": "z-base",
          "version": "1.0.0",
          "ruleset": {
            "id": "z-base",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "default": "defense" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "affinities": [ { "id": "neutral" } ],
            "techniques": [
              { "id": "jab", "displayName": "Jab", "affinityId": "neutral", "categoryId": "physical", "power": 20, "accuracy": 100 }
            ],
            "combatants": [
              { "id": "spark-kit", "displayName": "Spark Kit", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 25 }, "techniqueIds": [ "jab" ], "portraitAssetId": "spark-kit-front" },
              { "id": "stone-bulwark", "displayName": "Stone Bulwark", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 20, "defense": 15, "speed": 10 }, "techniqueIds": [ "jab" ] }
            ]
          },
          "presentation": {
            "assets": [
              { "id": "spark-kit-front", "path": "sprites/base-front.png", "kind": "sprite" }
            ]
          }
        }
        """);
    }

    private static void WriteOverlay(string directory, string packId, string label)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "pack.json"), $$"""
        {
          "id": "{{packId}}",
          "version": "1.0.0",
          "dependencies": [ { "id": "z-base", "minVersion": "1.0.0" } ],
          "ruleset": {
            "techniques": [
              { "id": "jab", "mode": "patch", "displayName": "{{label}} Jab" }
            ]
          },
          "presentation": {
            "assets": [
              { "id": "spark-kit-front", "path": "sprites/{{label}}-front.png", "kind": "sprite" }
            ]
          }
        }
        """);
        File.WriteAllText(Path.Combine(directory, TowerCatalogLoader.FileName), $$"""
        {
          "id": "{{packId}}-tower",
          "floors": [
            { "floor": 1, "name": "{{label}} Floor", "steps": [ { "step": 1, "pool": [ "spark-kit" ] } ] }
          ]
        }
        """);
    }
}
