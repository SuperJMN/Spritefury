namespace Spritefury.Arena.Game.Battle;

public sealed record BattleTeamMemberSetup
{
    public BattleTeamMemberSetup(
        string archetypeId,
        string? presetId = null,
        int? levelOverride = null,
        IReadOnlyList<string>? selectedTechniqueIds = null,
        int masteryPoints = 0,
        IReadOnlyList<string>? unlockedTechniqueIds = null)
    {
        ArchetypeId = RequireId(archetypeId, nameof(archetypeId));
        PresetId = string.IsNullOrWhiteSpace(presetId)
            ? null
            : RequireId(presetId, nameof(presetId));
        if (levelOverride is < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(levelOverride), "Level override must be at least 1.");
        }

        if (masteryPoints < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(masteryPoints), "Mastery points cannot be negative.");
        }

        LevelOverride = levelOverride;
        SelectedTechniqueIds = selectedTechniqueIds is null
            ? []
            : selectedTechniqueIds
                .Select(x => RequireId(x, nameof(selectedTechniqueIds)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        MasteryPoints = masteryPoints;
        UnlockedTechniqueIds = unlockedTechniqueIds is null
            ? []
            : unlockedTechniqueIds
                .Select(x => RequireId(x, nameof(unlockedTechniqueIds)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
    }

    public string ArchetypeId { get; }

    public string? PresetId { get; }

    public int? LevelOverride { get; }

    public IReadOnlyList<string> SelectedTechniqueIds { get; }

    public int MasteryPoints { get; }

    public IReadOnlyList<string> UnlockedTechniqueIds { get; }

    private static string RequireId(string id, string paramName)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new ArgumentException("Identifier cannot be empty.", paramName);
        }

        return id.Trim();
    }
}

public sealed record BattleTeamSetup
{
    public const int MaxTeamSize = 6;

    public BattleTeamSetup(string sideId, IReadOnlyList<string> archetypeIds, string? initialArchetypeId = null)
        : this(sideId, archetypeIds.Select(x => new BattleTeamMemberSetup(x)).ToArray(), initialArchetypeId)
    {
    }

    public BattleTeamSetup(string sideId, IReadOnlyList<BattleTeamMemberSetup> members, string? initialArchetypeId = null)
    {
        SideId = RequireId(sideId, nameof(sideId));
        var teamMembers = members
            .Select(x => x ?? throw new ArgumentException("Team member cannot be null.", nameof(members)))
            .ToArray();

        if (teamMembers.Length == 0)
        {
            throw new InvalidOperationException("A battle team needs at least one combatant.");
        }

        if (teamMembers.Length > MaxTeamSize)
        {
            throw new InvalidOperationException($"A battle team can contain at most {MaxTeamSize} combatants.");
        }

        var duplicate = teamMembers
            .GroupBy(x => x.ArchetypeId, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(x => x.Count() > 1)
            ?.Key;
        if (duplicate is not null)
        {
            throw new InvalidOperationException($"Combatant '{duplicate}' is duplicated in side '{SideId}'.");
        }

        var initial = string.IsNullOrWhiteSpace(initialArchetypeId)
            ? teamMembers[0].ArchetypeId
            : RequireId(initialArchetypeId, nameof(initialArchetypeId));
        if (!teamMembers.Select(x => x.ArchetypeId).Contains(initial, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Initial combatant '{initial}' is not part of side '{SideId}'.");
        }

        Members = teamMembers;
        ArchetypeIds = teamMembers.Select(x => x.ArchetypeId).ToArray();
        InitialArchetypeId = initial;
    }

    public string SideId { get; }

    public IReadOnlyList<BattleTeamMemberSetup> Members { get; }

    public IReadOnlyList<string> ArchetypeIds { get; }

    public string InitialArchetypeId { get; }

    private static string RequireId(string id, string paramName)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new ArgumentException("Identifier cannot be empty.", paramName);
        }

        return id.Trim();
    }
}

public sealed record NormalBattleSideSetup(
    BattleTeamSetup Team,
    IReadOnlyList<string> CombatantIds)
{
    public string SideId => Team.SideId;
}
