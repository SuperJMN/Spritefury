namespace Spritefury.Arena.Game.Tower;

public enum TowerRecruitmentPlacement
{
    ActiveRoster,
    Reserve,
}

public sealed record TowerRecruitmentCandidate(
    string Id,
    string ArchetypeId,
    string CombatantName,
    int Cost,
    int SourceFloor,
    int SourceStepNumber,
    TowerStepKind SourceStepKind,
    string? PresetId,
    int? LevelOverride,
    IReadOnlyList<string> SelectedTechniqueIds);

public sealed record TowerRecruitmentPurchase(
    TowerRunState Run,
    TowerRecruitmentCandidate Candidate,
    TowerRecruitmentPlacement Placement);

public static class TowerRecruitmentService
{
    public const int RecruitCost = 45;
    public const int ActiveRosterLimit = TowerRunService.CombatTeamSize;

    public static IReadOnlyList<TowerRecruitmentCandidate> GetCandidates(TowerRunState run)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (run.IsCompleted || run.EncounteredRivals.Count == 0)
        {
            return [];
        }

        var owned = run.PlayerTeam.Members
            .Concat(run.ReserveMembers)
            .Select(member => member.ArchetypeId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return run.EncounteredRivals
            .Where(encountered => !owned.Contains(encountered.ArchetypeId))
            .GroupBy(encountered => encountered.ArchetypeId, StringComparer.OrdinalIgnoreCase)
            .Select(group => group
                .OrderByDescending(encountered => encountered.Floor)
                .ThenByDescending(encountered => encountered.StepIndex)
                .First())
            .Select(encountered =>
            {
                var archetype = run.Session.Pack.Ruleset.GetCombatantArchetype(encountered.ArchetypeId);
                var effectiveJoinLevel = ResolveEffectiveJoinLevel(run, encountered.Member);
                return new TowerRecruitmentCandidate(
                    $"recruit:{encountered.ArchetypeId}",
                    encountered.ArchetypeId,
                    archetype.GetDisplayName(run.Session.Locale),
                    RecruitCost,
                    encountered.Floor,
                    encountered.StepNumber,
                    encountered.StepKind,
                    encountered.Member.PresetId,
                    effectiveJoinLevel,
                    encountered.Member.SelectedTechniqueIds);
            })
            .OrderBy(candidate => candidate.SourceFloor)
            .ThenBy(candidate => candidate.SourceStepNumber)
            .ThenBy(candidate => candidate.CombatantName, StringComparer.Ordinal)
            .ToArray();
    }

    public static bool CanRecruit(TowerRunState run, TowerRecruitmentCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(candidate);
        var currentCandidate = GetCandidates(run)
            .FirstOrDefault(x => string.Equals(x.Id, candidate.Id, StringComparison.OrdinalIgnoreCase));
        return currentCandidate is not null
               && run.Coins >= currentCandidate.Cost
               && CanBeginEncounterAfterRecruitment(run, currentCandidate);
    }

    public static TowerRecruitmentPurchase Recruit(TowerRunState run, TowerRecruitmentCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(candidate);

        var currentCandidate = GetCandidates(run)
            .FirstOrDefault(x => string.Equals(x.Id, candidate.Id, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Tower recruitment candidate '{candidate.Id}' is no longer available.");

        if (run.Coins < currentCandidate.Cost)
        {
            throw new InvalidOperationException($"Not enough coins. Have {run.Coins}, need {currentCandidate.Cost}.");
        }

        if (!CanBeginEncounterAfterRecruitment(run, currentCandidate))
        {
            throw new InvalidOperationException($"Recruiting '{currentCandidate.CombatantName}' would leave too few rivals for the next tower encounter.");
        }

        var (updatedRun, placement) = BuildUpdatedRun(run, currentCandidate);
        return new TowerRecruitmentPurchase(updatedRun, currentCandidate, placement);
    }

    private static bool CanBeginEncounterAfterRecruitment(TowerRunState run, TowerRecruitmentCandidate candidate)
    {
        var (updatedRun, _) = BuildUpdatedRun(run, candidate);
        return TowerRunService.CanBeginEncounter(updatedRun);
    }

    private static (TowerRunState Run, TowerRecruitmentPlacement Placement) BuildUpdatedRun(
        TowerRunState run,
        TowerRecruitmentCandidate currentCandidate)
    {
        var recruit = new BattleTeamMemberSetup(
            currentCandidate.ArchetypeId,
            currentCandidate.PresetId,
            currentCandidate.LevelOverride,
            currentCandidate.SelectedTechniqueIds);
        var joinsActiveRoster = run.PlayerTeam.Members.Count < ActiveRosterLimit;
        var updatedRun = run with
        {
            Coins = run.Coins - currentCandidate.Cost,
            PlayerTeam = joinsActiveRoster
                ? new BattleTeamSetup(
                    run.PlayerTeam.SideId,
                    run.PlayerTeam.Members.Append(recruit).ToArray(),
                    run.PlayerTeam.InitialArchetypeId)
                : run.PlayerTeam,
            ReserveMembers = joinsActiveRoster
                ? run.ReserveMembers
                : run.ReserveMembers.Append(recruit).ToArray(),
            Opponents = run.Opponents
                .Where(opponent => !string.Equals(opponent.Id, currentCandidate.ArchetypeId, StringComparison.OrdinalIgnoreCase))
                .ToArray(),
        };

        return (updatedRun, joinsActiveRoster ? TowerRecruitmentPlacement.ActiveRoster : TowerRecruitmentPlacement.Reserve);
    }

    private static int? ResolveEffectiveJoinLevel(TowerRunState run, BattleTeamMemberSetup encounteredMember)
    {
        var rawLevel = encounteredMember.LevelOverride ?? TowerShopService.GetCurrentLevel(run, encounteredMember);
        if (rawLevel is null)
        {
            return null;
        }

        var activeLevels = run.PlayerTeam.Members
            .Select(member => TowerShopService.GetCurrentLevel(run, member))
            .OfType<int>()
            .ToArray();
        if (activeLevels.Length == 0)
        {
            return encounteredMember.LevelOverride;
        }

        var averageActiveLevel = activeLevels.Sum() / activeLevels.Length;
        var cappedLevel = Math.Min(rawLevel.Value, averageActiveLevel);
        return encounteredMember.LevelOverride is null && cappedLevel == rawLevel.Value
            ? null
            : cappedLevel;
    }
}
