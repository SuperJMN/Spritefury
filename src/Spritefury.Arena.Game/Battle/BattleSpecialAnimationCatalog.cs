using SuppaBattle.Presentation;

namespace Spritefury.Arena.Game.Battle;

public static class BattleSpecialAnimationCatalog
{
    public const string FailAnimationId = "fail";
    public const string KnockoutAnimationId = "ko";
    public const string FaintAnimationId = "faint";
    public const string SwitchOutAnimationId = "switch-out";
    public const string SwitchInAnimationId = "switch-in";

    private const string FailAnimationPrefix = "fail:";
    private const string KnockoutAnimationPrefix = "ko:";
    private const string FaintAnimationPrefix = "faint:";
    private const string SwitchOutAnimationPrefix = "switch-out:";
    private const string SwitchInAnimationPrefix = "switch-in:";

    public static IReadOnlyList<BattleSpecialAnimationDefinition> Entries { get; } =
    [
        new(BattleSpecialAnimationKind.Fail, FailAnimationId, "Fail", "Shows a blocked or failed action"),
        new(BattleSpecialAnimationKind.Knockout, KnockoutAnimationId, "KO", "Plays a battle-deciding knockout cue"),
        new(BattleSpecialAnimationKind.Faint, FaintAnimationId, "Faint", "Fades out the selected combatant"),
        new(BattleSpecialAnimationKind.SwitchOut, SwitchOutAnimationId, "Switch Out", "Removes the selected combatant from the stage"),
        new(BattleSpecialAnimationKind.SwitchIn, SwitchInAnimationId, "Switch In", "Brings the selected combatant into the stage"),
    ];

    public static bool IsSpecialAnimationId(string? animationId)
    {
        return Matches(animationId, FailAnimationId, FailAnimationPrefix)
               || Matches(animationId, KnockoutAnimationId, KnockoutAnimationPrefix)
               || Matches(animationId, FaintAnimationId, FaintAnimationPrefix)
               || Matches(animationId, SwitchOutAnimationId, SwitchOutAnimationPrefix)
               || Matches(animationId, SwitchInAnimationId, SwitchInAnimationPrefix);
    }

    public static AnimationDefinition Resolve(
        LoadedPackSession session,
        BattleSpecialAnimationKind kind,
        string? archetypeId)
    {
        ArgumentNullException.ThrowIfNull(session);

        return kind switch
        {
            BattleSpecialAnimationKind.Fail => ResolveFail(session, archetypeId),
            BattleSpecialAnimationKind.Knockout => ResolveKnockout(session, archetypeId),
            BattleSpecialAnimationKind.Faint => ResolveFaint(session, archetypeId),
            BattleSpecialAnimationKind.SwitchOut => ResolveSwitchOut(session, archetypeId),
            BattleSpecialAnimationKind.SwitchIn => ResolveSwitchIn(session, archetypeId),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };
    }

    public static AnimationDefinition ResolveFail(LoadedPackSession session, string? archetypeId)
    {
        ArgumentNullException.ThrowIfNull(session);

        return FindSpecificOrFallback(session, archetypeId, FailAnimationPrefix, FailAnimationId)
               ?? new AnimationDefinition(FailAnimationId, GenericFailAnimation());
    }

    public static AnimationDefinition ResolveKnockout(LoadedPackSession session, string? archetypeId)
    {
        ArgumentNullException.ThrowIfNull(session);

        var animation = FindSpecificOrFallback(session, archetypeId, KnockoutAnimationPrefix, KnockoutAnimationId)
                        ?? FindSpecificOrFallback(session, archetypeId, FaintAnimationPrefix, FaintAnimationId)
                        ?? new AnimationDefinition(KnockoutAnimationId, GenericFaintAnimation());
        return EnsureFaintHidesActor(animation);
    }

    public static AnimationDefinition ResolveFaint(LoadedPackSession session, string? archetypeId)
    {
        ArgumentNullException.ThrowIfNull(session);

        var animation = FindSpecificOrFallback(session, archetypeId, FaintAnimationPrefix, FaintAnimationId)
                        ?? new AnimationDefinition(FaintAnimationId, GenericFaintAnimation());
        return EnsureFaintHidesActor(animation);
    }

    public static AnimationDefinition ResolveSwitchOut(LoadedPackSession session, string? archetypeId)
    {
        ArgumentNullException.ThrowIfNull(session);

        return FindSpecificOrFallback(session, archetypeId, SwitchOutAnimationPrefix, SwitchOutAnimationId)
               ?? new AnimationDefinition(SwitchOutAnimationId, GenericSwitchOutAnimation());
    }

    public static AnimationDefinition ResolveSwitchIn(LoadedPackSession session, string? archetypeId)
    {
        ArgumentNullException.ThrowIfNull(session);

        return FindSpecificOrFallback(session, archetypeId, SwitchInAnimationPrefix, SwitchInAnimationId)
               ?? new AnimationDefinition(SwitchInAnimationId, GenericSwitchInAnimation());
    }

    private static AnimationDefinition? FindSpecificOrFallback(
        LoadedPackSession session,
        string? archetypeId,
        string specificPrefix,
        string fallbackId)
    {
        if (!string.IsNullOrWhiteSpace(archetypeId)
            && FindAnimation(session, $"{specificPrefix}{archetypeId}") is { } exactAnimation)
        {
            return exactAnimation;
        }

        return FindAnimation(session, fallbackId);
    }

    private static AnimationStep GenericFaintAnimation()
    {
        return new ParallelStep([
            new FadeActorStep(ActorAnchor.User, 0m, 750, AnimationEasing.CubicEaseIn),
            new ShiftActorStep(ActorAnchor.User, 0m, 60m, 750, AnimationEasing.CubicEaseIn),
        ]);
    }

    private static AnimationStep GenericFailAnimation()
    {
        return new ParallelStep([
            new ShakeActorStep(ActorAnchor.User, 4m, 2, 160),
            new FlashStep(ActorAnchor.User, "#FFFFFF", 140),
        ]);
    }

    private static AnimationDefinition EnsureFaintHidesActor(AnimationDefinition animation)
    {
        return FaintHidesUserActor(animation.Root)
            ? animation
            : animation with { Root = AddFaintHideStep(animation.Root) };
    }

    private static AnimationStep AddFaintHideStep(AnimationStep root)
    {
        var hideActor = new FadeActorStep(ActorAnchor.User, 0m, 180, AnimationEasing.CubicEaseIn);
        return root is ParallelStep parallel
            ? parallel with { Steps = parallel.Steps.Concat([hideActor]).ToArray() }
            : new SequenceStep([root, hideActor]);
    }

    private static bool FaintHidesUserActor(AnimationStep step)
    {
        return step switch
        {
            FadeActorStep { Actor: ActorAnchor.User, Opacity: <= 0m } => true,
            SequenceStep sequence => sequence.Steps.Any(FaintHidesUserActor),
            ParallelStep parallel => parallel.Steps.Any(FaintHidesUserActor),
            _ => false,
        };
    }

    private static AnimationStep GenericSwitchOutAnimation()
    {
        return new ParallelStep([
            new FadeActorStep(ActorAnchor.User, 0m, 180, AnimationEasing.CubicEaseIn),
            new ShiftActorStep(ActorAnchor.User, -34m, 0m, 180, AnimationEasing.CubicEaseIn),
            new ScaleActorStep(ActorAnchor.User, 0.9m, 180, AnimationEasing.CubicEaseIn),
        ]);
    }

    private static AnimationStep GenericSwitchInAnimation()
    {
        return new SequenceStep([
            new PrepareEntryPoseStep(ActorAnchor.User, 44m, 0m, 0.92m, 0m),
            new ParallelStep([
                new FadeActorStep(ActorAnchor.User, 1m, 220, AnimationEasing.CubicEaseOut),
                new ReturnActorStep(ActorAnchor.User, 220, AnimationEasing.CubicEaseOut),
                new ScaleActorStep(ActorAnchor.User, 1m, 220, AnimationEasing.CubicEaseOut),
            ]),
            new ResetActorVisualStep(ActorAnchor.User),
        ]);
    }

    private static AnimationDefinition? FindAnimation(LoadedPackSession session, string? animationId)
    {
        if (string.IsNullOrWhiteSpace(animationId))
        {
            return null;
        }

        return session.Pack.Presentation.Animations.FirstOrDefault(x =>
            string.Equals(x.Id, animationId, StringComparison.OrdinalIgnoreCase));
    }

    private static bool Matches(string? animationId, string fallbackId, string specificPrefix)
    {
        return !string.IsNullOrWhiteSpace(animationId)
               && (string.Equals(animationId, fallbackId, StringComparison.OrdinalIgnoreCase)
                   || animationId.StartsWith(specificPrefix, StringComparison.OrdinalIgnoreCase));
    }
}

public sealed record BattleSpecialAnimationDefinition(
    BattleSpecialAnimationKind Kind,
    string Id,
    string Name,
    string Summary);

public enum BattleSpecialAnimationKind
{
    Fail,
    Knockout,
    Faint,
    SwitchOut,
    SwitchIn,
}
