
namespace Spritefury.Arena.Tests;

public sealed class TowerCatalogTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"spritefury-arena-tower-catalog-{Guid.NewGuid():N}");

    public TowerCatalogTests()
    {
        Directory.CreateDirectory(root);
    }

    [Fact]
    public void LoadFolder_LoadsOptionalTowerCatalogFromBundleRoot()
    {
        WriteTowerRulesPack(Path.Combine(root, "rules"));
        WriteTowerRosterPack(Path.Combine(root, "roster"));
        WriteTowerCatalog(root, """
        {
          "id": "demo-tower",
          "floors": [
            {
              "floor": 1,
              "name": "Verdant Meadow",
              "backgroundAssetId": "meadow-field",
              "steps": [
                { "kind": "normal", "pool": [ "meadow-rival" ] },
                { "kind": "boss", "pool": [ "boss-rival" ] }
              ]
            }
          ]
        }
        """);

        var session = new PackLoadService().Load(root);

        Assert.NotNull(session.TowerCatalog);
        Assert.Equal("demo-tower", session.TowerCatalog.Id);
        var floor = Assert.Single(session.TowerCatalog.Floors);
        Assert.Equal(1, floor.Floor);
        Assert.Equal("Verdant Meadow", floor.Name);
        Assert.Equal("meadow-field", floor.BackgroundAssetId);
        Assert.Equal(["meadow-rival"], floor.GetStep(0)?.Pool);
        Assert.Equal(TowerStepKind.Boss, floor.GetStep(1)?.Kind);
        Assert.Empty(session.TowerCatalog.Training.SafePool);
    }

    [Fact]
    public void LoadFolder_LoadsTowerTrainingSafePool()
    {
        WriteTowerRulesPack(Path.Combine(root, "rules"));
        WriteTowerRosterPack(Path.Combine(root, "roster"));
        WriteTowerCatalog(root, """
        {
          "id": "demo-tower",
          "training": {
            "safePool": [ "meadow-rival", "storm-rival" ]
          },
          "floors": [
            { "floor": 1, "name": "Verdant Meadow" }
          ]
        }
        """);

        var session = new PackLoadService().Load(root);

        Assert.NotNull(session.TowerCatalog);
        Assert.Equal(["meadow-rival", "storm-rival"], session.TowerCatalog.Training.SafePool);
    }

    [Fact]
    public void LoadFolder_LoadsTowerCatalogFromPackBundleSubdirectoryWithoutPackJson()
    {
        var bundle = Path.Combine(root, "creatures");
        WriteTowerRulesPack(Path.Combine(bundle, "rules"));
        WriteTowerRosterPack(Path.Combine(bundle, "roster"));
        WriteTowerCatalog(bundle, """
        {
          "id": "creatures-tower",
          "floors": [
            { "floor": 1, "name": "Verdant Meadow" }
          ]
        }
        """);

        var session = new PackLoadService().Load(root);

        Assert.NotNull(session.TowerCatalog);
        Assert.Equal("creatures-tower", session.TowerCatalog.Id);
        Assert.Equal("Verdant Meadow", session.TowerCatalog.FindFloor(1)?.Name);
    }

    [Fact]
    public void TowerRunService_UsesTowerCatalogPoolsForCurrentFloorStep()
    {
        WriteTowerRulesPack(Path.Combine(root, "rules"));
        WriteTowerRosterPack(Path.Combine(root, "roster"));
        WriteTowerCatalog(root, """
        {
          "id": "demo-tower",
          "floors": [
            {
              "floor": 1,
              "steps": [
                { "kind": "normal", "pool": [ "meadow-rival" ] },
                { "kind": "normal", "pool": [ "storm-rival" ] },
                { "kind": "boss", "pool": [ "boss-rival" ] }
              ]
            }
          ]
        }
        """);
        var session = new PackLoadService().Load(root);

        var run = TowerRunService.Start(session, "spark-kit", seed: 4);
        var first = TowerRunService.BeginEncounter(run, encounterSeed: 11);
        var afterFirst = TowerRunService.ResolveBattle(first.Run, TowerBattleOutcome.Victory).Run;
        var second = TowerRunService.BeginEncounter(afterFirst, encounterSeed: 12);
        var afterSecond = TowerRunService.ResolveBattle(second.Run, TowerBattleOutcome.Victory).Run;
        var boss = TowerRunService.BeginEncounter(afterSecond, encounterSeed: 13);

        Assert.Equal(["meadow-rival"], first.RivalTeam.ArchetypeIds);
        Assert.Equal(["storm-rival"], second.RivalTeam.ArchetypeIds);
        Assert.Equal(["boss-rival"], boss.RivalTeam.ArchetypeIds);
    }

    [Fact]
    public void TowerBattlefieldResolver_UsesTowerCatalogBackgroundBeforeNameConvention()
    {
        WriteTowerRulesPack(Path.Combine(root, "rules"));
        WriteTowerRosterPack(Path.Combine(root, "roster"));
        WriteTowerPresentationPack(Path.Combine(root, "presentation"));
        WriteTowerCatalog(root, """
        {
          "id": "demo-tower",
          "floors": [
            {
              "floor": 1,
              "backgroundAssetId": "meadow-field"
            }
          ]
        }
        """);
        var session = new PackLoadService().Load(root);

        var background = TowerBattlefieldResolver.Resolve(session, floor: 1);

        Assert.Equal("meadow-field", background?.AssetId);
        Assert.Equal(Path.Combine(root, "presentation", "background", "meadow.png"), background?.SourcePath);
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void WriteTowerCatalog(string directory, string json)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "arena.tower.json"), json);
    }

    private static void WritePack(string directory, string json)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "pack.json"), json);
    }

    private static void WriteTowerRulesPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "tower-rules",
          "ruleset": {
            "id": "tower-rules",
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
            ]
          }
        }
        """);
    }

    private static void WriteTowerRosterPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "tower-roster",
          "ruleset": {
            "id": "tower-roster",
            "combatants": [
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 25 },
                "techniqueIds": [ "jab" ]
              },
              {
                "id": "meadow-rival",
                "displayName": "Meadow Rival",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 20, "defense": 15, "speed": 10 },
                "techniqueIds": [ "jab" ]
              },
              {
                "id": "storm-rival",
                "displayName": "Storm Rival",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 22, "defense": 15, "speed": 10 },
                "techniqueIds": [ "jab" ]
              },
              {
                "id": "boss-rival",
                "displayName": "Boss Rival",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 25, "defense": 18, "speed": 12 },
                "techniqueIds": [ "jab" ]
              }
            ]
          }
        }
        """);
    }

    private static void WriteTowerPresentationPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "tower-presentation",
          "presentation": {
            "battleBackgroundAssetId": "default-field",
            "assets": [
              { "id": "default-field", "path": "background/default.png", "kind": "background" },
              { "id": "meadow-field", "path": "background/meadow.png", "kind": "background" },
              { "id": "tower-floor-00-fallback", "path": "background/tower-floor-00-fallback.png", "kind": "background" }
            ]
          }
        }
        """);
    }
}
