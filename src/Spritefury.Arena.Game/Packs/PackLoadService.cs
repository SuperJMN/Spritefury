using System.Globalization;
using SuppaBattle.Content;
using SuppaBattle.Core;
using SuppaBattle.Presentation;
using SuppaBattle.Scripting;

namespace Spritefury.Arena.Game.Packs;

public sealed class PackLoadService
{
    /// <summary>Validation issue code reported when the composed pack scripts cannot be loaded into the script runtime.</summary>
    public const string ScriptRuntimeUnavailableCode = "script-runtime-unavailable";

    public LoadedPackSession Load(string rootDirectory, string? locale = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        return Load([rootDirectory], locale);
    }

    public LoadedPackSession Load(IEnumerable<string> rootDirectories, string? locale = null)
    {
        ArgumentNullException.ThrowIfNull(rootDirectories);

        var normalizedRoots = new List<string>();
        var seenRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rootDirectory in rootDirectories)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
            var normalizedRoot = NormalizePath(rootDirectory);
            if (seenRoots.Add(normalizedRoot))
            {
                normalizedRoots.Add(normalizedRoot);
            }
        }

        var effectiveLocale = ResolveLocale(locale);
        var discoveredSources = DiscoverSources(normalizedRoots, effectiveLocale, out var schemaIssues);
        var rawSourcePacks = discoveredSources.Select(x => x.Pack).ToArray();
        var duplicatePackIssues = FindDuplicatePackIdIssues(rawSourcePacks);
        var compositionIssues = schemaIssues
            .Concat(duplicatePackIssues)
            .Concat(ContentPackValidator.ValidateComposition(rawSourcePacks).Issues)
            .ToArray();

        var hasBlockingCompositionError = compositionIssues.Any(issue =>
            issue.Severity == ContentPackValidationSeverity.Error
            && (string.Equals(issue.Code, "dependency-cycle", StringComparison.Ordinal)
                || string.Equals(issue.Code, "unsupported-schema-version", StringComparison.Ordinal)));

        if (hasBlockingCompositionError || !ContentPackComposer.TryOrderForComposition(discoveredSources, static x => x.Pack, out var orderedSources))
        {
            var fallbackOrderedPacks = discoveredSources
                .Select((source, index) => (source.Pack, Index: index))
                .OrderBy(x => x.Pack.Id, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Pack.Id, StringComparer.Ordinal)
                .ThenBy(x => x.Index)
                .Select(x => x.Pack)
                .ToArray();

            var emptyPack = new ContentPackDefinition(
                "arena-session",
                new RulesetDefinition("arena-session"),
                new PresentationDefinition([], [], []),
                string.Empty);

            return new LoadedPackSession(
                emptyPack,
                fallbackOrderedPacks,
                compositionIssues.ToArray(),
                new Dictionary<string, PackAssetReference>(StringComparer.OrdinalIgnoreCase),
                effectiveLocale,
                [],
                [],
                TowerCatalog: null);
        }

        var sourcePacks = orderedSources.Select(x => x.Pack).ToArray();
        var towerCatalog = TowerCatalogLoader.LoadOptional(
            orderedSources.Select(x => (x.RootDirectory, x.Directory)),
            normalizedRoots);
        var assetsById = BuildAssetMap(orderedSources);
        var composed = ContentPackComposer.Compose("arena-session", sourcePacks);
        var composedForGraphValidation = composed with
        {
            Dependencies = [],
            Patches = RulesetPatchSet.Empty,
        };
        var validationIssues = compositionIssues
            .Concat(ContentPackValidator.ValidateStrict(composedForGraphValidation).Issues)
            .ToList();
        var scriptRuntime = CreateScriptRuntime(composed, validationIssues);
        var ruleset = composed.Ruleset;

        return new LoadedPackSession(
            composed,
            sourcePacks,
            validationIssues.ToArray(),
            assetsById,
            effectiveLocale,
            ruleset.CombatantArchetypes
                .OrderBy(x => x.Id, StringComparer.Ordinal)
                .Select(x =>
                {
                    var affinities = BuildAffinityOptions(ruleset, composed.Presentation, x.AffinityIds, effectiveLocale);
                    return new CombatantOption(
                        x.Id,
                        x.GetDisplayName(effectiveLocale),
                        FormatAffinitySummary(affinities, Localized("No affinities", effectiveLocale)),
                        affinities,
                        FormatMap(x.Stats, effectiveLocale),
                        FormatTechniqueList(ruleset, x.TechniqueIds, effectiveLocale, Localized("No techniques", effectiveLocale)),
                        BuildPresetOptions(ruleset, x, effectiveLocale),
                        BuildIconPreview(x, assetsById, effectiveLocale),
                        BuildAssetPreviews(x, assetsById, effectiveLocale))
                    {
                        Traits = BuildTraitOptions(ruleset, x.TraitsBySlot, effectiveLocale),
                    };
                })
                .ToArray(),
            ruleset.Techniques
                .OrderBy(x => x.Id, StringComparer.Ordinal)
                .Select(x =>
                {
                    var style = FindAffinityStyle(composed.Presentation, x.AffinityId);
                    return new TechniqueOption(
                        x.Id,
                        x.GetDisplayName(effectiveLocale),
                        x.Power,
                        x.Accuracy,
                        x.CategoryId,
                        x.AffinityId,
                        FormatTechniqueSummary(ruleset, x, effectiveLocale),
                        style?.AccentColor,
                        style?.ForegroundColor);
                })
                .ToArray(),
            towerCatalog)
        {
            ScriptRuntime = scriptRuntime,
        };
    }

    /// <summary>
    /// Builds the Lua runtime for a composed pack that declares scripts or binds script hooks. Returns <see langword="null"/>
    /// for unscripted packs (keeping their battles identical to a host without scripting) and for packs that already failed
    /// validation. A runtime that cannot be built (for example a script with a syntax error) becomes a blocking
    /// <c>script-runtime-unavailable</c> issue instead of a load failure.
    /// </summary>
    private static ICustomEffectRuntime? CreateScriptRuntime(ContentPackDefinition composed, List<ContentPackValidationIssue> issues)
    {
        if (composed.Scripts.Count == 0 && !composed.Ruleset.RequiresCustomEffectRuntime)
        {
            return null;
        }

        if (issues.Any(issue => issue.Severity == ContentPackValidationSeverity.Error))
        {
            return null;
        }

        try
        {
            return LuaScriptRuntime.FromPack(composed);
        }
        catch (Exception exception) when (exception is LuaScriptException or ArgumentException)
        {
            var path = exception is LuaScriptException { ScriptId: { Length: > 0 } scriptId } ? $"scripts.{scriptId}" : "scripts";
            issues.Add(new ContentPackValidationIssue(
                ContentPackValidationSeverity.Error,
                ScriptRuntimeUnavailableCode,
                path,
                $"The pack scripts cannot be loaded: {exception.Message}"));
            return null;
        }
    }

    private static LoadedPackSource[] DiscoverSources(
        IReadOnlyList<string> rootDirectories,
        string locale,
        out List<ContentPackValidationIssue> schemaIssues)
    {
        var sources = new List<LoadedPackSource>();
        schemaIssues = [];
        var seenPackDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rootDirectory in rootDirectories)
        {
            foreach (var packDirectory in PackDirectoryDiscovery.DiscoverPackDirectories(rootDirectory))
            {
                var normalizedPackDir = NormalizePath(packDirectory);
                if (!seenPackDirectories.Add(normalizedPackDir))
                {
                    continue;
                }

                if (PackDirectoryDiscovery.InspectSchemaIssue(packDirectory, locale) is { } schemaIssue)
                {
                    schemaIssues.Add(schemaIssue);
                    continue;
                }

                var pack = ContentPackLoader.LoadDirectory(packDirectory);
                sources.Add(new LoadedPackSource(pack, packDirectory, rootDirectory));
            }
        }

        return sources.ToArray();
    }

    private static List<ContentPackValidationIssue> FindDuplicatePackIdIssues(IReadOnlyList<ContentPackDefinition> packs)
    {
        var issues = new List<ContentPackValidationIssue>();
        var counts = new Dictionary<string, (string CanonicalId, int Count)>(StringComparer.OrdinalIgnoreCase);

        foreach (var pack in packs)
        {
            if (counts.TryGetValue(pack.Id, out var existing))
            {
                var canonical = StringComparer.Ordinal.Compare(pack.Id, existing.CanonicalId) < 0
                    ? pack.Id
                    : existing.CanonicalId;
                counts[pack.Id] = (canonical, existing.Count + 1);
            }
            else
            {
                counts[pack.Id] = (pack.Id, 1);
            }
        }

        foreach (var (canonicalId, count) in counts.Values
                     .Where(x => x.Count > 1)
                     .OrderBy(x => x.CanonicalId, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(x => x.CanonicalId, StringComparer.Ordinal))
        {
            issues.Add(new ContentPackValidationIssue(
                ContentPackValidationSeverity.Error,
                "duplicate-pack-id",
                $"packs.{canonicalId}",
                $"Multiple source packs declare duplicate id '{canonicalId}' ({count} occurrences)."));
        }

        return issues;
    }

    private static string NormalizePath(string path)
    {
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    private static Dictionary<string, PackAssetReference> BuildAssetMap(IEnumerable<LoadedPackSource> sources)
    {
        var assets = new Dictionary<string, PackAssetReference>(StringComparer.OrdinalIgnoreCase);
        var sourceArray = sources.ToArray();
        var audioCategories = new Dictionary<string, AudioCategoryDefinition>(StringComparer.OrdinalIgnoreCase);
        var assetRoots = new Dictionary<string, LoadedAssetRoot>(StringComparer.OrdinalIgnoreCase);

        foreach (var source in sourceArray)
        {
            foreach (var category in source.Pack.Presentation.AudioCategories)
            {
                audioCategories[category.Id] = category;
            }

            foreach (var assetRoot in source.Pack.Presentation.AssetRoots)
            {
                assetRoots[assetRoot.Id] = new LoadedAssetRoot(assetRoot, source.Directory);
            }
        }

        foreach (var source in sourceArray)
        {
            foreach (var asset in source.Pack.Presentation.Assets)
            {
                assets[asset.Id] = new PackAssetReference(
                    asset.Id,
                    ResolveAssetPath(source.Directory, asset, assetRoots),
                    asset.Kind,
                    asset.AudioCategoryId is { Length: > 0 } categoryId
                    && audioCategories.TryGetValue(categoryId, out var category)
                        ? category
                        : null);
            }
        }

        return assets;
    }

    private static string ResolveAssetPath(
        string packDirectory,
        AssetDefinition asset,
        IReadOnlyDictionary<string, LoadedAssetRoot> assetRoots)
    {
        var basePath = packDirectory;
        if (!string.IsNullOrWhiteSpace(asset.AssetRootId)
            && assetRoots.TryGetValue(asset.AssetRootId, out var assetRoot))
        {
            basePath = ResolveAssetPath(assetRoot.Directory, assetRoot.Definition.Path);
        }

        return ResolveAssetPath(basePath, asset.Path);
    }

    private static string ResolveAssetPath(string packDirectory, string assetPath)
    {
        if (Uri.TryCreate(assetPath, UriKind.Absolute, out var uri) && !uri.IsFile)
        {
            return assetPath;
        }

        if (Uri.TryCreate(packDirectory, UriKind.Absolute, out var baseUri) && !baseUri.IsFile)
        {
            return new Uri(EnsureTrailingSlash(baseUri), assetPath).ToString();
        }

        return Path.GetFullPath(Path.IsPathRooted(assetPath)
            ? assetPath
            : Path.Combine(packDirectory, assetPath));
    }

    private static Uri EnsureTrailingSlash(Uri uri)
    {
        var value = uri.ToString();
        return value.EndsWith("/", StringComparison.Ordinal)
            ? uri
            : new Uri($"{value}/");
    }

    private static IReadOnlyList<CombatantAssetPreview> BuildAssetPreviews(
        CombatantArchetypeDefinition combatant,
        IReadOnlyDictionary<string, PackAssetReference> assetsById,
        string locale)
    {
        if (string.IsNullOrWhiteSpace(combatant.PortraitAssetId))
        {
            return [];
        }

        if (!assetsById.TryGetValue(combatant.PortraitAssetId, out var portraitAsset))
        {
            return [];
        }

        if (TryGetVariantRoot(portraitAsset.Id, "front", out var root)
            || TryGetVariantRoot(portraitAsset.Id, "back", out root))
        {
            return new[]
                {
                    SelectPreview("Front", $"{root}-front", $"{root}-front-anim", assetsById, locale),
                    SelectPreview("Back", $"{root}-back", $"{root}-back-anim", assetsById, locale),
                }
                .Where(x => x is not null)
                .Cast<CombatantAssetPreview>()
                .DistinctBy(x => x.AssetId, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        return [ToPreview("Portrait", SelectPreferredAsset(portraitAsset.Id, $"{portraitAsset.Id}-anim", assetsById) ?? portraitAsset, locale)];
    }

    private static CombatantAssetPreview? BuildIconPreview(
        CombatantArchetypeDefinition combatant,
        IReadOnlyDictionary<string, PackAssetReference> assetsById,
        string locale)
    {
        if (string.IsNullOrWhiteSpace(combatant.PortraitAssetId))
        {
            return null;
        }

        if (!assetsById.TryGetValue(combatant.PortraitAssetId, out var portraitAsset))
        {
            return null;
        }

        var iconAsset = SelectIconAsset(portraitAsset, assetsById);
        return ToPreview("Icon", iconAsset, locale, isAnimated: false);
    }

    private static PackAssetReference SelectIconAsset(
        PackAssetReference portraitAsset,
        IReadOnlyDictionary<string, PackAssetReference> assetsById)
    {
        if (TryGetVariantRoot(portraitAsset.Id, "front", out var root)
            || TryGetVariantRoot(portraitAsset.Id, "back", out root))
        {
            if (assetsById.TryGetValue($"{root}-icon", out var iconAsset))
            {
                return iconAsset;
            }

            if (assetsById.TryGetValue($"{root}-front", out var frontAsset))
            {
                return frontAsset;
            }

            if (assetsById.TryGetValue($"{root}-back", out var backAsset))
            {
                return backAsset;
            }
        }

        if (TryGetStaticAnimationAssetId(portraitAsset.Id, out var staticAssetId)
            && assetsById.TryGetValue(staticAssetId, out var staticAsset))
        {
            return staticAsset;
        }

        return portraitAsset;
    }

    private static CombatantAssetPreview? SelectPreview(
        string label,
        string staticAssetId,
        string animatedAssetId,
        IReadOnlyDictionary<string, PackAssetReference> assetsById,
        string locale)
    {
        var asset = SelectPreferredAsset(staticAssetId, animatedAssetId, assetsById);
        return asset is null ? null : ToPreview(label, asset, locale);
    }

    private static PackAssetReference? SelectPreferredAsset(
        string staticAssetId,
        string animatedAssetId,
        IReadOnlyDictionary<string, PackAssetReference> assetsById)
    {
        if (assetsById.TryGetValue($"{animatedAssetId}-sheet", out var spriteSheetAsset))
        {
            return spriteSheetAsset;
        }

        if (assetsById.TryGetValue(animatedAssetId, out var animatedAsset))
        {
            return animatedAsset;
        }

        return assetsById.TryGetValue(staticAssetId, out var staticAsset) ? staticAsset : null;
    }

    private static CombatantAssetPreview ToPreview(string label, PackAssetReference asset, string locale)
    {
        return ToPreview(label, asset, locale, IsAnimated(asset));
    }

    private static CombatantAssetPreview ToPreview(string label, PackAssetReference asset, string locale, bool isAnimated)
    {
        return new CombatantAssetPreview(
            LocalizeAssetPreviewLabel(label, locale),
            asset.Id,
            asset.SourcePath,
            asset.Kind,
            isAnimated);
    }

    private static bool IsAnimated(PackAssetReference asset)
    {
        return string.Equals(asset.Kind, "spriteSheetAnimation", StringComparison.OrdinalIgnoreCase)
               || string.Equals(asset.Kind, "animatedSprite", StringComparison.OrdinalIgnoreCase)
               || string.Equals(Path.GetExtension(asset.SourcePath), ".gif", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryGetVariantRoot(string assetId, string variant, out string root)
    {
        var animatedSuffix = $"-{variant}-anim";
        if (assetId.EndsWith(animatedSuffix, StringComparison.OrdinalIgnoreCase))
        {
            root = assetId[..^animatedSuffix.Length];
            return true;
        }

        var staticSuffix = $"-{variant}";
        if (assetId.EndsWith(staticSuffix, StringComparison.OrdinalIgnoreCase))
        {
            root = assetId[..^staticSuffix.Length];
            return true;
        }

        root = string.Empty;
        return false;
    }

    private static bool TryGetStaticAnimationAssetId(string assetId, out string staticAssetId)
    {
        const string animatedSuffix = "-anim";
        if (assetId.EndsWith(animatedSuffix, StringComparison.OrdinalIgnoreCase))
        {
            staticAssetId = assetId[..^animatedSuffix.Length];
            return true;
        }

        staticAssetId = string.Empty;
        return false;
    }

    private static string FormatList(IEnumerable<string> values, string emptyText)
    {
        var items = values
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return items.Length == 0 ? emptyText : string.Join(", ", items);
    }

    private static IReadOnlyList<CombatantAffinityOption> BuildAffinityOptions(
        RulesetDefinition ruleset,
        PresentationDefinition presentation,
        IEnumerable<string> affinityIds,
        string locale)
    {
        var ids = affinityIds.Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
        return ids
            .Select((id, index) =>
            {
                var style = FindAffinityStyle(presentation, id);
                var displayName = ruleset.FindAffinity(id)?.GetDisplayName(locale) ?? id;
                var separator = index < ids.Length - 1 ? "/" : string.Empty;
                return new CombatantAffinityOption(id, displayName, style?.AccentColor ?? string.Empty, style?.ForegroundColor ?? string.Empty, separator);
            })
            .ToArray();
    }

    private static string FormatAffinitySummary(IReadOnlyList<CombatantAffinityOption> affinities, string emptyText)
    {
        return affinities.Count == 0
            ? emptyText
            : string.Join(" / ", affinities.Select(x => x.DisplayName));
    }

    private static string FormatTechniqueList(
        RulesetDefinition ruleset,
        IEnumerable<string> techniqueIds,
        string locale,
        string emptyText)
    {
        return FormatList(
            techniqueIds.Select(id => ruleset.TryGetTechnique(id, out var technique) ? technique.GetDisplayName(locale) : id),
            emptyText);
    }

    private static IReadOnlyList<CombatantPresetOption> BuildPresetOptions(
        RulesetDefinition ruleset,
        CombatantArchetypeDefinition combatant,
        string locale)
    {
        return combatant.Presets
            .Select(preset =>
            {
                var statProfileId = string.IsNullOrWhiteSpace(preset.StatProfileId)
                    ? null
                    : preset.StatProfileId;
                var statProfileDisplayName = statProfileId is null
                    ? null
                    : ruleset.FindStatProfile(statProfileId)?.GetDisplayName(locale) ?? statProfileId;
                var resolvedTraitsBySlot = ResolvePresetTraitsBySlot(combatant, preset);
                return new CombatantPresetOption(
                    preset.Id,
                    preset.GetDisplayName(locale),
                    FormatMap(DerivePresetStats(ruleset, combatant, preset), locale),
                    FormatTechniqueList(ruleset, preset.TechniqueIds, locale, Localized("No techniques", locale)),
                    statProfileId,
                    statProfileDisplayName)
                {
                    Traits = BuildTraitOptions(ruleset, resolvedTraitsBySlot, locale),
                };
            })
            .ToArray();
    }

    private static IReadOnlyDictionary<string, string> ResolvePresetTraitsBySlot(
        CombatantArchetypeDefinition combatant,
        CombatantPresetDefinition preset)
    {
        if (preset.TraitsBySlot.Count == 0)
        {
            return combatant.TraitsBySlot;
        }

        var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (slotId, traitId) in combatant.TraitsBySlot)
        {
            merged[slotId] = traitId;
        }

        foreach (var (slotId, traitId) in preset.TraitsBySlot)
        {
            merged[slotId] = traitId;
        }

        return merged;
    }

    private static IReadOnlyList<CombatantTraitOption> BuildTraitOptions(
        RulesetDefinition ruleset,
        IReadOnlyDictionary<string, string> traitsBySlot,
        string locale)
    {
        if (traitsBySlot.Count == 0)
        {
            return [];
        }

        return traitsBySlot
            .Where(x => !string.IsNullOrWhiteSpace(x.Key) && !string.IsNullOrWhiteSpace(x.Value))
            .OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Key, StringComparer.Ordinal)
            .Select(x =>
            {
                var slotDisplayName = ruleset.FindTraitSlot(x.Key)?.GetDisplayName(locale) ?? x.Key;
                var traitDisplayName = ruleset.FindTrait(x.Value)?.GetDisplayName(locale) ?? x.Value;
                return new CombatantTraitOption(
                    x.Key,
                    slotDisplayName,
                    x.Value,
                    traitDisplayName);
            })
            .ToArray();
    }

    private static IReadOnlyDictionary<string, int> DerivePresetStats(
        RulesetDefinition ruleset,
        CombatantArchetypeDefinition combatant,
        CombatantPresetDefinition preset)
    {
        return ruleset.StatDerivation is null
            ? combatant.Stats
            : ruleset.StatDerivation.DeriveStats(
                ruleset.StatSchema,
                combatant,
                preset,
                preset.StatProfileId is null ? null : ruleset.FindStatProfile(preset.StatProfileId));
    }

    private static string FormatMap(IReadOnlyDictionary<string, int> values, string locale)
    {
        if (values.Count == 0)
        {
            return Localized("No stats", locale);
        }

        return string.Join(
            ", ",
            values
                .OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
                .Select(x => $"{LocalizeStatName(x.Key, locale)} {x.Value}"));
    }

    private static string FormatTechniqueSummary(RulesetDefinition ruleset, TechniqueDefinition technique, string locale)
    {
        var parts = new[]
            {
                $"{Localized("Power", locale)} {technique.Power}",
                $"{Localized("Accuracy", locale)} {technique.Accuracy}",
                LocalizeCategory(technique.CategoryId, locale),
                string.IsNullOrWhiteSpace(technique.AffinityId)
                    ? null
                    : ruleset.FindAffinity(technique.AffinityId)?.GetDisplayName(locale) ?? technique.AffinityId,
            }
            .Where(x => !string.IsNullOrWhiteSpace(x));

        return string.Join(" | ", parts);
    }

    private static AffinityStyleDefinition? FindAffinityStyle(PresentationDefinition presentation, string? affinityId)
    {
        if (string.IsNullOrWhiteSpace(affinityId))
        {
            return null;
        }

        return presentation.AffinityStyles.FirstOrDefault(x => string.Equals(x.AffinityId, affinityId, StringComparison.OrdinalIgnoreCase));
    }

    internal static string ResolveLocale(string? locale)
    {
        if (!string.IsNullOrWhiteSpace(locale))
        {
            return locale;
        }

        return string.IsNullOrWhiteSpace(CultureInfo.CurrentUICulture.Name)
            ? "en"
            : CultureInfo.CurrentUICulture.Name;
    }

    internal static bool IsSpanishLocale(string? locale)
    {
        return IsSpanish(ResolveLocale(locale));
    }

    private static string LocalizeCategory(string categoryId, string locale)
    {
        if (!IsSpanish(locale))
        {
            return categoryId;
        }

        return categoryId.ToLowerInvariant() switch
        {
            "physical" => "Físico",
            "special" => "Especial",
            "status" or "utility" => "Estado",
            "default" => "Base",
            _ => categoryId,
        };
    }

    private static string Localized(string key, string locale)
    {
        if (!IsSpanish(locale))
        {
            return key;
        }

        return key switch
        {
            "Accuracy" => "Precisión",
            "No affinities" => "Sin afinidades",
            "No stats" => "Sin estadísticas",
            "No techniques" => "Sin técnicas",
            "Power" => "Potencia",
            _ => key,
        };
    }

    private static string LocalizeAssetPreviewLabel(string label, string locale)
    {
        if (!IsSpanish(locale))
        {
            return label;
        }

        return label switch
        {
            "Back" => "Espalda",
            "Front" => "Frente",
            "Icon" => "Icono",
            "Portrait" => "Retrato",
            _ => label,
        };
    }

    private static string LocalizeStatName(string statId, string locale)
    {
        if (!IsSpanish(locale))
        {
            return statId;
        }

        return statId.ToLowerInvariant() switch
        {
            "attack" => "Ataque",
            "defense" => "Defensa",
            "hp" or "health" => "Salud",
            "level" => "Nivel",
            "specialattack" => "Ataque especial",
            "specialdefense" => "Defensa especial",
            "speed" => "Velocidad",
            _ => statId,
        };
    }

    private static bool IsSpanish(string locale)
    {
        return locale.StartsWith("es", StringComparison.OrdinalIgnoreCase);
    }

    private sealed record LoadedAssetRoot(AssetRootDefinition Definition, string Directory);
}

public sealed record LoadedPackSession(
    ContentPackDefinition Pack,
    IReadOnlyList<ContentPackDefinition> SourcePacks,
    IReadOnlyList<ContentPackValidationIssue> ValidationIssues,
    IReadOnlyDictionary<string, PackAssetReference> Assets,
    string Locale,
    IReadOnlyList<CombatantOption> Combatants,
    IReadOnlyList<TechniqueOption> Techniques,
    TowerCatalogDefinition? TowerCatalog = null)
{
    public const string TowerThemeAssetId = "tower-theme";
    public const string TowerTrainingBackgroundAssetId = "tower-training-background";
    public const string TowerTrainingThemeAssetId = "tower-training-theme";

    /// <summary>
    /// Script runtime that plays the pack hooks (<c>invokeScript</c> atoms and <c>ruleset.scriptHooks</c>) in every battle
    /// engine of this session: live rounds, replacements, AI lookahead and replays. <see langword="null"/> for packs without
    /// scripts, so their battles stay identical to a host without scripting.
    /// </summary>
    public ICustomEffectRuntime? ScriptRuntime { get; init; }

    /// <summary>
    /// Identity of the pack content recorded as the replay <c>RulesetVersion</c>: every source pack as <c>id@version</c>,
    /// in composition order, separated by <c>;</c>.
    /// </summary>
    public string ReplayRulesetVersion => string.Join(';', SourcePacks.Select(pack => $"{pack.Id}@{pack.Version}"));

    /// <summary>
    /// Creates a battle engine for this session's ruleset that runs the pack scripts through <see cref="ScriptRuntime"/>.
    /// Every engine the host builds (live rounds, replacements and AI lookahead) must come from here.
    /// </summary>
    public BattleEngine CreateBattleEngine(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return new BattleEngine(Pack.Ruleset, random, proposalInterceptor: null, ScriptRuntime);
    }

    public bool IsPlayable =>
        ValidationIssues.All(x => x.Severity != ContentPackValidationSeverity.Error)
        && Combatants.Count >= 2
        && Techniques.Count > 0;

    public PackAssetReference? MainMenuTheme =>
        !string.IsNullOrWhiteSpace(Pack.Presentation.MainMenuThemeAssetId)
        && Assets.TryGetValue(Pack.Presentation.MainMenuThemeAssetId, out var asset)
            ? asset
            : null;

    public PackAssetReference? BattleTheme =>
        !string.IsNullOrWhiteSpace(Pack.Presentation.BattleThemeAssetId)
        && Assets.TryGetValue(Pack.Presentation.BattleThemeAssetId, out var asset)
            ? asset
            : null;

    public PackAssetReference? TowerTheme =>
        Assets.TryGetValue(TowerThemeAssetId, out var asset)
            ? asset
            : null;

    public PackAssetReference? TowerTrainingTheme =>
        Assets.TryGetValue(TowerTrainingThemeAssetId, out var asset)
            ? asset
            : BattleTheme ?? TowerTheme;

    public PackAssetReference? BattleBackground =>
        !string.IsNullOrWhiteSpace(Pack.Presentation.BattleBackgroundAssetId)
        && Assets.TryGetValue(Pack.Presentation.BattleBackgroundAssetId, out var asset)
            ? asset
            : null;

    public PackAssetReference? TowerTrainingBackground =>
        Assets.TryGetValue(TowerTrainingBackgroundAssetId, out var asset)
        && string.Equals(asset.Kind, "background", StringComparison.OrdinalIgnoreCase)
            ? asset
            : null;
}

public sealed record CombatantOption(
    string Id,
    string DisplayName,
    string AffinitiesSummary,
    IReadOnlyList<CombatantAffinityOption> Affinities,
    string StatsSummary,
    string TechniquesSummary,
    IReadOnlyList<CombatantPresetOption> Presets,
    CombatantAssetPreview? IconPreview,
    IReadOnlyList<CombatantAssetPreview> AssetPreviews)
{
    private readonly IReadOnlyList<CombatantTraitOption> traits = [];

    public IReadOnlyList<CombatantTraitOption> Traits
    {
        get => traits;
        init => traits = CombatantTraitFormatting.NormalizeTraits(value);
    }

    public IReadOnlyDictionary<string, string> TraitsBySlot =>
        CombatantTraitFormatting.ToTraitsBySlot(traits);

    public string TraitsSummary =>
        CombatantTraitFormatting.FormatTraitsSummary(traits);

    public bool HasTraits => traits.Count > 0;

    public bool HasAssetPreviews => AssetPreviews.Count > 0;

    public bool HasIconPreview => IconPreview is not null;

    public bool HasPresets => Presets.Count > 0;

    public CombatantPresetOption? FindPreset(string? presetId)
    {
        if (string.IsNullOrWhiteSpace(presetId))
        {
            return null;
        }

        var normalized = presetId.Trim();
        return Presets.FirstOrDefault(x => string.Equals(x.Id, normalized, StringComparison.OrdinalIgnoreCase));
    }

    public IReadOnlyList<CombatantTraitOption> ResolveTraits(string? presetId)
    {
        return FindPreset(presetId)?.Traits ?? traits;
    }

    public string? ResolveStatProfileDisplayName(string? presetId)
    {
        return FindPreset(presetId)?.StatProfileDisplayName;
    }

    public string FormatMemberSummary(string? presetId, string? locale = null)
    {
        if (FindPreset(presetId) is { } preset)
        {
            var parts = new List<string>(3);
            if (!string.IsNullOrWhiteSpace(preset.DisplayName))
            {
                parts.Add(preset.DisplayName);
            }

            var details = preset.FormatDetailsSummary(locale);
            if (!string.IsNullOrWhiteSpace(details))
            {
                parts.Add(details);
            }

            return string.Join(" · ", parts);
        }

        return TraitsSummary;
    }
}

public sealed record CombatantAffinityOption(
    string Id,
    string DisplayName,
    string AccentColor,
    string ForegroundColor,
    string SeparatorAfter);

public sealed record CombatantTraitOption(
    string SlotId,
    string SlotDisplayName,
    string TraitId,
    string TraitDisplayName);

public sealed record CombatantPresetOption(
    string Id,
    string DisplayName,
    string StatsSummary,
    string TechniquesSummary,
    string? StatProfileId = null,
    string? StatProfileDisplayName = null)
{
    private readonly IReadOnlyList<CombatantTraitOption> traits = [];

    public IReadOnlyList<CombatantTraitOption> Traits
    {
        get => traits;
        init => traits = CombatantTraitFormatting.NormalizeTraits(value);
    }

    public IReadOnlyDictionary<string, string> TraitsBySlot =>
        CombatantTraitFormatting.ToTraitsBySlot(traits);

    public string TraitsSummary =>
        CombatantTraitFormatting.FormatTraitsSummary(traits);

    public bool HasTraits => traits.Count > 0;

    public bool HasStatProfile => !string.IsNullOrWhiteSpace(StatProfileDisplayName);

    public string FormatPickerLabel()
    {
        if (string.IsNullOrWhiteSpace(StatProfileDisplayName))
        {
            return DisplayName;
        }

        var profile = StatProfileDisplayName.Trim();
        if (DisplayName.Contains(profile, StringComparison.OrdinalIgnoreCase))
        {
            return DisplayName;
        }

        return $"{DisplayName} ({profile})";
    }

    public string FormatDetailsSummary(string? locale = null)
    {
        var parts = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(StatProfileDisplayName))
        {
            var label = PackLoadService.IsSpanishLocale(locale) ? "Perfil" : "Profile";
            parts.Add($"{label}: {StatProfileDisplayName.Trim()}");
        }

        if (HasTraits)
        {
            parts.Add(TraitsSummary);
        }

        return string.Join(" · ", parts);
    }

    public bool Equals(CombatantPresetOption? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null)
        {
            return false;
        }

        return string.Equals(Id, other.Id, StringComparison.Ordinal)
               && string.Equals(DisplayName, other.DisplayName, StringComparison.Ordinal)
               && string.Equals(StatsSummary, other.StatsSummary, StringComparison.Ordinal)
               && string.Equals(TechniquesSummary, other.TechniquesSummary, StringComparison.Ordinal)
               && string.Equals(StatProfileId, other.StatProfileId, StringComparison.Ordinal)
               && string.Equals(StatProfileDisplayName, other.StatProfileDisplayName, StringComparison.Ordinal)
               && traits.SequenceEqual(other.traits);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Id, StringComparer.Ordinal);
        hash.Add(DisplayName, StringComparer.Ordinal);
        hash.Add(StatsSummary, StringComparer.Ordinal);
        hash.Add(TechniquesSummary, StringComparer.Ordinal);
        hash.Add(StatProfileId, StringComparer.Ordinal);
        hash.Add(StatProfileDisplayName, StringComparer.Ordinal);
        foreach (var trait in traits)
        {
            hash.Add(trait);
        }

        return hash.ToHashCode();
    }
}

internal static class CombatantTraitFormatting
{
    public static IReadOnlyList<CombatantTraitOption> NormalizeTraits(IReadOnlyList<CombatantTraitOption>? source)
    {
        if (source is null || source.Count == 0)
        {
            return [];
        }

        var seenSlots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var normalized = new List<CombatantTraitOption>(source.Count);
        foreach (var item in source)
        {
            ArgumentNullException.ThrowIfNull(item);
            if (string.IsNullOrWhiteSpace(item.SlotId))
            {
                throw new ArgumentException("Trait slot id cannot be empty.", nameof(source));
            }

            if (string.IsNullOrWhiteSpace(item.TraitId))
            {
                throw new ArgumentException("Trait id cannot be empty.", nameof(source));
            }

            var slotId = item.SlotId.Trim();
            var traitId = item.TraitId.Trim();
            if (!seenSlots.Add(slotId))
            {
                throw new ArgumentException($"Duplicate trait slot '{slotId}'.", nameof(source));
            }

            var slotDisplayName = string.IsNullOrWhiteSpace(item.SlotDisplayName) ? slotId : item.SlotDisplayName.Trim();
            var traitDisplayName = string.IsNullOrWhiteSpace(item.TraitDisplayName) ? traitId : item.TraitDisplayName.Trim();
            normalized.Add(new CombatantTraitOption(slotId, slotDisplayName, traitId, traitDisplayName));
        }

        return normalized
            .OrderBy(x => x.SlotId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.SlotId, StringComparer.Ordinal)
            .ToArray();
    }

    public static IReadOnlyDictionary<string, string> ToTraitsBySlot(IReadOnlyList<CombatantTraitOption> traits)
    {
        var map = new Dictionary<string, string>(traits.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var trait in traits)
        {
            map[trait.SlotId] = trait.TraitId;
        }

        return map;
    }

    public static string FormatTraitsSummary(IReadOnlyList<CombatantTraitOption> traits)
    {
        if (traits.Count == 0)
        {
            return string.Empty;
        }

        return string.Join(" · ", traits.Select(x => $"{x.SlotDisplayName}: {x.TraitDisplayName}"));
    }
}

public sealed record CombatantAssetPreview(
    string Label,
    string AssetId,
    string SourcePath,
    string Kind,
    bool IsAnimated);

public sealed record PackAssetReference(
    string Id,
    string SourcePath,
    string Kind,
    AudioCategoryDefinition? AudioCategory = null);

public sealed record TechniqueOption(
    string Id,
    string DisplayName,
    int Power,
    int Accuracy,
    string CategoryId,
    string? AffinityId,
    string Summary,
    string? AccentColor = null,
    string? ForegroundColor = null);

internal sealed record LoadedPackSource(ContentPackDefinition Pack, string Directory, string RootDirectory);
