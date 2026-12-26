using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;
using Spritefury.Arena.Game.Packs;
using Spritefury.Arena.Game.Tower;

namespace Spritefury.Arena.Godot.Settings;

public sealed record ArenaSettings(
    float MusicVolume,
    float SoundVolume,
    bool Muted,
    float ShaderScale,
    bool UseViewportStretch,
    string? SelectedInstalledPackId,
    float BattleSpeedMultiplier = 1f,
    MasteryFeedbackLevel MasteryFeedback = MasteryFeedbackLevel.Standard,
    IReadOnlyList<string>? EnabledOverlayPackIds = null,
    IReadOnlyDictionary<string, string>? HandledBundledExpansions = null,
    string? LastMainMenuThemePath = null)
{
    private readonly IReadOnlyList<string> enabledOverlayPackIds = NormalizeEnabledOverlayPackIds(EnabledOverlayPackIds);

    public IReadOnlyList<string> EnabledOverlayPackIds
    {
        get => enabledOverlayPackIds;
        init => enabledOverlayPackIds = NormalizeEnabledOverlayPackIds(value);
    }

    public static ArenaSettings CreateDefault() => new(
        MusicVolume: 0.45f,
        SoundVolume: 0.85f,
        Muted: false,
        ShaderScale: OS.HasFeature("mobile") ? 0.5f : 1.0f,
        UseViewportStretch: OS.HasFeature("mobile"),
        SelectedInstalledPackId: null,
        BattleSpeedMultiplier: 1f,
        MasteryFeedback: MasteryFeedbackLevel.Standard,
        EnabledOverlayPackIds: []);

    public static float NormalizeBattleSpeed(float value) => value >= 1.5f ? 2f : 1f;

    public static MasteryFeedbackLevel NormalizeMasteryFeedback(MasteryFeedbackLevel value) =>
        Enum.IsDefined(value) ? value : MasteryFeedbackLevel.Standard;

    public static string[] NormalizeEnabledOverlayPackIds(IEnumerable<string>? ids)
    {
        if (ids is null)
        {
            return [];
        }

        var normalized = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawId in ids)
        {
            if (string.IsNullOrWhiteSpace(rawId))
            {
                continue;
            }

            try
            {
                var id = ArenaInstallManifest.NormalizeInstallationId(rawId);
                if (seen.Add(id))
                {
                    normalized.Add(id);
                }
            }
            catch (InvalidDataException)
            {
                // Ignore invalid persisted overlay IDs cleanly.
            }
        }

        return normalized.ToArray();
    }
}

public static class ArenaSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private static string SettingsPath => Path.Combine(OS.GetUserDataDir(), "arena-settings.json");

    public static ArenaSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var loaded = JsonSerializer.Deserialize<ArenaSettings>(File.ReadAllText(SettingsPath), JsonOptions);
                if (loaded is not null)
                {
                    return loaded with
                    {
                        MusicVolume = Math.Clamp(loaded.MusicVolume, 0f, 1f),
                        SoundVolume = Math.Clamp(loaded.SoundVolume, 0f, 1f),
                        ShaderScale = Math.Clamp(loaded.ShaderScale, 0.25f, 1f),
                        BattleSpeedMultiplier = ArenaSettings.NormalizeBattleSpeed(loaded.BattleSpeedMultiplier),
                        MasteryFeedback = ArenaSettings.NormalizeMasteryFeedback(loaded.MasteryFeedback),
                        EnabledOverlayPackIds = ArenaSettings.NormalizeEnabledOverlayPackIds(loaded.EnabledOverlayPackIds),
                    };
                }
            }
        }
        catch (Exception exception)
        {
            GD.PushWarning($"Could not load Arena settings: {exception.Message}");
        }

        return ArenaSettings.CreateDefault();
    }

    public static void Save(ArenaSettings settings)
    {
        try
        {
            var dir = Path.GetDirectoryName(SettingsPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings, JsonOptions));
        }
        catch (Exception exception)
        {
            GD.PushWarning($"Could not save Arena settings: {exception.Message}");
        }
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
