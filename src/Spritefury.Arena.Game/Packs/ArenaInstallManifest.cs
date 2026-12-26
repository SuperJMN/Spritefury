using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Spritefury.Arena.Game.Packs;

public enum InstalledPackKind
{
    Base,
    Overlay,
}

public sealed record ArenaInstallManifest(
    int FormatVersion,
    string InstallationId,
    string DisplayName,
    InstalledPackKind Kind = InstalledPackKind.Base)
{
    public const int CurrentFormatVersion = 1;
    public const string FileName = "arena.install.json";
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    public static ArenaInstallManifest Create(
        string installationId,
        string displayName,
        InstalledPackKind kind = InstalledPackKind.Base)
    {
        return new ArenaInstallManifest(CurrentFormatVersion, installationId, displayName, kind).Normalize();
    }

    public static ArenaInstallManifest Read(string rootDirectory)
    {
        return ReadWithMetadata(rootDirectory, out _);
    }

    internal static ArenaInstallManifest ReadWithMetadata(string rootDirectory, out bool hasExplicitKind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        var path = Path.Combine(rootDirectory, FileName);
        if (!File.Exists(path))
        {
            throw new InvalidDataException($"The pack install manifest '{FileName}' was not found.");
        }

        return ParseJson(File.ReadAllText(path), out hasExplicitKind);
    }

    public static ArenaInstallManifest ReadArchive(string archivePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
        using var archive = ZipFile.OpenRead(archivePath);
        var entry = archive.GetEntry(FileName)
                    ?? throw new InvalidDataException($"The pack install manifest '{FileName}' was not found.");
        using var reader = new StreamReader(entry.Open());
        return ParseJson(reader.ReadToEnd(), out _);
    }

    public static ArenaInstallManifest? TryRead(string rootDirectory)
    {
        return TryReadWithMetadata(rootDirectory, out _);
    }

    internal static ArenaInstallManifest? TryReadWithMetadata(string rootDirectory, out bool hasExplicitKind)
    {
        hasExplicitKind = false;
        try
        {
            return ReadWithMetadata(rootDirectory, out hasExplicitKind);
        }
        catch (Exception exception) when (IsRecoverableManifestException(exception))
        {
            hasExplicitKind = false;
            return null;
        }
    }

    public static void Write(string rootDirectory, ArenaInstallManifest manifest)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        ArgumentNullException.ThrowIfNull(manifest);
        Directory.CreateDirectory(rootDirectory);
        File.WriteAllText(
            Path.Combine(rootDirectory, FileName),
            JsonSerializer.Serialize(manifest.Normalize(), JsonOptions));
    }

    public ArenaInstallManifest Normalize()
    {
        if (FormatVersion != CurrentFormatVersion)
        {
            throw new InvalidDataException($"Unsupported Arena install manifest format version '{FormatVersion}'.");
        }

        if (!Enum.IsDefined(Kind))
        {
            throw new InvalidDataException($"Unsupported Arena install manifest kind '{Kind}'.");
        }

        var installationId = NormalizeInstallationId(InstallationId);
        var displayName = string.IsNullOrWhiteSpace(DisplayName)
            ? installationId
            : DisplayName.Trim();
        return new ArenaInstallManifest(CurrentFormatVersion, installationId, displayName, Kind);
    }

    public static string NormalizeInstallationId(string installationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(installationId);
        var normalized = installationId.Trim().ToLowerInvariant();
        if (normalized.Length == 0
            || normalized is "." or ".."
            || normalized.Any(character => !char.IsLetterOrDigit(character) && character is not '-' and not '_'))
        {
            throw new InvalidDataException($"Arena installation id '{installationId}' is not a valid install directory name.");
        }

        return normalized;
    }

    private static ArenaInstallManifest ParseJson(string json, out bool hasExplicitKind)
    {
        hasExplicitKind = false;
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true });
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"The pack install manifest '{FileName}' is not valid JSON.", exception);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException($"The pack install manifest '{FileName}' must be a JSON object.");
            }

            if (!TryGetPropertyIgnoreCase(root, "formatVersion", out var formatVersionElement)
                || formatVersionElement.ValueKind != JsonValueKind.Number
                || !formatVersionElement.TryGetInt32(out var formatVersion))
            {
                throw new InvalidDataException($"The pack install manifest '{FileName}' requires an integer 'formatVersion'.");
            }

            if (!TryGetPropertyIgnoreCase(root, "installationId", out var installationIdElement)
                || installationIdElement.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(installationIdElement.GetString()))
            {
                throw new InvalidDataException($"The pack install manifest '{FileName}' requires a non-empty 'installationId'.");
            }

            var installationId = installationIdElement.GetString()!;
            var displayName = installationId;
            if (TryGetPropertyIgnoreCase(root, "displayName", out var displayNameElement))
            {
                if (displayNameElement.ValueKind == JsonValueKind.String)
                {
                    displayName = displayNameElement.GetString() ?? installationId;
                }
                else if (displayNameElement.ValueKind != JsonValueKind.Null)
                {
                    throw new InvalidDataException($"The pack install manifest '{FileName}' field 'displayName' must be a string.");
                }
            }

            var kind = InstalledPackKind.Base;
            if (TryGetPropertyIgnoreCase(root, "kind", out var kindElement))
            {
                hasExplicitKind = true;
                kind = ParseKind(kindElement);
            }

            return new ArenaInstallManifest(formatVersion, installationId, displayName, kind).Normalize();
        }
    }

    private static InstalledPackKind ParseKind(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.String)
        {
            throw new InvalidDataException($"The pack install manifest '{FileName}' field 'kind' must be 'base' or 'overlay'.");
        }

        var raw = element.GetString()?.Trim();
        if (string.Equals(raw, "base", StringComparison.OrdinalIgnoreCase))
        {
            return InstalledPackKind.Base;
        }

        if (string.Equals(raw, "overlay", StringComparison.OrdinalIgnoreCase))
        {
            return InstalledPackKind.Overlay;
        }

        throw new InvalidDataException($"Unsupported Arena install manifest kind '{raw}'. Expected 'base' or 'overlay'.");
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        foreach (var property in obj.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = true,
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        return options;
    }

    private static bool IsRecoverableManifestException(Exception exception)
    {
        return exception is IOException
               or UnauthorizedAccessException
               or InvalidDataException
               or JsonException
               or NotSupportedException
               or ArgumentException;
    }
}
