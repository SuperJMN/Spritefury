using System.Text;
using System.Text.Json;
using SuppaBattle.Core;

namespace Spritefury.Arena.Game.Battle;

/// <summary>
/// Persists a <see cref="NormalBattleMatchReplay"/> as a versioned JSON document (<see cref="CurrentFormatVersion"/>).
/// </summary>
/// <remarks>
/// The document holds <c>formatVersion</c>, the match <c>configuration</c> (teams, seed and player carryover) and the
/// <c>steps</c> (each replay manifest and the identities of the post-turn effects that ran after it). Each manifest is
/// embedded in the engine's canonical shape (<see cref="BattleReplayManifestJson"/>), never copied here, so a manifest
/// change in the engine reaches saved replays. Enumerations are written by name, never by ordinal, and maps in ordinal
/// key order, so the same replay always produces the same text.
/// Reading is strict: an unsupported or missing <c>formatVersion</c>, unknown or missing properties, wrong value types,
/// unknown enumeration names, blank identities, invalid team setups (including player and rival sharing a side id) and
/// repeated map keys throw <see cref="InvalidDataException"/>. Map keys (technique resources, stat stages) are
/// case-insensitive, like the carryover they come from, so keys differing only in case count as repeated.
/// <c>formatVersion</c> identifies this document format only; it is unrelated to pack <c>schemaVersion</c>,
/// <c>ContentHash</c>, <c>RulesetVersion</c> and <c>EngineVersion</c>, which the manifests record on their own.
/// </remarks>
public static class NormalBattleMatchReplayJson
{
    public const int CurrentFormatVersion = 1;

    /// <exception cref="ArgumentException">
    /// The replay has null parts, a blank post-turn effect identity or a manifest that
    /// <see cref="BattleReplayManifestJson.Write"/> rejects (null parts, ill-formed UTF-16 strings, an undefined step or
    /// choice kind).
    /// </exception>
    public static string Serialize(NormalBattleMatchReplay replay)
    {
        ArgumentNullException.ThrowIfNull(replay);
        ArgumentNullException.ThrowIfNull(replay.Configuration);
        ArgumentNullException.ThrowIfNull(replay.Steps);

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteNumber("formatVersion", CurrentFormatVersion);
            writer.WritePropertyName("configuration");
            WriteConfiguration(writer, replay.Configuration);
            writer.WriteStartArray("steps");
            foreach (var step in replay.Steps)
            {
                ArgumentNullException.ThrowIfNull(step, nameof(replay));
                WriteStep(writer, step);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <exception cref="InvalidDataException">The document is not a valid match replay of a supported format version.</exception>
    public static NormalBattleMatchReplay Deserialize(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The match replay is not valid JSON.", exception);
        }

        using (document)
        {
            var root = document.RootElement;
            RequireKind(root, JsonValueKind.Object, "$");
            var formatVersion = ReadInt(root, "formatVersion", "$");
            if (formatVersion != CurrentFormatVersion)
            {
                throw new InvalidDataException(
                    $"Unsupported match replay format version {formatVersion}; supported version is {CurrentFormatVersion}.");
            }

            RequireOnly(root, "$", "formatVersion", "configuration", "steps");
            try
            {
                var configuration = ReadConfiguration(Require(root, "configuration", "$"), "$.configuration");
                var steps = ReadArray(root, "steps", "$", ReadStep);
                return new NormalBattleMatchReplay(configuration, steps);
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
            {
                throw new InvalidDataException($"The match replay is invalid: {exception.Message}", exception);
            }
        }
    }

    private static void WriteConfiguration(Utf8JsonWriter writer, NormalBattleMatchConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration.Player);
        ArgumentNullException.ThrowIfNull(configuration.Rival);

        writer.WriteStartObject();
        writer.WriteNumber("seed", configuration.Seed);
        writer.WritePropertyName("player");
        WriteTeam(writer, configuration.Player);
        writer.WritePropertyName("rival");
        WriteTeam(writer, configuration.Rival);
        writer.WritePropertyName("playerCarryover");
        if (configuration.PlayerCarryover is { } carryover)
        {
            WriteCarryover(writer, carryover);
        }
        else
        {
            writer.WriteNullValue();
        }

        writer.WriteEndObject();
    }

    private static void WriteTeam(Utf8JsonWriter writer, BattleTeamSetup team)
    {
        writer.WriteStartObject();
        writer.WriteString("sideId", team.SideId);
        writer.WriteString("initialArchetypeId", team.InitialArchetypeId);
        writer.WriteStartArray("members");
        foreach (var member in team.Members)
        {
            writer.WriteStartObject();
            writer.WriteString("archetypeId", member.ArchetypeId);
            WriteNullableString(writer, "presetId", member.PresetId);
            if (member.LevelOverride is { } level)
            {
                writer.WriteNumber("levelOverride", level);
            }
            else
            {
                writer.WriteNull("levelOverride");
            }

            WriteStrings(writer, "selectedTechniqueIds", member.SelectedTechniqueIds);
            writer.WriteNumber("masteryPoints", member.MasteryPoints);
            WriteStrings(writer, "unlockedTechniqueIds", member.UnlockedTechniqueIds);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WriteCarryover(Utf8JsonWriter writer, BattleTeamCarryover carryover)
    {
        writer.WriteStartObject();
        WriteNullableString(writer, "activeArchetypeId", carryover.ActiveArchetypeId);
        writer.WriteStartArray("members");
        foreach (var member in carryover.Members)
        {
            writer.WriteStartObject();
            writer.WriteString("archetypeId", member.ArchetypeId);
            writer.WriteNumber("currentHealth", member.CurrentHealth);
            writer.WriteNumber("maximumHealth", member.MaximumHealth);
            WriteMap(writer, "techniqueResources", member.TechniqueResources);
            writer.WriteStartArray("tokens");
            foreach (var token in member.Tokens)
            {
                writer.WriteStartObject();
                writer.WriteString("id", token.Id);
                writer.WriteNumber("stacks", token.Stacks);
                if (token.Duration is { } duration)
                {
                    writer.WriteNumber("duration", duration);
                }
                else
                {
                    writer.WriteNull("duration");
                }

                WriteNullableString(writer, "sourceOwnerId", token.SourceOwnerId);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            WriteMap(writer, "statStages", member.StatStages);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WriteStep(Utf8JsonWriter writer, NormalBattleMatchReplayStep step)
    {
        ArgumentNullException.ThrowIfNull(step.Manifest);
        ArgumentNullException.ThrowIfNull(step.PostTurnEffectIdentities);

        writer.WriteStartObject();
        writer.WritePropertyName("manifest");
        BattleReplayManifestJson.Write(writer, step.Manifest);
        writer.WriteStartArray("postTurnEffects");
        foreach (var identity in step.PostTurnEffectIdentities)
        {
            if (string.IsNullOrWhiteSpace(identity))
            {
                throw new ArgumentException("Post-turn effect identities cannot be blank.", nameof(step));
            }

            writer.WriteStringValue(identity);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WriteStrings(Utf8JsonWriter writer, string propertyName, IReadOnlyList<string> values)
    {
        writer.WriteStartArray(propertyName);
        foreach (var value in values)
        {
            writer.WriteStringValue(value);
        }

        writer.WriteEndArray();
    }

    private static void WriteMap(Utf8JsonWriter writer, string propertyName, IReadOnlyDictionary<string, int> map)
    {
        writer.WriteStartObject(propertyName);
        foreach (var (key, value) in map.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            writer.WriteNumber(key, value);
        }

        writer.WriteEndObject();
    }

    private static void WriteNullableString(Utf8JsonWriter writer, string propertyName, string? value)
    {
        if (value is null)
        {
            writer.WriteNull(propertyName);
        }
        else
        {
            writer.WriteString(propertyName, value);
        }
    }

    private static NormalBattleMatchConfiguration ReadConfiguration(JsonElement element, string path)
    {
        RequireKind(element, JsonValueKind.Object, path);
        RequireOnly(element, path, "seed", "player", "rival", "playerCarryover");
        var carryover = Require(element, "playerCarryover", path);
        var player = ReadTeam(Require(element, "player", path), $"{path}.player");
        var rival = ReadTeam(Require(element, "rival", path), $"{path}.rival");
        if (string.Equals(player.SideId, rival.SideId, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"'{path}' uses side id '{player.SideId}' for both player and rival.");
        }

        return new NormalBattleMatchConfiguration(
            player,
            rival,
            ReadInt(element, "seed", path),
            carryover.ValueKind == JsonValueKind.Null ? null : ReadCarryover(carryover, $"{path}.playerCarryover"));
    }

    private static BattleTeamSetup ReadTeam(JsonElement element, string path)
    {
        RequireKind(element, JsonValueKind.Object, path);
        RequireOnly(element, path, "sideId", "initialArchetypeId", "members");
        return new BattleTeamSetup(
            ReadString(element, "sideId", path),
            ReadArray(element, "members", path, ReadMember),
            ReadString(element, "initialArchetypeId", path));
    }

    private static BattleTeamMemberSetup ReadMember(JsonElement element, string path)
    {
        RequireKind(element, JsonValueKind.Object, path);
        RequireOnly(element, path, "archetypeId", "presetId", "levelOverride", "selectedTechniqueIds", "masteryPoints", "unlockedTechniqueIds");
        return new BattleTeamMemberSetup(
            ReadString(element, "archetypeId", path),
            ReadNullableString(element, "presetId", path),
            ReadNullableInt(element, "levelOverride", path),
            ReadArray(element, "selectedTechniqueIds", path, ReadStringValue),
            ReadInt(element, "masteryPoints", path),
            ReadArray(element, "unlockedTechniqueIds", path, ReadStringValue));
    }

    private static BattleTeamCarryover ReadCarryover(JsonElement element, string path)
    {
        RequireKind(element, JsonValueKind.Object, path);
        RequireOnly(element, path, "activeArchetypeId", "members");
        return new BattleTeamCarryover(
            ReadArray(element, "members", path, ReadCarryoverMember),
            ReadNullableString(element, "activeArchetypeId", path));
    }

    private static BattleCombatantCarryover ReadCarryoverMember(JsonElement element, string path)
    {
        RequireKind(element, JsonValueKind.Object, path);
        RequireOnly(element, path, "archetypeId", "currentHealth", "maximumHealth", "techniqueResources", "tokens", "statStages");
        return new BattleCombatantCarryover(
            ReadString(element, "archetypeId", path),
            ReadInt(element, "currentHealth", path),
            ReadInt(element, "maximumHealth", path),
            ReadMap(element, "techniqueResources", path),
            ReadArray(element, "tokens", path, ReadToken),
            ReadMap(element, "statStages", path));
    }

    private static BattleCarryoverToken ReadToken(JsonElement element, string path)
    {
        RequireKind(element, JsonValueKind.Object, path);
        RequireOnly(element, path, "id", "stacks", "duration", "sourceOwnerId");
        return new BattleCarryoverToken(
            ReadString(element, "id", path),
            ReadInt(element, "stacks", path),
            ReadNullableInt(element, "duration", path),
            ReadNullableString(element, "sourceOwnerId", path));
    }

    private static NormalBattleMatchReplayStep ReadStep(JsonElement element, string path)
    {
        RequireKind(element, JsonValueKind.Object, path);
        RequireOnly(element, path, "manifest", "postTurnEffects");
        var manifest = BattleReplayManifestJson.Read(Require(element, "manifest", path), $"{path}.manifest");
        var identities = ReadArray(element, "postTurnEffects", path, (value, itemPath) =>
        {
            var identity = ReadStringValue(value, itemPath);
            if (string.IsNullOrWhiteSpace(identity))
            {
                throw new InvalidDataException($"'{itemPath}' must be a non-blank post-turn effect identity.");
            }

            return identity;
        });
        return new NormalBattleMatchReplayStep(manifest, identities);
    }

    private static JsonElement Require(JsonElement element, string propertyName, string path)
    {
        if (!element.TryGetProperty(propertyName, out var value))
        {
            throw new InvalidDataException($"'{path}' is missing required property '{propertyName}'.");
        }

        return value;
    }

    private static void RequireOnly(JsonElement element, string path, params string[] propertyNames)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!propertyNames.Contains(property.Name, StringComparer.Ordinal))
            {
                throw new InvalidDataException($"'{path}' has unknown property '{property.Name}'.");
            }

            if (!seen.Add(property.Name))
            {
                throw new InvalidDataException($"'{path}' repeats property '{property.Name}'.");
            }
        }

        foreach (var propertyName in propertyNames)
        {
            Require(element, propertyName, path);
        }
    }

    private static void RequireKind(JsonElement element, JsonValueKind kind, string path)
    {
        if (element.ValueKind != kind)
        {
            throw new InvalidDataException($"'{path}' must be {kind}, not {element.ValueKind}.");
        }
    }

    private static string ReadString(JsonElement element, string propertyName, string path)
    {
        return ReadStringValue(Require(element, propertyName, path), $"{path}.{propertyName}");
    }

    private static string ReadStringValue(JsonElement element, string path)
    {
        RequireKind(element, JsonValueKind.String, path);
        return element.GetString()!;
    }

    private static string? ReadNullableString(JsonElement element, string propertyName, string path)
    {
        var value = Require(element, propertyName, path);
        return value.ValueKind == JsonValueKind.Null ? null : ReadStringValue(value, $"{path}.{propertyName}");
    }

    private static int ReadInt(JsonElement element, string propertyName, string path)
    {
        return ReadIntValue(Require(element, propertyName, path), $"{path}.{propertyName}");
    }

    private static int? ReadNullableInt(JsonElement element, string propertyName, string path)
    {
        var value = Require(element, propertyName, path);
        return value.ValueKind == JsonValueKind.Null ? null : ReadIntValue(value, $"{path}.{propertyName}");
    }

    private static int ReadIntValue(JsonElement element, string path)
    {
        RequireKind(element, JsonValueKind.Number, path);
        if (!element.TryGetInt32(out var value))
        {
            throw new InvalidDataException($"'{path}' must be a 32-bit integer.");
        }

        return value;
    }

    private static IReadOnlyDictionary<string, int> ReadMap(JsonElement element, string propertyName, string path)
    {
        var map = Require(element, propertyName, path);
        var mapPath = $"{path}.{propertyName}";
        RequireKind(map, JsonValueKind.Object, mapPath);
        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in map.EnumerateObject())
        {
            if (string.IsNullOrWhiteSpace(property.Name) || !result.TryAdd(property.Name, ReadIntValue(property.Value, $"{mapPath}.{property.Name}")))
            {
                throw new InvalidDataException($"'{mapPath}' has a blank or repeated key '{property.Name}'.");
            }
        }

        return result;
    }

    private static IReadOnlyList<T> ReadArray<T>(JsonElement element, string propertyName, string path, Func<JsonElement, string, T> read)
    {
        var array = Require(element, propertyName, path);
        var arrayPath = $"{path}.{propertyName}";
        RequireKind(array, JsonValueKind.Array, arrayPath);
        return array.EnumerateArray().Select((item, index) => read(item, $"{arrayPath}[{index}]")).ToArray();
    }
}
