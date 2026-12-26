using System.Text.Json;

namespace Spritefury.Arena.Game.Tower;

public sealed record TowerCatalogDefinition(
    string Id,
    IReadOnlyList<TowerFloorDefinition> Floors,
    TowerTrainingCatalogDefinition? Training = null)
{
    public TowerTrainingCatalogDefinition Training { get; init; } = Training ?? TowerTrainingCatalogDefinition.Empty;

    public TowerFloorDefinition? FindFloor(int floor)
    {
        return Floors.FirstOrDefault(x => x.Floor == floor);
    }
}

public sealed record TowerTrainingCatalogDefinition(IReadOnlyList<string>? SafePool = null)
{
    public static TowerTrainingCatalogDefinition Empty { get; } = new();

    public IReadOnlyList<string> SafePool { get; init; } = SafePool?.ToArray() ?? [];
}

public sealed record TowerFloorDefinition(
    int Floor,
    string? Name = null,
    string? BackgroundAssetId = null,
    IReadOnlyList<TowerStepDefinition>? Steps = null)
{
    public IReadOnlyList<TowerStepDefinition> Steps { get; init; } = Steps?.ToArray() ?? [];

    public TowerStepDefinition? GetStep(int stepIndex)
    {
        return Steps.FirstOrDefault(x => x.StepIndex == stepIndex);
    }
}

public sealed record TowerStepDefinition(
    int StepIndex,
    TowerStepKind? Kind = null,
    IReadOnlyList<string>? Pool = null,
    string? Name = null)
{
    public IReadOnlyList<string> Pool { get; init; } = Pool?.ToArray() ?? [];
}

public static class TowerCatalogLoader
{
    public const string FileName = "arena.tower.json";

    public static TowerCatalogDefinition? LoadOptional(
        string rootDirectory,
        IEnumerable<string> packDirectories)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        ArgumentNullException.ThrowIfNull(packDirectories);

        var rootPath = Path.GetFullPath(rootDirectory);
        return LoadOptional(
            packDirectories.Select(directory => (rootPath, directory)),
            [rootPath]);
    }

    public static TowerCatalogDefinition? LoadOptional(
        IEnumerable<(string RootDirectory, string PackDirectory)> packEntries,
        IEnumerable<string>? rootDirectories = null)
    {
        ArgumentNullException.ThrowIfNull(packEntries);

        var candidateDirs = new List<string>();
        var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddCandidate(string directory)
        {
            var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
            if (seenDirs.Add(normalized))
            {
                candidateDirs.Add(normalized);
            }
        }

        var entries = packEntries.ToArray();
        if (entries.Length == 0 && rootDirectories is not null)
        {
            foreach (var rootDirectory in rootDirectories)
            {
                if (!string.IsNullOrWhiteSpace(rootDirectory))
                {
                    AddCandidate(rootDirectory);
                }
            }
        }
        else
        {
            foreach (var (rootDirectory, packDirectory) in entries)
            {
                if (string.IsNullOrWhiteSpace(rootDirectory) || string.IsNullOrWhiteSpace(packDirectory))
                {
                    continue;
                }

                foreach (var candidate in CandidateDirectories(Path.GetFullPath(rootDirectory), packDirectory))
                {
                    AddCandidate(candidate);
                }
            }

            if (rootDirectories is not null)
            {
                foreach (var rootDirectory in rootDirectories)
                {
                    if (!string.IsNullOrWhiteSpace(rootDirectory))
                    {
                        AddCandidate(rootDirectory);
                    }
                }
            }
        }

        var paths = candidateDirs
            .Select(directory => Path.Combine(directory, FileName))
            .Where(File.Exists)
            .ToArray();

        if (paths.Length == 0)
        {
            return null;
        }

        return Compose(paths.Select(LoadFile).ToArray());
    }

    public static TowerCatalogDefinition LoadFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return LoadJson(File.ReadAllText(path));
    }

    public static TowerCatalogDefinition LoadJson(string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true });
        var root = document.RootElement;
        var id = OptionalString(root, "id") ?? "arena-tower";
        var floors = OptionalArray(root, "floors")
            .Select(LoadFloor)
            .ToArray();

        var training = root.TryGetProperty("training", out var trainingElement) && trainingElement.ValueKind == JsonValueKind.Object
            ? LoadTraining(trainingElement)
            : TowerTrainingCatalogDefinition.Empty;

        return new TowerCatalogDefinition(id, floors, training);
    }

    private static TowerCatalogDefinition Compose(IReadOnlyList<TowerCatalogDefinition> catalogs)
    {
        var floors = new Dictionary<int, TowerFloorDefinition>();
        foreach (var catalog in catalogs)
        {
            foreach (var floor in catalog.Floors)
            {
                floors[floor.Floor] = floor;
            }
        }

        return new TowerCatalogDefinition(
            catalogs.LastOrDefault()?.Id ?? "arena-tower",
            floors.Values.OrderBy(x => x.Floor).ToArray(),
            catalogs.LastOrDefault(x => x.Training.SafePool.Count > 0)?.Training ?? TowerTrainingCatalogDefinition.Empty);
    }

    private static IEnumerable<string> CandidateDirectories(string rootPath, string packDirectory)
    {
        var current = Path.GetFullPath(packDirectory);
        var stack = new Stack<string>();
        while (IsSameOrDescendant(rootPath, current))
        {
            stack.Push(current);
            if (string.Equals(
                    Path.TrimEndingDirectorySeparator(rootPath),
                    Path.TrimEndingDirectorySeparator(current),
                    StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            var parent = Directory.GetParent(current);
            if (parent is null)
            {
                break;
            }

            current = parent.FullName;
        }

        return stack;
    }

    private static bool IsSameOrDescendant(string rootPath, string candidatePath)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath));
        var candidate = Path.GetFullPath(candidatePath);
        var relative = Path.GetRelativePath(root, candidate);
        return relative == "."
               || (!relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                   && !relative.StartsWith($"..{Path.AltDirectorySeparatorChar}", StringComparison.Ordinal)
                   && !Path.IsPathRooted(relative));
    }

    private static TowerFloorDefinition LoadFloor(JsonElement element)
    {
        var floor = OptionalInt(element, "floor", 0);
        if (floor < 1)
        {
            throw new InvalidDataException("Tower catalog floor entries require a 1-based 'floor' value.");
        }

        return new TowerFloorDefinition(
            floor,
            OptionalString(element, "name"),
            OptionalString(element, "backgroundAssetId"),
            OptionalArray(element, "steps")
                .Select((step, index) => LoadStep(step, index))
                .ToArray());
    }

    private static TowerTrainingCatalogDefinition LoadTraining(JsonElement element)
    {
        return new TowerTrainingCatalogDefinition(OptionalStringArray(element, "safePool"));
    }

    private static TowerStepDefinition LoadStep(JsonElement element, int arrayIndex)
    {
        var stepNumber = OptionalInt(element, "step", arrayIndex + 1);
        if (stepNumber < 1)
        {
            throw new InvalidDataException("Tower catalog step entries require a 1-based 'step' value.");
        }

        return new TowerStepDefinition(
            stepNumber - 1,
            OptionalString(element, "kind") is { } kind ? ParseStepKind(kind) : null,
            OptionalStringArray(element, "pool"),
            OptionalString(element, "name"));
    }

    private static TowerStepKind ParseStepKind(string value)
    {
        return Normalize(value) switch
        {
            "normal" => TowerStepKind.Normal,
            "elite" => TowerStepKind.Elite,
            "boss" => TowerStepKind.Boss,
            _ => throw new InvalidDataException($"Tower step kind '{value}' is not supported."),
        };
    }

    private static JsonElement[] OptionalArray(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().ToArray()
            : [];
    }

    private static string[] OptionalStringArray(JsonElement element, string property)
    {
        return OptionalArray(element, property)
            .Where(x => x.ValueKind == JsonValueKind.String)
            .Select(x => x.GetString())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Cast<string>()
            .ToArray();
    }

    private static string? OptionalString(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static int OptionalInt(JsonElement element, string property, int fallback)
    {
        return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32()
            : fallback;
    }

    private static string Normalize(string value)
    {
        return value.Replace("_", "", StringComparison.Ordinal)
            .Replace("-", "", StringComparison.Ordinal)
            .ToLowerInvariant();
    }
}
