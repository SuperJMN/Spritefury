using SuppaBattle.Core;

namespace Spritefury.Arena.Game.Tower;

public enum MasteryFeedbackLevel
{
    Off,
    Reduced,
    Standard,
    Enhanced,
}

public enum TowerMasteryVisualArchetype
{
    Balanced,
    Precise,
    Heavy,
}

public sealed record TowerMasteryVisualProfile(
    int MasteryPoints,
    int VisualRank,
    int PotentialRank,
    int BaseBst,
    int EffectiveBst,
    double Tuneability,
    string AuraColor,
    bool ShowsBadge,
    bool ShowsRing,
    bool ShowsAura,
    TowerMasteryVisualArchetype Archetype = TowerMasteryVisualArchetype.Balanced,
    double VisualIntensity = 1.0)
{
    public string BadgeText => $"M{VisualRank}";

    public int BstBonus => Math.Max(0, EffectiveBst - BaseBst);
}

public sealed record TowerMasteryStatComparison(
    string StatId,
    int BaseValue,
    int EffectiveValue)
{
    public int Bonus => EffectiveValue - BaseValue;
}

public sealed record TowerMasteryMemberSummary(
    string ArchetypeId,
    string CombatantName,
    int MasteryPoints,
    int PotentialRank,
    int? NextPotentialThreshold,
    int PointsToNextPotentialRank,
    int VisualRank,
    int BaseBst,
    int EffectiveBst,
    IReadOnlyList<TowerMasteryStatComparison> Stats,
    TowerMasteryVisualProfile VisualProfile)
{
    public int BstBonus => Math.Max(0, EffectiveBst - BaseBst);

    public bool IsMaxPotentialRank => PotentialRank >= TowerPotentialCalculator.MaxPotentialRank;
}

public sealed record TowerMasteryProgression(
    string ArchetypeId,
    string CombatantName,
    int PreviousMasteryPoints,
    int NewMasteryPoints,
    int PreviousPotentialRank,
    int NewPotentialRank,
    int PreviousVisualRank,
    int NewVisualRank,
    int BaseBst,
    int EffectiveBst,
    string? UnlockedTechniqueId = null,
    string? UnlockedTechniqueName = null,
    bool AutoEquipped = false)
{
    public bool PotentialRankIncreased => NewPotentialRank > PreviousPotentialRank;

    public bool VisualRankIncreased => NewVisualRank > PreviousVisualRank;

    public bool HasTechniqueUnlock => !string.IsNullOrWhiteSpace(UnlockedTechniqueId);

    public int BstBonus => Math.Max(0, EffectiveBst - BaseBst);
}

public static class TowerMasteryFeedbackTuning
{
    public static bool AllowsMotion(MasteryFeedbackLevel level) =>
        level is MasteryFeedbackLevel.Standard or MasteryFeedbackLevel.Enhanced;

    public static double StaticIntensityMultiplier(MasteryFeedbackLevel level) => level switch
    {
        MasteryFeedbackLevel.Off => 0.0,
        MasteryFeedbackLevel.Reduced => 0.45,
        MasteryFeedbackLevel.Enhanced => 1.25,
        _ => 1.0,
    };

    public static double MotionIntensityMultiplier(MasteryFeedbackLevel level) => level switch
    {
        MasteryFeedbackLevel.Enhanced => 1.25,
        MasteryFeedbackLevel.Standard => 1.0,
        _ => 0.0,
    };
}

public static class TowerPotentialCalculator
{
    public const int TargetEffectiveBst = 600;
    public const int FullBoostBstFloor = 250;
    public const int MaxPotentialRank = 6;
    public const int MaxVisualRank = 10;

    private const double MinimumTuneability = 0.40;
    private const double MaximumTuneability = 1.35;

    private static readonly int[] PotentialThresholds = [0, 2, 5, 9, 14, 20, 28];
    private static readonly decimal[] PotentialMultipliers = [0m, 0.12m, 0.25m, 0.42m, 0.60m, 0.78m, 0.95m];
    private static readonly int[] VisualThresholds = [0, 1, 2, 4, 6, 9, 12, 16, 20, 24, 28];
    private static readonly string[] StandardSixStatKeys =
    [
        "hp",
        "attack",
        "defense",
        "specialAttack",
        "specialDefense",
        "speed",
    ];

    public static IReadOnlyList<int> PotentialRankThresholds => PotentialThresholds;

    public static IReadOnlyList<int> VisualRankThresholds => VisualThresholds;

    public static int GetPotentialRank(int masteryPoints)
    {
        var normalized = Math.Max(0, masteryPoints);
        var rank = 0;
        for (var i = 1; i < PotentialThresholds.Length; i++)
        {
            if (normalized < PotentialThresholds[i])
            {
                break;
            }

            rank = i;
        }

        return rank;
    }

    public static int GetPointsToNextPotentialRank(int masteryPoints)
    {
        var normalized = Math.Max(0, masteryPoints);
        var rank = GetPotentialRank(normalized);
        if (rank >= MaxPotentialRank)
        {
            return 0;
        }

        return Math.Max(0, PotentialThresholds[rank + 1] - normalized);
    }

    public static int? GetNextPotentialThreshold(int masteryPoints)
    {
        var rank = GetPotentialRank(masteryPoints);
        return rank >= MaxPotentialRank ? null : PotentialThresholds[rank + 1];
    }

    public static int GetMasteryPointsForPotentialRank(int rank) =>
        PotentialThresholds[Math.Clamp(rank, 0, MaxPotentialRank)];

    public static int GetVisualRank(int masteryPoints)
    {
        var normalized = Math.Max(0, masteryPoints);
        var rank = 0;
        for (var i = 1; i < VisualThresholds.Length; i++)
        {
            if (normalized < VisualThresholds[i])
            {
                break;
            }

            rank = i;
        }

        return rank;
    }

    public static int GetMasteryPointsForVisualRank(int rank) =>
        VisualThresholds[Math.Clamp(rank, 0, MaxVisualRank)];

    public static IReadOnlyDictionary<string, int> ExtractBaseStats(
        RulesetDefinition ruleset,
        CombatantArchetypeDefinition archetype)
    {
        ArgumentNullException.ThrowIfNull(ruleset);
        ArgumentNullException.ThrowIfNull(archetype);

        var levelStatIds = GetLevelStatIds(ruleset);
        var hasExplicitBaseStats = HasExplicitBaseStats(archetype);

        if (hasExplicitBaseStats)
        {
            var canonicalBaseKeys = CollectCanonicalStatKeys(ruleset.StatSchema, archetype.BaseStats, levelStatIds);
            var explicitStats = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var key in canonicalBaseKeys)
            {
                if (archetype.BaseStats.TryGetValue(key, out var value))
                {
                    explicitStats[key] = Math.Max(0, value);
                }
            }

            return OrderStats(explicitStats, ruleset.StatSchema);
        }

        var canonicalKeys = CollectCanonicalStatKeys(ruleset.StatSchema, archetype.Stats, levelStatIds);
        var rawStats = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in canonicalKeys)
        {
            if (archetype.Stats.TryGetValue(key, out var value))
            {
                rawStats[key] = Math.Max(0, value);
            }
        }

        // For preset-less combatants running inside a scaled StatDerivation ruleset,
        // invert the derivation formula from their fixed level stats so their effective BST lives on the same base scale.
        if (ruleset.StatDerivation is { } derivation && rawStats.Count > 0)
        {
            var baseLevel = ResolveArchetypeLevel(archetype, derivation);
            var inferred = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var (statId, derivedValue) in rawStats)
            {
                inferred[statId] = InvertDerivedStat(
                    derivedValue,
                    isHealth: string.Equals(statId, ruleset.StatSchema.Health, StringComparison.OrdinalIgnoreCase),
                    baseLevel,
                    derivation);
            }

            return OrderStats(inferred, ruleset.StatSchema);
        }

        return OrderStats(rawStats, ruleset.StatSchema);
    }

    public static int GetBst(IReadOnlyDictionary<string, int> stats)
    {
        ArgumentNullException.ThrowIfNull(stats);
        var sum = 0;
        foreach (var value in stats.Values)
        {
            sum += Math.Max(0, value);
        }

        return sum;
    }

    public static int CalculateBonusTotal(int baseBst, int potentialRank)
    {
        var clampedRank = Math.Clamp(potentialRank, 0, MaxPotentialRank);
        if (clampedRank == 0)
        {
            return 0;
        }

        var deficit = Math.Max(0, TargetEffectiveBst - Math.Max(0, baseBst));
        if (deficit == 0)
        {
            return 0;
        }

        var eligibility = Math.Clamp(
            (decimal)deficit / (TargetEffectiveBst - FullBoostBstFloor),
            0m,
            1m);
        var bonus = (int)Math.Floor(deficit * eligibility * PotentialMultipliers[clampedRank]);
        return Math.Min(bonus, deficit);
    }

    public static IReadOnlyDictionary<string, int> CalculateEffectiveBaseStats(
        IReadOnlyDictionary<string, int> baseStats,
        int masteryPoints)
    {
        ArgumentNullException.ThrowIfNull(baseStats);

        var rank = GetPotentialRank(masteryPoints);
        if (rank == 0 || baseStats.Count == 0)
        {
            return new Dictionary<string, int>(baseStats, StringComparer.OrdinalIgnoreCase);
        }

        var bonus = CalculateBonusTotal(GetBst(baseStats), rank);
        if (bonus <= 0)
        {
            return new Dictionary<string, int>(baseStats, StringComparer.OrdinalIgnoreCase);
        }

        var allocation = AllocateBonus(baseStats, bonus);
        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (statId, baseValue) in baseStats)
        {
            result[statId] = baseValue + allocation.GetValueOrDefault(statId, 0);
        }

        return result;
    }

    public static IReadOnlyDictionary<string, int> GetEffectiveBaseStats(
        RulesetDefinition ruleset,
        CombatantArchetypeDefinition archetype,
        int masteryPoints)
    {
        var baseStats = ExtractBaseStats(ruleset, archetype);
        return CalculateEffectiveBaseStats(baseStats, masteryPoints);
    }

    public static TowerMasteryVisualProfile CreateVisualProfile(
        RulesetDefinition ruleset,
        CombatantArchetypeDefinition archetype,
        int masteryPoints)
    {
        var baseStats = ExtractBaseStats(ruleset, archetype);
        var effectiveStats = CalculateEffectiveBaseStats(baseStats, masteryPoints);
        return CreateVisualProfile(GetBst(baseStats), GetBst(effectiveStats), masteryPoints);
    }

    public static TowerMasteryVisualProfile CreateVisualProfile(
        int baseBst,
        int effectiveBst,
        int masteryPoints)
    {
        var normalizedPoints = Math.Max(0, masteryPoints);
        var visualRank = GetVisualRank(normalizedPoints);
        var potentialRank = GetPotentialRank(normalizedPoints);
        var deficit = Math.Max(0, TargetEffectiveBst - Math.Max(0, baseBst));
        var eligibility = Math.Clamp((double)deficit / (TargetEffectiveBst - FullBoostBstFloor), 0.0, 1.0);
        var tuneability = Math.Clamp(0.55 + eligibility * 0.80, MinimumTuneability, MaximumTuneability);
        var archetype = ResolveVisualArchetype(tuneability, baseBst);
        var auraColor = ResolveAuraColor(tuneability, baseBst);
        var visualIntensity = ResolveVisualIntensity(visualRank, tuneability, baseBst, archetype);

        return new TowerMasteryVisualProfile(
            MasteryPoints: normalizedPoints,
            VisualRank: visualRank,
            PotentialRank: potentialRank,
            BaseBst: baseBst,
            EffectiveBst: Math.Max(baseBst, effectiveBst),
            Tuneability: tuneability,
            AuraColor: auraColor,
            ShowsBadge: visualRank >= 3,
            ShowsRing: visualRank >= 5,
            ShowsAura: visualRank >= 7,
            Archetype: archetype,
            VisualIntensity: visualIntensity);
    }

    private static IReadOnlyDictionary<string, int> AllocateBonus(
        IReadOnlyDictionary<string, int> baseStats,
        int bonus)
    {
        if (HasExactStandardSixStats(baseStats))
        {
            return AllocateStandardSix(baseStats, bonus);
        }

        return AllocateProportionally(baseStats, bonus);
    }

    private static bool HasExactStandardSixStats(IReadOnlyDictionary<string, int> baseStats) =>
        baseStats.Count == StandardSixStatKeys.Length
        && StandardSixStatKeys.All(baseStats.ContainsKey);

    private static IReadOnlyDictionary<string, int> AllocateStandardSix(
        IReadOnlyDictionary<string, int> baseStats,
        int bonus)
    {
        var physicalPrimary = baseStats["attack"] >= baseStats["specialAttack"];
        decimal[] weights = physicalPrimary
            ? [0.18m, 0.26m, 0.15m, 0.03m, 0.15m, 0.23m]
            : [0.18m, 0.03m, 0.15m, 0.26m, 0.15m, 0.23m];

        var shares = AllocateByWeights(weights, bonus);
        var allocation = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < StandardSixStatKeys.Length; i++)
        {
            allocation[StandardSixStatKeys[i]] = shares[i];
        }

        return allocation;
    }

    private static IReadOnlyDictionary<string, int> AllocateProportionally(
        IReadOnlyDictionary<string, int> baseStats,
        int bonus)
    {
        var keys = baseStats.Keys.ToArray();
        var total = keys.Sum(k => Math.Max(0, baseStats[k]));
        var weights = total > 0
            ? keys.Select(k => (decimal)Math.Max(0, baseStats[k]) / total).ToArray()
            : Enumerable.Repeat(1m / keys.Length, keys.Length).ToArray();

        var shares = AllocateByWeights(weights, bonus);
        var allocation = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < keys.Length; i++)
        {
            allocation[keys[i]] = shares[i];
        }

        return allocation;
    }

    private static int[] AllocateByWeights(decimal[] weights, int bonus)
    {
        var shares = weights
            .Select(weight =>
            {
                var raw = bonus * weight;
                var whole = (int)Math.Floor(raw);
                return (Whole: whole, Fraction: raw - whole);
            })
            .ToArray();

        var remaining = bonus - shares.Sum(x => x.Whole);
        foreach (var index in shares
                     .Select((share, index) => (share.Fraction, Index: index))
                     .OrderByDescending(x => x.Fraction)
                     .ThenBy(x => x.Index)
                     .Take(Math.Max(0, remaining))
                     .Select(x => x.Index))
        {
            shares[index].Whole++;
        }

        return shares.Select(x => x.Whole).ToArray();
    }

    private static HashSet<string> GetLevelStatIds(RulesetDefinition ruleset)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "level" };
        if (!string.IsNullOrWhiteSpace(ruleset.StatDerivation?.LevelStatId))
        {
            ids.Add(ruleset.StatDerivation.LevelStatId);
        }

        if (!string.IsNullOrWhiteSpace(ruleset.DamageModel.LevelStatId))
        {
            ids.Add(ruleset.DamageModel.LevelStatId);
        }

        return ids;
    }

    private static IReadOnlyList<string> CollectCanonicalStatKeys(
        StatSchema schema,
        IReadOnlyDictionary<string, int> stats,
        HashSet<string> levelStatIds)
    {
        var ordered = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(string? key)
        {
            if (string.IsNullOrWhiteSpace(key) || levelStatIds.Contains(key))
            {
                return;
            }

            if (stats.ContainsKey(key) && seen.Add(key))
            {
                ordered.Add(key);
            }
        }

        TryAdd(schema.Health);
        foreach (var key in schema.OffenseByCategory.Values)
        {
            TryAdd(key);
        }

        foreach (var key in schema.DefenseByCategory.Values)
        {
            TryAdd(key);
        }

        TryAdd(schema.Action);

        if (ordered.Count > 0)
        {
            return ordered;
        }

        foreach (var key in stats.Keys)
        {
            if (!levelStatIds.Contains(key) && seen.Add(key))
            {
                ordered.Add(key);
            }
        }

        return ordered;
    }

    private static IReadOnlyDictionary<string, int> OrderStats(
        IReadOnlyDictionary<string, int> stats,
        StatSchema schema)
    {
        var ordered = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (HasExactStandardSixStats(stats))
        {
            foreach (var key in StandardSixStatKeys)
            {
                ordered[key] = stats[key];
            }

            return ordered;
        }

        void TryAdd(string? key)
        {
            if (!string.IsNullOrWhiteSpace(key) && stats.TryGetValue(key, out var val) && !ordered.ContainsKey(key))
            {
                ordered[key] = val;
            }
        }

        TryAdd(schema.Health);
        foreach (var key in schema.OffenseByCategory.Values)
        {
            TryAdd(key);
        }

        foreach (var key in schema.DefenseByCategory.Values)
        {
            TryAdd(key);
        }

        TryAdd(schema.Action);
        foreach (var (key, val) in stats)
        {
            ordered.TryAdd(key, val);
        }

        return ordered;
    }

    internal static bool HasExplicitBaseStats(CombatantArchetypeDefinition archetype)
    {
        if (archetype.BaseStats.Count == 0 || ReferenceEquals(archetype.BaseStats, archetype.Stats))
        {
            return false;
        }

        if (archetype.BaseStats.Count != archetype.Stats.Count)
        {
            return true;
        }

        foreach (var (key, value) in archetype.BaseStats)
        {
            if (!archetype.Stats.TryGetValue(key, out var statValue) || statValue != value)
            {
                return true;
            }
        }

        return false;
    }

    internal static int ResolveArchetypeLevel(
        CombatantArchetypeDefinition archetype,
        StatDerivationDefinition derivation)
    {
        if (archetype.Stats.TryGetValue(derivation.LevelStatId, out var existingLevel) && existingLevel > 0)
        {
            return existingLevel;
        }

        if (archetype.Stats.TryGetValue("level", out var genericLevel) && genericLevel > 0)
        {
            return genericLevel;
        }

        return derivation.DefaultLevel;
    }

    private static int InvertDerivedStat(
        int derivedValue,
        bool isHealth,
        int level,
        StatDerivationDefinition derivation)
    {
        var effectiveLevel = Math.Max(1, level);
        var raw = isHealth
            ? derivedValue - effectiveLevel - derivation.HealthLevelBonus
            : derivedValue - derivation.OtherStatBonus;
        var scaled = raw * (double)derivation.ScaleDivisor / effectiveLevel;
        var baseEstimate = (scaled - derivation.DefaultIndividualValue) / 2.0;
        return Math.Max(1, (int)Math.Round(baseEstimate, MidpointRounding.AwayFromZero));
    }

    private static TowerMasteryVisualArchetype ResolveVisualArchetype(double tuneability, int baseBst)
    {
        if (tuneability >= 1.10)
        {
            return TowerMasteryVisualArchetype.Precise;
        }

        if (tuneability <= 0.75 || baseBst >= 500)
        {
            return TowerMasteryVisualArchetype.Heavy;
        }

        return TowerMasteryVisualArchetype.Balanced;
    }

    private static string ResolveAuraColor(double tuneability, int baseBst)
    {
        if (tuneability >= 1.10)
        {
            return "#8DEEFF";
        }

        if (tuneability <= 0.75)
        {
            return "#E7B66F";
        }

        return baseBst >= 500 ? "#F4D35E" : "#FFF1A8";
    }

    private static double ResolveVisualIntensity(
        int visualRank,
        double tuneability,
        int baseBst,
        TowerMasteryVisualArchetype archetype)
    {
        var mastery = 0.48 + visualRank * 0.055;
        var tuneabilityBoost = (tuneability - 1.0) * 0.24;
        var underdogBoost = baseBst < 350 ? 0.08 : 0.0;
        var heavyPenalty = archetype == TowerMasteryVisualArchetype.Heavy ? -0.08 : 0.0;

        return Math.Clamp(mastery + tuneabilityBoost + underdogBoost + heavyPenalty, 0.35, 1.28);
    }
}

public static class TowerMasteryService
{
    public const int TechniqueUnlockInterval = 2;

    public static TowerMasteryVisualProfile CreateVisualProfile(
        RulesetDefinition ruleset,
        BattleTeamMemberSetup member)
    {
        ArgumentNullException.ThrowIfNull(ruleset);
        ArgumentNullException.ThrowIfNull(member);

        var archetype = ruleset.GetCombatantArchetype(member.ArchetypeId);
        return TowerPotentialCalculator.CreateVisualProfile(ruleset, archetype, member.MasteryPoints);
    }

    public static TowerMasteryMemberSummary GetMemberSummary(
        TowerRunState run,
        BattleTeamMemberSetup member)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(member);

        var ruleset = run.Session.Pack.Ruleset;
        var archetype = ruleset.GetCombatantArchetype(member.ArchetypeId);
        var combatantName = archetype.GetDisplayName(run.Session.Locale);
        var baseStats = TowerPotentialCalculator.ExtractBaseStats(ruleset, archetype);
        var effectiveStats = TowerPotentialCalculator.CalculateEffectiveBaseStats(baseStats, member.MasteryPoints);
        var baseBst = TowerPotentialCalculator.GetBst(baseStats);
        var effectiveBst = TowerPotentialCalculator.GetBst(effectiveStats);
        var profile = TowerPotentialCalculator.CreateVisualProfile(baseBst, effectiveBst, member.MasteryPoints);

        var comparisons = baseStats
            .Select(kv => new TowerMasteryStatComparison(
                kv.Key,
                kv.Value,
                effectiveStats.GetValueOrDefault(kv.Key, kv.Value)))
            .ToArray();

        return new TowerMasteryMemberSummary(
            member.ArchetypeId,
            combatantName,
            member.MasteryPoints,
            profile.PotentialRank,
            TowerPotentialCalculator.GetNextPotentialThreshold(member.MasteryPoints),
            TowerPotentialCalculator.GetPointsToNextPotentialRank(member.MasteryPoints),
            profile.VisualRank,
            baseBst,
            effectiveBst,
            comparisons,
            profile);
    }

    internal static (BattleTeamSetup UpdatedTeam, IReadOnlyList<TowerMasteryProgression> Progressions) ApplyVictoryProgression(
        TowerRunState run,
        TowerBattleSummary summary)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(summary);

        if (summary.Outcome != TowerBattleOutcome.Victory || summary.Participants.Count == 0)
        {
            return (run.PlayerTeam, []);
        }

        var contributingArchetypeIds = summary.PlayerParticipants
            .Where(p => p.Contributed)
            .Select(p => p.ArchetypeId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (contributingArchetypeIds.Count == 0)
        {
            return (run.PlayerTeam, []);
        }

        var ruleset = run.Session.Pack.Ruleset;
        var updatedMembers = new List<BattleTeamMemberSetup>(run.PlayerTeam.Members.Count);
        var progressions = new List<TowerMasteryProgression>();

        foreach (var member in run.PlayerTeam.Members)
        {
            if (!contributingArchetypeIds.Contains(member.ArchetypeId))
            {
                updatedMembers.Add(member);
                continue;
            }

            var archetype = ruleset.GetCombatantArchetype(member.ArchetypeId);
            var combatantName = archetype.GetDisplayName(run.Session.Locale);
            var previousMastery = member.MasteryPoints;
            var newMastery = previousMastery + 1;
            var previousPotentialRank = TowerPotentialCalculator.GetPotentialRank(previousMastery);
            var newPotentialRank = TowerPotentialCalculator.GetPotentialRank(newMastery);
            var previousVisualRank = TowerPotentialCalculator.GetVisualRank(previousMastery);
            var newVisualRank = TowerPotentialCalculator.GetVisualRank(newMastery);

            var baseStats = TowerPotentialCalculator.ExtractBaseStats(ruleset, archetype);
            var effectiveStats = TowerPotentialCalculator.CalculateEffectiveBaseStats(baseStats, newMastery);
            var baseBst = TowerPotentialCalculator.GetBst(baseStats);
            var effectiveBst = TowerPotentialCalculator.GetBst(effectiveStats);

            var selectedTechniques = member.SelectedTechniqueIds;
            var unlockedTechniques = member.UnlockedTechniqueIds;
            string? unlockedTechniqueId = null;
            string? unlockedTechniqueName = null;
            var autoEquipped = false;

            if (newMastery % TechniqueUnlockInterval == 0)
            {
                var nextTechniqueId = PickNextMasteryTechnique(run, member, archetype);
                if (!string.IsNullOrWhiteSpace(nextTechniqueId)
                    && ruleset.TryGetTechnique(nextTechniqueId, out var unlockedTech))
                {
                    unlockedTechniqueId = nextTechniqueId;
                    unlockedTechniqueName = unlockedTech.GetDisplayName(run.Session.Locale);

                    var currentEquipped = TowerShopService.GetSelectedTechniqueIds(run, member);
                    if (currentEquipped.Count < TowerShopService.MaxEquippedTechniques)
                    {
                        selectedTechniques = currentEquipped
                            .Append(nextTechniqueId)
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .ToArray();
                        autoEquipped = true;
                    }
                    else
                    {
                        unlockedTechniques = unlockedTechniques
                            .Append(nextTechniqueId)
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .ToArray();
                    }
                }
            }

            updatedMembers.Add(new BattleTeamMemberSetup(
                member.ArchetypeId,
                member.PresetId,
                member.LevelOverride,
                selectedTechniques,
                newMastery,
                unlockedTechniques));

            progressions.Add(new TowerMasteryProgression(
                member.ArchetypeId,
                combatantName,
                previousMastery,
                newMastery,
                previousPotentialRank,
                newPotentialRank,
                previousVisualRank,
                newVisualRank,
                baseBst,
                effectiveBst,
                unlockedTechniqueId,
                unlockedTechniqueName,
                autoEquipped));
        }

        var updatedTeam = new BattleTeamSetup(
            run.PlayerTeam.SideId,
            updatedMembers,
            run.PlayerTeam.InitialArchetypeId);

        return (updatedTeam, progressions);
    }

    private static string? PickNextMasteryTechnique(
        TowerRunState run,
        BattleTeamMemberSetup member,
        CombatantArchetypeDefinition archetype)
    {
        var ruleset = run.Session.Pack.Ruleset;
        var equippedIds = TowerShopService.GetSelectedTechniqueIds(run, member);
        var excluded = equippedIds
            .Concat(member.UnlockedTechniqueIds)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var knownTechniques = equippedIds
            .Concat(member.UnlockedTechniqueIds)
            .Select(id => ruleset.TryGetTechnique(id, out var technique) ? technique : null)
            .OfType<TechniqueDefinition>()
            .ToArray();

        var pool = archetype.TechniquePoolIds.Count > 0
            ? archetype.TechniquePoolIds
            : archetype.TechniqueIds;

        return pool
            .Where(id => !excluded.Contains(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(id => ruleset.TryGetTechnique(id, out var candidate)
                                  && !TowerShopService.IsStrictlyObsolete(candidate, knownTechniques));
    }
}
