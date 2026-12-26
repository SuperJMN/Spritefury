using System.Globalization;

namespace Spritefury.Arena.Game.Tower;

public sealed class TowerTrainingReserveRecoveryEffect : IBattleTurnStateEffect
{
    public static TowerTrainingReserveRecoveryEffect Instance { get; } = new();

    private const int ReserveRecoveryDivisor = 32;

    private TowerTrainingReserveRecoveryEffect()
    {
    }

    /// <inheritdoc />
    public string Identity { get; } = string.Create(CultureInfo.InvariantCulture, $"tower-training-reserve-recovery;divisor={ReserveRecoveryDivisor}");

    public void Apply(LoadedPackSession session, NormalBattleSetup setup)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(setup);

        var healthStat = session.Pack.Ruleset.StatSchema.Health;
        var activeId = setup.State.GetSide(setup.Player.SideId).ActiveCombatantId;
        foreach (var combatantId in setup.Player.CombatantIds)
        {
            if (string.Equals(combatantId, activeId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var combatant = setup.State.GetCombatant(combatantId);
            if (combatant.IsDefeated)
            {
                continue;
            }

            combatant.Heal(Math.Max(1, combatant.MaxHealth(healthStat) / ReserveRecoveryDivisor), healthStat);
        }
    }
}
