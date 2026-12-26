using System.Security.Cryptography;

namespace Spritefury.Arena.Game.Packs;

/// <summary>
/// Installs the expansions that ship with the app next to the player's own packs. Every archive is handled once:
/// a new expansion is installed and enabled, a changed one is updated, and what the player did with it since
/// (disable it, uninstall it, install another version) stays.
/// </summary>
public static class BundledExpansionInstaller
{
    /// <param name="handledArchives">SHA-256 of the last archive handled for each installation id.</param>
    public static BundledExpansionSync Sync(
        IEnumerable<string> archivePaths,
        string installedPacksRoot,
        string basePackRoot,
        IReadOnlyDictionary<string, string> handledArchives,
        IReadOnlyList<string> enabledOverlayIds)
    {
        ArgumentNullException.ThrowIfNull(archivePaths);
        ArgumentNullException.ThrowIfNull(handledArchives);
        ArgumentNullException.ThrowIfNull(enabledOverlayIds);

        var handled = new Dictionary<string, string>(handledArchives, StringComparer.OrdinalIgnoreCase);
        var enabled = enabledOverlayIds.ToList();
        var failures = new List<string>();
        foreach (var archivePath in archivePaths)
        {
            try
            {
                var id = ArenaInstallManifest.ReadArchive(archivePath).InstallationId;
                var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(archivePath))).ToLowerInvariant();
                var isKnown = handled.TryGetValue(id, out var handledHash);
                if (isKnown && string.Equals(handledHash, hash, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var isInstalled = InstalledPackCatalog.FindByInstallationId(installedPacksRoot, id) is not null;
                if (isInstalled || !isKnown)
                {
                    new PackArchiveInstaller().Install(archivePath, installedPacksRoot, basePackRoot, enabled);
                }

                // The installer accepts an expansion that fits any installed base; the active one decides here.
                if ((isInstalled || !isKnown)
                    && !InstalledPackCatalog.FindCompatibleOverlays(basePackRoot, installedPacksRoot).Any(entry => IsSameId(entry.InstallationId, id)))
                {
                    if (!isInstalled)
                    {
                        Directory.Delete(Path.Combine(installedPacksRoot, id), recursive: true);
                    }

                    throw new InvalidDataException("The expansion does not fit the active base pack.");
                }

                // Also when it is already on disk: a first start that ended before saving its result left it there.
                if (!isKnown && !enabled.Any(enabledId => IsSameId(enabledId, id)))
                {
                    enabled.Add(id);
                }

                handled[id] = hash;
            }
            catch (Exception exception)
            {
                // An expansion that does not fit the player's base pack must not stop the game from starting.
                // It is not marked as handled, so the next start tries again.
                failures.Add($"{Path.GetFileName(archivePath)}: {exception.Message}");
            }
        }

        return new BundledExpansionSync(handled, enabled, failures);
    }

    private static bool IsSameId(string left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}

public sealed record BundledExpansionSync(
    IReadOnlyDictionary<string, string> HandledArchives,
    IReadOnlyList<string> EnabledOverlayIds,
    IReadOnlyList<string> Failures);
