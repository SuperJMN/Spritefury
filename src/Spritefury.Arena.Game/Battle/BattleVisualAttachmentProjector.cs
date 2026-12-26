using SuppaBattle.Core;
using SuppaBattle.Presentation;

namespace Spritefury.Arena.Game.Battle;

public static class BattleVisualAttachmentProjector
{
    public static IReadOnlyList<BattleVisualAttachment> Project(LoadedPackSession session, BattleScreenState state)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(state);

        var attachments = new Dictionary<string, BattleVisualAttachment>(StringComparer.OrdinalIgnoreCase);
        foreach (var definition in session.Pack.Presentation.VisualAttachments)
        {
            if (!TryResolveVisual(session, definition, out var asset, out var animation))
            {
                continue;
            }

            AddMatchingAttachments(session, definition, asset, animation, state, attachments);
        }

        if (state.IsPlaybackLocked)
        {
            foreach (var definition in session.Pack.Presentation.VisualAttachments)
            {
                if (!TryResolveVisual(session, definition, out var asset, out var animation)
                    || BattlePresentationVisibilityPolicy.IsTokenHidden(session.Pack.Ruleset, definition.TokenId))
                {
                    continue;
                }

                AddTimelineAttachments(session, definition, asset, animation, state, attachments);
            }
        }

        return attachments.Values
            .Where(attachment => attachment.Scope != VisualAttachmentScope.Combatant
                                 || IsOnStage(state, attachment.OwnerId))
            .ToArray();
    }

    // Tokens outlive their combatant's presence: the engine keeps them after a defeat or a switch.
    private static bool IsOnStage(BattleScreenState state, string combatantId)
    {
        var isLeaving = state.Timeline.LastOrDefault() is { Kind: BattleTimelineStepKind.Switch } step
                        && string.Equals(step.SubjectId, combatantId, StringComparison.OrdinalIgnoreCase);
        return !isLeaving
               && new[] { state.Player, state.Enemy }.Any(active =>
                   !active.IsDefeated
                   && string.Equals(active.BattleId, combatantId, StringComparison.OrdinalIgnoreCase));
    }

    private static bool TryResolveVisual(
        LoadedPackSession session,
        VisualAttachmentDefinition definition,
        out PackAssetReference? asset,
        out AnimationStep? animation)
    {
        asset = null;
        animation = null;

        switch (definition.Kind)
        {
            case VisualAttachmentKind.Asset:
                return !string.IsNullOrWhiteSpace(definition.AssetId)
                       && session.Assets.TryGetValue(definition.AssetId, out asset);
            case VisualAttachmentKind.Animation:
                animation = session.Pack.Presentation.Animations.FirstOrDefault(x =>
                    string.Equals(x.Id, definition.AnimationId, StringComparison.OrdinalIgnoreCase))?.Root;
                return animation is not null;
            case VisualAttachmentKind.SpriteCluster:
                return definition.SpriteCluster is not null
                       && !string.IsNullOrWhiteSpace(definition.AssetId)
                       && session.Assets.TryGetValue(definition.AssetId, out asset);
            default:
                return true;
        }
    }

    private static void AddMatchingAttachments(
        LoadedPackSession session,
        VisualAttachmentDefinition definition,
        PackAssetReference? asset,
        AnimationStep? animation,
        BattleScreenState state,
        IDictionary<string, BattleVisualAttachment> attachments)
    {
        switch (definition.Scope)
        {
            case VisualAttachmentScope.Combatant:
                AddCombatantAttachment(session, definition, asset, animation, state.Player, attachments);
                AddCombatantAttachment(session, definition, asset, animation, state.Enemy, attachments);
                break;
            case VisualAttachmentScope.Side:
                AddSideAttachment(session, definition, asset, animation, state.PlayerSide, attachments);
                AddSideAttachment(session, definition, asset, animation, state.EnemySide, attachments);
                break;
            case VisualAttachmentScope.Field:
                if (HasToken(state.FieldTokens, definition.TokenId))
                {
                    AddAttachment(attachments, ToAttachment(session, definition, asset, animation, "field"));
                }

                break;
        }
    }

    private static void AddCombatantAttachment(
        LoadedPackSession session,
        VisualAttachmentDefinition definition,
        PackAssetReference? asset,
        AnimationStep? animation,
        BattleCombatantScreenState combatant,
        IDictionary<string, BattleVisualAttachment> attachments)
    {
        if (HasToken(combatant.Tokens, definition.TokenId))
        {
            AddAttachment(attachments, ToAttachment(session, definition, asset, animation, combatant.BattleId));
        }
    }

    private static void AddSideAttachment(
        LoadedPackSession session,
        VisualAttachmentDefinition definition,
        PackAssetReference? asset,
        AnimationStep? animation,
        BattleSideScreenState side,
        IDictionary<string, BattleVisualAttachment> attachments)
    {
        if (HasToken(side.Tokens, definition.TokenId))
        {
            AddAttachment(attachments, ToAttachment(session, definition, asset, animation, side.SideId));
        }
    }

    private static bool HasToken(IEnumerable<BattleScreenToken> tokens, string tokenId)
    {
        return tokens.Any(token => string.Equals(token.Id, tokenId, StringComparison.OrdinalIgnoreCase));
    }

    private static BattleVisualAttachment ToAttachment(
        LoadedPackSession session,
        VisualAttachmentDefinition definition,
        PackAssetReference? asset,
        AnimationStep? animation,
        string ownerId)
    {
        return new BattleVisualAttachment(
            definition.Id,
            definition.TokenId,
            definition.Scope,
            ownerId,
            asset,
            animation,
            session.Assets,
            definition.Target,
            definition.Layer,
            definition.Loop,
            definition.Kind,
            definition.Color,
            definition.Opacity,
            definition.SpriteCluster);
    }

    private static void AddTimelineAttachments(
        LoadedPackSession session,
        VisualAttachmentDefinition definition,
        PackAssetReference? asset,
        AnimationStep? animation,
        BattleScreenState state,
        IDictionary<string, BattleVisualAttachment> attachments)
    {
        foreach (var token in ActiveTimelineTokens(session, state))
        {
            if (token.Scope == definition.Scope
                && string.Equals(token.TokenId, definition.TokenId, StringComparison.OrdinalIgnoreCase))
            {
                AddAttachment(attachments, ToAttachment(session, definition, asset, animation, token.OwnerId));
            }
        }
    }

    private static IEnumerable<TimelineAttachmentToken> ActiveTimelineTokens(
        LoadedPackSession session,
        BattleScreenState state)
    {
        var active = new Dictionary<string, TimelineAttachmentToken>(StringComparer.OrdinalIgnoreCase);
        foreach (var step in state.Timeline)
        {
            if (step.Kind != BattleTimelineStepKind.Token
                || string.IsNullOrWhiteSpace(step.DetailId)
                || string.IsNullOrWhiteSpace(step.SubjectId)
                || BattlePresentationVisibilityPolicy.IsTokenHidden(session.Pack.Ruleset, step.DetailId))
            {
                continue;
            }

            var scope = session.Pack.Ruleset.FindToken(step.DetailId)?.Scope ?? TokenScope.Combatant;
            if (!TryResolveOwnerId(state, scope, step.SubjectId, out var ownerId))
            {
                continue;
            }

            var key = TimelineTokenKey(scope, ownerId, step.DetailId);
            switch (step.EventKind)
            {
                case BattleEventKind.TokenApplied:
                    active[key] = new TimelineAttachmentToken(step.DetailId, ToVisualAttachmentScope(scope), ownerId);
                    break;
                case BattleEventKind.TokenCleared:
                    active.Remove(key);
                    break;
            }
        }

        return active.Values.ToArray();
    }

    private static bool TryResolveOwnerId(
        BattleScreenState state,
        TokenScope scope,
        string subjectId,
        out string ownerId)
    {
        switch (scope)
        {
            case TokenScope.Combatant:
                ownerId = subjectId;
                return true;
            case TokenScope.Side:
                var side = SideForCombatant(state, subjectId);
                ownerId = side?.SideId ?? string.Empty;
                return side is not null;
            case TokenScope.Field:
            case TokenScope.Battle:
                ownerId = "field";
                return true;
            default:
                ownerId = string.Empty;
                return false;
        }
    }

    private static BattleSideScreenState? SideForCombatant(BattleScreenState state, string combatantId)
    {
        if (state.PlayerSide.Team.Any(x => string.Equals(x.BattleId, combatantId, StringComparison.OrdinalIgnoreCase)))
        {
            return state.PlayerSide;
        }

        return state.EnemySide.Team.Any(x => string.Equals(x.BattleId, combatantId, StringComparison.OrdinalIgnoreCase))
            ? state.EnemySide
            : null;
    }

    private static string TimelineTokenKey(TokenScope scope, string ownerId, string tokenId)
    {
        return $"{scope}:{ownerId}:{tokenId}";
    }

    private static VisualAttachmentScope ToVisualAttachmentScope(TokenScope scope)
    {
        return scope switch
        {
            TokenScope.Side => VisualAttachmentScope.Side,
            TokenScope.Field or TokenScope.Battle => VisualAttachmentScope.Field,
            _ => VisualAttachmentScope.Combatant,
        };
    }

    private static void AddAttachment(
        IDictionary<string, BattleVisualAttachment> attachments,
        BattleVisualAttachment attachment)
    {
        attachments[$"{attachment.Scope}:{attachment.OwnerId}:{attachment.Id}"] = attachment;
    }

    private sealed record TimelineAttachmentToken(string TokenId, VisualAttachmentScope Scope, string OwnerId);
}

public sealed record BattleVisualAttachment(
    string Id,
    string TokenId,
    VisualAttachmentScope Scope,
    string OwnerId,
    PackAssetReference? Asset,
    AnimationStep? Animation,
    IReadOnlyDictionary<string, PackAssetReference> Assets,
    ActorAnchor Target,
    string Layer,
    bool Loop,
    VisualAttachmentKind Kind = VisualAttachmentKind.Asset,
    string Color = "#FFDD44",
    decimal Opacity = 0.58m,
    SpriteClusterVisualDefinition? SpriteCluster = null);
