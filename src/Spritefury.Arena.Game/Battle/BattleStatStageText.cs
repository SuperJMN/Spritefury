namespace Spritefury.Arena.Game.Battle;

internal static class BattleStatStageText
{
    public static string DisplayName(string statId, string? locale)
    {
        var normalized = NormalizeStatId(statId);
        if (locale?.StartsWith("es", StringComparison.OrdinalIgnoreCase) == true)
        {
            return normalized switch
            {
                "attack" => "Atq.",
                "defense" => "Def.",
                "specialattack" => "Atq. Sp.",
                "specialdefense" => "Def. Sp.",
                "speed" => "Vel.",
                "accuracy" => "Prec.",
                "evasion" => "Evas.",
                _ => HumanizeStatId(statId),
            };
        }

        return normalized switch
        {
            "attack" => "Atk",
            "defense" => "Def",
            "specialattack" => "Sp. Atk",
            "specialdefense" => "Sp. Def",
            "speed" => "Spe",
            "accuracy" => "Acc",
            "evasion" => "Eva",
            _ => HumanizeStatId(statId),
        };
    }

    public static string DisplayText(string statId, int stage, string? locale)
    {
        return $"{DisplayName(statId, locale)} {FormatStage(stage)}";
    }

    public static string NarrativeName(string statId, string? locale)
    {
        var normalized = NormalizeStatId(statId);
        if (locale?.StartsWith("es", StringComparison.OrdinalIgnoreCase) == true)
        {
            return normalized switch
            {
                "attack" => "ataque",
                "defense" => "defensa",
                "specialattack" => "ataque especial",
                "specialdefense" => "defensa especial",
                "speed" => "velocidad",
                "accuracy" => "precisión",
                "evasion" => "evasión",
                _ => HumanizeNarrativeStatId(statId),
            };
        }

        return normalized switch
        {
            "attack" => "attack",
            "defense" => "defense",
            "specialattack" => "special attack",
            "specialdefense" => "special defense",
            "speed" => "speed",
            "accuracy" => "accuracy",
            "evasion" => "evasion",
            _ => HumanizeNarrativeStatId(statId),
        };
    }

    public static string DetailName(string statId, string? locale)
    {
        var name = NarrativeName(statId, locale);
        return name.Length == 0
            ? name
            : string.Concat(char.ToUpperInvariant(name[0]), name.Length > 1 ? name[1..] : string.Empty);
    }

    public static int Order(string statId)
    {
        return NormalizeStatId(statId) switch
        {
            "attack" => 10,
            "defense" => 20,
            "specialattack" => 30,
            "specialdefense" => 40,
            "speed" => 50,
            "accuracy" => 60,
            "evasion" => 70,
            _ => 100,
        };
    }

    private static string FormatStage(int stage)
    {
        return stage > 0 ? $"+{stage}" : stage.ToString();
    }

    private static string NormalizeStatId(string statId)
    {
        return statId.Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace("_", string.Empty, StringComparison.Ordinal)
            .ToLowerInvariant();
    }

    private static string HumanizeStatId(string statId)
    {
        var words = statId
            .Replace('-', ' ')
            .Replace('_', ' ')
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(SplitCamelCase)
            .Select(Capitalize);

        return string.Join(" ", words);
    }

    private static string HumanizeNarrativeStatId(string statId)
    {
        return HumanizeStatId(statId).ToLowerInvariant();
    }

    private static IEnumerable<string> SplitCamelCase(string word)
    {
        if (word.Length == 0)
        {
            yield break;
        }

        var start = 0;
        for (var index = 1; index < word.Length; index++)
        {
            if (char.IsUpper(word[index]) && !char.IsUpper(word[index - 1]))
            {
                yield return word[start..index];
                start = index;
            }
        }

        yield return word[start..];
    }

    private static string Capitalize(string word)
    {
        return word.Length == 0
            ? word
            : string.Concat(char.ToUpperInvariant(word[0]), word.Length > 1 ? word[1..] : string.Empty);
    }
}
