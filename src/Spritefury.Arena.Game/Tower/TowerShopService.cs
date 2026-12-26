using SuppaBattle.Core;

namespace Spritefury.Arena.Game.Tower;

public enum TowerShopOfferKind
{
    LevelUp,
    TeachTechnique,
}

public sealed record TowerShopOffer(
    string Id,
    TowerShopOfferKind Kind,
    string ArchetypeId,
    string CombatantName,
    int Cost,
    int? CurrentLevel = null,
    int? NextLevel = null,
    string? TechniqueId = null,
    string? TechniqueName = null,
    bool IsMasteryUnlock = false);

public sealed record TowerShopPurchase(TowerRunState Run, TowerShopOffer Offer);

public static class TowerShopService
{
    public const int LevelUpCost = 14;
    public const int TeachTechniqueCost = 35;
    public const int LevelUpAmount = 2;
    public const int MaxLevel = 100;
    public const int MaxEquippedTechniques = 4;

    public static IReadOnlyList<TowerShopOffer> GetOffers(TowerRunState run)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (run.IsCompleted)
        {
            return [];
        }

        var offers = new List<TowerShopOffer>();
        foreach (var member in run.PlayerTeam.Members)
        {
            var archetype = run.Session.Pack.Ruleset.GetCombatantArchetype(member.ArchetypeId);
            var combatantName = archetype.GetDisplayName(run.Session.Locale);
            if (CanLevelUp(run, member) && GetCurrentLevel(run, member) is { } currentLevel)
            {
                offers.Add(new TowerShopOffer(
                    $"level:{member.ArchetypeId}",
                    TowerShopOfferKind.LevelUp,
                    member.ArchetypeId,
                    combatantName,
                    LevelUpCost,
                    currentLevel,
                    Math.Min(MaxLevel, currentLevel + LevelUpAmount)));
            }

            var unlockedSet = member.UnlockedTechniqueIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var teachable = GetTeachableTechniqueIds(run, member, archetype)
                .OrderByDescending(id => unlockedSet.Contains(id))
                .ToArray();
            foreach (var techniqueId in teachable)
            {
                var technique = run.Session.Pack.Ruleset.GetTechnique(techniqueId);
                var isMasteryUnlock = unlockedSet.Contains(techniqueId);
                offers.Add(new TowerShopOffer(
                    $"technique:{member.ArchetypeId}:{techniqueId}",
                    TowerShopOfferKind.TeachTechnique,
                    member.ArchetypeId,
                    combatantName,
                    isMasteryUnlock ? 0 : TeachTechniqueCost,
                    TechniqueId: techniqueId,
                    TechniqueName: technique.GetDisplayName(run.Session.Locale),
                    IsMasteryUnlock: isMasteryUnlock));
            }
        }

        return offers;
    }

    public static bool CanPurchase(TowerRunState run, TowerShopOffer offer)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(offer);
        return run.Coins >= offer.Cost
               && GetOffers(run).Any(x => string.Equals(x.Id, offer.Id, StringComparison.OrdinalIgnoreCase));
    }

    public static bool RequiresTechniqueReplacement(TowerRunState run, TowerShopOffer offer)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(offer);
        if (offer.Kind != TowerShopOfferKind.TeachTechnique)
        {
            return false;
        }

        var member = run.PlayerTeam.Members.FirstOrDefault(x =>
            string.Equals(x.ArchetypeId, offer.ArchetypeId, StringComparison.OrdinalIgnoreCase));
        return member is not null && GetSelectedTechniqueIds(run, member).Count >= MaxEquippedTechniques;
    }

    public static TowerShopPurchase Purchase(
        TowerRunState run,
        TowerShopOffer offer,
        string? replaceTechniqueId = null)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(offer);

        var currentOffer = GetOffers(run)
            .FirstOrDefault(x => string.Equals(x.Id, offer.Id, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Tower shop offer '{offer.Id}' is no longer available.");
        if (run.Coins < currentOffer.Cost)
        {
            throw new InvalidOperationException($"Not enough coins. Have {run.Coins}, need {currentOffer.Cost}.");
        }

        var updatedRun = currentOffer.Kind switch
        {
            TowerShopOfferKind.LevelUp => ApplyLevelUp(run, currentOffer),
            TowerShopOfferKind.TeachTechnique => ApplyTechnique(run, currentOffer, replaceTechniqueId),
            _ => throw new ArgumentOutOfRangeException(nameof(offer), offer.Kind, "Unsupported tower shop offer."),
        };

        return new TowerShopPurchase(updatedRun with { Coins = updatedRun.Coins - currentOffer.Cost }, currentOffer);
    }

    public static int? GetCurrentLevel(TowerRunState run, BattleTeamMemberSetup member)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(member);

        if (member.LevelOverride is { } levelOverride)
        {
            return levelOverride;
        }

        var ruleset = run.Session.Pack.Ruleset;
        var archetype = ruleset.GetCombatantArchetype(member.ArchetypeId);
        if (member.PresetId is not null
            && archetype.Presets.FirstOrDefault(x => string.Equals(x.Id, member.PresetId, StringComparison.OrdinalIgnoreCase)) is { Level: { } presetLevel })
        {
            return presetLevel;
        }

        var levelStatId = ruleset.StatDerivation?.LevelStatId ?? "level";
        if (archetype.Stats.TryGetValue(levelStatId, out var statLevel))
        {
            return statLevel;
        }

        return ruleset.StatDerivation?.DefaultLevel;
    }

    public static IReadOnlyList<string> GetSelectedTechniqueIds(TowerRunState run, BattleTeamMemberSetup member)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(member);
        if (member.SelectedTechniqueIds.Count > 0)
        {
            return member.SelectedTechniqueIds;
        }

        var archetype = run.Session.Pack.Ruleset.GetCombatantArchetype(member.ArchetypeId);
        if (member.PresetId is not null
            && archetype.Presets.FirstOrDefault(x => string.Equals(x.Id, member.PresetId, StringComparison.OrdinalIgnoreCase)) is { } preset)
        {
            return preset.TechniqueIds;
        }

        return archetype.TechniqueIds;
    }

    private static bool CanLevelUp(TowerRunState run, BattleTeamMemberSetup member)
    {
        return GetCurrentLevel(run, member) is { } level
               && level < MaxLevel;
    }

    private static IReadOnlyList<string> GetTeachableTechniqueIds(
        TowerRunState run,
        BattleTeamMemberSetup member,
        CombatantArchetypeDefinition archetype)
    {
        var ruleset = run.Session.Pack.Ruleset;
        var activeIds = GetSelectedTechniqueIds(run, member);
        var active = activeIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var knownTechniques = activeIds
            .Select(id => ruleset.TryGetTechnique(id, out var technique) ? technique : null)
            .OfType<TechniqueDefinition>()
            .ToArray();
        var unlocked = member.UnlockedTechniqueIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pool = archetype.TechniquePoolIds.Count > 0
            ? archetype.TechniquePoolIds
            : archetype.TechniqueIds;

        return pool
            .Concat(member.UnlockedTechniqueIds)
            .Where(id => !active.Contains(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(id => ruleset.TryGetTechnique(id, out var candidate)
                         && (unlocked.Contains(id) || !IsStrictlyObsolete(candidate, knownTechniques)))
            .ToArray();
    }

    internal static bool IsStrictlyObsolete(
        TechniqueDefinition candidate,
        IReadOnlyList<TechniqueDefinition> knownTechniques)
    {
        if (!candidate.DealsDamage)
        {
            return false;
        }

        return knownTechniques.Any(known => StrictlyDominates(known, candidate));
    }

    private static bool StrictlyDominates(TechniqueDefinition known, TechniqueDefinition candidate)
    {
        if (!known.DealsDamage || !candidate.DealsDamage)
        {
            return false;
        }

        if (!string.Equals(known.AffinityId, candidate.AffinityId, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(known.CategoryId, candidate.CategoryId, StringComparison.OrdinalIgnoreCase)
            || known.Targeting != candidate.Targeting)
        {
            return false;
        }

        if (known.Power <= candidate.Power)
        {
            return false;
        }

        if (!known.BypassAccuracyCheck && (candidate.BypassAccuracyCheck || known.Accuracy < candidate.Accuracy))
        {
            return false;
        }

        if (known.Priority < candidate.Priority)
        {
            return false;
        }

        foreach (var (defenderAffinity, multiplier) in candidate.AffinityMultiplierOverrides)
        {
            if (!known.AffinityMultiplierOverrides.TryGetValue(defenderAffinity, out var knownMultiplier)
                || knownMultiplier < multiplier)
            {
                return false;
            }
        }

        if (HasUnsharedDrawback(known, candidate))
        {
            return false;
        }

        foreach (var effect in candidate.Effects)
        {
            if (IsDrawbackEffect(effect))
            {
                continue;
            }

            if (!EffectIsCoveredBy(known, effect))
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasUnsharedDrawback(TechniqueDefinition known, TechniqueDefinition candidate)
    {
        foreach (var effect in known.Effects)
        {
            if (!IsDrawbackEffect(effect))
            {
                continue;
            }

            var shared = candidate.Effects.Any(candidateEffect =>
                IsDrawbackEffect(candidateEffect)
                && candidateEffect.Kind == effect.Kind
                && candidateEffect.Target == effect.Target);
            if (!shared)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsDrawbackEffect(EffectAtom effect)
    {
        return effect.Kind switch
        {
            AtomKind.SelfFaint or AtomKind.QueueContinuation or AtomKind.FailAction
                or AtomKind.SetTechniqueLock or AtomKind.DamageAndFailAction => true,
            AtomKind.DealDamage when effect.Target == ActorSelector.User => true,
            AtomKind.ModifyStatStage when effect.Target == ActorSelector.User =>
                effect.Amount is null || effect.Amount.Kind != FormulaKind.Constant || effect.Amount.Value < 0m,
            _ => false,
        };
    }

    private static bool EffectIsCoveredBy(TechniqueDefinition known, EffectAtom candidateEffect)
    {
        switch (candidateEffect.Kind)
        {
            case AtomKind.ModifyCriticalStage:
                if (candidateEffect.Amount is not { Kind: FormulaKind.Constant } candCrit)
                {
                    return false;
                }

                return known.Effects.Any(e =>
                    e.Kind == AtomKind.ModifyCriticalStage
                    && e.Amount is { Kind: FormulaKind.Constant } knownCrit
                    && knownCrit.Value >= candCrit.Value);

            case AtomKind.ApplyToken:
                if (string.IsNullOrWhiteSpace(candidateEffect.TokenId)
                    || TryGetConstantChance(candidateEffect.ChancePercent) is not { } candTokenChance)
                {
                    return false;
                }

                return known.Effects.Any(e =>
                    e.Kind == AtomKind.ApplyToken
                    && e.Target == candidateEffect.Target
                    && string.Equals(e.TokenId, candidateEffect.TokenId, StringComparison.OrdinalIgnoreCase)
                    && TryGetConstantChance(e.ChancePercent) is { } knownTokenChance
                    && knownTokenChance >= candTokenChance);

            case AtomKind.ModifyStatStage:
                if (string.IsNullOrWhiteSpace(candidateEffect.StatId)
                    || candidateEffect.Amount is not { Kind: FormulaKind.Constant } candStage
                    || TryGetConstantChance(candidateEffect.ChancePercent) is not { } candStageChance)
                {
                    return false;
                }

                return known.Effects.Any(e =>
                    e.Kind == AtomKind.ModifyStatStage
                    && e.Target == candidateEffect.Target
                    && string.Equals(e.StatId, candidateEffect.StatId, StringComparison.OrdinalIgnoreCase)
                    && e.Amount is { Kind: FormulaKind.Constant } knownStage
                    && Math.Sign(knownStage.Value) == Math.Sign(candStage.Value)
                    && Math.Abs(knownStage.Value) >= Math.Abs(candStage.Value)
                    && TryGetConstantChance(e.ChancePercent) is { } knownStageChance
                    && knownStageChance >= candStageChance);

            default:
                return false;
        }
    }

    private static decimal? TryGetConstantChance(FormulaExpression? chancePercent)
    {
        if (chancePercent is null)
        {
            return 100m;
        }

        return chancePercent.Kind == FormulaKind.Constant ? chancePercent.Value : null;
    }

    private static TowerRunState ApplyLevelUp(TowerRunState run, TowerShopOffer offer)
    {
        var updatedMembers = run.PlayerTeam.Members
            .Select(member => string.Equals(member.ArchetypeId, offer.ArchetypeId, StringComparison.OrdinalIgnoreCase)
                ? new BattleTeamMemberSetup(
                    member.ArchetypeId,
                    member.PresetId,
                    offer.NextLevel ?? GetCurrentLevel(run, member),
                    member.SelectedTechniqueIds,
                    member.MasteryPoints,
                    member.UnlockedTechniqueIds)
                : member)
            .ToArray();

        return run with
        {
            PlayerTeam = new BattleTeamSetup(run.PlayerTeam.SideId, updatedMembers, run.PlayerTeam.InitialArchetypeId),
        };
    }

    private static TowerRunState ApplyTechnique(
        TowerRunState run,
        TowerShopOffer offer,
        string? replaceTechniqueId)
    {
        if (string.IsNullOrWhiteSpace(offer.TechniqueId))
        {
            throw new InvalidOperationException($"Tower shop offer '{offer.Id}' is missing its technique id.");
        }

        var updatedMembers = run.PlayerTeam.Members
            .Select(member =>
            {
                if (!string.Equals(member.ArchetypeId, offer.ArchetypeId, StringComparison.OrdinalIgnoreCase))
                {
                    return member;
                }

                var equipped = GetSelectedTechniqueIds(run, member).ToList();
                if (equipped.Count >= MaxEquippedTechniques)
                {
                    if (string.IsNullOrWhiteSpace(replaceTechniqueId))
                    {
                        throw new InvalidOperationException(
                            $"Combatant '{offer.CombatantName}' already knows {MaxEquippedTechniques} techniques; choose a technique to replace.");
                    }

                    var replaceIndex = equipped.FindIndex(id =>
                        string.Equals(id, replaceTechniqueId, StringComparison.OrdinalIgnoreCase));
                    if (replaceIndex < 0)
                    {
                        throw new InvalidOperationException(
                            $"Technique '{replaceTechniqueId}' is not currently equipped on '{offer.CombatantName}'.");
                    }

                    equipped[replaceIndex] = offer.TechniqueId;
                }
                else if (!string.IsNullOrWhiteSpace(replaceTechniqueId))
                {
                    var replaceIndex = equipped.FindIndex(id =>
                        string.Equals(id, replaceTechniqueId, StringComparison.OrdinalIgnoreCase));
                    if (replaceIndex < 0)
                    {
                        throw new InvalidOperationException(
                            $"Technique '{replaceTechniqueId}' is not currently equipped on '{offer.CombatantName}'.");
                    }

                    equipped[replaceIndex] = offer.TechniqueId;
                }
                else
                {
                    equipped.Add(offer.TechniqueId);
                }

                var selectedTechniques = equipped
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                var remainingUnlocked = member.UnlockedTechniqueIds
                    .Where(id => !string.Equals(id, offer.TechniqueId, StringComparison.OrdinalIgnoreCase))
                    .ToArray();
                return new BattleTeamMemberSetup(
                    member.ArchetypeId,
                    member.PresetId,
                    member.LevelOverride,
                    selectedTechniques,
                    member.MasteryPoints,
                    remainingUnlocked);
            })
            .ToArray();

        return run with
        {
            PlayerTeam = new BattleTeamSetup(run.PlayerTeam.SideId, updatedMembers, run.PlayerTeam.InitialArchetypeId),
        };
    }
}
