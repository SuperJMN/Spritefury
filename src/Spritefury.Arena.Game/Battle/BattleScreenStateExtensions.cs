namespace Spritefury.Arena.Game.Battle;

public static class BattleScreenStateExtensions
{
    public static BattleCombatantScreenState GetCombatant(this BattleScreenState state, string combatantId)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(combatantId);

        return state.PlayerSide.Team.Concat(state.EnemySide.Team)
            .First(x => string.Equals(x.BattleId, combatantId, StringComparison.OrdinalIgnoreCase));
    }

    public static BattleScreenState WithCombatantHealth(
        this BattleScreenState state,
        string combatantId,
        int currentHealth,
        double? displayedHealthPercentOverride = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(combatantId);

        return state.UpdateCombatant(
            combatantId,
            combatant => combatant with
            {
                CurrentHealth = Math.Clamp(currentHealth, 0, combatant.MaxHealth),
                DisplayedHealthPercentOverride = displayedHealthPercentOverride,
            });
    }

    public static BattleScreenState WithDisplayedHealthPercent(
        this BattleScreenState state,
        string combatantId,
        double? displayedHealthPercentOverride)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(combatantId);

        return state.UpdateCombatant(
            combatantId,
            combatant => combatant with { DisplayedHealthPercentOverride = displayedHealthPercentOverride });
    }

    public static BattleScreenState SwitchActiveCombatant(this BattleScreenState state, string outgoingCombatantId, string incomingCombatantId)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(outgoingCombatantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(incomingCombatantId);

        return state with
        {
            PlayerSide = state.PlayerSide.SwitchActiveCombatant(outgoingCombatantId, incomingCombatantId),
            EnemySide = state.EnemySide.SwitchActiveCombatant(outgoingCombatantId, incomingCombatantId),
        };
    }

    public static BattleScreenState WithCombatantTokens(
        this BattleScreenState state,
        string combatantId,
        IReadOnlyList<BattleScreenToken> tokens)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(combatantId);
        ArgumentNullException.ThrowIfNull(tokens);

        return state.UpdateCombatant(combatantId, combatant => combatant with { Tokens = tokens.ToArray() });
    }

    public static BattleScreenState WithSideTokens(
        this BattleScreenState state,
        string sideId,
        IReadOnlyList<BattleScreenToken> tokens)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(sideId);
        ArgumentNullException.ThrowIfNull(tokens);

        return state with
        {
            PlayerSide = state.PlayerSide.WithTokens(sideId, tokens),
            EnemySide = state.EnemySide.WithTokens(sideId, tokens),
        };
    }

    private static BattleScreenState UpdateCombatant(
        this BattleScreenState state,
        string combatantId,
        Func<BattleCombatantScreenState, BattleCombatantScreenState> update)
    {
        return state with
        {
            PlayerSide = state.PlayerSide.UpdateCombatant(combatantId, update),
            EnemySide = state.EnemySide.UpdateCombatant(combatantId, update),
        };
    }

    private static BattleSideScreenState UpdateCombatant(
        this BattleSideScreenState side,
        string combatantId,
        Func<BattleCombatantScreenState, BattleCombatantScreenState> update)
    {
        var team = side.Team
            .Select(combatant => string.Equals(combatant.BattleId, combatantId, StringComparison.OrdinalIgnoreCase)
                ? update(combatant)
                : combatant)
            .ToArray();
        var active = string.Equals(side.Active.BattleId, combatantId, StringComparison.OrdinalIgnoreCase)
            ? update(side.Active)
            : side.Active;

        if (!string.Equals(active.BattleId, combatantId, StringComparison.OrdinalIgnoreCase))
        {
            active = team.FirstOrDefault(x => string.Equals(x.BattleId, side.Active.BattleId, StringComparison.OrdinalIgnoreCase))
                     ?? active;
        }

        return side with { Active = active, Team = team };
    }

    private static BattleSideScreenState WithTokens(
        this BattleSideScreenState side,
        string sideId,
        IReadOnlyList<BattleScreenToken> tokens)
    {
        return string.Equals(side.SideId, sideId, StringComparison.OrdinalIgnoreCase)
            ? side with { Tokens = tokens.ToArray() }
            : side;
    }

    private static BattleSideScreenState SwitchActiveCombatant(
        this BattleSideScreenState side,
        string outgoingCombatantId,
        string incomingCombatantId)
    {
        if (!string.Equals(side.Active.BattleId, outgoingCombatantId, StringComparison.OrdinalIgnoreCase)
            && side.Team.All(x => !string.Equals(x.BattleId, incomingCombatantId, StringComparison.OrdinalIgnoreCase)))
        {
            return side;
        }

        var incoming = side.Team.FirstOrDefault(x => string.Equals(x.BattleId, incomingCombatantId, StringComparison.OrdinalIgnoreCase));
        return incoming is null ? side : side with { Active = incoming };
    }
}
