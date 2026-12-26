using SuppaBattle.Core;

namespace Spritefury.Arena.Game.Battle;

internal static class BattlePresentationVisibilityPolicy
{
    public const string HiddenTag = "presentation:hidden";

    public static bool IsTokenVisible(RulesetDefinition ruleset, StateToken token)
    {
        ArgumentNullException.ThrowIfNull(ruleset);
        ArgumentNullException.ThrowIfNull(token);

        return !IsTokenHidden(ruleset, token.Id);
    }

    public static bool IsTokenHidden(RulesetDefinition ruleset, string? tokenId)
    {
        ArgumentNullException.ThrowIfNull(ruleset);

        return !string.IsNullOrWhiteSpace(tokenId)
               && ruleset.FindToken(tokenId)?.Tags.Any(tag =>
                   string.Equals(tag, HiddenTag, StringComparison.OrdinalIgnoreCase)) == true;
    }

    public static bool IsTechniqueHidden(RulesetDefinition ruleset, string? techniqueId)
    {
        ArgumentNullException.ThrowIfNull(ruleset);

        return !string.IsNullOrWhiteSpace(techniqueId)
               && ruleset.TryGetTechnique(techniqueId, out var technique)
               && technique.Tags.Any(tag => string.Equals(tag, HiddenTag, StringComparison.OrdinalIgnoreCase));
    }
}
