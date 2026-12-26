using SuppaBattle.Core;

namespace Spritefury.Arena.Game.Tower;

public static class TowerTrainingCarryoverPolicy
{
    public const string CarryoverTokenTag = "training:carryover";
    public const string SoftenTokenTag = "training:soften";
    private const int VictoryHealingPercent = 10;
    private const int TechniqueResourceRecoveredPerVictory = 1;
    private const int StatStageCarryoverCap = 2;

    public static BattleTeamCarryover AfterVictory(
        LoadedPackSession session,
        BattleTeamSetup playerTeam,
        BattleTeamCarryover? currentCarryover,
        BattleTeamCarryover? previousCarryover = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(playerTeam);
        if (currentCarryover is null || currentCarryover.IsEmpty)
        {
            return BattleTeamCarryover.Empty;
        }

        var members = playerTeam.Members
            .Select(member => (Current: currentCarryover.Find(member.ArchetypeId), Previous: previousCarryover?.Find(member.ArchetypeId)))
            .Where(member => member.Current is not null)
            .Select(member => ApplyPostVictoryRecovery(session, member.Current!, member.Previous))
            .ToArray();

        return members.Length == 0 ? BattleTeamCarryover.Empty : new BattleTeamCarryover(members, currentCarryover.ActiveArchetypeId);
    }

    public static bool CanCarryToken(RulesetDefinition ruleset, string tokenId)
    {
        ArgumentNullException.ThrowIfNull(ruleset);
        return ruleset.FindToken(tokenId)?.Tags.Contains(CarryoverTokenTag, StringComparer.OrdinalIgnoreCase) == true;
    }

    private static bool ShouldSoftenToken(RulesetDefinition ruleset, string tokenId)
    {
        return ruleset.FindToken(tokenId)?.Tags.Contains(SoftenTokenTag, StringComparer.OrdinalIgnoreCase) == true;
    }

    private static IReadOnlyList<BattleCarryoverToken> FilterTokensForNextRound(
        LoadedPackSession session,
        BattleCombatantCarryover current,
        BattleCombatantCarryover? previous)
    {
        var previouslyCarried = previous?.Tokens
            .Select(token => token.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase)
            ?? [];

        return current.Tokens
            .Where(token => CanCarryToken(session.Pack.Ruleset, token.Id))
            .Where(token => !previouslyCarried.Contains(token.Id))
            .Select(token => ShouldSoftenToken(session.Pack.Ruleset, token.Id)
                ? new BattleCarryoverToken(token.Id, token.Stacks, duration: 1, token.SourceOwnerId)
                : token)
            .ToArray();
    }

    // Arena carries only pack-opted-in combatant tokens. Field/side and volatile setup
    // stay reset because each training round starts from a fresh battle session.
    private static BattleCombatantCarryover ApplyPostVictoryRecovery(
        LoadedPackSession session,
        BattleCombatantCarryover member,
        BattleCombatantCarryover? previous)
    {
        if (member.IsDefeated)
        {
            return new BattleCombatantCarryover(
                member.ArchetypeId,
                member.CurrentHealth,
                member.MaximumHealth,
                member.TechniqueResources,
                tokens: [],
                statStages: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));
        }

        var healing = member.CurrentHealth < member.MaximumHealth
            ? Math.Max(1, member.MaximumHealth * VictoryHealingPercent / 100)
            : 0;
        return new BattleCombatantCarryover(
            member.ArchetypeId,
            Math.Min(member.MaximumHealth, member.CurrentHealth + healing),
            member.MaximumHealth,
            RecoverTechniqueResources(session, member.TechniqueResources),
            FilterTokensForNextRound(session, member, previous),
            DecayStatStages(member.StatStages));
    }

    private static IReadOnlyDictionary<string, int> RecoverTechniqueResources(
        LoadedPackSession session,
        IReadOnlyDictionary<string, int> resources)
    {
        return resources
            .Select(resource => RecoverTechniqueResource(session, resource))
            .Where(resource => resource is not null)
            .Select(resource => resource!.Value)
            .ToDictionary(x => x.TechniqueId, x => x.Current, StringComparer.OrdinalIgnoreCase);
    }

    private static (string TechniqueId, int Current)? RecoverTechniqueResource(
        LoadedPackSession session,
        KeyValuePair<string, int> resource)
    {
        if (!session.Pack.Ruleset.TryGetTechnique(resource.Key, out var technique)
            || technique.BaseResource is not { } baseResource)
        {
            return (resource.Key, Math.Max(0, resource.Value));
        }

        var maximum = Math.Max(0, baseResource);
        return (technique.Id, Math.Min(maximum, Math.Max(0, resource.Value) + TechniqueResourceRecoveredPerVictory));
    }

    private static IReadOnlyDictionary<string, int> DecayStatStages(IReadOnlyDictionary<string, int> statStages)
    {
        return statStages
            .Select(x => new KeyValuePair<string, int>(x.Key, DecayStatStage(x.Value)))
            .Where(x => x.Value != 0)
            .ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase);
    }

    private static int DecayStatStage(int stage)
    {
        if (stage == 0)
        {
            return 0;
        }

        var decayed = stage > 0 ? stage - 1 : stage + 1;
        return Math.Clamp(decayed, -StatStageCarryoverCap, StatStageCarryoverCap);
    }
}
