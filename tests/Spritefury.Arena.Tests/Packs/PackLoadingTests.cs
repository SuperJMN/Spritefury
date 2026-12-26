using System.IO.Compression;
using System.Text.Json;
using SuppaBattle.Presentation;

namespace Spritefury.Arena.Tests;

public sealed class PackLoadingTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"spritefury-arena-{Guid.NewGuid():N}");

    public PackLoadingTests()
    {
        Directory.CreateDirectory(root);
    }

    [Fact]
    public void DiscoverPackDirectories_ReturnsRootPackAndChildPacksInStableOrder()
    {
        WritePack(root, """
        {
          "id": "root-pack"
        }
        """);
        WritePack(Path.Combine(root, "z-roster"), """
        {
          "id": "z-roster"
        }
        """);
        WritePack(Path.Combine(root, "a-rules"), """
        {
          "id": "a-rules"
        }
        """);
        Directory.CreateDirectory(Path.Combine(root, "not-a-pack"));

        var packs = PackDirectoryDiscovery.Discover(root);

        Assert.Equal(
            ["root-pack", "a-rules", "z-roster"],
            packs.Select(x => x.Id).ToArray());
        Assert.Equal(
            [root, Path.Combine(root, "a-rules"), Path.Combine(root, "z-roster")],
            packs.Select(x => x.Directory).ToArray());
    }

    [Fact]
    public void DiscoverPackDirectories_ReturnsNestedPacksSoGuestPacksCanSitBesidePackBundles()
    {
        WritePack(Path.Combine(root, "monsters", "z-roster"), """
        {
          "id": "monsters-roster"
        }
        """);
        WritePack(Path.Combine(root, "monsters", "a-rules"), """
        {
          "id": "monsters-rules"
        }
        """);
        WritePack(Path.Combine(root, "guest"), """
        {
          "id": "guest"
        }
        """);
        Directory.CreateDirectory(Path.Combine(root, "monsters", "assets-only"));

        var packs = PackDirectoryDiscovery.Discover(root);

        Assert.Equal(
            ["guest", "monsters-rules", "monsters-roster"],
            packs.Select(x => x.Id).ToArray());
        Assert.Equal(
            [
                Path.Combine(root, "guest"),
                Path.Combine(root, "monsters", "a-rules"),
                Path.Combine(root, "monsters", "z-roster")
            ],
            packs.Select(x => x.Directory).ToArray());
    }

    [Fact]
    public void LoadFolder_ComposesDiscoveredPacksAndReportsPlayableSummary()
    {
        WriteDemoRulesPack(root);
        WriteDemoRosterPack(Path.Combine(root, "roster"));

        var session = new PackLoadService().Load(root);

        Assert.True(session.IsPlayable);
        Assert.Equal("arena-session", session.Pack.Id);
        Assert.Equal(["arena-rules", "arena-roster"], session.SourcePacks.Select(x => x.Id).ToArray());
        Assert.Empty(session.ValidationIssues);
        Assert.Equal(["spark-kit", "stone-bulwark"], session.Combatants.Select(x => x.Id).ToArray());
        Assert.Equal(["jab"], session.Techniques.Select(x => x.Id).ToArray());
        var jab = Assert.Single(session.Techniques);
        Assert.Equal("#62748E", jab.AccentColor);
        Assert.Equal("#F8FAFC", jab.ForegroundColor);
    }

    [Fact]
    public void LoadFolder_UsesRequestedLocaleForPackAuthoredNames()
    {
        WritePack(root, """
        {
          "id": "localized-rules",
          "ruleset": {
            "id": "localized-rules",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "default": "defense" }
            },
            "affinities": [
              { "id": "neutral", "displayNames": { "en": "Neutral", "es": "Neutro" } }
            ],
            "techniques": [
              {
                "id": "jab",
                "displayName": "Jab",
                "displayNames": { "en": "Jab", "es": "Golpe" },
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
                "displayNames": { "en": "Spark Kit", "es": "Kit Chispa" },
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 25 },
                "techniqueIds": [ "jab" ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "displayNames": { "en": "Stone Bulwark", "es": "Baluarte Piedra" },
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 20, "defense": 15, "speed": 10 },
                "techniqueIds": [ "jab" ]
              }
            ]
          }
        }
        """);

        var session = new PackLoadService().Load(root, "es-ES");

        Assert.Equal("es-ES", session.Locale);
        var combatant = session.Combatants.Single(x => x.Id == "spark-kit");
        Assert.Equal("Kit Chispa", combatant.DisplayName);
        Assert.Equal("Neutro", combatant.AffinitiesSummary);
        Assert.Equal("Golpe", combatant.TechniquesSummary);
        var technique = Assert.Single(session.Techniques);
        Assert.Equal("Golpe", technique.DisplayName);
        Assert.Equal("Potencia 20 | Precisión 100 | Físico | Neutro", technique.Summary);
    }

    [Fact]
    public void InstallArchive_ExtractsPackBundleToLoadableInstalledDirectory()
    {
        var sourceRoot = Path.Combine(root, "archive-source", "monsters");
        WriteDemoRulesPack(sourceRoot);
        WriteDemoRosterPack(Path.Combine(sourceRoot, "roster"));
        var archivePath = Path.Combine(root, "monsters.fury");
        ZipFile.CreateFromDirectory(Path.Combine(root, "archive-source"), archivePath);
        var installedPacksRoot = Path.Combine(root, "installed");

        var installed = new PackArchiveInstaller().Install(archivePath, installedPacksRoot);

        Assert.Equal(Path.Combine(installedPacksRoot, "monsters"), installed.RootDirectory);
        Assert.Equal("monsters", installed.InstallationId);
        Assert.Equal(["arena-rules", "arena-roster"], installed.SourcePackIds);
        Assert.DoesNotContain(Directory.EnumerateDirectories(installedPacksRoot), x => Path.GetFileName(x).StartsWith(".installing-", StringComparison.Ordinal));

        var session = new PackLoadService().Load(installed.RootDirectory);
        Assert.True(session.IsPlayable);
        Assert.Equal(["spark-kit", "stone-bulwark"], session.Combatants.Select(x => x.Id).ToArray());
    }

    [Theory]
    [InlineData("demo.fury")]
    [InlineData("demo.suppapack")]
    public void InstallArchive_OpensArchivesWithTheCurrentAndTheFormerExtension(string archiveName)
    {
        var sourceRoot = Path.Combine(root, "archive-source", "demo");
        WriteDemoRulesPack(Path.Combine(sourceRoot, "rules"));
        WriteDemoRosterPack(Path.Combine(sourceRoot, "roster"));
        var archivePath = Path.Combine(root, archiveName);
        ZipFile.CreateFromDirectory(sourceRoot, archivePath);

        var installed = new PackArchiveInstaller().Install(archivePath, Path.Combine(root, "installed-packs"));

        Assert.Equal("demo", installed.InstallationId);
    }

    [Fact]
    public void InstallArchive_UsesArenaManifestIdentityInsteadOfArchiveName()
    {
        var sourceRoot = Path.Combine(root, "archive-source");
        WriteArenaInstallManifest(sourceRoot, "suppabattle-official", "Spritefury Oficial");
        WriteDemoRulesPack(Path.Combine(sourceRoot, "rules"));
        WriteDemoRosterPack(Path.Combine(sourceRoot, "roster"));
        var archivePath = Path.Combine(root, "renamed-download.fury");
        ZipFile.CreateFromDirectory(sourceRoot, archivePath);
        var installedPacksRoot = Path.Combine(root, "installed");

        var installed = new PackArchiveInstaller().Install(archivePath, installedPacksRoot);

        Assert.Equal("suppabattle-official", installed.InstallationId);
        Assert.Equal("Spritefury Oficial", installed.DisplayName);
        Assert.Equal(Path.Combine(installedPacksRoot, "suppabattle-official"), installed.RootDirectory);
        Assert.True(File.Exists(Path.Combine(installed.RootDirectory, "arena.install.json")));
    }

    [Fact]
    public void InstallArchive_ReplacesExistingInstallWithSameArenaManifestIdentity()
    {
        var firstSourceRoot = Path.Combine(root, "first-source");
        WriteArenaInstallManifest(firstSourceRoot, "suppabattle-official", "Spritefury Oficial");
        WriteDemoRulesPack(Path.Combine(firstSourceRoot, "rules"));
        WriteDemoRosterPack(Path.Combine(firstSourceRoot, "roster"));
        var firstArchivePath = Path.Combine(root, "official-v1.fury");
        ZipFile.CreateFromDirectory(firstSourceRoot, firstArchivePath);
        var installedPacksRoot = Path.Combine(root, "installed");
        var firstInstall = new PackArchiveInstaller().Install(firstArchivePath, installedPacksRoot);
        File.WriteAllText(Path.Combine(firstInstall.RootDirectory, "old-file.txt"), "previous");

        var secondSourceRoot = Path.Combine(root, "second-source");
        WriteArenaInstallManifest(secondSourceRoot, "suppabattle-official", "Spritefury Oficial");
        WriteDemoRulesPack(Path.Combine(secondSourceRoot, "rules"));
        WriteDemoRosterPack(Path.Combine(secondSourceRoot, "roster"));
        File.WriteAllText(Path.Combine(secondSourceRoot, "new-file.txt"), "current");
        var secondArchivePath = Path.Combine(root, "totally-renamed.fury");
        ZipFile.CreateFromDirectory(secondSourceRoot, secondArchivePath);

        var secondInstall = new PackArchiveInstaller().Install(secondArchivePath, installedPacksRoot);

        Assert.Equal(firstInstall.RootDirectory, secondInstall.RootDirectory);
        Assert.False(File.Exists(Path.Combine(secondInstall.RootDirectory, "old-file.txt")));
        Assert.True(File.Exists(Path.Combine(secondInstall.RootDirectory, "new-file.txt")));
    }

    [Fact]
    public void InstalledPackCatalog_ListsManagedInstallsFromArenaManifests()
    {
        var installedPacksRoot = Path.Combine(root, "installed");
        var alphaRoot = Path.Combine(installedPacksRoot, "alpha");
        WriteArenaInstallManifest(alphaRoot, "alpha", "Alpha Pack");
        WriteDemoRulesPack(Path.Combine(alphaRoot, "rules"));
        WriteDemoRosterPack(Path.Combine(alphaRoot, "roster"));
        var betaRoot = Path.Combine(installedPacksRoot, "beta");
        WriteArenaInstallManifest(betaRoot, "beta", "Beta Pack");
        WriteDemoRulesPack(Path.Combine(betaRoot, "rules"));
        WriteDemoRosterPack(Path.Combine(betaRoot, "roster"));
        Directory.CreateDirectory(Path.Combine(installedPacksRoot, ".installing-temp"));
        Directory.CreateDirectory(Path.Combine(installedPacksRoot, "not-a-pack"));

        var installed = InstalledPackCatalog.List(installedPacksRoot);

        Assert.Equal(["Alpha Pack", "Beta Pack"], installed.Select(x => x.DisplayName).ToArray());
        Assert.Equal(["alpha", "beta"], installed.Select(x => x.InstallationId).ToArray());
        Assert.Equal([alphaRoot, betaRoot], installed.Select(x => x.RootDirectory).ToArray());
    }

    [Fact]
    public void InstallArchive_WritesSuccessAuditAndInstalledManifest()
    {
        var sourceRoot = Path.Combine(root, "archive-source", "monsters");
        WriteDemoRulesPack(sourceRoot);
        WriteDemoRosterPack(Path.Combine(sourceRoot, "roster"));
        var archivePath = Path.Combine(root, "monsters.fury");
        ZipFile.CreateFromDirectory(Path.Combine(root, "archive-source"), archivePath);
        var installedPacksRoot = Path.Combine(root, "installed");

        var installed = new PackArchiveInstaller().Install(archivePath, installedPacksRoot);

        using var audit = JsonDocument.Parse(File.ReadLines(Path.Combine(installedPacksRoot, ".install-audit.jsonl")).Single());
        Assert.Equal("Succeeded", audit.RootElement.GetProperty("status").GetString());
        Assert.Equal("monsters.fury", audit.RootElement.GetProperty("archiveName").GetString());
        Assert.Equal("monsters", audit.RootElement.GetProperty("installationId").GetString());
        Assert.Equal(installed.RootDirectory, audit.RootElement.GetProperty("rootDirectory").GetString());
        Assert.True(audit.RootElement.GetProperty("archiveSizeBytes").GetInt64() > 0);
        Assert.Matches("^[0-9a-f]{64}$", audit.RootElement.GetProperty("archiveSha256").GetString());
        Assert.Equal(["arena-rules", "arena-roster"], audit.RootElement.GetProperty("sourcePackIds").EnumerateArray().Select(x => x.GetString()).Cast<string>().ToArray());

        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(installed.RootDirectory, ".suppabattle-install.json")));
        Assert.Equal("Succeeded", manifest.RootElement.GetProperty("status").GetString());
        Assert.Equal(audit.RootElement.GetProperty("archiveSha256").GetString(), manifest.RootElement.GetProperty("archiveSha256").GetString());
    }

    [Fact]
    public void CreateArchive_FromPackCollectionPreservesSiblingGuestPacksForAndroidInstall()
    {
        var sourceRoot = Path.Combine(root, "official-pack-source");
        WriteDemoRulesPack(Path.Combine(sourceRoot, "monsters", "rules"));
        WriteDemoRosterPack(Path.Combine(sourceRoot, "monsters", "roster"));
        WriteGuestPack(Path.Combine(sourceRoot, "guest"));
        WriteArenaInstallManifest(sourceRoot, "suppabattle-official", "Spritefury Oficial");
        var archivePath = Path.Combine(root, "official.fury");
        var installedPacksRoot = Path.Combine(root, "installed");

        var created = PackArchiveBuilder.Create(sourceRoot, archivePath);
        var installed = new PackArchiveInstaller().Install(archivePath, installedPacksRoot);

        Assert.Equal(archivePath, created.ArchivePath);
        Assert.Equal(["arena-roster", "arena-rules", "guest"], created.SourcePackIds.Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(["arena-roster", "arena-rules", "guest"], installed.SourcePackIds.Order(StringComparer.Ordinal).ToArray());

        var session = new PackLoadService().Load(installed.RootDirectory);
        Assert.True(session.IsPlayable);
        Assert.Contains(session.Combatants, x => x.Id == "guest");
        Assert.Contains(session.Combatants, x => x.Id == "spark-kit");
        Assert.True(Directory.Exists(Path.Combine(installed.RootDirectory, "guest")));
        Assert.True(Directory.Exists(Path.Combine(installed.RootDirectory, "monsters")));
    }

    [Fact]
    public void InstallArchive_RejectsEntriesThatEscapeTheInstallDirectory()
    {
        var archivePath = Path.Combine(root, "escape.fury");
        using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("../escape.txt");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("bad");
        }
        var installedPacksRoot = Path.Combine(root, "installed");

        var exception = Assert.Throws<InvalidDataException>(() => new PackArchiveInstaller().Install(archivePath, installedPacksRoot));

        Assert.Contains("unsafe path", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(Path.Combine(root, "escape.txt")));
    }

    [Fact]
    public void InstallArchive_WritesFailureAuditWhenArchiveCannotBeInstalled()
    {
        var archivePath = Path.Combine(root, "not-a-pack.fury");
        using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("readme.txt");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("not a pack");
        }
        var installedPacksRoot = Path.Combine(root, "installed");

        var exception = Assert.Throws<InvalidDataException>(() => new PackArchiveInstaller().Install(archivePath, installedPacksRoot));

        using var audit = JsonDocument.Parse(File.ReadLines(Path.Combine(installedPacksRoot, ".install-audit.jsonl")).Single());
        Assert.Contains("does not contain", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Failed", audit.RootElement.GetProperty("status").GetString());
        Assert.Equal("not-a-pack.fury", audit.RootElement.GetProperty("archiveName").GetString());
        Assert.Equal("not-a-pack", audit.RootElement.GetProperty("installationId").GetString());
        Assert.Equal(nameof(InvalidDataException), audit.RootElement.GetProperty("errorType").GetString());
        Assert.Contains("does not contain", audit.RootElement.GetProperty("errorMessage").GetString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Directory.EnumerateDirectories(installedPacksRoot), x => Path.GetFileName(x).StartsWith(".installing-", StringComparison.Ordinal));
    }

    [Fact]
    public void InstallArchive_RejectsDuplicateArchiveEntriesBeforeInstalling()
    {
        var archivePath = Path.Combine(root, "duplicate.fury");
        using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
        {
            WriteArchiveEntry(archive, "monsters/pack.json", """{ "id": "first-pack" }""");
            WriteArchiveEntry(archive, "monsters/pack.json", """{ "id": "second-pack" }""");
        }
        var installedPacksRoot = Path.Combine(root, "installed");

        var exception = Assert.Throws<InvalidDataException>(() => new PackArchiveInstaller().Install(archivePath, installedPacksRoot));

        Assert.Contains("duplicate", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(Directory.Exists(Path.Combine(installedPacksRoot, "duplicate")));
    }

    [Fact]
    public void LoadFolder_ComposesRulePacksBeforeRosterAndPresentationChildPacks()
    {
        WritePack(Path.Combine(root, "a-assets"), """
        {
          "id": "arena-assets",
          "dependencies": [
            { "id": "arena-roster" }
          ]
        }
        """);
        WriteDemoRosterPack(Path.Combine(root, "b-roster"));
        WriteDemoRulesPack(Path.Combine(root, "z-rules"));

        var session = new PackLoadService().Load(root);

        Assert.True(session.IsPlayable);
        Assert.Equal("hp", session.Pack.Ruleset.StatSchema.Health);
        Assert.Equal(["arena-rules", "arena-roster", "arena-assets"], session.SourcePacks.Select(x => x.Id).ToArray());
    }

    [Fact]
    public void LoadFolder_LeavesRosterTraitPacksAfterBaseRules()
    {
        WritePack(Path.Combine(root, "a-roster"), """
        {
          "id": "arena-roster",
          "dependencies": [
            { "id": "arena-moves" }
          ],
          "ruleset": {
            "id": "arena-roster",
            "traits": [
              { "id": "sturdy", "slotId": "passive" }
            ],
            "combatants": [
              {
                "id": "stone-bulwark",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 20, "defense": 15, "speed": 10 },
                "techniqueIds": [ "jab" ],
                "traitsBySlot": { "passive": "sturdy" }
              }
            ]
          }
        }
        """);
        WritePack(Path.Combine(root, "b-moves"), """
        {
          "id": "arena-moves",
          "dependencies": [
            { "id": "arena-rules" }
          ],
          "ruleset": {
            "id": "arena-moves",
            "techniques": [
              {
                "id": "jab",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 20,
                "accuracy": 100
              }
            ]
          }
        }
        """);
        WritePack(Path.Combine(root, "z-rules"), """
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
            "traitSlots": [
              { "id": "passive" }
            ]
          }
        }
        """);

        var session = new PackLoadService().Load(root);

        Assert.Equal("hp", session.Pack.Ruleset.StatSchema.Health);
        Assert.Equal(["arena-rules", "arena-moves", "arena-roster"], session.SourcePacks.Select(x => x.Id).ToArray());
        Assert.DoesNotContain(session.ValidationIssues, x => x.Code == "missing-stat");
    }

    [Fact]
    public void LoadFolder_ResolvesCombatantPreviewAssetsWithStaticListIconAndLoopingAnimationFallback()
    {
        WriteDemoRulesPack(root);
        WritePack(Path.Combine(root, "assets"), """
        {
          "id": "arena-assets",
          "presentation": {
            "assets": [
              { "id": "spark-kit-front", "path": "combatants/spark-kit/front.png", "kind": "sprite" },
              { "id": "spark-kit-front-anim", "path": "combatants/spark-kit/front.gif", "kind": "animatedSprite" },
              { "id": "spark-kit-back", "path": "/tmp/spritefury/spark-kit-back.png", "kind": "sprite" }
            ]
          }
        }
        """);
        WritePack(Path.Combine(root, "roster"), """
        {
          "id": "arena-roster",
          "ruleset": {
            "id": "arena-roster",
            "combatants": [
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 25 },
                "techniqueIds": [ "jab" ],
                "portraitAssetId": "spark-kit-front-anim"
              }
            ]
          }
        }
        """);

        var session = new PackLoadService().Load(root);

        var combatant = Assert.Single(session.Combatants);
        Assert.NotNull(combatant.IconPreview);
        Assert.Equal("spark-kit-front", combatant.IconPreview.AssetId);
        Assert.Equal(Path.Combine(root, "assets", "combatants/spark-kit/front.png"), combatant.IconPreview.SourcePath);
        Assert.False(combatant.IconPreview.IsAnimated);
        Assert.Equal(["Front", "Back"], combatant.AssetPreviews.Select(x => x.Label).ToArray());

        var front = combatant.AssetPreviews[0];
        Assert.Equal("spark-kit-front-anim", front.AssetId);
        Assert.Equal(Path.Combine(root, "assets", "combatants/spark-kit/front.gif"), front.SourcePath);
        Assert.Equal("animatedSprite", front.Kind);
        Assert.True(front.IsAnimated);

        var back = combatant.AssetPreviews[1];
        Assert.Equal("spark-kit-back", back.AssetId);
        Assert.Equal("/tmp/spritefury/spark-kit-back.png", back.SourcePath);
        Assert.False(back.IsAnimated);
    }

    [Fact]
    public void LoadFolder_PrefersSpriteSheetAnimationPreviewWhenGeneratedBesideLegacyGif()
    {
        WriteDemoRulesPack(root);
        WritePack(Path.Combine(root, "assets"), """
        {
          "id": "arena-assets",
          "presentation": {
            "assets": [
              { "id": "spark-kit-front", "path": "combatants/spark-kit/front.png", "kind": "sprite" },
              { "id": "spark-kit-front-anim", "path": "combatants/spark-kit/front.gif", "kind": "animatedSprite" },
              { "id": "spark-kit-front-anim-sheet", "path": "combatants/spark-kit/front.anim.png", "kind": "spriteSheetAnimation" }
            ]
          }
        }
        """);
        WritePack(Path.Combine(root, "roster"), """
        {
          "id": "arena-roster",
          "ruleset": {
            "id": "arena-roster",
            "combatants": [
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 25 },
                "techniqueIds": [ "jab" ],
                "portraitAssetId": "spark-kit-front"
              }
            ]
          }
        }
        """);

        var session = new PackLoadService().Load(root);

        var combatant = Assert.Single(session.Combatants);
        var front = Assert.Single(combatant.AssetPreviews);
        Assert.Equal("spark-kit-front-anim-sheet", front.AssetId);
        Assert.Equal(Path.Combine(root, "assets", "combatants/spark-kit/front.anim.png"), front.SourcePath);
        Assert.Equal("spriteSheetAnimation", front.Kind);
        Assert.True(front.IsAnimated);
    }

    [Fact]
    public void LoadFolder_ExposesResolvedPackAssetsForAnimationAndAudioPlayback()
    {
        WriteDemoRulesPack(root);
        WritePack(Path.Combine(root, "assets"), """
        {
          "id": "arena-assets",
          "presentation": {
            "mainMenuThemeAssetId": "main-menu-theme",
            "battleThemeAssetId": "main-battle-theme",
            "battleBackgroundAssetId": "battle-field",
            "audioCategories": [
              { "id": "music", "role": "music", "volume": 0.45 },
              { "id": "impact", "role": "soundEffect", "volume": 0.9, "duckMusicTo": 0.25, "duckReleaseMs": 220 }
            ],
            "assets": [
              { "id": "main-menu-theme", "path": "audio/menu.mp3", "kind": "music", "audioCategoryId": "music" },
              { "id": "main-battle-theme", "path": "audio/battle.mp3", "kind": "music", "audioCategoryId": "music" },
              { "id": "tower-training-theme", "path": "audio/training.mp3", "kind": "music", "audioCategoryId": "music" },
              { "id": "battle-field", "path": "background/field.png", "kind": "background" },
              { "id": "tower-training-background", "path": "background/gym.png", "kind": "background" },
              { "id": "jab-sound", "path": "audio/jab.wav", "kind": "sound", "audioCategoryId": "impact" },
              { "id": "jab-projectile", "path": "effects/jab.png", "kind": "sprite" }
            ]
          }
        }
        """);
        WriteDemoRosterPack(Path.Combine(root, "roster"));

        var session = new PackLoadService().Load(root);

        Assert.True(session.Assets.TryGetValue("jab-sound", out var sound));
        Assert.Equal("sound", sound.Kind);
        Assert.Equal(Path.Combine(root, "assets", "audio/jab.wav"), sound.SourcePath);
        Assert.NotNull(sound.AudioCategory);
        Assert.Equal("impact", sound.AudioCategory.Id);
        Assert.Equal(AudioCategoryRole.SoundEffect, sound.AudioCategory.Role);
        Assert.Equal(0.9m, sound.AudioCategory.Volume);
        Assert.Equal(0.25m, sound.AudioCategory.DuckMusicTo);
        Assert.Equal(220, sound.AudioCategory.DuckReleaseMs);

        Assert.NotNull(session.MainMenuTheme);
        Assert.Equal("main-menu-theme", session.MainMenuTheme.Id);
        Assert.Equal("music", session.MainMenuTheme.Kind);
        Assert.Equal(Path.Combine(root, "assets", "audio/menu.mp3"), session.MainMenuTheme.SourcePath);
        Assert.NotNull(session.MainMenuTheme.AudioCategory);
        Assert.Equal(AudioCategoryRole.Music, session.MainMenuTheme.AudioCategory.Role);

        Assert.NotNull(session.BattleTheme);
        Assert.Equal("main-battle-theme", session.BattleTheme.Id);
        Assert.Equal("music", session.BattleTheme.Kind);
        Assert.Equal(Path.Combine(root, "assets", "audio/battle.mp3"), session.BattleTheme.SourcePath);
        Assert.NotNull(session.BattleTheme.AudioCategory);
        Assert.Equal(AudioCategoryRole.Music, session.BattleTheme.AudioCategory.Role);

        Assert.NotNull(session.TowerTrainingTheme);
        Assert.Equal("tower-training-theme", session.TowerTrainingTheme.Id);
        Assert.Equal("music", session.TowerTrainingTheme.Kind);
        Assert.Equal(Path.Combine(root, "assets", "audio/training.mp3"), session.TowerTrainingTheme.SourcePath);
        Assert.NotNull(session.TowerTrainingTheme.AudioCategory);
        Assert.Equal(AudioCategoryRole.Music, session.TowerTrainingTheme.AudioCategory.Role);

        Assert.NotNull(session.BattleBackground);
        Assert.Equal("battle-field", session.BattleBackground.Id);
        Assert.Equal("background", session.BattleBackground.Kind);
        Assert.Equal(Path.Combine(root, "assets", "background/field.png"), session.BattleBackground.SourcePath);

        Assert.NotNull(session.TowerTrainingBackground);
        Assert.Equal("tower-training-background", session.TowerTrainingBackground.Id);
        Assert.Equal("background", session.TowerTrainingBackground.Kind);
        Assert.Equal(Path.Combine(root, "assets", "background/gym.png"), session.TowerTrainingBackground.SourcePath);

        Assert.True(session.Assets.TryGetValue("jab-projectile", out var projectile));
        Assert.Equal("sprite", projectile.Kind);
        Assert.Equal(Path.Combine(root, "assets", "effects/jab.png"), projectile.SourcePath);
    }

    [Fact]
    public void LoadFolder_ResolvesPackAssetsAgainstDeclaredAssetRoots()
    {
        WriteDemoRulesPack(root);
        WritePack(Path.Combine(root, "presentation"), """
        {
          "id": "arena-presentation",
          "presentation": {
            "assetRoots": [
              { "id": "shared-effects", "path": "../shared-assets" }
            ],
            "assets": [
              { "id": "jab-projectile", "path": "effects/jab.png", "kind": "sprite", "assetRootId": "shared-effects" }
            ]
          }
        }
        """);
        WriteDemoRosterPack(Path.Combine(root, "roster"));

        var session = new PackLoadService().Load(root);

        var projectile = Assert.Single(session.Assets.Values, x => x.Id == "jab-projectile");
        Assert.Equal(Path.Combine(root, "shared-assets", "effects/jab.png"), projectile.SourcePath);
    }

    [Fact]
    public void LoadFolder_ResolvesPackAssetsAgainstAssetRootsDeclaredBySiblingPacks()
    {
        WriteDemoRulesPack(root);
        WritePack(Path.Combine(root, "asset-roots"), """
        {
          "id": "arena-asset-roots",
          "presentation": {
            "assetRoots": [
              { "id": "shared-effects", "path": "../shared-assets" }
            ]
          }
        }
        """);
        WritePack(Path.Combine(root, "presentation"), """
        {
          "id": "arena-presentation",
          "presentation": {
            "assets": [
              { "id": "jab-projectile", "path": "effects/jab.png", "kind": "sprite", "assetRootId": "shared-effects" }
            ]
          }
        }
        """);
        WriteDemoRosterPack(Path.Combine(root, "roster"));

        var session = new PackLoadService().Load(root);

        var projectile = Assert.Single(session.Assets.Values, x => x.Id == "jab-projectile");
        Assert.Equal(Path.Combine(root, "shared-assets", "effects/jab.png"), projectile.SourcePath);
    }

    [Fact]
    public void LoadFolder_ReportsUnsatisfiedPackDependencies()
    {
        WriteDemoRulesPack(root);
        WritePack(Path.Combine(root, "roster"), """
        {
          "id": "arena-roster",
          "dependencies": [
            { "id": "missing-rules-addon", "minVersion": "1.0.0" }
          ],
          "ruleset": {
            "id": "arena-roster",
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
          }
        }
        """);

        var session = new PackLoadService().Load(root);

        var issue = Assert.Single(session.ValidationIssues, x => x.Code == "missing-dependency");
        Assert.Equal("dependencies.missing-rules-addon", issue.Path);
        Assert.False(session.IsPlayable);
    }

    [Fact]
    public void NormalBattleService_CanExecuteARoundFromLoadedPack()
    {
        WriteDemoRulesPack(root);
        WriteDemoRosterPack(Path.Combine(root, "roster"));
        var session = new PackLoadService().Load(root);

        var setup = NormalBattleService.Create(session, "spark-kit", "stone-bulwark");
        var result = NormalBattleService.ExecuteRound(session, setup, "jab");

        Assert.Equal(65, result.State.GetCombatant("rival-1").CurrentHealth);
        Assert.Contains(result.Messages, x => x.Kind == SuppaBattle.Core.BattleEventKind.TechniqueUsed && x.SubjectId == "player-1");
    }

    [Fact]
    public void TowerRunService_ResolvesTowerProgressionAndRewards()
    {
        WriteDemoRulesPack(root);
        WriteDemoRosterPack(Path.Combine(root, "roster"));
        var session = new PackLoadService().Load(root);

        var run = TowerRunService.Start(session, "spark-kit", seed: 4);
        var first = TowerRunService.BeginEncounter(run, encounterSeed: 11);
        var afterNormal = TowerRunService.ResolveBattle(first.Run, TowerBattleOutcome.Victory).Run;
        var second = TowerRunService.BeginEncounter(afterNormal, encounterSeed: 12);
        var afterSecondNormal = TowerRunService.ResolveBattle(second.Run, TowerBattleOutcome.Victory).Run;
        var third = TowerRunService.BeginEncounter(afterSecondNormal, encounterSeed: 13);
        var afterBoss = TowerRunService.ResolveBattle(third.Run, TowerBattleOutcome.Victory).Run;

        Assert.Equal(TowerStepKind.Normal, first.StepKind);
        Assert.Equal(["spark-kit"], first.PlayerTeam.ArchetypeIds);
        Assert.Equal(["stone-bulwark"], first.RivalTeam.ArchetypeIds);
        Assert.Equal(1, afterNormal.Floor);
        Assert.Equal(1, afterNormal.StepIndex);
        Assert.Equal(5, afterNormal.Coins);
        Assert.Equal(1, afterNormal.CurrentWinStreak);
        Assert.Equal(TowerStepKind.Normal, second.StepKind);
        Assert.Equal(1, afterSecondNormal.Floor);
        Assert.Equal(2, afterSecondNormal.StepIndex);
        Assert.Equal(11, afterSecondNormal.Coins);
        Assert.Equal(2, afterSecondNormal.CurrentWinStreak);
        Assert.Equal(TowerStepKind.Boss, third.StepKind);
        Assert.Equal(2, afterBoss.Floor);
        Assert.Equal(0, afterBoss.StepIndex);
        Assert.Equal(29, afterBoss.Coins);
        Assert.Equal(3, afterBoss.CurrentWinStreak);
        Assert.False(afterBoss.IsCompleted);
    }

    [Fact]
    public void TowerRunService_UsesReferenceStepEscalationAcrossFloors()
    {
        WriteDemoRulesPack(root);
        WriteDemoRosterPack(Path.Combine(root, "roster"));
        var session = new PackLoadService().Load(root);

        var run = TowerRunService.Start(session, "spark-kit", seed: 4);

        Assert.Equal(TowerStepKind.Normal, (run with { Floor = 1, StepIndex = 0 }).CurrentStepKind);
        Assert.Equal(TowerStepKind.Normal, (run with { Floor = 1, StepIndex = 1 }).CurrentStepKind);
        Assert.Equal(TowerStepKind.Boss, (run with { Floor = 1, StepIndex = 2 }).CurrentStepKind);
        Assert.Equal(TowerStepKind.Normal, (run with { Floor = 10, StepIndex = 1 }).CurrentStepKind);
        Assert.Equal(TowerStepKind.Elite, (run with { Floor = 11, StepIndex = 1 }).CurrentStepKind);
        Assert.Equal(TowerStepKind.Elite, (run with { Floor = 20, StepIndex = 0 }).CurrentStepKind);
        Assert.Equal(TowerStepKind.Elite, (run with { Floor = 20, StepIndex = 1 }).CurrentStepKind);
    }

    [Fact]
    public void TowerRunService_VictoryStreakBonusCapsAtFiveCoins()
    {
        WriteDemoRulesPack(root);
        WriteDemoRosterPack(Path.Combine(root, "roster"));
        var session = new PackLoadService().Load(root);

        var run = TowerRunService.Start(session, "spark-kit", seed: 4);
        TowerBattleResolution resolution = null!;
        for (var i = 0; i < 8; i++)
        {
            var encounter = TowerRunService.BeginEncounter(run, encounterSeed: i + 1);
            resolution = TowerRunService.ResolveBattle(encounter.Run, TowerBattleOutcome.Victory);
            run = resolution.Run;
        }

        Assert.Equal(8, run.CurrentWinStreak);
        Assert.Equal(5, resolution.StreakBonus);
    }

    [Fact]
    public void TowerRunService_DefeatKeepsCurrentNodeAndResetsStreak()
    {
        WriteDemoRulesPack(root);
        WriteDemoRosterPack(Path.Combine(root, "roster"));
        var session = new PackLoadService().Load(root);

        var run = TowerRunService.Start(session, "spark-kit", seed: 4);
        var encounter = TowerRunService.BeginEncounter(run, encounterSeed: 11);
        var afterWin = TowerRunService.ResolveBattle(encounter.Run, TowerBattleOutcome.Victory).Run;
        var retry = TowerRunService.BeginEncounter(afterWin, encounterSeed: 12);
        var resolution = TowerRunService.ResolveBattle(retry.Run, TowerBattleOutcome.Defeat);

        Assert.Equal(TowerBattleOutcome.Defeat, resolution.Outcome);
        Assert.Equal(2, resolution.CoinsAwarded);
        Assert.False(resolution.Advanced);
        Assert.Equal(1, resolution.Run.Floor);
        Assert.Equal(1, resolution.Run.StepIndex);
        Assert.Equal(7, resolution.Run.Coins);
        Assert.Equal(0, resolution.Run.CurrentWinStreak);
        Assert.Equal(1, resolution.Run.BestWinStreak);
        Assert.Equal(1, resolution.Run.DefeatCount);
    }

    [Fact]
    public void TowerRunService_ForfeitStepsBackWithoutAwardingCoins()
    {
        WriteDemoRulesPack(root);
        WriteDemoRosterPack(Path.Combine(root, "roster"));
        var session = new PackLoadService().Load(root);

        var run = TowerRunService.Start(session, "spark-kit", seed: 4);
        var first = TowerRunService.BeginEncounter(run, encounterSeed: 11);
        var afterWin = TowerRunService.ResolveBattle(first.Run, TowerBattleOutcome.Victory).Run;
        var second = TowerRunService.BeginEncounter(afterWin, encounterSeed: 12);
        var resolution = TowerRunService.ResolveBattle(second.Run, TowerBattleOutcome.Forfeit);

        Assert.Equal(TowerBattleOutcome.Forfeit, resolution.Outcome);
        Assert.Equal(0, resolution.CoinsAwarded);
        Assert.False(resolution.Advanced);
        Assert.Equal(1, resolution.Run.Floor);
        Assert.Equal(0, resolution.Run.StepIndex);
        Assert.Equal(5, resolution.Run.Coins);
        Assert.Equal(0, resolution.Run.CurrentWinStreak);
        Assert.Equal(1, resolution.Run.BestWinStreak);
        Assert.Equal(1, resolution.Run.DefeatCount);
    }

    [Fact]
    public void NormalBattleService_AppliesHostLevelOverrideWhenCreatingPresetCombatants()
    {
        WriteScaledRulesPack(root);
        WriteScaledRosterPack(Path.Combine(root, "roster"));
        var session = new PackLoadService().Load(root);
        var playerTeam = new BattleTeamSetup("player", [new BattleTeamMemberSetup("spark-kit", "default")], "spark-kit");
        var rivalTeam = new BattleTeamSetup("rival", [new BattleTeamMemberSetup("stone-bulwark", "default", levelOverride: 75)], "stone-bulwark");

        var setup = NormalBattleService.Create(session, playerTeam, rivalTeam);

        var rival = setup.State.GetCombatant("rival-1");
        Assert.Equal(75, rival.GetStat("level"));
        Assert.True(rival.GetStat("hp") > 100);
    }

    [Fact]
    public void TowerRunService_AssignsScaledRivalLevelsWhenRulesetSupportsDerivedStats()
    {
        WriteScaledRulesPack(root);
        WriteScaledRosterPack(Path.Combine(root, "roster"));
        var session = new PackLoadService().Load(root);

        var run = TowerRunService.Start(session, "spark-kit", seed: 4);
        var firstFloor = TowerRunService.BeginEncounter(run with { Floor = 1, StepIndex = 0 }, encounterSeed: 11);
        var finalBoss = TowerRunService.BeginEncounter(run with { Floor = 20, StepIndex = 2 }, encounterSeed: 12);

        Assert.All(firstFloor.RivalTeam.Members, member => Assert.Equal(50, member.LevelOverride));
        Assert.All(finalBoss.RivalTeam.Members, member => Assert.Equal(100, member.LevelOverride));
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void WritePack(string directory, string json)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "pack.json"), json);
    }

    private static void WriteArchiveEntry(ZipArchive archive, string name, string content)
    {
        var entry = archive.CreateEntry(name);
        using var writer = new StreamWriter(entry.Open());
        writer.Write(content);
    }

    private static void WriteArenaInstallManifest(string directory, string installationId, string displayName)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "arena.install.json"), $$"""
        {
          "formatVersion": 1,
          "installationId": "{{installationId}}",
          "displayName": "{{displayName}}"
        }
        """);
    }

    private static void WriteDemoRulesPack(string directory)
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
          },
          "presentation": {
            "affinityStyles": [
              { "affinityId": "neutral", "accentColor": "#62748E", "foregroundColor": "#F8FAFC" }
            ]
          }
        }
        """);
    }

    private static void WriteDemoRosterPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "arena-roster",
          "dependencies": [
            { "id": "arena-rules" }
          ],
          "ruleset": {
            "id": "arena-roster",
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
          }
        }
        """);
    }

    private static void WriteScaledRulesPack(string directory)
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
              "defaultLevel": 50,
              "levelStatId": "level"
            },
            "statDerivation": {
              "kind": "scaled",
              "levelStatId": "level",
              "defaultLevel": 50,
              "defaultIndividualValue": 31,
              "healthLevelBonus": 10,
              "otherStatBonus": 5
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

    private static void WriteScaledRosterPack(string directory)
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
                "stats": { "level": 50, "hp": 100, "attack": 30, "defense": 20, "speed": 25 },
                "baseStats": { "hp": 35, "attack": 55, "defense": 40, "speed": 90 },
                "techniqueIds": [ "jab" ],
                "presets": [
                  {
                    "id": "default",
                    "displayName": "Default",
                    "techniqueIds": [ "jab" ],
                    "level": 50
                  }
                ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "affinityIds": [ "neutral" ],
                "stats": { "level": 50, "hp": 100, "attack": 20, "defense": 15, "speed": 10 },
                "baseStats": { "hp": 70, "attack": 40, "defense": 65, "speed": 20 },
                "techniqueIds": [ "jab" ],
                "presets": [
                  {
                    "id": "default",
                    "displayName": "Default",
                    "techniqueIds": [ "jab" ],
                    "level": 50
                  }
                ]
              }
            ]
          }
        }
        """);
    }

    private static void WriteGuestPack(string directory)
    {
        WritePack(directory, """
        {
          "id": "guest",
          "ruleset": {
            "id": "guest",
            "combatants": [
              {
                "id": "guest",
                "displayName": "Guest",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 25, "defense": 20, "speed": 30 },
                "techniqueIds": [ "jab" ]
              }
            ]
          }
        }
        """);
    }
}
