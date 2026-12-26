using System.Globalization;
using SuppaBattle.Core;
using SuppaBattle.Presentation;

namespace Spritefury.Arena.Game.Battle;

public static class BattleNarrationBuilder
{
    public const string DefaultLocale = "es-ES";

    public static BattleNarrationLine BuildLine(
        LoadedPackSession session,
        TurnResult result,
        BattleEvent battleEvent,
        string? locale = DefaultLocale)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(battleEvent);

        var text = TextFor(session, result, battleEvent, locale);
        var explanation = ExplanationFor(session, result, battleEvent, locale);
        var kind = KindFor(battleEvent.Kind);

        return new BattleNarrationLine(
            text,
            explanation,
            kind,
            battleEvent.Kind,
            battleEvent.SubjectId,
            battleEvent.TargetId,
            battleEvent.SourceId,
            battleEvent.DetailId,
            battleEvent.Value,
            CalculateReadDelay(text, explanation, kind, battleEvent.Kind));
    }

    private static string TextFor(
        LoadedPackSession session,
        TurnResult result,
        BattleEvent battleEvent,
        string? locale)
    {
        var subject = NameOfCombatant(session, result.State, battleEvent.SubjectId, locale);
        var target = NameOfCombatant(session, result.State, battleEvent.TargetId, locale);
        var technique = NameOfTechnique(session, battleEvent.SourceId, locale);
        var token = NameOfToken(session, battleEvent.DetailId, locale);
        var traitId = battleEvent.SourceId ?? battleEvent.DetailId;
        var trait = NameOfTrait(session, traitId, locale);
        var value = battleEvent.Value ?? 0;

        return battleEvent.Kind switch
        {
            BattleEventKind.TechniqueUsed => Localized(locale, $"{subject} usa {technique}.", $"{subject} uses {technique}."),
            BattleEventKind.ResourceFallbackUsed => Localized(locale, $"{subject} usa {technique}.", $"{subject} uses {technique}."),
            BattleEventKind.TechniqueMissed => Localized(locale, $"{subject} falla contra {target}.", $"{subject} misses {target}."),
            BattleEventKind.TechniqueHadNoEffect => Localized(locale, $"{technique} no afecta a {target}.", $"{technique} does not affect {target}."),
            BattleEventKind.ActionFailed => FailureText(session, battleEvent, subject, target, technique, token, trait, value, locale)
                                            ?? Localized(locale, $"{subject} no puede actuar.", $"{subject} cannot act."),
            BattleEventKind.ChanceFailed => FailureText(session, battleEvent, subject, target, technique, token, trait, value, locale)
                                             ?? Localized(locale, $"{technique} falló.", $"{technique} failed."),
            BattleEventKind.DamageApplied when DamageSourceName(session, battleEvent, locale) is { } source =>
                Localized(locale, $"{subject} recibe {value} de daño por {source}.", $"{subject} takes {value} damage from {source}."),
            BattleEventKind.DamageApplied => DamageCallout(result, battleEvent, locale)
                                             ?? Localized(locale, $"{subject} recibe {value} de daño.", $"{subject} takes {value} damage."),
            BattleEventKind.HealingApplied => Localized(locale, $"{subject} recupera {value} de salud.", $"{subject} recovers {value} health."),
            BattleEventKind.CombatantDefeated => Localized(locale, $"{subject} cae derrotado.", $"{subject} is defeated."),
            BattleEventKind.CombatantSwitched when string.Equals(battleEvent.SourceId, "replacement", StringComparison.OrdinalIgnoreCase) =>
                Localized(locale, $"{target} entra al combate.", $"{target} enters the battle."),
            BattleEventKind.CombatantSwitched => Localized(locale, $"{subject} da paso a {target}.", $"{subject} gives way to {target}."),
            BattleEventKind.TokenApplied => TokenText(session, battleEvent.DetailId, x => x.Applied, subject, target, technique, token, trait, value, locale)
                                            ?? Localized(locale, $"{subject} gana {token}.", $"{subject} gains {token}."),
            BattleEventKind.TokenApplicationBlocked => Localized(locale, $"{subject} evita {token}.", $"{subject} avoids {token}."),
            BattleEventKind.TokenCleared => TokenText(session, battleEvent.DetailId, x => x.Cleared, subject, target, technique, token, trait, value, locale)
                                            ?? Localized(locale, $"{subject} ya no tiene {token}.", $"{subject} is no longer affected by {token}."),
            BattleEventKind.TraitActivated => TraitText(session, traitId, x => x.Activated, subject, target, technique, token, trait, value, locale)
                                              ?? Localized(locale, $"{subject} activa {trait}.", $"{subject} activates {trait}."),
            BattleEventKind.StatStageChanged => StatStageText(battleEvent.DetailId, subject, value, locale),
            _ => battleEvent.Kind.ToString(),
        };
    }

    /// <summary>
    /// Name of the visible trait or token that dealt the damage, or null when it came from a technique or nothing was dealt.
    /// A technique without power deals none itself, so its damage is the one of the token that shares its id.
    /// </summary>
    internal static string? DamageSourceName(LoadedPackSession session, BattleEvent battleEvent, string? locale)
    {
        var ruleset = session.Pack.Ruleset;
        if (battleEvent.Value is not > 0
            || string.IsNullOrWhiteSpace(battleEvent.SourceId)
            || ruleset.TryGetTechnique(battleEvent.SourceId, out var technique) && technique.Power > 0
            || BattlePresentationVisibilityPolicy.IsTokenHidden(ruleset, battleEvent.SourceId))
        {
            return null;
        }

        return ruleset.FindToken(battleEvent.SourceId)?.GetDisplayName(locale)
               ?? ruleset.FindTrait(battleEvent.SourceId)?.GetDisplayName(locale);
    }

    private static string? ExplanationFor(
        LoadedPackSession session,
        TurnResult result,
        BattleEvent battleEvent,
        string? locale)
    {
        return battleEvent.Kind switch
        {
            BattleEventKind.ResourceFallbackUsed => ResourceFallbackExplanation(session, battleEvent, locale),
            BattleEventKind.ActionFailed => FailureExplanation(session, battleEvent, locale),
            BattleEventKind.DamageApplied => DamageExplanation(session, result, battleEvent, locale),
            BattleEventKind.TechniqueHadNoEffect => DamageExplanation(session, result, battleEvent, locale),
            _ => null,
        };
    }

    private static string? ResourceFallbackExplanation(LoadedPackSession session, BattleEvent battleEvent, string? locale)
    {
        if (string.IsNullOrWhiteSpace(battleEvent.DetailId))
        {
            return Localized(locale, "La técnica elegida no tenía recursos disponibles.", "The selected technique had no resources left.");
        }

        var original = session.Pack.Ruleset.TryGetTechnique(battleEvent.DetailId, out var technique)
            ? technique.GetDisplayName(locale)
            : Localized(locale, "La técnica elegida", "The selected technique");
        return Localized(locale, $"{original} no tenía recursos disponibles.", $"{original} had no resources left.");
    }

    private static string? FailureExplanation(LoadedPackSession session, BattleEvent battleEvent, string? locale)
    {
        if (string.IsNullOrWhiteSpace(battleEvent.DetailId))
        {
            return null;
        }

        if (string.Equals(battleEvent.DetailId, "resource.empty", StringComparison.OrdinalIgnoreCase))
        {
            return Localized(locale, "La técnica no tenía recursos disponibles.", "The technique had no resources left.");
        }

        return null;
    }

    private static string? DamageExplanation(
        LoadedPackSession session,
        TurnResult result,
        BattleEvent battleEvent,
        string? locale)
    {
        var calculation = result.Calculations.FirstOrDefault(calculation =>
            calculation.Kind == CalculationKind.Damage
            && MatchesOptionalId(calculation.TargetId, battleEvent.SubjectId)
            && MatchesOptionalId(calculation.SourceId, battleEvent.SourceId));
        if (calculation is null)
        {
            return null;
        }

        var parts = calculation.Modifiers
            .Select(modifier => DescribeModifier(session, result.State, calculation, modifier, locale))
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Cast<string>()
            .ToList();

        return parts.Count == 0 ? null : string.Join(" ", parts);
    }

    private static string? DescribeModifier(
        LoadedPackSession session,
        BattleState state,
        CalculationTrace calculation,
        CalculationModifier modifier,
        string? locale)
    {
        if (string.Equals(modifier.Label, "affinity.multiplier", StringComparison.OrdinalIgnoreCase))
        {
            var multiplier = modifier.Operand ?? modifier.ResultValue;
            var attackAffinity = AttackAffinityName(session, calculation.SourceId, locale);
            var defenseAffinities = DefenseAffinityNames(
                session,
                state,
                calculation.TargetId,
                modifier.Factors.Select(factor => factor.Id).ToArray(),
                locale);
            var relation = multiplier switch
            {
                0m => Localized(locale, "no tiene efecto", "has no effect"),
                < 1m => Localized(locale, "es poco eficaz", "is not very effective"),
                > 1m => Localized(locale, "es eficaz", "is effective"),
                _ => Localized(locale, "mantiene eficacia neutral", "has neutral effectiveness"),
            };

            return Localized(
                locale,
                $"{attackAffinity} {relation} contra {defenseAffinities} ({FormatMultiplier(multiplier)}).",
                $"{attackAffinity} {relation} against {defenseAffinities} ({FormatMultiplier(multiplier)}).");
        }

        if (string.Equals(modifier.Label, "critical.multiplier", StringComparison.OrdinalIgnoreCase))
        {
            return Localized(locale, $"Golpe crítico ({FormatMultiplier(modifier.Operand ?? modifier.ResultValue)}).", $"Critical hit ({FormatMultiplier(modifier.Operand ?? modifier.ResultValue)}).");
        }

        if (string.Equals(modifier.Label, "same-affinity.multiplier", StringComparison.OrdinalIgnoreCase))
        {
            var attacker = NameOfCombatant(session, state, calculation.SubjectId, locale);
            var multiplier = FormatMultiplier(modifier.Operand ?? modifier.ResultValue);
            return Localized(
                locale,
                $"{attacker} usa una técnica de su mismo tipo ({multiplier}).",
                $"{attacker} uses a technique of its own type ({multiplier}).");
        }

        return null;
    }

    private static string AttackAffinityName(LoadedPackSession session, string? techniqueId, string? locale)
    {
        if (string.IsNullOrWhiteSpace(techniqueId)
            || !session.Pack.Ruleset.TryGetTechnique(techniqueId, out var technique)
            || string.IsNullOrWhiteSpace(technique.AffinityId))
        {
            return Localized(locale, "La afinidad", "The affinity");
        }

        return session.Pack.Ruleset.FindAffinity(technique.AffinityId)?.GetDisplayName(locale)
               ?? technique.AffinityId;
    }

    private static string DefenseAffinityNames(
        LoadedPackSession session,
        BattleState state,
        string? combatantId,
        IReadOnlyCollection<string>? affinityIds,
        string? locale)
    {
        if (affinityIds is { Count: > 0 })
        {
            return JoinAffinityNames(session, affinityIds, locale);
        }

        if (string.IsNullOrWhiteSpace(combatantId))
        {
            return Localized(locale, "el objetivo", "the target");
        }

        var combatant = state.Combatants.FirstOrDefault(x =>
            string.Equals(x.Id, combatantId, StringComparison.OrdinalIgnoreCase));
        if (combatant is null || combatant.AffinityIds.Count == 0)
        {
            return Localized(locale, "el objetivo", "the target");
        }

        return JoinAffinityNames(session, combatant.AffinityIds, locale);
    }

    private static string JoinAffinityNames(
        LoadedPackSession session,
        IEnumerable<string> affinityIds,
        string? locale)
    {
        return string.Join(
            ", ",
            affinityIds.Select(id => session.Pack.Ruleset.FindAffinity(id)?.GetDisplayName(locale) ?? id));
    }

    private static string? DamageCallout(TurnResult result, BattleEvent battleEvent, string? locale)
    {
        var calculation = result.Calculations.FirstOrDefault(calculation =>
            calculation.Kind == CalculationKind.Damage
            && MatchesOptionalId(calculation.TargetId, battleEvent.SubjectId)
            && MatchesOptionalId(calculation.SourceId, battleEvent.SourceId));
        if (calculation is null)
        {
            return null;
        }

        if (calculation.Modifiers.Any(x => string.Equals(x.Label, "critical.multiplier", StringComparison.OrdinalIgnoreCase)))
        {
            return Localized(locale, "¡Golpe crítico!", "Critical hit!");
        }

        var affinity = calculation.Modifiers.FirstOrDefault(x =>
            string.Equals(x.Label, "affinity.multiplier", StringComparison.OrdinalIgnoreCase));
        var multiplier = affinity?.Operand ?? affinity?.ResultValue;
        return multiplier switch
        {
            0m => Localized(locale, "No tiene efecto.", "It has no effect."),
            < 1m => Localized(locale, "No es muy eficaz.", "It's not very effective."),
            > 1m => Localized(locale, "¡Es muy eficaz!", "It's super effective!"),
            _ => null,
        };
    }

    private static string? FailureText(
        LoadedPackSession session,
        BattleEvent battleEvent,
        string subject,
        string target,
        string technique,
        string token,
        string trait,
        int value,
        string? locale)
    {
        if (string.Equals(battleEvent.DetailId, "resource.empty", StringComparison.OrdinalIgnoreCase))
        {
            return Localized(locale, $"{technique} no tiene usos disponibles.", $"{technique} has no uses left.");
        }

        var battleText = session.Pack.Presentation.BattleText;
        if (!string.IsNullOrWhiteSpace(battleEvent.DetailId)
            && battleText?.Failures.TryGetValue(battleEvent.DetailId, out var failureText) == true
            && ResolveLocalized(failureText, locale) is { } failureTemplate)
        {
            return Render(failureTemplate, subject, target, technique, token, trait, value);
        }

        return TokenText(session, battleEvent.DetailId, x => x.Blocked, subject, target, technique, token, trait, value, locale);
    }

    private static string? TokenText(
        LoadedPackSession session,
        string? tokenId,
        Func<BattleTokenTextDefinition, IReadOnlyDictionary<string, string>> select,
        string subject,
        string target,
        string technique,
        string token,
        string trait,
        int value,
        string? locale)
    {
        if (string.IsNullOrWhiteSpace(tokenId)
            || session.Pack.Presentation.BattleText is not { } battleText
            || !battleText.Tokens.TryGetValue(tokenId, out var text))
        {
            return null;
        }

        if (ResolveLocalized(select(text), locale) is not { } template)
        {
            return null;
        }

        return Render(template, subject, target, technique, token, trait, value);
    }

    private static string? TraitText(
        LoadedPackSession session,
        string? traitId,
        Func<BattleTraitTextDefinition, IReadOnlyDictionary<string, string>> select,
        string subject,
        string target,
        string technique,
        string token,
        string trait,
        int value,
        string? locale)
    {
        if (string.IsNullOrWhiteSpace(traitId)
            || session.Pack.Presentation.BattleText is not { } battleText
            || !battleText.Traits.TryGetValue(traitId, out var text))
        {
            return null;
        }

        if (ResolveLocalized(select(text), locale) is not { } template)
        {
            return null;
        }

        return Render(template, subject, target, technique, token, trait, value);
    }

    private static string Render(
        string template,
        string subject,
        string target,
        string technique,
        string token,
        string trait,
        int value)
    {
        return template
            .Replace("{subject}", subject, StringComparison.Ordinal)
            .Replace("{target}", target, StringComparison.Ordinal)
            .Replace("{technique}", technique, StringComparison.Ordinal)
            .Replace("{token}", token, StringComparison.Ordinal)
            .Replace("{trait}", trait, StringComparison.Ordinal)
            .Replace("{value}", value.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    private static string? ResolveLocalized(IReadOnlyDictionary<string, string> values, string? locale)
    {
        if (!string.IsNullOrWhiteSpace(locale))
        {
            if (values.TryGetValue(locale, out var exact) && !string.IsNullOrWhiteSpace(exact))
            {
                return exact;
            }

            var neutral = locale.Split('-', '_')[0];
            if (values.TryGetValue(neutral, out var neutralValue) && !string.IsNullOrWhiteSpace(neutralValue))
            {
                return neutralValue;
            }
        }

        if (values.TryGetValue("en", out var english) && !string.IsNullOrWhiteSpace(english))
        {
            return english;
        }

        return values.Values.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
    }

    private static string NameOfCombatant(
        LoadedPackSession session,
        BattleState state,
        string? battleId,
        string? locale)
    {
        if (string.IsNullOrWhiteSpace(battleId))
        {
            return Localized(locale, "Alguien", "Someone");
        }

        var combatant = state.Combatants.FirstOrDefault(x =>
            string.Equals(x.Id, battleId, StringComparison.OrdinalIgnoreCase));
        if (combatant is null)
        {
            return Localized(locale, "Alguien", "Someone");
        }

        return session.Pack.Ruleset.GetCombatantArchetype(combatant.ArchetypeId).GetDisplayName(locale);
    }

    private static string NameOfTechnique(LoadedPackSession session, string? techniqueId, string? locale)
    {
        if (string.IsNullOrWhiteSpace(techniqueId))
        {
            return Localized(locale, "una acción", "an action");
        }

        return session.Pack.Ruleset.TryGetTechnique(techniqueId, out var definition)
            ? definition.GetDisplayName(locale)
            : Localized(locale, "una acción", "an action");
    }

    private static string NameOfToken(LoadedPackSession session, string? tokenId, string? locale)
    {
        if (string.IsNullOrWhiteSpace(tokenId))
        {
            return Localized(locale, "un estado", "a status condition");
        }

        var token = session.Pack.Ruleset.FindToken(tokenId);
        if (token is null || token.DisplayNames.Count == 0)
        {
            return Localized(locale, "un estado", "a status condition");
        }

        return token.GetDisplayName(locale);
    }

    private static string NameOfTrait(LoadedPackSession session, string? traitId, string? locale)
    {
        if (string.IsNullOrWhiteSpace(traitId))
        {
            return Localized(locale, "un rasgo", "a trait");
        }

        var trait = session.Pack.Ruleset.FindTrait(traitId);
        if (trait is null || trait.DisplayNames.Count == 0)
        {
            return Localized(locale, "un rasgo", "a trait");
        }

        return trait.GetDisplayName(locale);
    }

    private static string Localized(string? locale, string spanish, string english)
    {
        return IsSpanish(locale) ? spanish : english;
    }

    private static bool IsSpanish(string? locale)
    {
        return locale?.StartsWith("es", StringComparison.OrdinalIgnoreCase) == true;
    }

    private static BattleNarrationKind KindFor(BattleEventKind eventKind)
    {
        return eventKind switch
        {
            BattleEventKind.TechniqueUsed or BattleEventKind.ResourceFallbackUsed => BattleNarrationKind.Action,
            BattleEventKind.DamageApplied or BattleEventKind.HealingApplied or BattleEventKind.CombatantDefeated => BattleNarrationKind.Result,
            BattleEventKind.TechniqueMissed or BattleEventKind.TechniqueHadNoEffect or BattleEventKind.ActionFailed or BattleEventKind.ChanceFailed or BattleEventKind.TokenApplicationBlocked => BattleNarrationKind.Problem,
            BattleEventKind.CombatantSwitched or BattleEventKind.TokenApplied or BattleEventKind.TokenCleared or BattleEventKind.StatStageChanged => BattleNarrationKind.State,
            BattleEventKind.TraitActivated => BattleNarrationKind.Trait,
            _ => BattleNarrationKind.Info,
        };
    }

    private static string StatStageText(string? statId, string subject, int delta, string? locale)
    {
        var stat = string.IsNullOrWhiteSpace(statId)
            ? Localized(locale, "estadística", "stat")
            : BattleStatStageText.NarrativeName(statId, locale);
        var amount = Math.Abs(delta);
        var unit = Localized(
            locale,
            amount == 1 ? "nivel" : "niveles",
            amount == 1 ? "stage" : "stages");

        return delta > 0
            ? Localized(locale, $"{subject} aumenta su {stat} en {amount} {unit}.", $"{subject} raises its {stat} by {amount} {unit}.")
            : Localized(locale, $"{subject} reduce su {stat} en {amount} {unit}.", $"{subject} lowers its {stat} by {amount} {unit}.");
    }

    private static int CalculateReadDelay(
        string text,
        string? explanation,
        BattleNarrationKind kind,
        BattleEventKind eventKind)
    {
        var characterCount = text.Length + (explanation?.Length ?? 0);
        var calculated = 900 + (characterCount * 22);
        var minimum = kind is BattleNarrationKind.Problem or BattleNarrationKind.State or BattleNarrationKind.Trait
                      || eventKind == BattleEventKind.CombatantDefeated
            ? 1800
            : 1200;

        return Math.Clamp(Math.Max(minimum, calculated), minimum, 3200);
    }

    private static bool MatchesOptionalId(string? value, string? expected)
    {
        return string.IsNullOrWhiteSpace(expected)
               || string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatMultiplier(decimal multiplier)
    {
        return $"x{FormatNumber(multiplier)}";
    }

    private static string FormatNumber(decimal value)
    {
        return value % 1m == 0
            ? ((int)value).ToString(CultureInfo.InvariantCulture)
            : value.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private static string HumanizeId(string value)
    {
        return value.Replace('.', ' ').Replace('-', ' ').Replace('_', ' ');
    }
}
