using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SuppaBattle.Content;

namespace Spritefury.Arena.Game.Packs;

public sealed class PackArchiveInstaller
{
    private const string AuditFileName = ".install-audit.jsonl";
    private const string InstalledManifestFileName = ".suppabattle-install.json";
    private static readonly JsonSerializerOptions AuditJsonOptions = new(JsonSerializerDefaults.Web);

    public InstalledPack Install(
        string archivePath,
        string installedPacksRoot,
        string? basePackRoot = null,
        IEnumerable<string>? activeOverlayIds = null,
        string? locale = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
        using var stream = File.OpenRead(archivePath);
        return Install(stream, Path.GetFileName(archivePath), installedPacksRoot, basePackRoot, activeOverlayIds, locale);
    }

    public InstalledPack Install(
        Stream archiveStream,
        string archiveName,
        string installedPacksRoot,
        string? basePackRoot = null,
        IEnumerable<string>? activeOverlayIds = null,
        string? locale = null)
    {
        ArgumentNullException.ThrowIfNull(archiveStream);
        ArgumentException.ThrowIfNullOrWhiteSpace(installedPacksRoot);

        var installationId = InstallationIdFrom(archiveName);
        var displayName = DisplayNameFromArchiveName(archiveName);
        Directory.CreateDirectory(installedPacksRoot);

        var attemptId = Guid.NewGuid().ToString("N");
        var stagingRoot = Path.Combine(installedPacksRoot, $".installing-{attemptId}");
        var stagingArchivePath = Path.Combine(installedPacksRoot, $".installing-{attemptId}.archive");
        Directory.CreateDirectory(stagingRoot);
        string? archiveSha256 = null;
        long? archiveSizeBytes = null;

        try
        {
            CopyArchiveToStaging(archiveStream, stagingArchivePath);
            archiveSizeBytes = new FileInfo(stagingArchivePath).Length;
            archiveSha256 = ComputeSha256(stagingArchivePath);

            using (var stagedArchiveStream = File.OpenRead(stagingArchivePath))
            {
                ExtractArchive(stagedArchiveStream, stagingRoot);
            }

            var extractedRoot = ResolveExtractedPackRoot(stagingRoot);
            ValidateSchemaVersions(extractedRoot, locale);
            var extractedPacks = PackDirectoryDiscovery.DiscoverLoaded(extractedRoot)
                .Select(x => x.Pack)
                .ToArray();
            var externalDependencies = InstalledPackCatalog.GetExternalDependencies(extractedPacks);
            var rawManifest = ReadOptionalInstallManifest(extractedRoot, out var hasExplicitKind);
            var effectiveKind = InstalledPackCatalog.ResolveKind(rawManifest, hasExplicitKind, externalDependencies);
            var installManifest = rawManifest is not null
                ? rawManifest with { Kind = effectiveKind }
                : ArenaInstallManifest.Create(InstallationIdFrom(archiveName), DisplayNameFromArchiveName(archiveName), effectiveKind);

            installationId = installManifest.InstallationId;
            displayName = installManifest.DisplayName;

            ValidateSlotKindCompatibility(installationId, effectiveKind, installedPacksRoot, basePackRoot);

            ValidateInstalledPack(
                extractedRoot,
                externalDependencies,
                effectiveKind,
                installationId,
                installedPacksRoot,
                basePackRoot,
                activeOverlayIds,
                locale);

            var ownSourcePackIds = ContentPackComposer.TryOrderForComposition(extractedPacks, static x => x, out var orderedOwnPacks)
                ? orderedOwnPacks.Select(x => x.Id).ToArray()
                : extractedPacks.Select(x => x.Id).ToArray();

            ArenaInstallManifest.Write(extractedRoot, installManifest);
            var installedRoot = Path.Combine(installedPacksRoot, installationId);
            var successAudit = PackInstallationAuditRecord.Succeeded(
                archiveName,
                installationId,
                displayName,
                installedRoot,
                archiveSha256,
                archiveSizeBytes,
                ownSourcePackIds,
                effectiveKind);
            WriteInstalledManifest(extractedRoot, successAudit);

            installedRoot = ReplaceInstalledPack(extractedRoot, installedPacksRoot, installationId);
            AppendAuditRecord(installedPacksRoot, successAudit);
            Directory.SetLastWriteTimeUtc(installedRoot, DateTime.UtcNow);

            return new InstalledPack(
                installationId,
                installedRoot,
                displayName,
                ownSourcePackIds,
                effectiveKind);
        }
        catch (Exception exception)
        {
            TryAppendAuditRecord(installedPacksRoot, PackInstallationAuditRecord.Failed(
                archiveName,
                installationId,
                displayName,
                archiveSha256,
                archiveSizeBytes,
                exception));
            DeleteDirectoryIfExists(stagingRoot);
            throw;
        }
        finally
        {
            DeleteDirectoryIfExists(stagingRoot);
            DeleteFileIfExists(stagingArchivePath);
        }
    }

    private static void CopyArchiveToStaging(Stream archiveStream, string stagingArchivePath)
    {
        using var file = File.Create(stagingArchivePath);
        archiveStream.CopyTo(file);
    }

    private static void ExtractArchive(Stream archiveStream, string destinationRoot)
    {
        using var archive = new ZipArchive(archiveStream, ZipArchiveMode.Read, leaveOpen: true);
        var destinationRootPath = Path.GetFullPath(destinationRoot);
        var destinationRootPrefix = destinationRootPath.EndsWith(Path.DirectorySeparatorChar)
            ? destinationRootPath
            : destinationRootPath + Path.DirectorySeparatorChar;
        var extractedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in archive.Entries)
        {
            var relativeArchivePath = NormalizeArchiveEntryPath(entry.FullName);
            if (relativeArchivePath is null)
            {
                continue;
            }

            var isDirectory = IsDirectoryEntry(entry);
            if (!isDirectory && !extractedFiles.Add(relativeArchivePath))
            {
                throw new InvalidDataException($"Archive contains duplicate entry '{relativeArchivePath}'.");
            }

            var relativePath = relativeArchivePath.Replace('/', Path.DirectorySeparatorChar);
            var destinationPath = Path.GetFullPath(Path.Combine(destinationRootPath, relativePath));
            if (!destinationPath.StartsWith(destinationRootPrefix, StringComparison.Ordinal)
                && !string.Equals(destinationPath, destinationRootPath, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Archive entry '{entry.FullName}' has an unsafe path.");
            }

            if (isDirectory)
            {
                Directory.CreateDirectory(destinationPath);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destinationPath) ?? destinationRootPath);
            entry.ExtractToFile(destinationPath, overwrite: true);
        }
    }

    private static string? NormalizeArchiveEntryPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || IsIgnoredArchiveEntry(path))
        {
            return null;
        }

        var normalized = path.Replace('\\', '/').Trim('/');
        if (string.IsNullOrWhiteSpace(normalized)
            || Path.IsPathRooted(path)
            || normalized.Split('/').Any(segment => string.IsNullOrWhiteSpace(segment) || segment is "." or ".."))
        {
            throw new InvalidDataException($"Archive entry '{path}' has an unsafe path.");
        }

        return normalized;
    }

    private static bool IsDirectoryEntry(ZipArchiveEntry entry)
    {
        return string.IsNullOrEmpty(entry.Name)
               || entry.FullName.EndsWith("/", StringComparison.Ordinal)
               || entry.FullName.EndsWith("\\", StringComparison.Ordinal);
    }

    private static void ValidateSchemaVersions(string rootDirectory, string? locale)
    {
        var schemaIssues = PackDirectoryDiscovery.DiscoverPackDirectories(rootDirectory)
            .Select(dir => PackDirectoryDiscovery.InspectSchemaIssue(dir, locale))
            .OfType<ContentPackValidationIssue>()
            .ToArray();
        if (schemaIssues.Length > 0)
        {
            throw new InvalidDataException(string.Join("; ", schemaIssues.Select(x => x.Message)));
        }
    }

    private static string ResolveExtractedPackRoot(string stagingRoot)
    {
        var visibleFiles = Directory.EnumerateFiles(stagingRoot)
            .Where(path => !IsIgnoredExtractedPath(path))
            .ToArray();
        var visibleDirectories = Directory.EnumerateDirectories(stagingRoot)
            .Where(path => !IsIgnoredExtractedPath(path))
            .ToArray();

        // An archive that wraps its content in one folder: that folder is the product.
        if (visibleFiles.Length == 0
            && visibleDirectories.Length == 1
            && PackDirectoryDiscovery.DiscoverPackDirectories(visibleDirectories[0]).Count > 0)
        {
            return visibleDirectories[0];
        }

        if (PackDirectoryDiscovery.DiscoverPackDirectories(stagingRoot).Count > 0)
        {
            return stagingRoot;
        }

        throw new InvalidDataException("The selected archive does not contain a Spritefury pack.");
    }

    private static ArenaInstallManifest? ReadOptionalInstallManifest(string extractedRoot, out bool hasExplicitKind)
    {
        hasExplicitKind = false;
        var manifestPath = Path.Combine(extractedRoot, ArenaInstallManifest.FileName);
        if (!File.Exists(manifestPath))
        {
            return null;
        }

        return ArenaInstallManifest.ReadWithMetadata(extractedRoot, out hasExplicitKind);
    }

    private static void ValidateSlotKindCompatibility(
        string installationId,
        InstalledPackKind incomingKind,
        string installedPacksRoot,
        string? basePackRoot)
    {
        var targetRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(installedPacksRoot, installationId)));
        if (incomingKind == InstalledPackKind.Overlay
            && !string.IsNullOrWhiteSpace(basePackRoot)
            && string.Equals(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(basePackRoot)),
                targetRoot,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"Cannot install additive overlay '{installationId}' because it would overwrite the target base pack at '{targetRoot}'.");
        }

        var existing = InstalledPackCatalog.FindByInstallationId(installedPacksRoot, installationId);
        if (existing is not null && existing.Kind != incomingKind)
        {
            var incomingLabel = incomingKind == InstalledPackKind.Overlay ? "additive overlay" : "base";
            var existingLabel = existing.Kind == InstalledPackKind.Overlay ? "additive overlay" : "base";
            throw new InvalidDataException(
                $"Cannot install {incomingLabel} pack '{installationId}' because an installed {existingLabel} pack already uses that installation id.");
        }
    }

    private static void ValidateInstalledPack(
        string extractedRoot,
        IReadOnlyList<PackDependencyDefinition> externalDependencies,
        InstalledPackKind kind,
        string installationId,
        string installedPacksRoot,
        string? basePackRoot,
        IEnumerable<string>? activeOverlayIds,
        string? locale)
    {
        if (kind == InstalledPackKind.Base)
        {
            var session = new PackLoadService().Load(extractedRoot, locale);
            var errors = GetValidationErrors(session);
            if (errors.Length > 0)
            {
                throw new InvalidDataException($"The selected archive contains an invalid pack: {string.Join("; ", errors)}");
            }

            return;
        }

        ValidateOverlayAgainstBasePacks(
            extractedRoot,
            externalDependencies,
            installationId,
            installedPacksRoot,
            basePackRoot,
            activeOverlayIds,
            locale);
    }

    private static void ValidateOverlayAgainstBasePacks(
        string extractedRoot,
        IReadOnlyList<PackDependencyDefinition> externalDependencies,
        string installationId,
        string installedPacksRoot,
        string? basePackRoot,
        IEnumerable<string>? activeOverlayIds,
        string? locale)
    {
        var normalizedActiveOverlays = NormalizeOverlayIds(activeOverlayIds);
        var isUpgradingActiveOverlay = !string.IsNullOrWhiteSpace(basePackRoot)
            && normalizedActiveOverlays.Contains(installationId, StringComparer.OrdinalIgnoreCase);

        if (isUpgradingActiveOverlay)
        {
            var normalizedBaseRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(basePackRoot!));
            if (!Directory.Exists(normalizedBaseRoot))
            {
                throw new InvalidDataException($"The target base pack directory '{normalizedBaseRoot}' does not exist.");
            }

            var otherActiveOverlayRoots = InstalledPackCatalog.ListOverlays(installedPacksRoot)
                .Where(entry =>
                    !string.Equals(entry.InstallationId, installationId, StringComparison.OrdinalIgnoreCase)
                    && normalizedActiveOverlays.Contains(entry.InstallationId, StringComparer.OrdinalIgnoreCase))
                .Select(entry => entry.RootDirectory)
                .ToArray();

            var upgradeLoadRoots = new List<string>(otherActiveOverlayRoots.Length + 2) { normalizedBaseRoot };
            upgradeLoadRoots.AddRange(otherActiveOverlayRoots);
            upgradeLoadRoots.Add(extractedRoot);

            var upgradeSession = new PackLoadService().Load(upgradeLoadRoots, locale);
            var upgradeErrors = GetValidationErrors(upgradeSession);
            if (upgradeErrors.Length > 0 || !upgradeSession.IsPlayable)
            {
                var detail = upgradeErrors.Length > 0
                    ? string.Join("; ", upgradeErrors)
                    : "The composed pack session is not playable (requires at least 2 combatants and 1 technique).";
                throw new InvalidDataException(
                    $"Cannot replace active additive pack '{installationId}' because it breaks the active composed session: {detail}");
            }

            return;
        }

        var candidateBaseRoots = ResolveCandidateBaseRoots(
            externalDependencies,
            installationId,
            installedPacksRoot,
            basePackRoot);

        if (candidateBaseRoots.Length == 0)
        {
            var requiredDeps = externalDependencies
                .Where(dep => !dep.Optional)
                .Select(dep => string.IsNullOrWhiteSpace(dep.MinVersion) ? dep.Id : $"{dep.Id} >= {dep.MinVersion}")
                .ToArray();
            var detail = requiredDeps.Length == 0
                ? "Install a base pack collection first."
                : $"Required dependencies: {string.Join(", ", requiredDeps)}.";
            throw new InvalidDataException(
                $"The selected additive pack requires a compatible installed base pack. {detail}");
        }

        string? bestFailure = null;
        foreach (var candidateBaseRoot in candidateBaseRoots)
        {
            var compatibleOverlays = InstalledPackCatalog.FindCompatibleOverlays(candidateBaseRoot, installedPacksRoot)
                .Where(entry => !string.Equals(entry.InstallationId, installationId, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            var dependencyOverlayRoots = ResolveTransitiveOverlayDependencyRoots(
                candidateBaseRoot,
                externalDependencies,
                compatibleOverlays);
            var loadRoots = new List<string>(dependencyOverlayRoots.Count + 2) { candidateBaseRoot };
            loadRoots.AddRange(dependencyOverlayRoots);
            loadRoots.Add(extractedRoot);

            var session = new PackLoadService().Load(loadRoots, locale);
            var errors = GetValidationErrors(session);
            if (errors.Length == 0 && session.IsPlayable)
            {
                return;
            }

            var candidateError = errors.Length > 0
                ? string.Join("; ", errors)
                : "The composed pack session is not playable (requires at least 2 combatants and 1 technique).";
            bestFailure ??= candidateError;
        }

        throw new InvalidDataException($"The selected archive contains an invalid additive pack: {bestFailure}");
    }

    private static string[] ResolveCandidateBaseRoots(
        IReadOnlyList<PackDependencyDefinition> externalDependencies,
        string installationId,
        string installedPacksRoot,
        string? preferredBasePackRoot)
    {
        var candidates = new List<string>();
        var seenRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(preferredBasePackRoot))
        {
            var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(preferredBasePackRoot));
            if (!Directory.Exists(fullPath))
            {
                throw new InvalidDataException($"The target base pack directory '{fullPath}' does not exist.");
            }

            seenRoots.Add(fullPath);
            candidates.Add(fullPath);
        }

        var requiredDepIds = externalDependencies
            .Where(dep => !dep.Optional)
            .Select(dep => dep.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in InstalledPackCatalog.ListBasePacks(installedPacksRoot)
                     .Where(entry => !string.Equals(entry.InstallationId, installationId, StringComparison.OrdinalIgnoreCase))
                     .OrderByDescending(entry => entry.SourcePackIds.Count(id => requiredDepIds.Contains(id)))
                     .ThenBy(entry => entry.DisplayName, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(entry => entry.InstallationId, StringComparer.OrdinalIgnoreCase))
        {
            var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(entry.RootDirectory));
            if (seenRoots.Add(normalized))
            {
                candidates.Add(normalized);
            }
        }

        return candidates.ToArray();
    }

    private static List<string> ResolveTransitiveOverlayDependencyRoots(
        string baseRoot,
        IReadOnlyList<PackDependencyDefinition> initialExternalDependencies,
        IReadOnlyList<InstalledPackEntry> installedOverlays)
    {
        if (installedOverlays.Count == 0
            || initialExternalDependencies.Count == 0
            || PackDirectoryDiscovery.HasSchemaIssues(baseRoot))
        {
            return [];
        }

        var providedVersions = InstalledPackCatalog.CollectPackVersions(
            PackDirectoryDiscovery.DiscoverLoaded(baseRoot).Select(x => x.Pack));
        var overlayVersions = installedOverlays
            .Where(overlay => !PackDirectoryDiscovery.HasSchemaIssues(overlay.RootDirectory))
            .Select(overlay => (
                Entry: overlay,
                Versions: InstalledPackCatalog.CollectPackVersions(
                    PackDirectoryDiscovery.DiscoverLoaded(overlay.RootDirectory).Select(x => x.Pack))))
            .ToArray();

        var selectedRoots = new List<string>();
        var selectedOverlayIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queuedDeps = new Queue<PackDependencyDefinition>();
        var processedDepKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void EnqueueMissing(IEnumerable<PackDependencyDefinition> dependencies)
        {
            foreach (var dep in dependencies)
            {
                var alreadySatisfied = providedVersions.TryGetValue(dep.Id, out var availableVersion)
                    && (string.IsNullOrWhiteSpace(dep.MinVersion)
                        || InstalledPackCatalog.IsVersionAtLeast(availableVersion, dep.MinVersion));
                var key = $"{dep.Id}\0{dep.MinVersion ?? string.Empty}";
                if (!alreadySatisfied && processedDepKeys.Add(key))
                {
                    queuedDeps.Enqueue(dep);
                }
            }
        }

        EnqueueMissing(initialExternalDependencies);

        while (queuedDeps.Count > 0)
        {
            var dep = queuedDeps.Dequeue();
            var matchingProviders = overlayVersions
                .Where(item =>
                    !selectedOverlayIds.Contains(item.Entry.InstallationId)
                    && item.Versions.TryGetValue(dep.Id, out var version)
                    && (string.IsNullOrWhiteSpace(dep.MinVersion)
                        || InstalledPackCatalog.IsVersionAtLeast(version, dep.MinVersion)))
                .ToArray();

            var provider = SelectBestProvider(matchingProviders, dep.Id);
            if (provider is null)
            {
                continue;
            }

            selectedOverlayIds.Add(provider.Value.Entry.InstallationId);
            selectedRoots.Add(provider.Value.Entry.RootDirectory);
            foreach (var (packId, version) in provider.Value.Versions)
            {
                if (!providedVersions.TryGetValue(packId, out var existing)
                    || InstalledPackCatalog.IsVersionAtLeast(version, existing))
                {
                    providedVersions[packId] = version;
                }
            }

            EnqueueMissing(provider.Value.Entry.ExternalDependencies);
        }

        return selectedRoots;
    }

    private static (InstalledPackEntry Entry, Dictionary<string, string> Versions)? SelectBestProvider(
        (InstalledPackEntry Entry, Dictionary<string, string> Versions)[] candidates,
        string packId)
    {
        if (candidates.Length == 0)
        {
            return null;
        }

        var best = candidates[0];
        var bestVersion = best.Versions[packId];
        for (var i = 1; i < candidates.Length; i++)
        {
            var candidate = candidates[i];
            var candidateVersion = candidate.Versions[packId];
            var isNewer = InstalledPackCatalog.IsVersionAtLeast(candidateVersion, bestVersion)
                && !InstalledPackCatalog.IsVersionAtLeast(bestVersion, candidateVersion);
            var isSameVersion = InstalledPackCatalog.IsVersionAtLeast(candidateVersion, bestVersion)
                && InstalledPackCatalog.IsVersionAtLeast(bestVersion, candidateVersion);
            if (isNewer || (isSameVersion && StringComparer.OrdinalIgnoreCase.Compare(candidate.Entry.InstallationId, best.Entry.InstallationId) < 0))
            {
                best = candidate;
                bestVersion = candidateVersion;
            }
        }

        return best;
    }

    private static HashSet<string> NormalizeOverlayIds(IEnumerable<string>? overlayIds)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (overlayIds is null)
        {
            return result;
        }

        foreach (var rawId in overlayIds)
        {
            if (string.IsNullOrWhiteSpace(rawId))
            {
                continue;
            }

            try
            {
                result.Add(ArenaInstallManifest.NormalizeInstallationId(rawId));
            }
            catch (InvalidDataException)
            {
                // Ignore invalid persisted IDs cleanly.
            }
        }

        return result;
    }

    private static string[] GetValidationErrors(LoadedPackSession session)
    {
        return session.ValidationIssues
            .Where(x => x.Severity == ContentPackValidationSeverity.Error)
            .Select(x => x.ToString())
            .ToArray();
    }

    private static string ReplaceInstalledPack(string extractedRoot, string installedPacksRoot, string installationId)
    {
        var installedRoot = Path.Combine(installedPacksRoot, installationId);
        var previousRoot = Path.Combine(installedPacksRoot, $".previous-{Guid.NewGuid():N}");

        if (Directory.Exists(installedRoot))
        {
            Directory.Move(installedRoot, previousRoot);
        }

        try
        {
            Directory.Move(extractedRoot, installedRoot);
            DeleteDirectoryIfExists(previousRoot);
            return installedRoot;
        }
        catch
        {
            if (Directory.Exists(previousRoot) && !Directory.Exists(installedRoot))
            {
                Directory.Move(previousRoot, installedRoot);
            }

            throw;
        }
    }

    private static string InstallationIdFrom(string archiveName)
    {
        var name = Path.GetFileNameWithoutExtension(archiveName);
        var sanitized = new string(name
            .Select(character => char.IsLetterOrDigit(character) || character is '-' or '_' ? char.ToLowerInvariant(character) : '-')
            .ToArray())
            .Trim('-');

        if (!string.IsNullOrWhiteSpace(sanitized))
        {
            return sanitized;
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(archiveName));
        return $"pack-{Convert.ToHexString(hash)[..12].ToLowerInvariant()}";
    }

    private static string DisplayNameFromArchiveName(string archiveName)
    {
        var name = Path.GetFileNameWithoutExtension(archiveName);
        return string.IsNullOrWhiteSpace(name)
            ? InstallationIdFrom(archiveName)
            : name.Trim();
    }

    private static bool IsIgnoredArchiveEntry(string path)
    {
        var normalized = path.Replace('\\', '/').Trim('/');
        return string.IsNullOrWhiteSpace(normalized)
               || normalized.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase)
               || normalized.StartsWith("__MACOSX/", StringComparison.OrdinalIgnoreCase)
               || normalized.Split('/').Any(x => x is "." || x.Equals(".DS_Store", StringComparison.OrdinalIgnoreCase));
    }

    private static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static void WriteInstalledManifest(string installedRoot, PackInstallationAuditRecord record)
    {
        File.WriteAllText(
            Path.Combine(installedRoot, InstalledManifestFileName),
            JsonSerializer.Serialize(record, AuditJsonOptions));
    }

    private static void AppendAuditRecord(string installedPacksRoot, PackInstallationAuditRecord record)
    {
        File.AppendAllText(
            Path.Combine(installedPacksRoot, AuditFileName),
            JsonSerializer.Serialize(record, AuditJsonOptions) + Environment.NewLine);
    }

    private static void TryAppendAuditRecord(string installedPacksRoot, PackInstallationAuditRecord record)
    {
        try
        {
            AppendAuditRecord(installedPacksRoot, record);
        }
        catch
        {
            // Installation errors must keep their original exception. The UI will
            // still surface that failure even if the audit sink is unavailable.
        }
    }

    private static bool IsIgnoredExtractedPath(string path)
    {
        var name = Path.GetFileName(path);
        return name.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase)
               || name.Equals(".DS_Store", StringComparison.OrdinalIgnoreCase);
    }

    private static void DeleteDirectoryIfExists(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private static void DeleteFileIfExists(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}

internal sealed record PackInstallationAuditRecord(
    DateTimeOffset TimestampUtc,
    string Status,
    string ArchiveName,
    string InstallationId,
    string? DisplayName,
    string? RootDirectory,
    string? ArchiveSha256,
    long? ArchiveSizeBytes,
    IReadOnlyList<string> SourcePackIds,
    string? ErrorType,
    string? ErrorMessage,
    string? Kind = null)
{
    public static PackInstallationAuditRecord Succeeded(
        string archiveName,
        string installationId,
        string displayName,
        string rootDirectory,
        string? archiveSha256,
        long? archiveSizeBytes,
        IReadOnlyList<string> sourcePackIds,
        InstalledPackKind kind)
    {
        return new PackInstallationAuditRecord(
            DateTimeOffset.UtcNow,
            "Succeeded",
            archiveName,
            installationId,
            displayName,
            rootDirectory,
            archiveSha256,
            archiveSizeBytes,
            sourcePackIds,
            null,
            null,
            kind == InstalledPackKind.Overlay ? "overlay" : "base");
    }

    public static PackInstallationAuditRecord Failed(
        string archiveName,
        string installationId,
        string? displayName,
        string? archiveSha256,
        long? archiveSizeBytes,
        Exception exception)
    {
        return new PackInstallationAuditRecord(
            DateTimeOffset.UtcNow,
            "Failed",
            archiveName,
            installationId,
            displayName,
            null,
            archiveSha256,
            archiveSizeBytes,
            [],
            exception.GetType().Name,
            exception.Message);
    }
}

public sealed record InstalledPack(
    string InstallationId,
    string RootDirectory,
    string DisplayName,
    IReadOnlyList<string> SourcePackIds,
    InstalledPackKind Kind = InstalledPackKind.Base);
