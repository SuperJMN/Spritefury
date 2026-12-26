using System.IO.Compression;
using SuppaBattle.Content;

namespace Spritefury.Arena.Tests;

public sealed class ExpansionProductTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("arena-expansions-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void Collection_leaves_out_folders_that_are_their_own_product()
    {
        var collection = WriteCollection();

        Assert.Equal(["rules"], PackDirectoryDiscovery.Discover(collection).Select(x => x.Id));
        Assert.Equal([Path.Combine(collection, "sparky")], PackDirectoryDiscovery.DiscoverNestedProducts(collection));

        var archivePath = PackArchiveBuilder.Create(collection, Path.Combine(root, "base.fury")).ArchivePath;
        using var archive = ZipFile.OpenRead(archivePath);
        Assert.Contains(archive.Entries, entry => entry.FullName == "rules/pack.json");
        Assert.DoesNotContain(archive.Entries, entry => entry.FullName.StartsWith("sparky/", StringComparison.Ordinal));
    }

    [Fact]
    public void Archive_leaves_out_the_repository_data_of_the_collection()
    {
        var collection = WriteCollection();
        Directory.CreateDirectory(Path.Combine(collection, ".git"));
        File.WriteAllText(Path.Combine(collection, ".git", "HEAD"), "ref: refs/heads/master");
        File.WriteAllText(Path.Combine(collection, ".gitignore"), "artifacts/");

        var archivePath = PackArchiveBuilder.Create(collection, Path.Combine(root, "base.fury")).ArchivePath;

        using var archive = ZipFile.OpenRead(archivePath);
        Assert.DoesNotContain(archive.Entries, entry => entry.FullName.StartsWith(".git", StringComparison.Ordinal));
    }

    [Fact]
    public void Archive_is_identical_for_the_same_content()
    {
        var product = Path.Combine(WriteCollection(), "sparky");
        var first = File.ReadAllBytes(PackArchiveBuilder.Create(product, Path.Combine(root, "first.fury")).ArchivePath);
        File.SetLastWriteTimeUtc(Path.Combine(product, "pack.json"), new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        var second = File.ReadAllBytes(PackArchiveBuilder.Create(product, Path.Combine(root, "second.fury")).ArchivePath);

        Assert.Equal(first, second);
    }

    [Fact]
    public void Install_accepts_an_archive_that_wraps_the_product_in_a_folder()
    {
        var collection = WriteCollection();
        var archive = Path.Combine(root, "wrapped.fury");
        ZipFile.CreateFromDirectory(Path.Combine(collection, "sparky"), archive, CompressionLevel.Fastest, includeBaseDirectory: true);

        var installed = new PackArchiveInstaller().Install(archive, Path.Combine(root, "installed"), collection);

        Assert.Equal("sparky-expansion", installed.InstallationId);
        Assert.Equal(InstalledPackKind.Overlay, installed.Kind);
    }

    [Fact]
    public void Bundled_expansion_is_installed_and_enabled_the_first_time()
    {
        var collection = WriteCollection();

        var sync = Sync(collection, new Dictionary<string, string>(), []);

        Assert.Empty(sync.Failures);
        Assert.Equal(["sparky-expansion"], sync.EnabledOverlayIds);
        var session = InstalledPackCatalog.LoadComposedSession(collection, InstalledRoot, sync.EnabledOverlayIds);
        Assert.Contains(session.Combatants, x => x.Id == "sparky");
    }

    [Fact]
    public void Install_accepts_a_product_folder_next_to_loose_files()
    {
        var collection = WriteCollection();
        var content = Path.Combine(root, "content");
        Directory.CreateDirectory(content);
        Directory.Move(Path.Combine(collection, "sparky"), Path.Combine(content, "sparky"));
        File.WriteAllText(Path.Combine(content, "README.txt"), "Read me");
        var archive = Path.Combine(root, "my-mod.fury");
        ZipFile.CreateFromDirectory(content, archive);

        var installed = new PackArchiveInstaller().Install(archive, InstalledRoot, collection);

        Assert.Equal(["sparky"], installed.SourcePackIds);
        Assert.Contains(InstalledPackCatalog.ListOverlays(InstalledRoot), x => x.InstallationId == installed.InstallationId);
    }

    [Fact]
    public void Bundled_expansion_is_enabled_after_a_first_start_that_did_not_save_its_result()
    {
        var collection = WriteCollection();
        Sync(collection, new Dictionary<string, string>(), []);

        var next = Sync(collection, new Dictionary<string, string>(), []);

        Assert.Empty(next.Failures);
        Assert.Equal(["sparky-expansion"], next.EnabledOverlayIds);
    }

    [Fact]
    public void Bundled_expansion_the_player_uninstalled_stays_uninstalled()
    {
        var collection = WriteCollection();
        var first = Sync(collection, new Dictionary<string, string>(), []);
        Directory.Delete(Path.Combine(InstalledRoot, "sparky-expansion"), recursive: true);

        var sameApp = Sync(collection, first.HandledArchives, []);
        WriteExpansion(collection, version: "1.1.0");
        var updatedApp = Sync(collection, sameApp.HandledArchives, []);

        Assert.Empty(updatedApp.Failures);
        Assert.Empty(updatedApp.EnabledOverlayIds);
        Assert.Empty(InstalledPackCatalog.ListOverlays(InstalledRoot));
    }

    [Fact]
    public void Bundled_expansion_is_updated_with_the_app_and_stays_disabled()
    {
        var collection = WriteCollection();
        var first = Sync(collection, new Dictionary<string, string>(), []);
        WriteExpansion(collection, version: "1.1.0");

        var updated = Sync(collection, first.HandledArchives, []);

        Assert.Empty(updated.Failures);
        Assert.Empty(updated.EnabledOverlayIds);
        var pack = ContentPackLoader.LoadDirectory(Path.Combine(InstalledRoot, "sparky-expansion"));
        Assert.Equal("1.1.0", pack.Version);
    }

    [Fact]
    public void Bundled_expansion_that_does_not_fit_the_base_is_reported_and_tried_again_later()
    {
        var collection = WriteCollection();
        var otherBase = Path.Combine(root, "other-base");
        WriteBase(otherBase, "other-rules");
        var compatibleArchive = PackArchiveBuilder.Create(collection, Path.Combine(root, "base.fury")).ArchivePath;
        new PackArchiveInstaller().Install(compatibleArchive, InstalledRoot);

        var rejected = Sync(collection, new Dictionary<string, string>(), [], otherBase);
        Assert.Empty(InstalledPackCatalog.ListOverlays(InstalledRoot));
        var accepted = Sync(collection, rejected.HandledArchives, rejected.EnabledOverlayIds);

        Assert.Single(rejected.Failures);
        Assert.Empty(rejected.EnabledOverlayIds);
        Assert.Equal(["sparky-expansion"], accepted.EnabledOverlayIds);
    }

    private string InstalledRoot => Path.Combine(root, "installed");

    private BundledExpansionSync Sync(
        string collection,
        IReadOnlyDictionary<string, string> handled,
        IReadOnlyList<string> enabled,
        string? basePackRoot = null)
    {
        var archive = PackArchiveBuilder.Create(Path.Combine(collection, "sparky"), Path.Combine(root, "sparky.fury")).ArchivePath;
        return BundledExpansionInstaller.Sync([archive], InstalledRoot, basePackRoot ?? collection, handled, enabled);
    }

    private string WriteCollection()
    {
        var collection = Path.Combine(root, "collection");
        WriteBase(collection, "rules");
        WriteExpansion(collection, version: "1.0.0");
        return collection;
    }

    private static void WriteBase(string directory, string packId)
    {
        ArenaInstallManifest.Write(directory, ArenaInstallManifest.Create("collection", "Collection"));
        Write(Path.Combine(directory, "rules"), $$"""
        {
          "id": "{{packId}}",
          "version": "1.0.0",
          "ruleset": {
            "id": "{{packId}}",
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "default": "attack" },
              "defenseByCategory": { "default": "defense" }
            },
            "affinities": [ { "id": "neutral" } ],
            "techniques": [ { "id": "jab", "displayName": "Jab", "affinityId": "neutral", "categoryId": "physical", "power": 40, "accuracy": 100 } ],
            "combatants": [
              { "id": "one", "displayName": "One", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 20, "defense": 20, "speed": 20 }, "techniqueIds": [ "jab" ] },
              { "id": "two", "displayName": "Two", "affinityIds": [ "neutral" ], "stats": { "hp": 100, "attack": 20, "defense": 20, "speed": 10 }, "techniqueIds": [ "jab" ] }
            ]
          }
        }
        """);
    }

    private static void WriteExpansion(string collection, string version)
    {
        var directory = Path.Combine(collection, "sparky");
        ArenaInstallManifest.Write(directory, ArenaInstallManifest.Create("sparky-expansion", "Sparky", InstalledPackKind.Overlay));
        Write(directory, $$"""
        {
          "id": "sparky",
          "version": "{{version}}",
          "dependencies": [ { "id": "rules", "minVersion": "1.0.0" } ],
          "ruleset": {
            "id": "sparky",
            "combatants": [
              { "id": "sparky", "displayName": "Sparky", "affinityIds": [ "neutral" ], "stats": { "hp": 80, "attack": 30, "defense": 10, "speed": 30 }, "techniqueIds": [ "jab" ] }
            ]
          }
        }
        """);
    }

    private static void Write(string directory, string json)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "pack.json"), json);
    }
}
