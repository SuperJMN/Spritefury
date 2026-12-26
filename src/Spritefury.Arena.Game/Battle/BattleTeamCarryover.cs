using SuppaBattle.Core;

namespace Spritefury.Arena.Game.Battle;

public sealed record BattleCarryoverToken
{
    public BattleCarryoverToken(string id, int stacks, int? duration, string? sourceOwnerId = null)
    {
        Id = RequireId(id, nameof(id));
        Stacks = Math.Max(1, stacks);
        Duration = duration;
        SourceOwnerId = string.IsNullOrWhiteSpace(sourceOwnerId) ? null : sourceOwnerId.Trim();
    }

    public string Id { get; }

    public int Stacks { get; }

    public int? Duration { get; }

    public string? SourceOwnerId { get; }

    internal StateToken ToStateToken() => new(Id, Stacks, Duration, SourceOwnerId);

    private static string RequireId(string id, string paramName)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new ArgumentException("Identifier cannot be empty.", paramName);
        }

        return id.Trim();
    }
}

public sealed record BattleCombatantCarryover
{
    public BattleCombatantCarryover(
        string archetypeId,
        int currentHealth,
        int maximumHealth,
        IReadOnlyDictionary<string, int>? techniqueResources = null,
        IReadOnlyList<BattleCarryoverToken>? tokens = null,
        IReadOnlyDictionary<string, int>? statStages = null)
    {
        ArchetypeId = RequireId(archetypeId, nameof(archetypeId));
        MaximumHealth = Math.Max(1, maximumHealth);
        CurrentHealth = Math.Clamp(currentHealth, 0, MaximumHealth);
        TechniqueResources = new Dictionary<string, int>(
            techniqueResources ?? new Dictionary<string, int>(),
            StringComparer.OrdinalIgnoreCase);
        Tokens = (tokens ?? []).ToArray();
        StatStages = new Dictionary<string, int>(
            statStages ?? new Dictionary<string, int>(),
            StringComparer.OrdinalIgnoreCase);
    }

    public string ArchetypeId { get; }

    public int CurrentHealth { get; }

    public int MaximumHealth { get; }

    public IReadOnlyDictionary<string, int> TechniqueResources { get; }

    public IReadOnlyList<BattleCarryoverToken> Tokens { get; }

    public IReadOnlyDictionary<string, int> StatStages { get; }

    public bool IsDefeated => CurrentHealth <= 0;

    private static string RequireId(string id, string paramName)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new ArgumentException("Identifier cannot be empty.", paramName);
        }

        return id.Trim();
    }
}

public sealed record BattleTeamCarryover
{
    public static BattleTeamCarryover Empty { get; } = new([]);

    public BattleTeamCarryover(IReadOnlyList<BattleCombatantCarryover>? members, string? activeArchetypeId = null)
    {
        Members = (members ?? [])
            .Where(x => x is not null)
            .GroupBy(x => x.ArchetypeId, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.First())
            .ToArray();
        ActiveArchetypeId = string.IsNullOrWhiteSpace(activeArchetypeId)
            || Members.All(member => !string.Equals(member.ArchetypeId, activeArchetypeId, StringComparison.OrdinalIgnoreCase))
            ? null
            : activeArchetypeId.Trim();
    }

    public IReadOnlyList<BattleCombatantCarryover> Members { get; }

    public string? ActiveArchetypeId { get; }

    public bool IsEmpty => Members.Count == 0;

    public BattleCombatantCarryover? Find(string archetypeId)
    {
        return Members.FirstOrDefault(x => string.Equals(x.ArchetypeId, archetypeId, StringComparison.OrdinalIgnoreCase));
    }

    public string? FirstLivingArchetypeId(BattleTeamSetup team)
    {
        ArgumentNullException.ThrowIfNull(team);
        return team.Members
            .Select(member => Find(member.ArchetypeId))
            .FirstOrDefault(member => member is { IsDefeated: false })
            ?.ArchetypeId;
    }

    public string? PreferredLeadArchetypeId(BattleTeamSetup team)
    {
        ArgumentNullException.ThrowIfNull(team);
        var active = string.IsNullOrWhiteSpace(ActiveArchetypeId)
            ? null
            : Find(ActiveArchetypeId);
        var activeBelongsToTeam = active is not null
            && team.Members.Any(member => string.Equals(member.ArchetypeId, active.ArchetypeId, StringComparison.OrdinalIgnoreCase));
        return active is { IsDefeated: false } && activeBelongsToTeam
            ? active.ArchetypeId
            : FirstLivingArchetypeId(team);
    }
}
