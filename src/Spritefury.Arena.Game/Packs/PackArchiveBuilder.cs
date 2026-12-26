using System.IO.Compression;
using SuppaBattle.Content;

namespace Spritefury.Arena.Game.Packs;

public static class PackArchiveBuilder
{
    public static CreatedPackArchive Create(
        string sourceRoot,
        string archivePath,
        IEnumerable<string>? dependencyRoots = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);

        var sourceRootPath = Path.GetFullPath(sourceRoot);
        if (!Directory.Exists(sourceRootPath))
        {
            throw new DirectoryNotFoundException($"Pack source directory '{sourceRootPath}' was not found.");
        }

        var manifest = ArenaInstallManifest.ReadWithMetadata(sourceRootPath, out var hasExplicitKind);
        var sourcePackIds = ValidateSourcePack(sourceRootPath, manifest, hasExplicitKind, dependencyRoots);
        var archiveFullPath = Path.GetFullPath(archivePath);
        if (IsSameOrDescendant(sourceRootPath, archiveFullPath))
        {
            throw new InvalidOperationException("The archive output path must be outside the source pack directory.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(archiveFullPath) ?? Directory.GetCurrentDirectory());
        var temporaryArchivePath = Path.Combine(
            Path.GetDirectoryName(archiveFullPath) ?? Directory.GetCurrentDirectory(),
            $".{Path.GetFileName(archiveFullPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            CreateArchive(sourceRootPath, temporaryArchivePath);
            File.Move(temporaryArchivePath, archiveFullPath, overwrite: true);
        }
        catch
        {
            DeleteFileIfExists(temporaryArchivePath);
            throw;
        }

        return new CreatedPackArchive(
            archiveFullPath,
            sourceRootPath,
            sourcePackIds);
    }

    private static string[] ValidateSourcePack(
        string sourceRoot,
        ArenaInstallManifest manifest,
        bool hasExplicitKind,
        IEnumerable<string>? dependencyRoots)
    {
        var schemaIssues = PackDirectoryDiscovery.DiscoverPackDirectories(sourceRoot)
            .Select(dir => PackDirectoryDiscovery.InspectSchemaIssue(dir, locale: null))
            .OfType<ContentPackValidationIssue>()
            .ToArray();
        if (schemaIssues.Length > 0)
        {
            throw new InvalidDataException(string.Join("; ", schemaIssues.Select(x => x.Message)));
        }

        var discoveredPacks = PackDirectoryDiscovery.DiscoverLoaded(sourceRoot)
            .Select(x => x.Pack)
            .ToArray();
        if (discoveredPacks.Length == 0)
        {
            throw new InvalidDataException("The source directory does not contain a Spritefury pack.");
        }

        var externalDependencies = InstalledPackCatalog.GetExternalDependencies(discoveredPacks);
        var effectiveKind = InstalledPackCatalog.ResolveKind(manifest, hasExplicitKind, externalDependencies);
        var dependencyRootList = new List<string>();
        if (dependencyRoots is not null)
        {
            foreach (var dependencyRoot in dependencyRoots)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(dependencyRoot);
                dependencyRootList.Add(dependencyRoot);
            }
        }

        if (dependencyRootList.Count > 0)
        {
            var session = new PackLoadService().Load([.. dependencyRootList, sourceRoot]);
            var errors = session.ValidationIssues
                .Where(x => x.Severity == ContentPackValidationSeverity.Error)
                .Select(x => x.ToString())
                .ToArray();
            if (errors.Length > 0)
            {
                throw new InvalidDataException($"The source directory contains an invalid pack: {string.Join("; ", errors)}");
            }
        }
        else if (effectiveKind == InstalledPackKind.Base)
        {
            var session = new PackLoadService().Load(sourceRoot);
            var errors = session.ValidationIssues
                .Where(x => x.Severity == ContentPackValidationSeverity.Error)
                .Select(x => x.ToString())
                .ToArray();
            if (errors.Length > 0)
            {
                throw new InvalidDataException($"The source directory contains an invalid pack: {string.Join("; ", errors)}");
            }
        }
        else
        {
            var compositionErrors = ContentPackValidator.ValidateComposition(discoveredPacks)
                .Issues
                .Where(x => x.Severity == ContentPackValidationSeverity.Error
                            && !string.Equals(x.Code, "missing-dependency", StringComparison.Ordinal)
                            && !string.Equals(x.Code, "missing-patch-target", StringComparison.Ordinal))
                .Select(x => x.ToString());
            var authoringErrors = discoveredPacks
                .SelectMany(pack => ContentPackValidator.ValidateAuthoring(pack).Issues)
                .Where(x => x.Severity == ContentPackValidationSeverity.Error)
                .Select(x => x.ToString());
            var errors = compositionErrors.Concat(authoringErrors).Distinct(StringComparer.Ordinal).ToArray();
            if (errors.Length > 0)
            {
                throw new InvalidDataException($"The source directory contains an invalid additive pack: {string.Join("; ", errors)}");
            }
        }

        return ContentPackComposer.TryOrderForComposition(discoveredPacks, static x => x, out var ordered)
            ? ordered.Select(x => x.Id).ToArray()
            : discoveredPacks.Select(x => x.Id).ToArray();
    }

    private static void CreateArchive(string sourceRoot, string archivePath)
    {
        var nestedProducts = PackDirectoryDiscovery.DiscoverNestedProducts(sourceRoot);
        using var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create);
        foreach (var file in Directory.EnumerateFiles(sourceRoot, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var relativePath = Path.GetRelativePath(sourceRoot, file);
            if (IsIgnoredPath(relativePath) || nestedProducts.Any(product => IsSameOrDescendant(product, file)))
            {
                continue;
            }

            // A fixed time keeps the archive, and so its hash, the same for the same content.
            var entry = archive.CreateEntry(
                relativePath.Replace(Path.DirectorySeparatorChar, '/').Replace(Path.AltDirectorySeparatorChar, '/'),
                CompressionLevel.Optimal);
            entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
            using var source = File.OpenRead(file);
            using var target = entry.Open();
            source.CopyTo(target);
        }
    }

    private static bool IsSameOrDescendant(string root, string candidate)
    {
        var rootPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var candidatePath = Path.GetFullPath(candidate);
        var relative = Path.GetRelativePath(rootPath, candidatePath);
        return relative == "."
               || (!relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                   && !relative.StartsWith($"..{Path.AltDirectorySeparatorChar}", StringComparison.Ordinal)
                   && !Path.IsPathRooted(relative));
    }

    private static bool IsIgnoredPath(string relativePath)
    {
        return relativePath
            .Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Any(segment => segment.Equals(".DS_Store", StringComparison.OrdinalIgnoreCase)
                            || segment.StartsWith(".git", StringComparison.OrdinalIgnoreCase));
    }

    private static void DeleteFileIfExists(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}

public sealed record CreatedPackArchive(
    string ArchivePath,
    string SourceRoot,
    IReadOnlyList<string> SourcePackIds);
