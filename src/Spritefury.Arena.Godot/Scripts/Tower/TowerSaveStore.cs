using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;
using Spritefury.Arena.Game.Battle;
using Spritefury.Arena.Game.Packs;
using Spritefury.Arena.Game.Tower;

namespace Spritefury.Arena.Godot.Tower;

public enum TowerBattleDifficulty
{
    Easy,
    Normal,
    Hard,
    Expert,
}

public sealed record TowerDifficultyOption(string Id, string Label, TowerBattleDifficulty Difficulty)
{
    public static TowerDifficultyOption Easy { get; } = new("easy", "Fácil", TowerBattleDifficulty.Easy);

    public static TowerDifficultyOption Normal { get; } = new("normal", "Normal", TowerBattleDifficulty.Normal);

    public static TowerDifficultyOption Hard { get; } = new("hard", "Difícil", TowerBattleDifficulty.Hard);

    public static TowerDifficultyOption Expert { get; } = new("expert", "Experta", TowerBattleDifficulty.Expert);

    public static TowerDifficultyOption Default => Hard;

    public static IReadOnlyList<TowerDifficultyOption> Presets { get; } =
    [
        Easy,
        Normal,
        Hard,
        Expert,
    ];

    public IBattleOpponentStrategy CreateStrategy() => Difficulty switch
    {
        TowerBattleDifficulty.Easy => new TacticalBattleOpponentStrategy(BattleAiProfile.Casual),
        TowerBattleDifficulty.Normal => new TacticalBattleOpponentStrategy(BattleAiProfile.FairTense),
        TowerBattleDifficulty.Hard => new TacticalBattleOpponentStrategy(BattleAiProfile.Tactical),
        TowerBattleDifficulty.Expert => new TacticalBattleOpponentStrategy(BattleAiProfile.Expert),
        _ => new TacticalBattleOpponentStrategy(BattleAiProfile.FairTense),
    };
}

public sealed class TowerSavedGame
{
    private TowerRunState run;
    private readonly string? unavailableRosterText;

    public TowerSavedGame(
        string id,
        string title,
        TowerDifficultyOption difficulty,
        TowerRunState run,
        DateTimeOffset createdAt,
        DateTimeOffset? lastPlayedAt = null)
    {
        Id = id;
        Title = title;
        Difficulty = difficulty;
        this.run = run;
        CreatedAt = createdAt;
        LastPlayedAt = lastPlayedAt ?? createdAt;
    }

    private TowerSavedGame(
        string id,
        string title,
        TowerDifficultyOption difficulty,
        DateTimeOffset createdAt,
        DateTimeOffset lastPlayedAt,
        string rosterText,
        object persistenceSnapshot)
    {
        Id = id;
        Title = title;
        Difficulty = difficulty;
        run = null!;
        unavailableRosterText = rosterText;
        CreatedAt = createdAt;
        LastPlayedAt = lastPlayedAt;
        PersistenceSnapshot = persistenceSnapshot;
    }

    public string Id { get; }

    public string Title { get; }

    public TowerDifficultyOption Difficulty { get; private set; }

    public DateTimeOffset CreatedAt { get; }

    public DateTimeOffset LastPlayedAt { get; private set; }

    public bool IsAvailable => run is not null;

    public TowerRunState Run => IsAvailable
        ? run
        : throw new InvalidOperationException("Esta partida de Torre no se puede restaurar con el pack activo.");

    public List<string> Log { get; } = [];

    internal object? PersistenceSnapshot { get; }

    public string ProgressText
    {
        get
        {
            if (!IsAvailable)
            {
                return "No disponible con el pack activo";
            }

            if (run.IsCompleted)
            {
                return $"Torre completada · Planta {run.Floor} · {FormatCoins(run.Coins)}";
            }

            var floorName = ResolveFloorName(run, run.Floor);
            var floorPart = string.IsNullOrWhiteSpace(floorName)
                ? $"Planta {run.Floor}/{run.Configuration.FloorCount}"
                : $"Planta {run.Floor}/{run.Configuration.FloorCount} · {floorName}";
            return $"{floorPart} · Combate {run.StepNumber}/{run.Configuration.StepsPerFloor} ({FormatStepKind(run.CurrentStepKind)}) · {FormatCoins(run.Coins)}";
        }
    }

    public string RosterText => IsAvailable
        ? string.Join(", ", run.PlayerTeam.Members.Select(m => ResolveCombatantName(run.Session, m.ArchetypeId)))
        : unavailableRosterText ?? "Equipo no disponible";

    public static TowerSavedGame Unavailable(
        string id,
        string title,
        TowerDifficultyOption difficulty,
        DateTimeOffset createdAt,
        DateTimeOffset lastPlayedAt,
        string rosterText,
        object persistenceSnapshot) =>
        new(id, title, difficulty, createdAt, lastPlayedAt, rosterText, persistenceSnapshot);

    public void Update(TowerRunState updatedRun, TowerDifficultyOption? updatedDifficulty = null)
    {
        run = updatedRun;
        if (updatedDifficulty is not null)
        {
            Difficulty = updatedDifficulty;
        }

        LastPlayedAt = DateTimeOffset.UtcNow;
    }

    public void AddLog(string entry)
    {
        Log.Insert(0, entry);
        if (Log.Count > 60)
        {
            Log.RemoveRange(60, Log.Count - 60);
        }
    }

    public static string FormatStepKind(TowerStepKind kind) => kind switch
    {
        TowerStepKind.Elite => "Élite",
        TowerStepKind.Boss => "Jefe",
        _ => "Normal",
    };

    public static string FormatCoins(int count) => count == 1 ? "1 moneda" : $"{count} monedas";

    public static string FormatTurns(int count) => count == 1 ? "1 turno" : $"{count} turnos";

    public static string FormatRounds(int count) => count == 1 ? "1 ronda" : $"{count} rondas";

    public static string FormatCombats(int count) => count == 1 ? "1 combate" : $"{count} combates";

    public static string? ResolveFloorName(TowerRunState run, int floor)
    {
        var name = run.Session.TowerCatalog?.FindFloor(floor)?.Name;
        return string.IsNullOrWhiteSpace(name) ? null : name.Trim();
    }

    public static string? ResolveStepName(TowerRunState run, int floor, int stepIndex)
    {
        var name = run.Session.TowerCatalog?.FindFloor(floor)?.GetStep(stepIndex)?.Name;
        return string.IsNullOrWhiteSpace(name) ? null : name.Trim();
    }

    public static string ResolveCombatantName(LoadedPackSession session, string archetypeId) =>
        session.Combatants.FirstOrDefault(x => string.Equals(x.Id, archetypeId, StringComparison.OrdinalIgnoreCase))?.DisplayName ?? archetypeId;
}

/// <summary>
/// Persists Tower runs using the exact same JSON v1 schema as the Avalonia host so existing saves carry over seamlessly.
/// </summary>
public sealed class TowerSaveStore
{
    private const int CurrentFormatVersion = 1;
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();
    private readonly string rootDirectory;

    public TowerSaveStore(string rootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        this.rootDirectory = rootDirectory;
    }

    public static TowerSaveStore CreateDefault() => new(ResolveDefaultRoot());

    public IReadOnlyList<TowerSavedGame> Load(string packRoot, LoadedPackSession session)
    {
        var path = SavePathFor(packRoot);
        if (!File.Exists(path))
        {
            return [];
        }

        try
        {
            var file = JsonSerializer.Deserialize<TowerSaveFile>(File.ReadAllText(path), JsonOptions);
            if (file is null || file.FormatVersion != CurrentFormatVersion)
            {
                return [];
            }

            return (file.SavedGames ?? [])
                .Select(save => RestoreSavedGame(save, session))
                .OfType<TowerSavedGame>()
                .OrderByDescending(x => x.LastPlayedAt)
                .ToArray();
        }
        catch (Exception exception) when (IsRecoverable(exception))
        {
            GD.PushWarning($"Could not load tower saves from '{path}': {exception.Message}");
            return [];
        }
    }

    public void Save(string packRoot, LoadedPackSession session, IReadOnlyCollection<TowerSavedGame> savedGames)
    {
        Directory.CreateDirectory(rootDirectory);
        var path = SavePathFor(packRoot);
        var file = new TowerSaveFile(
            CurrentFormatVersion,
            NormalizePackRoot(packRoot),
            session.Pack.ContentHash,
            savedGames.Select(ToSnapshot).ToArray());
        var temporaryPath = Path.Combine(rootDirectory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");

        try
        {
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(file, JsonOptions));
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private static TowerSavedGameSnapshot ToSnapshot(TowerSavedGame save)
    {
        if (!save.IsAvailable && save.PersistenceSnapshot is TowerSavedGameSnapshot preserved)
        {
            return preserved;
        }

        return new TowerSavedGameSnapshot(
            save.Id,
            save.Title,
            save.Difficulty.Id,
            save.CreatedAt,
            save.LastPlayedAt,
            ToSnapshot(save.Run),
            save.Log.ToArray());
    }

    private static TowerRunSnapshot ToSnapshot(TowerRunState run) => new(
        ToSnapshot(run.PlayerTeam),
        run.Opponents.Select(x => x.Id).ToArray(),
        run.Floor,
        run.StepIndex,
        run.Seed,
        run.Coins,
        run.CurrentWinStreak,
        run.BestWinStreak,
        run.EncounterCount,
        run.DefeatCount,
        run.IsCompleted,
        new TowerConfigurationSnapshot(run.Configuration.FloorCount, run.Configuration.StepsPerFloor),
        run.ReserveMembers.Select(ToSnapshot).ToArray(),
        run.EncounteredRivals.Select(ToSnapshot).ToArray(),
        run.ConsecutiveDefeatsAtCurrentNode,
        run.DefeatStreakFloor,
        run.DefeatStreakStepIndex);

    private static BattleTeamSnapshot ToSnapshot(BattleTeamSetup team) => new(
        team.SideId,
        team.Members.Select(ToSnapshot).ToArray(),
        team.InitialArchetypeId);

    private static BattleTeamMemberSnapshot ToSnapshot(BattleTeamMemberSetup member) => new(
        member.ArchetypeId,
        member.PresetId,
        member.LevelOverride,
        member.SelectedTechniqueIds.ToArray(),
        member.MasteryPoints,
        member.UnlockedTechniqueIds.Count > 0 ? member.UnlockedTechniqueIds.ToArray() : null);

    private static TowerEncounteredRivalSnapshot ToSnapshot(TowerEncounteredRival rival) => new(
        rival.Floor,
        rival.StepIndex,
        rival.StepKind,
        ToSnapshot(rival.Member));

    private static TowerSavedGame? RestoreSavedGame(TowerSavedGameSnapshot snapshot, LoadedPackSession session)
    {
        try
        {
            if (snapshot.Run is null)
            {
                throw new InvalidDataException("Saved tower run is missing.");
            }

            var run = RestoreRun(snapshot.Run, session);
            var difficulty = TowerDifficultyOption.Presets.FirstOrDefault(x =>
                string.Equals(x.Id, snapshot.DifficultyId, StringComparison.OrdinalIgnoreCase)) ?? TowerDifficultyOption.Default;
            var save = new TowerSavedGame(snapshot.Id, snapshot.Title, difficulty, run, snapshot.CreatedAt, snapshot.LastPlayedAt);
            save.Log.AddRange(snapshot.Log ?? []);
            return save;
        }
        catch (Exception exception) when (IsRecoverable(exception))
        {
            var difficulty = TowerDifficultyOption.Presets.FirstOrDefault(x =>
                string.Equals(x.Id, snapshot.DifficultyId, StringComparison.OrdinalIgnoreCase)) ?? TowerDifficultyOption.Default;
            var roster = snapshot.Run?.PlayerTeam?.Members?.Select(m => m.ArchetypeId).Where(id => !string.IsNullOrWhiteSpace(id)).ToArray();
            var rosterText = roster is { Length: > 0 } ? string.Join(", ", roster) : "Equipo no disponible";
            var save = TowerSavedGame.Unavailable(snapshot.Id, snapshot.Title, difficulty, snapshot.CreatedAt, snapshot.LastPlayedAt, rosterText, snapshot);
            save.Log.AddRange(snapshot.Log ?? []);
            return save;
        }
    }

    private static TowerRunState RestoreRun(TowerRunSnapshot snapshot, LoadedPackSession session)
    {
        if (snapshot.PlayerTeam is null || snapshot.Configuration is null)
        {
            throw new InvalidDataException("Saved tower run is incomplete.");
        }

        var configuration = new TowerConfiguration(snapshot.Configuration.FloorCount, snapshot.Configuration.StepsPerFloor);
        if (snapshot.Floor < 1 || snapshot.Floor > configuration.FloorCount)
        {
            throw new InvalidDataException("Saved tower floor is outside the configured tower.");
        }

        if (snapshot.StepIndex < 0 || snapshot.StepIndex >= configuration.StepsPerFloor)
        {
            throw new InvalidDataException("Saved tower step is outside the configured floor.");
        }

        var playerTeam = new BattleTeamSetup(
            snapshot.PlayerTeam.SideId,
            (snapshot.PlayerTeam.Members ?? []).Select(m => RestoreMember(m, session)).ToArray(),
            snapshot.PlayerTeam.InitialArchetypeId);
        var opponentsById = session.Combatants.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        var opponents = (snapshot.OpponentIds ?? [])
            .Select(id => opponentsById.TryGetValue(id, out var opponent)
                ? opponent
                : throw new InvalidDataException($"Saved opponent '{id}' is not available."))
            .ToArray();
        var reserveMembers = (snapshot.ReserveMembers ?? []).Select(m => RestoreMember(m, session)).ToArray();
        var encounteredRivals = (snapshot.EncounteredRivals ?? [])
            .Select(r => new TowerEncounteredRival(r.Floor, r.StepIndex, r.StepKind, RestoreMember(r.Member, session)))
            .ToArray();

        return new TowerRunState(
            session,
            playerTeam,
            opponents,
            snapshot.Floor,
            snapshot.StepIndex,
            snapshot.Seed,
            snapshot.Coins,
            snapshot.CurrentWinStreak,
            snapshot.BestWinStreak,
            snapshot.EncounterCount,
            snapshot.DefeatCount,
            snapshot.IsCompleted,
            configuration)
        {
            ReserveMembers = reserveMembers,
            EncounteredRivals = encounteredRivals,
            ConsecutiveDefeatsAtCurrentNode = snapshot.ConsecutiveDefeatsAtCurrentNode,
            DefeatStreakFloor = snapshot.DefeatStreakFloor,
            DefeatStreakStepIndex = snapshot.DefeatStreakStepIndex,
        };
    }

    private static BattleTeamMemberSetup RestoreMember(BattleTeamMemberSnapshot snapshot, LoadedPackSession session)
    {
        if (!session.Combatants.Any(x => string.Equals(x.Id, snapshot.ArchetypeId, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException($"Saved combatant '{snapshot.ArchetypeId}' is not available.");
        }

        return new BattleTeamMemberSetup(
            snapshot.ArchetypeId,
            snapshot.PresetId,
            snapshot.LevelOverride,
            snapshot.SelectedTechniqueIds ?? [],
            Math.Max(0, snapshot.MasteryPoints),
            snapshot.UnlockedTechniqueIds ?? []);
    }

    private string SavePathFor(string packRoot) =>
        Path.Combine(rootDirectory, $"{HashKey(NormalizePackRoot(packRoot))}.json");

    private static string NormalizePackRoot(string packRoot) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(packRoot));

    private static string HashKey(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static string ResolveDefaultRoot()
    {
        if (OS.HasFeature("mobile"))
        {
            return Path.Combine(OS.GetUserDataDir(), "tower-saves");
        }

        var localAppData = System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = OS.GetUserDataDir();
        }

        // The game's former name: existing saves live here.
        return Path.Combine(localAppData, "SuppaBattle.Arena", "tower-saves");
    }

    private static bool IsRecoverable(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException or InvalidOperationException or ArgumentException;

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private sealed record TowerSaveFile(int FormatVersion, string PackRoot, string PackContentHash, IReadOnlyList<TowerSavedGameSnapshot> SavedGames);

    private sealed record TowerSavedGameSnapshot(string Id, string Title, string DifficultyId, DateTimeOffset CreatedAt, DateTimeOffset LastPlayedAt, TowerRunSnapshot Run, IReadOnlyList<string> Log);

    private sealed record TowerRunSnapshot(
        BattleTeamSnapshot PlayerTeam,
        IReadOnlyList<string> OpponentIds,
        int Floor,
        int StepIndex,
        int Seed,
        int Coins,
        int CurrentWinStreak,
        int BestWinStreak,
        int EncounterCount,
        int DefeatCount,
        bool IsCompleted,
        TowerConfigurationSnapshot Configuration,
        IReadOnlyList<BattleTeamMemberSnapshot> ReserveMembers,
        IReadOnlyList<TowerEncounteredRivalSnapshot> EncounteredRivals,
        int ConsecutiveDefeatsAtCurrentNode,
        int? DefeatStreakFloor,
        int? DefeatStreakStepIndex);

    private sealed record TowerConfigurationSnapshot(int FloorCount, int StepsPerFloor);

    private sealed record BattleTeamSnapshot(string SideId, IReadOnlyList<BattleTeamMemberSnapshot> Members, string InitialArchetypeId);

    private sealed record BattleTeamMemberSnapshot(
        string ArchetypeId,
        string? PresetId,
        int? LevelOverride,
        IReadOnlyList<string> SelectedTechniqueIds,
        int MasteryPoints = 0,
        IReadOnlyList<string>? UnlockedTechniqueIds = null);

    private sealed record TowerEncounteredRivalSnapshot(int Floor, int StepIndex, TowerStepKind StepKind, BattleTeamMemberSnapshot Member);
}
