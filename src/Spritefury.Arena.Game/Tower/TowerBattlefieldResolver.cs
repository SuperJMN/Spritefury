using System.Text.RegularExpressions;

namespace Spritefury.Arena.Game.Tower;

public static class TowerBattlefieldResolver
{
    private static readonly Regex FloorIndexPattern = new(
        @"(?:^|[-_])floor[-_]*(\d{1,3})(?:[-_]|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static BattleSceneAssetReference? Resolve(LoadedPackSession session, int floor)
    {
        ArgumentNullException.ThrowIfNull(session);

        var fallback = ToSceneAsset(session.BattleBackground);
        if (floor < 1)
        {
            return fallback;
        }

        if (TryResolveCatalogBackground(session, floor, out var catalogBackground))
        {
            return ToSceneAsset(catalogBackground);
        }

        var candidates = session.Assets.Values
            .Where(IsBackground)
            .Select(asset => new TowerBattlefieldCandidate(asset, FloorIndexFor(asset)))
            .Where(candidate => candidate.FloorIndex is not null && IsTowerFloorAsset(candidate.Asset))
            .GroupBy(candidate => candidate.FloorIndex!.Value)
            .Select(group => group
                .OrderBy(candidate => candidate.Asset.Id, StringComparer.OrdinalIgnoreCase)
                .First())
            .OrderBy(candidate => candidate.FloorIndex!.Value)
            .ThenBy(candidate => candidate.Asset.Id, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (candidates.Length == 0)
        {
            return fallback;
        }

        var selected = candidates[(floor - 1) % candidates.Length].Asset;
        return ToSceneAsset(selected);
    }

    public static BattleSceneAssetReference? ResolveTraining(LoadedPackSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        return ToSceneAsset(session.TowerTrainingBackground)
               ?? ToSceneAsset(session.BattleBackground)
               ?? Resolve(session, floor: 1);
    }

    private static bool IsBackground(PackAssetReference asset)
    {
        return string.Equals(asset.Kind, "background", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryResolveCatalogBackground(
        LoadedPackSession session,
        int floor,
        out PackAssetReference? asset)
    {
        asset = null;
        var assetId = session.TowerCatalog?.FindFloor(floor)?.BackgroundAssetId;
        return !string.IsNullOrWhiteSpace(assetId)
               && session.Assets.TryGetValue(assetId, out asset)
               && IsBackground(asset);
    }

    private static bool IsTowerFloorAsset(PackAssetReference asset)
    {
        return ContainsTowerToken(asset.Id)
               || ContainsTowerToken(Path.GetFileNameWithoutExtension(asset.SourcePath));
    }

    private static bool ContainsTowerToken(string? value)
    {
        return value is not null && value.Contains("tower", StringComparison.OrdinalIgnoreCase);
    }

    private static int? FloorIndexFor(PackAssetReference asset)
    {
        return FloorIndexFor(asset.Id)
               ?? FloorIndexFor(Path.GetFileNameWithoutExtension(asset.SourcePath));
    }

    private static int? FloorIndexFor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var match = FloorIndexPattern.Match(value);
        return match.Success && int.TryParse(match.Groups[1].Value, out var floorIndex)
            ? floorIndex
            : null;
    }

    private static BattleSceneAssetReference? ToSceneAsset(PackAssetReference? asset)
    {
        return asset is null
            ? null
            : new BattleSceneAssetReference(asset.Id, asset.SourcePath, asset.Kind, IsAnimated(asset));
    }

    private static bool IsAnimated(PackAssetReference asset)
    {
        return string.Equals(asset.Kind, "spriteSheetAnimation", StringComparison.OrdinalIgnoreCase)
               || string.Equals(asset.Kind, "animatedSprite", StringComparison.OrdinalIgnoreCase)
               || string.Equals(Path.GetExtension(asset.SourcePath), ".gif", StringComparison.OrdinalIgnoreCase);
    }

    private sealed record TowerBattlefieldCandidate(PackAssetReference Asset, int? FloorIndex);
}
