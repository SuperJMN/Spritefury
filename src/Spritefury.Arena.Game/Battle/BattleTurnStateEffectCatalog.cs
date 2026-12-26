using System.Diagnostics.CodeAnalysis;

namespace Spritefury.Arena.Game.Battle;

/// <summary>
/// Resolves the <see cref="IBattleTurnStateEffect"/>s a match replay recorded from their <see cref="IBattleTurnStateEffect.Identity"/>.
/// </summary>
public sealed class BattleTurnStateEffectCatalog
{
    private readonly Dictionary<string, IBattleTurnStateEffect> effects = new(StringComparer.Ordinal);

    /// <summary>Creates a catalog of <paramref name="effects"/>; identities must be non-blank and unique (ordinal).</summary>
    /// <exception cref="ArgumentException">An effect is null, has a blank identity or repeats another's identity.</exception>
    public BattleTurnStateEffectCatalog(IEnumerable<IBattleTurnStateEffect> effects)
    {
        ArgumentNullException.ThrowIfNull(effects);
        foreach (var effect in effects)
        {
            var identity = RequireIdentity(effect, nameof(effects));
            if (!this.effects.TryAdd(identity, effect))
            {
                throw new ArgumentException($"Post-turn effect identity '{identity}' is registered more than once.", nameof(effects));
            }
        }
    }

    /// <summary>The host's built-in post-turn effects: Tower reserve recovery.</summary>
    public static BattleTurnStateEffectCatalog Default { get; } = new([TowerTrainingReserveRecoveryEffect.Instance]);

    /// <summary>Finds the effect registered under exactly <paramref name="identity"/> (ordinal comparison).</summary>
    public bool TryResolve(string identity, [MaybeNullWhen(false)] out IBattleTurnStateEffect effect)
    {
        ArgumentNullException.ThrowIfNull(identity);
        return effects.TryGetValue(identity, out effect);
    }

    internal static string RequireIdentity(IBattleTurnStateEffect? effect, string paramName)
    {
        if (effect is null)
        {
            throw new ArgumentException("Post-turn effects cannot be null.", paramName);
        }

        if (string.IsNullOrWhiteSpace(effect.Identity))
        {
            throw new ArgumentException($"Post-turn effect '{effect.GetType().Name}' has a blank identity.", paramName);
        }

        return effect.Identity;
    }
}
