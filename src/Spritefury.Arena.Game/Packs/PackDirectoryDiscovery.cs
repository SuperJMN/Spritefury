using SuppaBattle.Content;

namespace Spritefury.Arena.Game.Packs;

public sealed record DiscoveredPack(string Id, string Directory);

internal sealed record DiscoveredLoadedPack(ContentPackDefinition Pack, string Directory);

public static class PackDirectoryDiscovery
{
    private const string PackFileName = "pack.json";

    public static IReadOnlyList<DiscoveredPack> Discover(string rootDirectory)
    {
        return DiscoverLoaded(rootDirectory)
            .Select(x => new DiscoveredPack(x.Pack.Id, x.Directory))
            .ToArray();
    }

    internal static IReadOnlyList<string> DiscoverPackDirectories(string rootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);

        var root = Path.GetFullPath(rootDirectory);
        if (!Directory.Exists(root))
        {
            return [];
        }

        return Explore(root).PackDirectories;
    }

    /// <summary>
    /// Folders below <paramref name="rootDirectory"/> that carry their own install manifest. Each one is a separate
    /// product, so its packs do not belong to the collection at the root. A root whose only content is one product
    /// is a wrapper around it: its packs are the root's packs, and there is no nested product.
    /// </summary>
    public static IReadOnlyList<string> DiscoverNestedProducts(string rootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);

        var root = Path.GetFullPath(rootDirectory);
        if (!Directory.Exists(root))
        {
            return [];
        }

        return Explore(root).NestedProducts;
    }

    internal static IReadOnlyList<DiscoveredLoadedPack> DiscoverLoaded(string rootDirectory)
    {
        var packs = new List<DiscoveredLoadedPack>();
        foreach (var directory in DiscoverPackDirectories(rootDirectory))
        {
            var pack = ContentPackLoader.LoadDirectory(directory);
            packs.Add(new DiscoveredLoadedPack(pack, directory));
        }

        return packs;
    }

    internal static bool HasSchemaIssues(string rootDirectory)
    {
        return DiscoverPackDirectories(rootDirectory)
            .Any(dir => InspectSchemaIssue(dir, locale: null) is not null);
    }

    /// <summary>
    /// Reports an unsupported manifest <c>schemaVersion</c> as a localized <c>unsupported-schema-version</c> issue.
    /// The supported range is decided by <see cref="ContentPackLoader.CheckSchemaVersion"/>; unreadable manifests are
    /// left to <see cref="ContentPackLoader"/> so parse errors are not misreported as schema errors.
    /// </summary>
    internal static ContentPackValidationIssue? InspectSchemaIssue(string directory, string? locale)
    {
        var manifestPath = Path.Combine(directory, PackFileName);
        if (!File.Exists(manifestPath))
        {
            return null;
        }

        var check = ContentPackLoader.CheckSchemaVersion(File.ReadAllText(manifestPath));
        if (check.ToValidationIssue() is not { } engineIssue)
        {
            return null;
        }

        var packLabel = !string.IsNullOrWhiteSpace(check.PackId)
            ? check.PackId.Trim()
            : Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)));
        return engineIssue with
        {
            Path = $"packs.{packLabel}.schemaVersion",
            Message = LocalizeSchemaIssue(check, packLabel, PackLoadService.IsSpanishLocale(locale)) ?? engineIssue.Message,
        };
    }

    private static string? LocalizeSchemaIssue(PackSchemaVersionCheck check, string packLabel, bool isSpanish)
    {
        var minVersion = ContentPackDefinition.MinimumSupportedSchemaVersion;
        var currentVersion = ContentPackDefinition.CurrentSchemaVersion;
        var declared = check.DeclaredSchemaVersion;
        return (check.Status, isSpanish) switch
        {
            (PackSchemaVersionStatus.BelowMinimum, true) =>
                $"El pack '{packLabel}' usa una versión de esquema incompatible (schemaVersion {declared}); el mínimo admitido es schemaVersion {minVersion} (actual: {currentVersion}).",
            (PackSchemaVersionStatus.BelowMinimum, false) =>
                $"Pack '{packLabel}' uses an incompatible schema version (schemaVersion {declared}); minimum supported is schemaVersion {minVersion} (current: {currentVersion}).",
            (PackSchemaVersionStatus.AboveMaximum, true) =>
                $"El pack '{packLabel}' usa una versión de esquema incompatible (schemaVersion {declared}); esta versión de Arena admite hasta schemaVersion {currentVersion}. Actualiza Arena para cargarlo.",
            (PackSchemaVersionStatus.AboveMaximum, false) =>
                $"Pack '{packLabel}' uses an incompatible schema version (schemaVersion {declared}); this version of Arena supports up to schemaVersion {currentVersion}. Update Arena to load it.",
            (PackSchemaVersionStatus.NotAnInteger, true) =>
                $"El pack '{packLabel}' declara un 'schemaVersion' no válido; debe ser un número entero compatible ({minVersion}..{currentVersion}).",
            (PackSchemaVersionStatus.NotAnInteger, false) =>
                $"Pack '{packLabel}' declares an invalid 'schemaVersion'; expected a supported integer ({minVersion}..{currentVersion}).",
            // A status added by a newer engine keeps the engine's own wording instead of a misleading localized one.
            _ => null,
        };
    }

    private static (IReadOnlyList<string> PackDirectories, IReadOnlyList<string> NestedProducts) Explore(string root)
    {
        var directories = new List<string>();
        AddDiscoveredPackDirectories(directories, root);
        var products = new List<string>();
        AddNestedProducts(products, root);
        return directories.Count == 0 && products.Count == 1
            ? (Explore(products[0]).PackDirectories, [])
            : (directories, products);
    }

    private static void AddDiscoveredPackDirectories(List<string> directories, string directory)
    {
        if (File.Exists(Path.Combine(directory, PackFileName)))
        {
            directories.Add(directory);
        }

        foreach (var child in EnumerateChildren(directory).Where(child => !IsProduct(child)))
        {
            AddDiscoveredPackDirectories(directories, child);
        }
    }

    private static void AddNestedProducts(List<string> products, string directory)
    {
        foreach (var child in EnumerateChildren(directory))
        {
            if (IsProduct(child))
            {
                products.Add(child);
            }
            else
            {
                AddNestedProducts(products, child);
            }
        }
    }

    private static IEnumerable<string> EnumerateChildren(string directory) =>
        Directory.EnumerateDirectories(directory).Order(StringComparer.Ordinal);

    private static bool IsProduct(string directory) =>
        File.Exists(Path.Combine(directory, ArenaInstallManifest.FileName));
}
