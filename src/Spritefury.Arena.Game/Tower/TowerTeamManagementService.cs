namespace Spritefury.Arena.Game.Tower;

public static class TowerTeamManagementService
{
    public static bool CanSetLead(TowerRunState run, string archetypeId)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentException.ThrowIfNullOrWhiteSpace(archetypeId);
        return !run.IsCompleted
               && !string.Equals(run.PlayerTeam.InitialArchetypeId, archetypeId, StringComparison.OrdinalIgnoreCase)
               && run.PlayerTeam.Members.Any(member => string.Equals(member.ArchetypeId, archetypeId, StringComparison.OrdinalIgnoreCase));
    }

    public static TowerRunState SetLead(TowerRunState run, string archetypeId)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentException.ThrowIfNullOrWhiteSpace(archetypeId);
        var lead = FindActiveMember(run, archetypeId);
        if (lead is null)
        {
            throw new InvalidOperationException($"Combatant '{archetypeId}' is not in the active tower roster.");
        }

        return run with
        {
            PlayerTeam = new BattleTeamSetup(run.PlayerTeam.SideId, run.PlayerTeam.Members, lead.ArchetypeId),
        };
    }

    public static bool CanMoveToReserve(TowerRunState run, string archetypeId)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentException.ThrowIfNullOrWhiteSpace(archetypeId);
        return !run.IsCompleted
               && run.PlayerTeam.Members.Count > 1
               && FindActiveMember(run, archetypeId) is not null;
    }

    public static TowerRunState MoveToReserve(TowerRunState run, string archetypeId)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentException.ThrowIfNullOrWhiteSpace(archetypeId);
        if (run.PlayerTeam.Members.Count <= 1)
        {
            throw new InvalidOperationException("Tower team must keep at least one active combatant.");
        }

        var member = FindActiveMember(run, archetypeId)
                     ?? throw new InvalidOperationException($"Combatant '{archetypeId}' is not in the active tower roster.");
        var active = run.PlayerTeam.Members
            .Where(x => !string.Equals(x.ArchetypeId, member.ArchetypeId, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var initial = string.Equals(run.PlayerTeam.InitialArchetypeId, member.ArchetypeId, StringComparison.OrdinalIgnoreCase)
            ? active[0].ArchetypeId
            : run.PlayerTeam.InitialArchetypeId;

        return run with
        {
            PlayerTeam = new BattleTeamSetup(run.PlayerTeam.SideId, active, initial),
            ReserveMembers = run.ReserveMembers.Append(member).ToArray(),
        };
    }

    public static bool CanMoveToActive(TowerRunState run, string archetypeId)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentException.ThrowIfNullOrWhiteSpace(archetypeId);
        return !run.IsCompleted
               && run.PlayerTeam.Members.Count < TowerRunService.CombatTeamSize
               && FindReserveMember(run, archetypeId) is not null
               && run.Opponents.Count >= run.PlayerTeam.Members.Count + 1;
    }

    public static TowerRunState MoveToActive(TowerRunState run, string archetypeId)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentException.ThrowIfNullOrWhiteSpace(archetypeId);
        if (run.PlayerTeam.Members.Count >= TowerRunService.CombatTeamSize)
        {
            throw new InvalidOperationException($"Tower active roster already has {TowerRunService.CombatTeamSize} combatants.");
        }

        var member = FindReserveMember(run, archetypeId)
                     ?? throw new InvalidOperationException($"Combatant '{archetypeId}' is not in the tower reserve.");
        if (run.Opponents.Count < run.PlayerTeam.Members.Count + 1)
        {
            throw new InvalidOperationException($"Moving '{member.ArchetypeId}' to the active roster would leave too few rivals for the next tower encounter.");
        }

        return run with
        {
            PlayerTeam = new BattleTeamSetup(
                run.PlayerTeam.SideId,
                run.PlayerTeam.Members.Append(member).ToArray(),
                run.PlayerTeam.InitialArchetypeId),
            ReserveMembers = run.ReserveMembers
                .Where(x => !string.Equals(x.ArchetypeId, member.ArchetypeId, StringComparison.OrdinalIgnoreCase))
                .ToArray(),
        };
    }

    public static bool CanSwapWithActive(TowerRunState run, string reserveArchetypeId, string activeArchetypeId)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentException.ThrowIfNullOrWhiteSpace(reserveArchetypeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(activeArchetypeId);
        return !run.IsCompleted
               && FindReserveMember(run, reserveArchetypeId) is not null
               && FindActiveMember(run, activeArchetypeId) is not null;
    }

    public static TowerRunState SwapWithActive(TowerRunState run, string reserveArchetypeId, string activeArchetypeId)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentException.ThrowIfNullOrWhiteSpace(reserveArchetypeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(activeArchetypeId);
        if (run.IsCompleted)
        {
            throw new InvalidOperationException("Tower run is already completed.");
        }

        var reserveMember = FindReserveMember(run, reserveArchetypeId)
                            ?? throw new InvalidOperationException($"Combatant '{reserveArchetypeId}' is not in the tower reserve.");
        var activeMember = FindActiveMember(run, activeArchetypeId)
                           ?? throw new InvalidOperationException($"Combatant '{activeArchetypeId}' is not in the active tower roster.");

        var updatedActive = run.PlayerTeam.Members
            .Select(member => string.Equals(member.ArchetypeId, activeMember.ArchetypeId, StringComparison.OrdinalIgnoreCase)
                ? reserveMember
                : member)
            .ToArray();
        var updatedReserve = run.ReserveMembers
            .Select(member => string.Equals(member.ArchetypeId, reserveMember.ArchetypeId, StringComparison.OrdinalIgnoreCase)
                ? activeMember
                : member)
            .ToArray();
        var updatedInitial = string.Equals(run.PlayerTeam.InitialArchetypeId, activeMember.ArchetypeId, StringComparison.OrdinalIgnoreCase)
            ? reserveMember.ArchetypeId
            : run.PlayerTeam.InitialArchetypeId;

        return run with
        {
            PlayerTeam = new BattleTeamSetup(run.PlayerTeam.SideId, updatedActive, updatedInitial),
            ReserveMembers = updatedReserve,
        };
    }

    private static BattleTeamMemberSetup? FindActiveMember(TowerRunState run, string archetypeId)
    {
        return run.PlayerTeam.Members.FirstOrDefault(member =>
            string.Equals(member.ArchetypeId, archetypeId, StringComparison.OrdinalIgnoreCase));
    }

    private static BattleTeamMemberSetup? FindReserveMember(TowerRunState run, string archetypeId)
    {
        return run.ReserveMembers.FirstOrDefault(member =>
            string.Equals(member.ArchetypeId, archetypeId, StringComparison.OrdinalIgnoreCase));
    }
}
