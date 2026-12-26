using System.Text.Json;
using SuppaBattle.Content;
using SuppaBattle.Presentation;

namespace Spritefury.Arena.Game.Packs;

public static class InstalledPackCatalog
{
    private const string InstalledManifestFileName = ".suppabattle-install.json";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static IReadOnlyList<InstalledPackEntry> List(string installedPacksRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(installedPacksRoot);
        if (!Directory.Exists(installedPacksRoot))
        {
            return [];
        }

        return Directory.EnumerateDirectories(installedPacksRoot)
            .Where(IsCandidateInstallDirectory)
            .Select(TryReadEntry)
            .OfType<InstalledPackEntry>()
            .OrderBy(entry => entry.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.InstallationId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static IReadOnlyList<InstalledPackEntry> ListBasePacks(string installedPacksRoot)
    {
        return List(installedPacksRoot)
            .Where(entry => entry.Kind == InstalledPackKind.Base)
            .ToArray();
    }

    public static IReadOnlyList<InstalledPackEntry> ListOverlays(string installedPacksRoot)
    {
        return List(installedPacksRoot)
            .Where(entry => entry.Kind == InstalledPackKind.Overlay)
            .ToArray();
    }

    public static InstalledPackEntry? FindByRoot(string installedPacksRoot, string packRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packRoot);
        var normalized = NormalizePath(packRoot);
        return List(installedPacksRoot)
            .FirstOrDefault(entry => string.Equals(NormalizePath(entry.RootDirectory), normalized, StringComparison.OrdinalIgnoreCase));
    }

    public static InstalledPackEntry? FindByInstallationId(string installedPacksRoot, string installationId)
    {
        var normalized = ArenaInstallManifest.NormalizeInstallationId(installationId);
        return List(installedPacksRoot)
            .FirstOrDefault(entry => string.Equals(entry.InstallationId, normalized, StringComparison.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<InstalledPackEntry> FindCompatibleOverlays(
        string basePackRoot,
        string installedPacksRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(basePackRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(installedPacksRoot);

        var normalizedBaseRoot = NormalizePath(basePackRoot);
        if (!Directory.Exists(normalizedBaseRoot)
            || PackDirectoryDiscovery.HasSchemaIssues(normalizedBaseRoot))
        {
            return [];
        }

        var availableVersions = CollectPackVersions(PackDirectoryDiscovery.DiscoverLoaded(normalizedBaseRoot).Select(x => x.Pack));
        var candidates = ListOverlays(installedPacksRoot)
            .Where(entry => !string.Equals(NormalizePath(entry.RootDirectory), normalizedBaseRoot, StringComparison.OrdinalIgnoreCase)
                            && !PackDirectoryDiscovery.HasSchemaIssues(entry.RootDirectory))
            .Select(entry => new
            {
                Entry = entry,
                Packs = PackDirectoryDiscovery.DiscoverLoaded(entry.RootDirectory).Select(x => x.Pack).ToArray(),
            })
            .ToList();

        var accepted = new List<InstalledPackEntry>();
        var progress = true;
        while (progress)
        {
            progress = false;
            for (var index = 0; index < candidates.Count; index++)
            {
                var candidate = candidates[index];
                if (!AreDependenciesSatisfied(candidate.Entry.ExternalDependencies, availableVersions))
                {
                    continue;
                }

                accepted.Add(candidate.Entry);
                MergePackVersions(availableVersions, candidate.Packs);
                candidates.RemoveAt(index);
                index--;
                progress = true;
            }
        }

        return accepted
            .OrderBy(entry => entry.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.InstallationId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static IReadOnlyList<string> ResolveLoadRoots(
        string basePackRoot,
        string installedPacksRoot,
        IEnumerable<string>? enabledOverlayIds = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(basePackRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(installedPacksRoot);

        var normalizedBaseRoot = NormalizePath(basePackRoot);
        var roots = new List<string> { normalizedBaseRoot };
        if (enabledOverlayIds is null)
        {
            return roots;
        }

        var normalizedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawId in enabledOverlayIds)
        {
            if (string.IsNullOrWhiteSpace(rawId))
            {
                continue;
            }

            try
            {
                normalizedIds.Add(ArenaInstallManifest.NormalizeInstallationId(rawId));
            }
            catch (InvalidDataException)
            {
                // Ignore invalid persisted IDs cleanly.
            }
        }

        if (normalizedIds.Count == 0)
        {
            return roots;
        }

        var seenRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { normalizedBaseRoot };
        foreach (var overlay in ListOverlays(installedPacksRoot))
        {
            if (!normalizedIds.Contains(overlay.InstallationId))
            {
                continue;
            }

            var normalizedOverlayRoot = NormalizePath(overlay.RootDirectory);
            if (seenRoots.Add(normalizedOverlayRoot))
            {
                roots.Add(normalizedOverlayRoot);
            }
        }

        return roots;
    }

    public static LoadedPackSession LoadComposedSession(
        string basePackRoot,
        string installedPacksRoot,
        IEnumerable<string>? enabledOverlayIds = null,
        string? locale = null)
    {
        var roots = ResolveLoadRoots(basePackRoot, installedPacksRoot, enabledOverlayIds);
        return new PackLoadService().Load(roots, locale);
    }

    public static ComposedPackLoadResult LoadWithCompatibleOverlays(
        string basePackRoot,
        string installedPacksRoot,
        IEnumerable<string>? requestedOverlayIds,
        string? locale = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(basePackRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(installedPacksRoot);

        var requested = NormalizeOverlayIds(requestedOverlayIds);
        var loader = new PackLoadService();
        if (requested.Length == 0)
        {
            return new ComposedPackLoadResult(loader.Load(basePackRoot, locale), [], []);
        }

        var compatibleById = FindCompatibleOverlays(basePackRoot, installedPacksRoot)
            .ToDictionary(entry => entry.InstallationId, StringComparer.OrdinalIgnoreCase);

        var compatibleRequested = new List<string>();
        var dropped = new List<string>();
        foreach (var id in requested)
        {
            if (compatibleById.ContainsKey(id))
            {
                compatibleRequested.Add(id);
            }
            else
            {
                dropped.Add(id);
            }
        }

        if (compatibleRequested.Count == 0)
        {
            return new ComposedPackLoadResult(loader.Load(basePackRoot, locale), [], dropped);
        }

        var fullAttempt = LoadComposedSession(basePackRoot, installedPacksRoot, compatibleRequested, locale);
        if (fullAttempt.IsPlayable)
        {
            return new ComposedPackLoadResult(fullAttempt, compatibleRequested, dropped);
        }

        var baseOnly = loader.Load(basePackRoot, locale);
        if (!baseOnly.IsPlayable)
        {
            return new ComposedPackLoadResult(baseOnly, [], requested);
        }

        // Greedily retain compatible overlays (including transitive chains) that compose cleanly.
        var accepted = new List<string>();
        var remaining = new List<string>(compatibleRequested);
        var bestSession = baseOnly;
        var progress = true;
        while (progress && remaining.Count > 0)
        {
            progress = false;
            for (var index = 0; index < remaining.Count; index++)
            {
                var candidateId = remaining[index];
                var trialIds = new List<string>(accepted.Count + 1);
                trialIds.AddRange(accepted);
                trialIds.Add(candidateId);

                var trialSession = LoadComposedSession(basePackRoot, installedPacksRoot, trialIds, locale);
                if (!trialSession.IsPlayable)
                {
                    continue;
                }

                accepted.Add(candidateId);
                bestSession = trialSession;
                remaining.RemoveAt(index);
                index--;
                progress = true;
            }
        }

        dropped.AddRange(remaining);
        var acceptedSet = accepted.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var orderedAccepted = requested.Where(id => acceptedSet.Contains(id)).ToArray();
        var orderedDropped = requested.Where(id => !acceptedSet.Contains(id)).ToArray();
        return new ComposedPackLoadResult(bestSession, orderedAccepted, orderedDropped);
    }

    private static string[] NormalizeOverlayIds(IEnumerable<string>? overlayIds)
    {
        if (overlayIds is null)
        {
            return [];
        }

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawId in overlayIds)
        {
            if (string.IsNullOrWhiteSpace(rawId))
            {
                continue;
            }

            try
            {
                var normalized = ArenaInstallManifest.NormalizeInstallationId(rawId);
                if (seen.Add(normalized))
                {
                    result.Add(normalized);
                }
            }
            catch (InvalidDataException)
            {
                // Ignore invalid persisted IDs cleanly.
            }
        }

        return result.ToArray();
    }

    internal static IReadOnlyList<PackDependencyDefinition> GetExternalDependencies(
        IReadOnlyList<ContentPackDefinition> sourcePacks)
    {
        if (sourcePacks.Count == 0)
        {
            return [];
        }

        var internalIds = sourcePacks
            .Select(pack => pack.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var merged = new Dictionary<string, PackDependencyDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var pack in sourcePacks)
        {
            foreach (var dependency in pack.Dependencies)
            {
                if (internalIds.Contains(dependency.Id))
                {
                    continue;
                }

                if (!merged.TryGetValue(dependency.Id, out var existing))
                {
                    merged[dependency.Id] = dependency;
                    continue;
                }

                merged[dependency.Id] = new PackDependencyDefinition(
                    existing.Id,
                    SelectStricterMinVersion(existing.MinVersion, dependency.MinVersion),
                    existing.Optional && dependency.Optional);
            }
        }

        if (merged.Count == 0)
        {
            return [];
        }

        return merged.Values
            .OrderBy(dep => dep.Id, StringComparer.OrdinalIgnoreCase)
            .ThenBy(dep => dep.Id, StringComparer.Ordinal)
            .ToArray();
    }

    internal static InstalledPackKind ResolveKind(
        ArenaInstallManifest? manifest,
        bool hasExplicitKind,
        IReadOnlyList<PackDependencyDefinition> externalDependencies)
    {
        if (manifest is not null && hasExplicitKind)
        {
            return manifest.Kind;
        }

        return externalDependencies.Any(dep => !dep.Optional)
            ? InstalledPackKind.Overlay
            : InstalledPackKind.Base;
    }

    internal static bool IsVersionAtLeast(string actual, string required)
    {
        if (Version.TryParse(actual, out var actualVersion)
            && Version.TryParse(required, out var requiredVersion))
        {
            return actualVersion >= requiredVersion;
        }

        return string.Compare(actual, required, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    internal static Dictionary<string, string> CollectPackVersions(IEnumerable<ContentPackDefinition> packs)
    {
        var versions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        MergePackVersions(versions, packs);
        return versions;
    }

    internal static void MergePackVersions(
        Dictionary<string, string> versions,
        IEnumerable<ContentPackDefinition> packs)
    {
        foreach (var pack in packs)
        {
            if (!versions.TryGetValue(pack.Id, out var existing)
                || IsVersionAtLeast(pack.Version, existing))
            {
                versions[pack.Id] = pack.Version;
            }
        }
    }

    internal static bool AreDependenciesSatisfied(
        IReadOnlyList<PackDependencyDefinition> dependencies,
        IReadOnlyDictionary<string, string> availableVersions)
    {
        foreach (var dependency in dependencies)
        {
            if (!availableVersions.TryGetValue(dependency.Id, out var availableVersion))
            {
                if (!dependency.Optional)
                {
                    return false;
                }

                continue;
            }

            if (!string.IsNullOrWhiteSpace(dependency.MinVersion)
                && !IsVersionAtLeast(availableVersion, dependency.MinVersion))
            {
                return false;
            }
        }

        return true;
    }

    private static string? SelectStricterMinVersion(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left))
        {
            return right;
        }

        if (string.IsNullOrWhiteSpace(right))
        {
            return left;
        }

        return IsVersionAtLeast(right, left) ? right : left;
    }

    private static InstalledPackEntry? TryReadEntry(string rootDirectory)
    {
        try
        {
            var loadedPacks = PackDirectoryDiscovery.DiscoverLoaded(rootDirectory);
            if (loadedPacks.Count == 0)
            {
                return null;
            }

            var sourcePacks = loadedPacks.Select(x => x.Pack).ToArray();
            var externalDependencies = GetExternalDependencies(sourcePacks);
            var manifest = ArenaInstallManifest.TryReadWithMetadata(rootDirectory, out var hasExplicitKind);
            var effectiveKind = ResolveKind(manifest, hasExplicitKind, externalDependencies);
            var normalizedDir = NormalizePath(rootDirectory);
            var effectiveManifest = manifest
                                    ?? ArenaInstallManifest.Create(
                                        Path.GetFileName(normalizedDir),
                                        Path.GetFileName(normalizedDir),
                                        effectiveKind);
            var installRecord = TryReadInstalledManifest(rootDirectory);
            var orderedSourcePackIds = ContentPackComposer.TryOrderForComposition(sourcePacks, static x => x, out var orderedPacks)
                ? orderedPacks.Select(x => x.Id).ToArray()
                : sourcePacks.Select(x => x.Id).ToArray();

            return new InstalledPackEntry(
                effectiveManifest.InstallationId,
                effectiveManifest.DisplayName,
                normalizedDir,
                installRecord?.SourcePackIds is { Count: > 0 } ids ? ids : orderedSourcePackIds,
                installRecord?.TimestampUtc,
                effectiveKind,
                externalDependencies);
        }
        catch (Exception exception) when (IsRecoverableCatalogException(exception))
        {
            return null;
        }
    }

    private static InstalledPackRecord? TryReadInstalledManifest(string rootDirectory)
    {
        var path = Path.Combine(rootDirectory, InstalledManifestFileName);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<InstalledPackRecord>(File.ReadAllText(path), JsonOptions);
        }
        catch (Exception exception) when (IsRecoverableCatalogException(exception))
        {
            return null;
        }
    }

    private static bool IsCandidateInstallDirectory(string path)
    {
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        return !string.IsNullOrWhiteSpace(name)
               && !name.StartsWith(".", StringComparison.Ordinal);
    }

    private static string NormalizePath(string path)
    {
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    private static bool IsRecoverableCatalogException(Exception exception)
    {
        return exception is IOException
               or UnauthorizedAccessException
               or InvalidDataException
               or JsonException
               or NotSupportedException
               or ArgumentException
               or ContentValidationException;
    }

    private sealed record InstalledPackRecord(
        DateTimeOffset TimestampUtc,
        IReadOnlyList<string>? SourcePackIds);
}

public sealed record ComposedPackLoadResult(
    LoadedPackSession Session,
    IReadOnlyList<string> ActiveOverlayIds,
    IReadOnlyList<string> DroppedOverlayIds);

public sealed record InstalledPackEntry(
    string InstallationId,
    string DisplayName,
    string RootDirectory,
    IReadOnlyList<string> SourcePackIds,
    DateTimeOffset? InstalledAtUtc,
    InstalledPackKind Kind = InstalledPackKind.Base,
    IReadOnlyList<PackDependencyDefinition>? ExternalDependencies = null)
{
    private readonly IReadOnlyList<PackDependencyDefinition> externalDependencies = ExternalDependencies?.ToArray() ?? [];

    public IReadOnlyList<PackDependencyDefinition> ExternalDependencies
    {
        get => externalDependencies;
        init => externalDependencies = value?.ToArray() ?? [];
    }

    public override string ToString()
    {
        return DisplayName;
    }
}
