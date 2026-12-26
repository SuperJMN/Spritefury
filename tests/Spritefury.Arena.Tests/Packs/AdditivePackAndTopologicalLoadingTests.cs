using System.IO.Compression;
using System.Text.Json;
using SuppaBattle.Content;
using SuppaBattle.Core;

namespace Spritefury.Arena.Tests;

public sealed class AdditivePackAndTopologicalLoadingTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"spritefury-arena-topo-{Guid.NewGuid():N}");

    public AdditivePackAndTopologicalLoadingTests()
    {
        Directory.CreateDirectory(root);
    }

    [Fact]
    public void Load_orders_packs_topologically_by_dependencies_regardless_of_folder_or_id_order()
    {
        WritePack(Path.Combine(root, "00-a-patch"), """
        {
          "id": "a-patch",
          "version": "1.0.0",
          "dependencies": [
            { "id": "m-roster", "minVersion": "1.0.0" }
          ],
          "ruleset": {
            "id": "a-patch",
            "techniques": [
              {
                "id": "burst-jab",
                "displayName": "Burst Jab",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 40,
                "accuracy": 100
              }
            ],
            "combatants": [
              {
                "id": "spark-kit",
                "mode": "patch",
                "displayName": "Super Spark Kit",
                "addTechniqueIds": [ "burst-jab" ]
              }
            ]
          }
        }
        """);
        WritePack(Path.Combine(root, "10-m-roster"), """
        {
          "id": "m-roster",
          "version": "1.0.0",
          "dependencies": [
            { "id": "z-rules", "minVersion": "1.0.0" }
          ],
          "ruleset": {
            "id": "m-roster",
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
        WritePack(Path.Combine(root, "99-z-rules"), """
        {
          "id": "z-rules",
          "version": "1.0.0",
          "ruleset": {
            "id": "z-rules",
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
          }
        }
        """);

        var session = new PackLoadService().Load(root);

        Assert.True(session.IsPlayable);
        Assert.Empty(session.ValidationIssues);
        Assert.Equal(["z-rules", "m-roster", "a-patch"], session.SourcePacks.Select(x => x.Id).ToArray());
        var sparkKit = session.Pack.Ruleset.GetCombatantArchetype("spark-kit");
        Assert.Equal("Super Spark Kit", sparkKit.DisplayName);
        Assert.Equal(["jab", "burst-jab"], sparkKit.TechniqueIds);
    }

    [Fact]
    public void Load_is_invariant_across_root_directory_and_folder_permutations()
    {
        var baseDir = Path.Combine(root, "dir-base");
        var movesDir = Path.Combine(root, "dir-moves");
        var modDir = Path.Combine(root, "dir-mod");

        WriteBaseRulesPack(Path.Combine(baseDir, "rules"), version: "1.2.0");
        WriteBaseRosterPack(Path.Combine(baseDir, "roster"), version: "1.2.0");
        WritePack(movesDir, """
        {
          "id": "extra-moves",
          "version": "1.0.0",
          "dependencies": [ { "id": "arena-rules", "minVersion": "1.0.0" } ],
          "ruleset": {
            "id": "extra-moves",
            "techniques": [
              { "id": "surge", "displayName": "Surge", "affinityId": "neutral", "categoryId": "physical", "power": 30, "accuracy": 100 }
            ]
          }
        }
        """);
        WritePack(modDir, """
        {
          "id": "fighter-mod",
          "version": "1.0.0",
          "dependencies": [
            { "id": "arena-roster", "minVersion": "1.0.0" },
            { "id": "extra-moves", "minVersion": "1.0.0" }
          ],
          "ruleset": {
            "id": "fighter-mod",
            "combatants": [
              { "id": "spark-kit", "mode": "patch", "addTechniqueIds": [ "surge" ] }
            ]
          }
        }
        """);

        var loader = new PackLoadService();
        var forward = loader.Load([baseDir, movesDir, modDir]);
        var reversed = loader.Load([modDir, movesDir, baseDir]);
        var shuffled = loader.Load([movesDir, baseDir, modDir]);

        Assert.True(forward.IsPlayable);
        Assert.Equal(forward.Pack.ContentHash, reversed.Pack.ContentHash);
        Assert.Equal(forward.Pack.ContentHash, shuffled.Pack.ContentHash);
        Assert.Equal(forward.SourcePacks.Select(x => x.Id), reversed.SourcePacks.Select(x => x.Id));
        Assert.Equal(forward.SourcePacks.Select(x => x.Id), shuffled.SourcePacks.Select(x => x.Id));
        Assert.Equal(["jab", "surge"], reversed.Pack.Ruleset.GetCombatantArchetype("spark-kit").TechniqueIds);
    }

    [Fact]
    public void Load_resolves_assets_and_asset_roots_in_topological_order_per_source_pack()
    {
        WritePack(Path.Combine(root, "z-base"), """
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
            "assetRoots": [
              { "id": "shared-root", "path": "../shared-sprites" }
            ],
            "audioCategories": [
              { "id": "sfx", "role": "soundEffect", "volume": 0.5 }
            ],
            "assets": [
              { "id": "spark-kit-front", "path": "sprites/base-front.png", "kind": "sprite" },
              { "id": "hit-sound", "path": "audio/base-hit.wav", "kind": "sound", "audioCategoryId": "sfx" }
            ]
          }
        }
        """);
        WritePack(Path.Combine(root, "a-overlay"), """
        {
          "id": "a-overlay",
          "version": "1.0.0",
          "dependencies": [
            { "id": "z-base", "minVersion": "1.0.0" }
          ],
          "presentation": {
            "audioCategories": [
              { "id": "sfx", "role": "soundEffect", "volume": 0.9 }
            ],
            "assets": [
              { "id": "spark-kit-front", "path": "sprites/mod-front.png", "kind": "sprite" },
              { "id": "shared-effect", "path": "effects/spark.png", "kind": "sprite", "assetRootId": "shared-root" }
            ]
          }
        }
        """);

        var session = new PackLoadService().Load(root);

        Assert.True(session.IsPlayable);
        Assert.Equal(["z-base", "a-overlay"], session.SourcePacks.Select(x => x.Id).ToArray());
        Assert.Equal(Path.Combine(root, "a-overlay", "sprites/mod-front.png"), session.Assets["spark-kit-front"].SourcePath);
        Assert.Equal(Path.Combine(root, "shared-sprites", "effects/spark.png"), session.Assets["shared-effect"].SourcePath);
        Assert.Equal(0.9m, session.Assets["hit-sound"].AudioCategory?.Volume);
    }

    [Fact]
    public void Load_composes_tower_catalogs_across_base_and_overlay_roots_in_topological_order()
    {
        var baseDir = Path.Combine(root, "z-base-root");
        var overlayDir = Path.Combine(root, "a-overlay-root");
        WriteBaseRulesPack(Path.Combine(baseDir, "rules"), version: "1.0.0");
        WriteBaseRosterPack(Path.Combine(baseDir, "roster"), version: "1.0.0");
        File.WriteAllText(Path.Combine(baseDir, TowerCatalogLoader.FileName), """
        {
          "id": "base-tower",
          "floors": [
            { "floor": 1, "name": "Base Floor 1", "steps": [ { "step": 1, "pool": [ "spark-kit" ] } ] }
          ]
        }
        """);

        WritePack(overlayDir, """
        {
          "id": "a-overlay-pack",
          "version": "1.0.0",
          "dependencies": [ { "id": "arena-roster", "minVersion": "1.0.0" } ]
        }
        """);
        File.WriteAllText(Path.Combine(overlayDir, TowerCatalogLoader.FileName), """
        {
          "id": "overlay-tower",
          "floors": [
            { "floor": 1, "name": "Overlay Floor 1", "steps": [ { "step": 1, "pool": [ "stone-bulwark" ] } ] },
            { "floor": 2, "name": "Bonus Floor 2", "steps": [ { "step": 1, "pool": [ "spark-kit" ] } ] }
          ]
        }
        """);

        var session = new PackLoadService().Load([overlayDir, baseDir]);

        Assert.True(session.IsPlayable);
        Assert.NotNull(session.TowerCatalog);
        Assert.Equal("Overlay Floor 1", session.TowerCatalog.FindFloor(1)?.Name);
        Assert.Equal("Bonus Floor 2", session.TowerCatalog.FindFloor(2)?.Name);
    }

    [Fact]
    public void Load_reports_conflicting_base_ruleset_errors_from_composition_validation()
    {
        WritePack(Path.Combine(root, "rules-a"), """
        {
          "id": "rules-a",
          "ruleset": {
            "id": "rules-a",
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "affinities": [ { "id": "neutral" } ],
            "techniques": [
              { "id": "jab", "displayName": "Jab", "affinityId": "neutral", "categoryId": "physical", "power": 20, "accuracy": 100 }
            ],
            "combatants": [
              { "id": "a", "displayName": "A", "affinityIds": [ "neutral" ], "stats": { "health": 100, "attack": 20, "defense": 10, "speed": 10 }, "techniqueIds": [ "jab" ] },
              { "id": "b", "displayName": "B", "affinityIds": [ "neutral" ], "stats": { "health": 100, "attack": 20, "defense": 10, "speed": 10 }, "techniqueIds": [ "jab" ] }
            ]
          }
        }
        """);
        WritePack(Path.Combine(root, "rules-b"), """
        {
          "id": "rules-b",
          "ruleset": {
            "id": "rules-b",
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 2.0 }
          }
        }
        """);

        var session = new PackLoadService().Load(root);

        Assert.False(session.IsPlayable);
        Assert.Contains(session.ValidationIssues, issue => issue.Code == "conflicting-base-ruleset");
    }

    [Fact]
    public void Load_reports_dependency_cycle_errors_without_throwing()
    {
        WritePack(Path.Combine(root, "pack-a"), """
        {
          "id": "pack-a",
          "dependencies": [ { "id": "pack-b" } ]
        }
        """);
        WritePack(Path.Combine(root, "pack-b"), """
        {
          "id": "pack-b",
          "dependencies": [ { "id": "pack-a" } ]
        }
        """);

        var session = new PackLoadService().Load(root);

        Assert.False(session.IsPlayable);
        Assert.Contains(session.ValidationIssues, issue => issue.Code == "dependency-cycle");
    }

    [Fact]
    public void Load_reports_self_dependency_cycle_without_throwing()
    {
        WritePack(Path.Combine(root, "self-cycle"), """
        {
          "id": "self-cycle",
          "dependencies": [ { "id": "self-cycle" } ]
        }
        """);

        var session = new PackLoadService().Load(root);

        Assert.False(session.IsPlayable);
        Assert.Contains(session.ValidationIssues, issue => issue.Code == "dependency-cycle");
    }

    [Fact]
    public void Load_reports_dangling_entity_patch_once_with_source_pack_id()
    {
        WritePack(Path.Combine(root, "base"), """
        {
          "id": "base-rules",
          "version": "1.0.0",
          "ruleset": {
            "id": "base-rules",
            "affinities": [ { "id": "neutral" } ],
            "techniques": [
              { "id": "jab", "displayName": "Jab", "affinityId": "neutral", "categoryId": "physical", "power": 20, "accuracy": 100 }
            ],
            "combatants": [
              { "id": "a", "displayName": "A", "affinityIds": [ "neutral" ], "stats": { "health": 100, "attack": 20, "defense": 10, "speed": 10 }, "techniqueIds": [ "jab" ] },
              { "id": "b", "displayName": "B", "affinityIds": [ "neutral" ], "stats": { "health": 100, "attack": 20, "defense": 10, "speed": 10 }, "techniqueIds": [ "jab" ] }
            ]
          }
        }
        """);
        WritePack(Path.Combine(root, "bad-patch"), """
        {
          "id": "bad-patch",
          "dependencies": [ { "id": "base-rules" } ],
          "ruleset": {
            "id": "bad-patch",
            "combatants": [
              { "id": "missing-fighter", "mode": "patch", "displayName": "Ghost" }
            ]
          }
        }
        """);

        var session = new PackLoadService().Load(root);

        Assert.False(session.IsPlayable);
        var issue = Assert.Single(session.ValidationIssues, x => x.Code == "missing-patch-target");
        Assert.Contains("bad-patch", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_resolves_base_ruleset_by_explicit_policy_presence_without_dependencies_or_folder_heuristics()
    {
        WritePack(Path.Combine(root, "00-assets"), """
        {
          "id": "a-assets"
        }
        """);
        WritePack(Path.Combine(root, "01-roster"), """
        {
          "id": "b-roster",
          "ruleset": {
            "id": "b-roster",
            "combatants": [
              { "id": "spark-kit", "displayName": "Spark Kit", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 25 }, "techniqueIds": [ "jab" ] },
              { "id": "stone-bulwark", "displayName": "Stone Bulwark", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 20, "defense": 15, "speed": 10 }, "techniqueIds": [ "jab" ] }
            ]
          }
        }
        """);
        WritePack(Path.Combine(root, "99-rules"), """
        {
          "id": "z-rules",
          "ruleset": {
            "id": "z-rules",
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
            ]
          }
        }
        """);

        var session = new PackLoadService().Load(root);

        Assert.True(session.IsPlayable);
        Assert.Empty(session.ValidationIssues);
        Assert.Equal("hp", session.Pack.Ruleset.StatSchema.Health);
        Assert.Equal(["a-assets", "b-roster", "z-rules"], session.SourcePacks.Select(x => x.Id).ToArray());
    }

    [Fact]
    public void ArenaInstallManifest_defaults_omitted_kind_to_base_and_strictly_validates_kind()
    {
        var legacyDir = Path.Combine(root, "legacy-manifest");
        Directory.CreateDirectory(legacyDir);
        File.WriteAllText(Path.Combine(legacyDir, ArenaInstallManifest.FileName), """
        {
          "formatVersion": 1,
          "installationId": "legacy-base",
          "displayName": "Legacy Base"
        }
        """);

        var legacy = ArenaInstallManifest.Read(legacyDir);
        Assert.Equal(InstalledPackKind.Base, legacy.Kind);

        var overlayDir = Path.Combine(root, "overlay-manifest");
        ArenaInstallManifest.Write(overlayDir, ArenaInstallManifest.Create("hero-mod", "Hero Mod", InstalledPackKind.Overlay));
        var roundtripped = ArenaInstallManifest.Read(overlayDir);
        Assert.Equal(InstalledPackKind.Overlay, roundtripped.Kind);
        using (var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(overlayDir, ArenaInstallManifest.FileName))))
        {
            Assert.Equal("overlay", doc.RootElement.GetProperty("kind").GetString());
        }

        var invalidDir = Path.Combine(root, "invalid-kind");
        Directory.CreateDirectory(invalidDir);
        File.WriteAllText(Path.Combine(invalidDir, ArenaInstallManifest.FileName), """
        {
          "formatVersion": 1,
          "installationId": "bad-mod",
          "displayName": "Bad Mod",
          "kind": "unknown"
        }
        """);
        Assert.Throws<InvalidDataException>(() => ArenaInstallManifest.Read(invalidDir));

        var numericKindDir = Path.Combine(root, "numeric-kind");
        Directory.CreateDirectory(numericKindDir);
        File.WriteAllText(Path.Combine(numericKindDir, ArenaInstallManifest.FileName), """
        {
          "formatVersion": 1,
          "installationId": "num-mod",
          "displayName": "Num Mod",
          "kind": 1
        }
        """);
        Assert.Throws<InvalidDataException>(() => ArenaInstallManifest.Read(numericKindDir));
    }

    [Fact]
    public void Install_accepts_additive_overlay_against_installed_base_and_plays_strict_composed_session()
    {
        var installedRoot = Path.Combine(root, "installed");
        var baseSource = Path.Combine(root, "base-src");
        WriteArenaInstallManifest(baseSource, "core-collection", "Core Collection");
        WriteBaseRulesPack(Path.Combine(baseSource, "rules"), version: "1.2.0");
        WriteBaseRosterPack(Path.Combine(baseSource, "roster"), version: "1.2.0");
        var baseArchive = Path.Combine(root, "core.fury");
        ZipFile.CreateFromDirectory(baseSource, baseArchive);

        var installer = new PackArchiveInstaller();
        var installedBase = installer.Install(baseArchive, installedRoot);
        Assert.Equal(InstalledPackKind.Base, installedBase.Kind);

        var overlaySource = Path.Combine(root, "overlay-src");
        WritePack(overlaySource, """
        {
          "id": "nova-fighter-mod",
          "version": "1.0.0",
          "dependencies": [
            { "id": "arena-rules", "minVersion": "1.0.0" },
            { "id": "arena-roster", "minVersion": "1.0.0" }
          ],
          "ruleset": {
            "id": "nova-fighter-mod",
            "techniques": [
              {
                "id": "nova-beam",
                "displayName": "Nova Beam",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 35,
                "accuracy": 100
              }
            ],
            "combatants": [
              {
                "id": "nova-ace",
                "displayName": "Nova Ace",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 110, "attack": 32, "defense": 20, "speed": 30 },
                "techniqueIds": [ "nova-beam", "jab" ],
                "portraitAssetId": "nova-ace-front"
              },
              {
                "id": "spark-kit",
                "mode": "patch",
                "addTechniqueIds": [ "nova-beam" ]
              }
            ]
          },
          "presentation": {
            "assets": [
              { "id": "nova-ace-front", "path": "sprites/nova-front.png", "kind": "sprite" }
            ]
          }
        }
        """);
        var overlayArchive = Path.Combine(root, "nova-fighter-mod.fury");
        ZipFile.CreateFromDirectory(overlaySource, overlayArchive);

        var installedOverlay = installer.Install(overlayArchive, installedRoot);

        Assert.Equal(InstalledPackKind.Overlay, installedOverlay.Kind);
        Assert.Equal(["nova-fighter-mod"], installedOverlay.SourcePackIds);

        var baseEntries = InstalledPackCatalog.ListBasePacks(installedRoot);
        var overlayEntries = InstalledPackCatalog.ListOverlays(installedRoot);
        Assert.Equal(["core-collection"], baseEntries.Select(x => x.InstallationId).ToArray());
        var overlayEntry = Assert.Single(overlayEntries);
        Assert.Equal("nova-fighter-mod", overlayEntry.InstallationId);
        Assert.Equal(InstalledPackKind.Overlay, overlayEntry.Kind);
        Assert.Equal(["arena-roster", "arena-rules"], overlayEntry.ExternalDependencies.Select(d => d.Id).ToArray());

        var compatible = InstalledPackCatalog.FindCompatibleOverlays(installedBase.RootDirectory, installedRoot);
        Assert.Equal(["nova-fighter-mod"], compatible.Select(x => x.InstallationId).ToArray());

        var composed = InstalledPackCatalog.LoadComposedSession(
            installedBase.RootDirectory,
            installedRoot,
            [installedOverlay.InstallationId]);

        Assert.True(composed.IsPlayable);
        Assert.Empty(composed.ValidationIssues);
        Assert.Equal(["arena-rules", "arena-roster", "nova-fighter-mod"], composed.SourcePacks.Select(x => x.Id).ToArray());
        Assert.Contains(composed.Combatants, c => c.Id == "nova-ace");
        Assert.Contains("nova-beam", composed.Pack.Ruleset.GetCombatantArchetype("spark-kit").TechniqueIds);
        Assert.Equal(Path.Combine(installedOverlay.RootDirectory, "sprites/nova-front.png"), composed.Assets["nova-ace-front"].SourcePath);

        var setup = NormalBattleService.Create(composed, "nova-ace", "stone-bulwark");
        var round = NormalBattleService.ExecuteRound(composed, setup, "nova-beam");
        Assert.True(round.State.GetCombatant("rival-1").CurrentHealth < 100);
    }

    [Fact]
    public void Install_rejects_additive_overlay_when_no_compatible_base_pack_is_installed()
    {
        var installedRoot = Path.Combine(root, "installed");
        var overlaySource = Path.Combine(root, "overlay-src");
        WritePack(overlaySource, """
        {
          "id": "orphan-mod",
          "version": "1.0.0",
          "dependencies": [
            { "id": "arena-rules", "minVersion": "2.0.0" }
          ],
          "ruleset": {
            "id": "orphan-mod",
            "combatants": [
              { "id": "orphan", "displayName": "Orphan", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 20, "defense": 10, "speed": 10 }, "techniqueIds": [ "jab" ] }
            ]
          }
        }
        """);
        var overlayArchive = Path.Combine(root, "orphan-mod.fury");
        ZipFile.CreateFromDirectory(overlaySource, overlayArchive);

        var installer = new PackArchiveInstaller();
        var exNoBase = Assert.Throws<InvalidDataException>(() => installer.Install(overlayArchive, installedRoot));
        Assert.Contains("base pack", exNoBase.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(InstalledPackCatalog.List(installedRoot));

        // Now install an older base pack (1.0.0 < required 2.0.0) and verify rejection with outdated-dependency.
        var baseSource = Path.Combine(root, "base-src");
        WriteArenaInstallManifest(baseSource, "old-base", "Old Base");
        WriteBaseRulesPack(Path.Combine(baseSource, "rules"), version: "1.0.0");
        WriteBaseRosterPack(Path.Combine(baseSource, "roster"), version: "1.0.0");
        var baseArchive = Path.Combine(root, "old-base.fury");
        ZipFile.CreateFromDirectory(baseSource, baseArchive);
        var installedBase = installer.Install(baseArchive, installedRoot);

        var exOutdated = Assert.Throws<InvalidDataException>(() => installer.Install(overlayArchive, installedRoot));
        Assert.Contains("outdated-dependency", exOutdated.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(InstalledPackCatalog.ListOverlays(installedRoot));
        Assert.Empty(InstalledPackCatalog.FindCompatibleOverlays(installedBase.RootDirectory, installedRoot));
    }

    [Fact]
    public void Install_rejects_additive_overlay_when_composed_session_fails_strict_validation()
    {
        var installedRoot = Path.Combine(root, "installed");
        var baseSource = Path.Combine(root, "base-src");
        WriteArenaInstallManifest(baseSource, "core-base", "Core Base");
        WriteBaseRulesPack(Path.Combine(baseSource, "rules"), version: "1.0.0");
        WriteBaseRosterPack(Path.Combine(baseSource, "roster"), version: "1.0.0");
        var baseArchive = Path.Combine(root, "core-base.fury");
        ZipFile.CreateFromDirectory(baseSource, baseArchive);

        var installer = new PackArchiveInstaller();
        installer.Install(baseArchive, installedRoot);

        var brokenOverlay = Path.Combine(root, "broken-overlay");
        WritePack(brokenOverlay, """
        {
          "id": "broken-mod",
          "dependencies": [ { "id": "arena-rules", "minVersion": "1.0.0" } ],
          "ruleset": {
            "id": "broken-mod",
            "combatants": [
              { "id": "bad-fighter", "displayName": "Bad", "affinityIds": [ "nonexistent-affinity" ], "stats": { "hp": 100, "attack": 20, "defense": 10, "speed": 10 }, "techniqueIds": [ "jab" ] }
            ]
          }
        }
        """);
        var brokenArchive = Path.Combine(root, "broken-mod.fury");
        ZipFile.CreateFromDirectory(brokenOverlay, brokenArchive);

        var exception = Assert.Throws<InvalidDataException>(() => installer.Install(brokenArchive, installedRoot));
        Assert.Contains("missing-affinity", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(InstalledPackCatalog.ListOverlays(installedRoot));
    }

    [Fact]
    public void Install_rejects_explicit_base_manifest_with_missing_external_dependency()
    {
        var installedRoot = Path.Combine(root, "installed");
        var baseSource = Path.Combine(root, "base-src");
        WriteArenaInstallManifest(baseSource, "core-base", "Core Base", InstalledPackKind.Base);
        WriteBaseRulesPack(Path.Combine(baseSource, "rules"), version: "1.0.0");
        WriteBaseRosterPack(Path.Combine(baseSource, "roster"), version: "1.0.0");
        var baseArchive = Path.Combine(root, "core-base.fury");
        ZipFile.CreateFromDirectory(baseSource, baseArchive);

        var installer = new PackArchiveInstaller();
        installer.Install(baseArchive, installedRoot);

        var explicitBaseSource = Path.Combine(root, "explicit-base-src");
        WriteArenaInstallManifest(explicitBaseSource, "partial-base", "Partial Base", InstalledPackKind.Base);
        WritePack(explicitBaseSource, """
        {
          "id": "partial-pack",
          "dependencies": [ { "id": "arena-rules", "minVersion": "1.0.0" } ],
          "ruleset": {
            "id": "partial-pack",
            "combatants": [
              { "id": "extra", "displayName": "Extra", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 20, "defense": 10, "speed": 10 }, "techniqueIds": [ "jab" ] }
            ]
          }
        }
        """);
        var explicitBaseArchive = Path.Combine(root, "partial-base.fury");
        ZipFile.CreateFromDirectory(explicitBaseSource, explicitBaseArchive);

        var exception = Assert.Throws<InvalidDataException>(() => installer.Install(explicitBaseArchive, installedRoot));
        Assert.Contains("missing-dependency", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Install_supports_chained_overlay_depending_on_another_installed_overlay_and_idempotent_reinstall()
    {
        var installedRoot = Path.Combine(root, "installed");
        var baseSource = Path.Combine(root, "base-src");
        WriteArenaInstallManifest(baseSource, "core-base", "Core Base");
        WriteBaseRulesPack(Path.Combine(baseSource, "rules"), version: "1.0.0");
        WriteBaseRosterPack(Path.Combine(baseSource, "roster"), version: "1.0.0");
        var baseArchive = Path.Combine(root, "core-base.fury");
        ZipFile.CreateFromDirectory(baseSource, baseArchive);

        var installer = new PackArchiveInstaller();
        var installedBase = installer.Install(baseArchive, installedRoot);

        var movesModSource = Path.Combine(root, "moves-mod-src");
        WriteArenaInstallManifest(movesModSource, "moves-mod", "Moves Expansion", InstalledPackKind.Overlay);
        WritePack(movesModSource, """
        {
          "id": "moves-mod",
          "version": "1.0.0",
          "dependencies": [ { "id": "arena-rules", "minVersion": "1.0.0" } ],
          "ruleset": {
            "id": "moves-mod",
            "techniques": [
              { "id": "comet-punch", "displayName": "Comet Punch", "affinityId": "neutral", "categoryId": "physical", "power": 45, "accuracy": 100 }
            ]
          }
        }
        """);
        var movesModArchive = Path.Combine(root, "moves-mod.fury");
        ZipFile.CreateFromDirectory(movesModSource, movesModArchive);
        var installedMovesMod = installer.Install(movesModArchive, installedRoot);

        var fighterModSource = Path.Combine(root, "fighter-mod-src");
        WriteArenaInstallManifest(fighterModSource, "fighter-mod", "Fighter Mod", InstalledPackKind.Overlay);
        WritePack(fighterModSource, """
        {
          "id": "fighter-mod",
          "version": "1.0.0",
          "dependencies": [
            { "id": "arena-rules", "minVersion": "1.0.0" },
            { "id": "moves-mod", "minVersion": "1.0.0" }
          ],
          "ruleset": {
            "id": "fighter-mod",
            "combatants": [
              { "id": "comet-ace", "displayName": "Comet Ace", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 28, "defense": 18, "speed": 26 }, "techniqueIds": [ "comet-punch" ] }
            ]
          }
        }
        """);
        var fighterModArchive = Path.Combine(root, "fighter-mod.fury");
        ZipFile.CreateFromDirectory(fighterModSource, fighterModArchive);
        var installedFighterMod = installer.Install(fighterModArchive, installedRoot);

        // Reinstall fighter-mod cleanly to confirm idempotent replacement.
        var reinstalledFighterMod = installer.Install(fighterModArchive, installedRoot);
        Assert.Equal(installedFighterMod.RootDirectory, reinstalledFighterMod.RootDirectory);

        var compatible = InstalledPackCatalog.FindCompatibleOverlays(installedBase.RootDirectory, installedRoot);
        Assert.Equal(["fighter-mod", "moves-mod"], compatible.Select(x => x.InstallationId).ToArray());

        var composed = InstalledPackCatalog.LoadComposedSession(
            installedBase.RootDirectory,
            installedRoot,
            [installedMovesMod.InstallationId, reinstalledFighterMod.InstallationId]);

        Assert.True(composed.IsPlayable);
        Assert.Empty(composed.ValidationIssues);
        Assert.Equal(["arena-rules", "arena-roster", "moves-mod", "fighter-mod"], composed.SourcePacks.Select(x => x.Id).ToArray());
        Assert.Contains(composed.Combatants, c => c.Id == "comet-ace");
    }

    [Fact]
    public void PackArchiveBuilder_packages_overlay_with_and_without_base_roots_and_rejects_malformed_patches()
    {
        var baseSource = Path.Combine(root, "base-src");
        WriteArenaInstallManifest(baseSource, "core-base", "Core Base");
        WriteBaseRulesPack(Path.Combine(baseSource, "rules"), version: "1.0.0");
        WriteBaseRosterPack(Path.Combine(baseSource, "roster"), version: "1.0.0");

        var overlaySource = Path.Combine(root, "overlay-src");
        WriteArenaInstallManifest(overlaySource, "patch-mod", "Patch Mod", InstalledPackKind.Overlay);
        WritePack(overlaySource, """
        {
          "id": "patch-mod",
          "version": "1.0.0",
          "dependencies": [ { "id": "arena-roster", "minVersion": "1.0.0" } ],
          "ruleset": {
            "id": "patch-mod",
            "combatants": [
              { "id": "spark-kit", "mode": "patch", "displayName": "Boosted Spark Kit" }
            ]
          }
        }
        """);

        var archiveStrict = Path.Combine(root, "patch-mod-strict.fury");
        var createdStrict = PackArchiveBuilder.Create(overlaySource, archiveStrict, [baseSource]);
        Assert.Equal(["patch-mod"], createdStrict.SourcePackIds);

        var archiveStandalone = Path.Combine(root, "patch-mod-standalone.fury");
        var createdStandalone = PackArchiveBuilder.Create(overlaySource, archiveStandalone);
        Assert.Equal(["patch-mod"], createdStandalone.SourcePackIds);

        var malformedOverlay = Path.Combine(root, "malformed-overlay");
        WriteArenaInstallManifest(malformedOverlay, "bad-patch-mod", "Bad Patch Mod", InstalledPackKind.Overlay);
        WritePack(malformedOverlay, """
        {
          "id": "bad-patch-mod",
          "dependencies": [ { "id": "arena-roster" } ],
          "ruleset": {
            "id": "bad-patch-mod",
            "combatants": [
              { "id": "spark-kit", "mode": "patch" }
            ]
          }
        }
        """);

        var ex = Assert.Throws<InvalidDataException>(() => PackArchiveBuilder.Create(malformedOverlay, Path.Combine(root, "bad.fury")));
        Assert.Contains("malformed-patch", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Install_rejects_archive_with_invalid_arena_manifest_kind()
    {
        var installedRoot = Path.Combine(root, "installed");
        var source = Path.Combine(root, "invalid-kind-src");
        WriteBaseRulesPack(Path.Combine(source, "rules"), version: "1.0.0");
        WriteBaseRosterPack(Path.Combine(source, "roster"), version: "1.0.0");
        File.WriteAllText(Path.Combine(source, ArenaInstallManifest.FileName), """
        {
          "formatVersion": 1,
          "installationId": "bad-kind",
          "displayName": "Bad Kind",
          "kind": "not-a-kind"
        }
        """);
        var archive = Path.Combine(root, "bad-kind.fury");
        ZipFile.CreateFromDirectory(source, archive);

        var ex = Assert.Throws<InvalidDataException>(() => new PackArchiveInstaller().Install(archive, installedRoot));
        Assert.Contains("kind", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Install_rejects_additive_overlay_whose_technique_patch_references_missing_token()
    {
        var installedRoot = Path.Combine(root, "installed");
        var baseSource = Path.Combine(root, "base-src");
        WriteArenaInstallManifest(baseSource, "core-base", "Core Base");
        WriteBaseRulesPack(Path.Combine(baseSource, "rules"), version: "1.0.0");
        WriteBaseRosterPack(Path.Combine(baseSource, "roster"), version: "1.0.0");
        var baseArchive = Path.Combine(root, "core-base.fury");
        ZipFile.CreateFromDirectory(baseSource, baseArchive);

        var installer = new PackArchiveInstaller();
        installer.Install(baseArchive, installedRoot);

        var badPatchSource = Path.Combine(root, "bad-token-patch-src");
        WritePack(badPatchSource, """
        {
          "id": "bad-token-patch",
          "dependencies": [ { "id": "arena-rules", "minVersion": "1.0.0" } ],
          "ruleset": {
            "id": "bad-token-patch",
            "techniques": [
              {
                "id": "jab",
                "mode": "patch",
                "addEffects": [
                  { "phase": "afterAction", "kind": "applyToken", "target": "target", "tokenId": "missing-token" }
                ]
              }
            ]
          }
        }
        """);
        var badPatchArchive = Path.Combine(root, "bad-token-patch.fury");
        ZipFile.CreateFromDirectory(badPatchSource, badPatchArchive);

        var ex = Assert.Throws<InvalidDataException>(() => installer.Install(badPatchArchive, installedRoot));
        Assert.Contains("missing-token", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Install_validates_overlay_against_explicit_base_pack_root_outside_installed_folder()
    {
        var repoBaseRoot = Path.Combine(root, "repo-packs");
        WriteBaseRulesPack(Path.Combine(repoBaseRoot, "rules"), version: "1.0.0");
        WriteBaseRosterPack(Path.Combine(repoBaseRoot, "roster"), version: "1.0.0");

        var installedRoot = Path.Combine(root, "installed");
        var overlaySource = Path.Combine(root, "overlay-src");
        WritePack(overlaySource, """
        {
          "id": "repo-guest-mod",
          "version": "1.0.0",
          "dependencies": [ { "id": "arena-rules", "minVersion": "1.0.0" } ],
          "ruleset": {
            "id": "repo-guest-mod",
            "combatants": [
              { "id": "guest-hero", "displayName": "Guest Hero", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 24, "defense": 18, "speed": 22 }, "techniqueIds": [ "jab" ] }
            ]
          }
        }
        """);
        var overlayArchive = Path.Combine(root, "repo-guest-mod.fury");
        ZipFile.CreateFromDirectory(overlaySource, overlayArchive);

        var installed = new PackArchiveInstaller().Install(overlayArchive, installedRoot, basePackRoot: repoBaseRoot);

        Assert.Equal(InstalledPackKind.Overlay, installed.Kind);
        var composed = InstalledPackCatalog.LoadComposedSession(repoBaseRoot, installedRoot, [installed.InstallationId]);
        Assert.True(composed.IsPlayable);
        Assert.Empty(composed.ValidationIssues);
        Assert.Contains(composed.Combatants, c => c.Id == "guest-hero");
    }

    [Fact]
    public void TowerShopService_treats_self_damage_atom_as_drawback_after_recoil_atom_removal()
    {
        WritePack(Path.Combine(root, "rules"), """
        {
          "id": "shop-rules",
          "ruleset": {
            "id": "shop-rules",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "default": "defense" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "affinities": [ { "id": "neutral" } ],
            "techniques": [
              {
                "id": "reckless-charge",
                "displayName": "Reckless Charge",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 60,
                "accuracy": 100,
                "effects": [
                  { "phase": "afterAction", "kind": "dealDamage", "target": "user", "amount": { "kind": "constant", "value": 15 } }
                ]
              },
              {
                "id": "clean-strike",
                "displayName": "Clean Strike",
                "affinityId": "neutral",
                "categoryId": "physical",
                "power": 60,
                "accuracy": 100
              }
            ],
            "combatants": [
              {
                "id": "spark-kit",
                "displayName": "Spark Kit",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 25 },
                "techniqueIds": [ "reckless-charge" ],
                "techniquePoolIds": [ "reckless-charge", "clean-strike" ]
              },
              {
                "id": "stone-bulwark",
                "displayName": "Stone Bulwark",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 20, "defense": 15, "speed": 10 },
                "techniqueIds": [ "clean-strike" ]
              }
            ]
          }
        }
        """);

        var session = new PackLoadService().Load(root);
        var run = TowerRunService.Start(session, "spark-kit", seed: 4);
        var offers = TowerShopService.GetOffers(run);

        Assert.Contains(offers, offer => offer.Kind == TowerShopOfferKind.TeachTechnique && offer.TechniqueId == "clean-strike");
    }

    [Fact]
    public void Install_rejects_overlay_that_collides_with_installed_base_pack_installation_id()
    {
        var installedRoot = Path.Combine(root, "installed");
        var baseSource = Path.Combine(root, "base-src");
        WriteArenaInstallManifest(baseSource, "core-base", "Core Base", InstalledPackKind.Base);
        WriteBaseRulesPack(Path.Combine(baseSource, "rules"), version: "1.0.0");
        WriteBaseRosterPack(Path.Combine(baseSource, "roster"), version: "1.0.0");
        var baseArchive = Path.Combine(root, "core-base.fury");
        ZipFile.CreateFromDirectory(baseSource, baseArchive);

        var installer = new PackArchiveInstaller();
        var installedBase = installer.Install(baseArchive, installedRoot);

        // Overlay whose archive name derives installationId "core-base" (same as installed base!).
        var collidingOverlaySource = Path.Combine(root, "colliding-overlay-src");
        WritePack(collidingOverlaySource, """
        {
          "id": "extra-fighter",
          "version": "1.0.0",
          "dependencies": [ { "id": "arena-rules", "minVersion": "1.0.0" } ],
          "ruleset": {
            "id": "extra-fighter",
            "combatants": [
              { "id": "ace", "displayName": "Ace", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 25, "defense": 18, "speed": 22 }, "techniqueIds": [ "jab" ] }
            ]
          }
        }
        """);
        var collidingArchive = Path.Combine(root, "core-base-overlay", "core-base.fury");
        Directory.CreateDirectory(Path.GetDirectoryName(collidingArchive)!);
        ZipFile.CreateFromDirectory(collidingOverlaySource, collidingArchive);

        var exWithTargetBase = Assert.Throws<InvalidDataException>(() =>
            installer.Install(collidingArchive, installedRoot, basePackRoot: installedBase.RootDirectory));
        Assert.Contains("core-base", exWithTargetBase.Message, StringComparison.OrdinalIgnoreCase);

        var exWithoutTargetBase = Assert.Throws<InvalidDataException>(() =>
            installer.Install(collidingArchive, installedRoot));
        Assert.Contains("core-base", exWithoutTargetBase.Message, StringComparison.OrdinalIgnoreCase);

        // Original base pack on disk must still be intact and playable.
        var reloadedBase = Assert.Single(InstalledPackCatalog.ListBasePacks(installedRoot));
        Assert.Equal("core-base", reloadedBase.InstallationId);
        Assert.True(new PackLoadService().Load(reloadedBase.RootDirectory).IsPlayable);
    }

    [Fact]
    public void Install_rejects_breaking_upgrade_of_active_overlay_before_replacing_previous_version()
    {
        var installedRoot = Path.Combine(root, "installed");
        var baseSource = Path.Combine(root, "base-src");
        WriteArenaInstallManifest(baseSource, "core-base", "Core Base");
        WriteBaseRulesPack(Path.Combine(baseSource, "rules"), version: "1.0.0");
        WriteBaseRosterPack(Path.Combine(baseSource, "roster"), version: "1.0.0");
        var baseArchive = Path.Combine(root, "core-base.fury");
        ZipFile.CreateFromDirectory(baseSource, baseArchive);

        var installer = new PackArchiveInstaller();
        var installedBase = installer.Install(baseArchive, installedRoot);

        var movesV1Source = Path.Combine(root, "moves-v1");
        WriteArenaInstallManifest(movesV1Source, "moves-mod", "Moves Mod", InstalledPackKind.Overlay);
        WritePack(movesV1Source, """
        {
          "id": "moves-mod",
          "version": "1.0.0",
          "dependencies": [ { "id": "arena-rules", "minVersion": "1.0.0" } ],
          "ruleset": {
            "id": "moves-mod",
            "techniques": [
              { "id": "comet-punch", "displayName": "Comet Punch", "affinityId": "neutral", "categoryId": "physical", "power": 45, "accuracy": 100 }
            ]
          }
        }
        """);
        var movesV1Archive = Path.Combine(root, "moves-v1.fury");
        ZipFile.CreateFromDirectory(movesV1Source, movesV1Archive);
        installer.Install(movesV1Archive, installedRoot, installedBase.RootDirectory);

        var fighterSource = Path.Combine(root, "fighter-mod");
        WriteArenaInstallManifest(fighterSource, "fighter-mod", "Fighter Mod", InstalledPackKind.Overlay);
        WritePack(fighterSource, """
        {
          "id": "fighter-mod",
          "version": "1.0.0",
          "dependencies": [
            { "id": "arena-rules", "minVersion": "1.0.0" },
            { "id": "moves-mod", "minVersion": "1.0.0" }
          ],
          "ruleset": {
            "id": "fighter-mod",
            "combatants": [
              { "id": "comet-ace", "displayName": "Comet Ace", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 28, "defense": 18, "speed": 26 }, "techniqueIds": [ "comet-punch" ] }
            ]
          }
        }
        """);
        var fighterArchive = Path.Combine(root, "fighter-mod.fury");
        ZipFile.CreateFromDirectory(fighterSource, fighterArchive);
        installer.Install(fighterArchive, installedRoot, installedBase.RootDirectory);

        // Breaking v2 removes comet-punch while fighter-mod is active.
        var movesV2Source = Path.Combine(root, "moves-v2");
        WriteArenaInstallManifest(movesV2Source, "moves-mod", "Moves Mod", InstalledPackKind.Overlay);
        WritePack(movesV2Source, """
        {
          "id": "moves-mod",
          "version": "2.0.0",
          "dependencies": [ { "id": "arena-rules", "minVersion": "1.0.0" } ],
          "ruleset": {
            "id": "moves-mod",
            "techniques": [
              { "id": "other-punch", "displayName": "Other Punch", "affinityId": "neutral", "categoryId": "physical", "power": 40, "accuracy": 100 }
            ]
          }
        }
        """);
        var movesV2Archive = Path.Combine(root, "moves-v2.fury");
        ZipFile.CreateFromDirectory(movesV2Source, movesV2Archive);

        var ex = Assert.Throws<InvalidDataException>(() =>
            installer.Install(
                movesV2Archive,
                installedRoot,
                basePackRoot: installedBase.RootDirectory,
                activeOverlayIds: ["moves-mod", "fighter-mod"]));
        Assert.Contains("missing-technique", ex.Message, StringComparison.OrdinalIgnoreCase);

        // Previous working v1.0 must remain on disk and active composition must still be playable.
        var composed = InstalledPackCatalog.LoadComposedSession(
            installedBase.RootDirectory,
            installedRoot,
            ["moves-mod", "fighter-mod"]);
        Assert.True(composed.IsPlayable);
        Assert.Contains(composed.Techniques, t => t.Id == "comet-punch");
    }

    [Fact]
    public void LoadWithCompatibleOverlays_prunes_incompatible_and_conflicting_overlays_while_retaining_valid_chain()
    {
        var installedRoot = Path.Combine(root, "installed");
        var baseSource = Path.Combine(root, "base-src");
        WriteArenaInstallManifest(baseSource, "core-base", "Core Base");
        WriteBaseRulesPack(Path.Combine(baseSource, "rules"), version: "1.0.0");
        WriteBaseRosterPack(Path.Combine(baseSource, "roster"), version: "1.0.0");
        var baseArchive = Path.Combine(root, "core-base.fury");
        ZipFile.CreateFromDirectory(baseSource, baseArchive);

        var installer = new PackArchiveInstaller();
        var installedBase = installer.Install(baseArchive, installedRoot);

        // Install valid chain: moves-mod -> fighter-mod
        var movesSource = Path.Combine(root, "moves-src");
        WriteArenaInstallManifest(movesSource, "moves-mod", "Moves Mod", InstalledPackKind.Overlay);
        WritePack(movesSource, """
        {
          "id": "moves-mod",
          "version": "1.0.0",
          "dependencies": [ { "id": "arena-rules", "minVersion": "1.0.0" } ],
          "ruleset": {
            "id": "moves-mod",
            "techniques": [
              { "id": "comet-punch", "displayName": "Comet Punch", "affinityId": "neutral", "categoryId": "physical", "power": 45, "accuracy": 100 }
            ]
          }
        }
        """);
        var movesArchive = Path.Combine(root, "moves-mod.fury");
        ZipFile.CreateFromDirectory(movesSource, movesArchive);
        installer.Install(movesArchive, installedRoot);

        var fighterSource = Path.Combine(root, "fighter-src");
        WriteArenaInstallManifest(fighterSource, "fighter-mod", "Fighter Mod", InstalledPackKind.Overlay);
        WritePack(fighterSource, """
        {
          "id": "fighter-mod",
          "version": "1.0.0",
          "dependencies": [
            { "id": "arena-rules", "minVersion": "1.0.0" },
            { "id": "moves-mod", "minVersion": "1.0.0" }
          ],
          "ruleset": {
            "id": "fighter-mod",
            "combatants": [
              { "id": "comet-ace", "displayName": "Comet Ace", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 28, "defense": 18, "speed": 26 }, "techniqueIds": [ "comet-punch" ] }
            ]
          }
        }
        """);
        var fighterArchive = Path.Combine(root, "fighter-mod.fury");
        ZipFile.CreateFromDirectory(fighterSource, fighterArchive);
        installer.Install(fighterArchive, installedRoot);

        // Place an incompatible overlay (depends on missing other-base) and a duplicate-id conflicting overlay on disk.
        var orphanDir = Path.Combine(installedRoot, "orphan-mod");
        WriteArenaInstallManifest(orphanDir, "orphan-mod", "Orphan Mod", InstalledPackKind.Overlay);
        WritePack(orphanDir, """
        {
          "id": "orphan-mod",
          "dependencies": [ { "id": "other-base-rules", "minVersion": "1.0.0" } ]
        }
        """);

        var dupDir = Path.Combine(installedRoot, "moves-mod-copy");
        WriteArenaInstallManifest(dupDir, "moves-mod-copy", "Moves Mod Copy", InstalledPackKind.Overlay);
        WritePack(dupDir, """
        {
          "id": "moves-mod",
          "version": "1.1.0",
          "dependencies": [ { "id": "arena-rules", "minVersion": "1.0.0" } ],
          "ruleset": {
            "id": "moves-mod",
            "techniques": [
              { "id": "comet-punch", "displayName": "Comet Punch", "affinityId": "neutral", "categoryId": "physical", "power": 45, "accuracy": 100 }
            ]
          }
        }
        """);

        // Request fighter-mod BEFORE moves-mod plus orphan-mod and moves-mod-copy.
        var result = InstalledPackCatalog.LoadWithCompatibleOverlays(
            installedBase.RootDirectory,
            installedRoot,
            ["fighter-mod", "orphan-mod", "moves-mod", "moves-mod-copy"]);

        Assert.True(result.Session.IsPlayable);
        Assert.Equal(["fighter-mod", "moves-mod"], result.ActiveOverlayIds);
        Assert.Equal(["orphan-mod", "moves-mod-copy"], result.DroppedOverlayIds);
        Assert.Contains(result.Session.Combatants, c => c.Id == "comet-ace");
    }

    [Fact]
    public void Load_reports_duplicate_pack_id_across_roots_and_blocks_duplicate_overlay_install()
    {
        var baseDir = Path.Combine(root, "base-root");
        var dupDir = Path.Combine(root, "dup-root");
        WriteBaseRulesPack(Path.Combine(baseDir, "rules"), version: "1.0.0");
        WriteBaseRosterPack(Path.Combine(baseDir, "roster"), version: "1.0.0");
        WritePack(dupDir, """
        {
          "id": "arena-roster",
          "version": "1.1.0",
          "dependencies": [ { "id": "arena-rules", "minVersion": "1.0.0" } ],
          "ruleset": {
            "id": "arena-roster",
            "combatants": [
              { "id": "extra", "displayName": "Extra", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 25, "defense": 18, "speed": 20 }, "techniqueIds": [ "jab" ] }
            ]
          }
        }
        """);

        var session = new PackLoadService().Load([baseDir, dupDir]);
        Assert.False(session.IsPlayable);
        var issue = Assert.Single(session.ValidationIssues, x => x.Code == "duplicate-pack-id");
        Assert.Equal("packs.arena-roster", issue.Path);

        // Installing that duplicate pack id as an overlay must be rejected.
        var installedRoot = Path.Combine(root, "installed");
        var dupArchive = Path.Combine(root, "dup-roster.fury");
        ZipFile.CreateFromDirectory(dupDir, dupArchive);

        var ex = Assert.Throws<InvalidDataException>(() =>
            new PackArchiveInstaller().Install(dupArchive, installedRoot, basePackRoot: baseDir));
        Assert.Contains("duplicate-pack-id", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Install_falls_back_to_other_installed_base_pack_when_preferred_base_is_incompatible()
    {
        var installedRoot = Path.Combine(root, "installed");
        var installer = new PackArchiveInstaller();

        // Install Base A (arena-rules)
        var baseASource = Path.Combine(root, "base-a");
        WriteArenaInstallManifest(baseASource, "base-a", "Base A");
        WriteBaseRulesPack(Path.Combine(baseASource, "rules"), version: "1.0.0");
        WriteBaseRosterPack(Path.Combine(baseASource, "roster"), version: "1.0.0");
        var baseAArchive = Path.Combine(root, "base-a.fury");
        ZipFile.CreateFromDirectory(baseASource, baseAArchive);
        var installedBaseA = installer.Install(baseAArchive, installedRoot);

        // Install Base B (beta-rules)
        var baseBSource = Path.Combine(root, "base-b");
        WriteArenaInstallManifest(baseBSource, "base-b", "Base B");
        WritePack(baseBSource, """
        {
          "id": "beta-rules",
          "version": "1.0.0",
          "ruleset": {
            "id": "beta-rules",
            "affinities": [ { "id": "solar" } ],
            "techniques": [
              { "id": "flare", "displayName": "Flare", "affinityId": "solar", "categoryId": "physical", "power": 25, "accuracy": 100 }
            ],
            "combatants": [
              { "id": "sun-a", "displayName": "Sun A", "affinityIds": [ "solar" ], "stats": { "health": 100, "attack": 25, "defense": 15, "speed": 20 }, "techniqueIds": [ "flare" ] },
              { "id": "sun-b", "displayName": "Sun B", "affinityIds": [ "solar" ], "stats": { "health": 100, "attack": 22, "defense": 18, "speed": 18 }, "techniqueIds": [ "flare" ] }
            ]
          }
        }
        """);
        var baseBArchive = Path.Combine(root, "base-b.fury");
        ZipFile.CreateFromDirectory(baseBSource, baseBArchive);
        var installedBaseB = installer.Install(baseBArchive, installedRoot);

        // Overlay targets Base B, while caller passes Base A as preferredBasePackRoot (active base).
        var overlayBSource = Path.Combine(root, "overlay-b");
        WritePack(overlayBSource, """
        {
          "id": "beta-guest",
          "version": "1.0.0",
          "dependencies": [ { "id": "beta-rules", "minVersion": "1.0.0" } ],
          "ruleset": {
            "id": "beta-guest",
            "combatants": [
              { "id": "sun-c", "displayName": "Sun C", "affinityIds": [ "solar" ], "stats": { "health": 100, "attack": 28, "defense": 14, "speed": 24 }, "techniqueIds": [ "flare" ] }
            ]
          }
        }
        """);
        var overlayBArchive = Path.Combine(root, "beta-guest.fury");
        ZipFile.CreateFromDirectory(overlayBSource, overlayBArchive);

        var installedOverlay = installer.Install(overlayBArchive, installedRoot, basePackRoot: installedBaseA.RootDirectory);

        Assert.Equal(InstalledPackKind.Overlay, installedOverlay.Kind);
        var composedB = InstalledPackCatalog.LoadComposedSession(installedBaseB.RootDirectory, installedRoot, [installedOverlay.InstallationId]);
        Assert.True(composedB.IsPlayable);
        Assert.Contains(composedB.Combatants, c => c.Id == "sun-c");
    }

    [Fact]
    public void Install_selects_overlay_provider_satisfying_min_version_when_multiple_versions_exist()
    {
        var installedRoot = Path.Combine(root, "installed");
        var installer = new PackArchiveInstaller();

        var baseSource = Path.Combine(root, "base-src");
        WriteArenaInstallManifest(baseSource, "core-base", "Core Base");
        WriteBaseRulesPack(Path.Combine(baseSource, "rules"), version: "1.0.0");
        WriteBaseRosterPack(Path.Combine(baseSource, "roster"), version: "1.0.0");
        var baseArchive = Path.Combine(root, "core-base.fury");
        ZipFile.CreateFromDirectory(baseSource, baseArchive);
        installer.Install(baseArchive, installedRoot);

        // Install an older v1.0 overlay (alphabetically first: "a-addon-old") and a newer v2.0 overlay ("z-addon-new") providing the same pack id.
        var oldAddonDir = Path.Combine(installedRoot, "a-addon-old");
        WriteArenaInstallManifest(oldAddonDir, "a-addon-old", "A Addon Old", InstalledPackKind.Overlay);
        WritePack(oldAddonDir, """
        {
          "id": "shared-addon",
          "version": "1.0.0",
          "dependencies": [ { "id": "arena-rules", "minVersion": "1.0.0" } ],
          "ruleset": {
            "id": "shared-addon",
            "techniques": [
              { "id": "old-beam", "displayName": "Old Beam", "affinityId": "neutral", "categoryId": "physical", "power": 25, "accuracy": 100 }
            ]
          }
        }
        """);

        var newAddonDir = Path.Combine(installedRoot, "z-addon-new");
        WriteArenaInstallManifest(newAddonDir, "z-addon-new", "Z Addon New", InstalledPackKind.Overlay);
        WritePack(newAddonDir, """
        {
          "id": "shared-addon",
          "version": "2.0.0",
          "dependencies": [ { "id": "arena-rules", "minVersion": "1.0.0" } ],
          "ruleset": {
            "id": "shared-addon",
            "techniques": [
              { "id": "new-beam", "displayName": "New Beam", "affinityId": "neutral", "categoryId": "physical", "power": 40, "accuracy": 100 }
            ]
          }
        }
        """);

        var dependentSource = Path.Combine(root, "dep-mod");
        WritePack(dependentSource, """
        {
          "id": "v2-consumer",
          "version": "1.0.0",
          "dependencies": [
            { "id": "arena-rules", "minVersion": "1.0.0" },
            { "id": "shared-addon", "minVersion": "2.0.0" }
          ],
          "ruleset": {
            "id": "v2-consumer",
            "combatants": [
              { "id": "v2-hero", "displayName": "V2 Hero", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 30, "defense": 20, "speed": 25 }, "techniqueIds": [ "new-beam" ] }
            ]
          }
        }
        """);
        var dependentArchive = Path.Combine(root, "v2-consumer.fury");
        ZipFile.CreateFromDirectory(dependentSource, dependentArchive);

        var installed = installer.Install(dependentArchive, installedRoot);
        Assert.Equal(InstalledPackKind.Overlay, installed.Kind);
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

    private static void WriteArenaInstallManifest(
        string directory,
        string installationId,
        string displayName,
        InstalledPackKind? kind = null)
    {
        Directory.CreateDirectory(directory);
        if (kind is null)
        {
            File.WriteAllText(Path.Combine(directory, ArenaInstallManifest.FileName), $$"""
            {
              "formatVersion": 1,
              "installationId": "{{installationId}}",
              "displayName": "{{displayName}}"
            }
            """);
            return;
        }

        ArenaInstallManifest.Write(directory, ArenaInstallManifest.Create(installationId, displayName, kind.Value));
    }

    private static void WriteBaseRulesPack(string directory, string version)
    {
        WritePack(directory, $$"""
        {
          "id": "arena-rules",
          "version": "{{version}}",
          "ruleset": {
            "id": "arena-rules",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack", "default": "attack" },
              "defenseByCategory": { "physical": "defense", "default": "defense" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "affinities": [ { "id": "neutral" } ],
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

    private static void WriteBaseRosterPack(string directory, string version)
    {
        WritePack(directory, $$"""
        {
          "id": "arena-roster",
          "version": "{{version}}",
          "dependencies": [ { "id": "arena-rules", "minVersion": "{{version}}" } ],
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
}
