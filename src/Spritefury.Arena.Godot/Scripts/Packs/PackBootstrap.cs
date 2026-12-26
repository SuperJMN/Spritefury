using Godot;
using Spritefury.Arena.Game.Packs;

namespace Spritefury.Arena.Godot.Packs;

/// <summary>
/// Finds the pack collection: the checkout's <c>packs</c> folder or the engine's sample packs when running from source, otherwise the
/// .fury bundled in the export, installed once into user:// with the regular Arena installer.
/// </summary>
public static class PackBootstrap
{
    private const string BundledArchive = "res://official.fury";
    private const string BundledExpansions = "res://expansions";

    public static string InstalledPacksRoot => Path.Combine(OS.GetUserDataDir(), "installed-packs");

    public static string ResolveRoot(Action<string> report, string? preferredInstallationId = null)
    {
        if (FindOverriddenRoot() is { } overridden)
        {
            return overridden;
        }

        var installedRoot = InstalledPacksRoot;
        if (!string.IsNullOrWhiteSpace(preferredInstallationId)
            && InstalledPackCatalog.FindByInstallationId(installedRoot, preferredInstallationId) is { Kind: InstalledPackKind.Base } preferred)
        {
            return preferred.RootDirectory;
        }

        if (OS.HasFeature("editor") && FindRepositoryPacks(ProjectSettings.GlobalizePath("res://")) is { } repositoryPacks)
        {
            return repositoryPacks;
        }

        if (InstalledPackCatalog.ListBasePacks(installedRoot).FirstOrDefault() is { } installed)
        {
            return installed.RootDirectory;
        }

        if (!global::Godot.FileAccess.FileExists(BundledArchive))
        {
            throw new InvalidOperationException("No pack collection found: set SPRITEFURY_PACK_ROOT or bundle official.fury.");
        }

        report("Instalando el pack incluido (solo la primera vez)…");
        var staged = Path.Combine(OS.GetUserDataDir(), "official.fury");
        CopyResource(BundledArchive, staged);

        try
        {
            return new PackArchiveInstaller().Install(staged, installedRoot).RootDirectory;
        }
        finally
        {
            File.Delete(staged);
        }
    }

    /// <summary>
    /// Installs the expansions that come with the game: the archives bundled in the export, or the expansion folders
    /// of the pack collection when running from source.
    /// </summary>
    public static BundledExpansionSync SyncExpansions(
        string basePackRoot,
        IReadOnlyDictionary<string, string> handledArchives,
        IReadOnlyList<string> enabledOverlayIds)
    {
        var staging = Path.Combine(OS.GetUserDataDir(), ".bundled-expansions");
        Directory.CreateDirectory(staging);
        try
        {
            return BundledExpansionInstaller.Sync(
                StageExpansions(staging), InstalledPacksRoot, basePackRoot, handledArchives, enabledOverlayIds);
        }
        finally
        {
            Directory.Delete(staging, recursive: true);
        }
    }

    private static List<string> StageExpansions(string staging)
    {
        var archives = new List<string>();
        var sourceRoot = FindOverriddenRoot()
                         ?? (OS.HasFeature("editor") ? FindRepositoryPacks(ProjectSettings.GlobalizePath("res://")) : null);
        if (sourceRoot is not null)
        {
            foreach (var product in PackDirectoryDiscovery.DiscoverNestedProducts(sourceRoot))
            {
                var archive = Path.Combine(staging, $"{Path.GetFileName(product)}.fury");
                archives.Add(PackArchiveBuilder.Create(product, archive).ArchivePath);
            }

            return archives;
        }

        if (DirAccess.DirExistsAbsolute(BundledExpansions))
        {
            foreach (var name in DirAccess.GetFilesAt(BundledExpansions).Where(name => name.EndsWith(".fury", StringComparison.Ordinal)))
            {
                var archive = Path.Combine(staging, name);
                CopyResource($"{BundledExpansions}/{name}", archive);
                archives.Add(archive);
            }
        }

        return archives;
    }

    private static void CopyResource(string resourcePath, string destination)
    {
        using var source = global::Godot.FileAccess.Open(resourcePath, global::Godot.FileAccess.ModeFlags.Read);
        using var target = File.Create(destination);
        while (!source.EofReached())
        {
            var chunk = source.GetBuffer(1 << 20);
            if (chunk.Length == 0)
            {
                break;
            }

            target.Write(chunk);
        }
    }

    private static string? FindOverriddenRoot() =>
        System.Environment.GetEnvironmentVariable("SPRITEFURY_PACK_ROOT") is { Length: > 0 } overridden && Directory.Exists(overridden)
            ? overridden
            : null;

    private static string? FindRepositoryPacks(string start)
    {
        for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
        {
            var collection = Path.Combine(directory.FullName, "packs");
            if (File.Exists(Path.Combine(collection, "arena.install.json")))
            {
                return collection;
            }

            var samples = Path.Combine(directory.FullName, "external", "SuppaBattle", "packs");
            if (Directory.Exists(samples))
            {
                return samples;
            }
        }

        return null;
    }
}
