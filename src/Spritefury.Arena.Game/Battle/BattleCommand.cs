namespace Spritefury.Arena.Game.Battle;

public sealed record BattleCommand(
    BattleCommandKind Kind,
    string? TechniqueId = null,
    string? IncomingCombatantId = null)
{
    public static BattleCommand UseTechnique(string techniqueId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(techniqueId);
        return new BattleCommand(BattleCommandKind.UseTechnique, TechniqueId: techniqueId);
    }

    public static BattleCommand SwitchTo(string incomingCombatantId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(incomingCombatantId);
        return new BattleCommand(BattleCommandKind.Switch, IncomingCombatantId: incomingCombatantId);
    }

    public static BattleCommand ReplaceWith(string incomingCombatantId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(incomingCombatantId);
        return new BattleCommand(BattleCommandKind.Replacement, IncomingCombatantId: incomingCombatantId);
    }
}

public enum BattleCommandKind
{
    UseTechnique,
    Switch,
    Replacement,
}
