namespace Spritefury.Arena.Game.Battle;

/// <summary>
/// A host state change that <see cref="BattleSession"/> applies after each round while the match is in progress (such as
/// Tower reserve recovery). The engine does not know about it, so match replays record its <see cref="Identity"/> and
/// resolve it again through a <see cref="BattleTurnStateEffectCatalog"/>.
/// </summary>
public interface IBattleTurnStateEffect
{
    /// <summary>
    /// Stable, non-blank identity of the effect: an id plus every parameter that changes what it does, written with the
    /// invariant culture (for example <c>tower-training-reserve-recovery;divisor=32</c>). Identities are compared
    /// ordinally, so changing a parameter changes the identity and replays recorded with the old one report drift.
    /// </summary>
    string Identity { get; }

    void Apply(LoadedPackSession session, NormalBattleSetup setup);
}
