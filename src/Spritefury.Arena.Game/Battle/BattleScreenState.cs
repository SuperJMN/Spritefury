using SuppaBattle.Core;
using SuppaBattle.Presentation;

namespace Spritefury.Arena.Game.Battle;

public sealed record BattleScreenState(
    BattleSideScreenState PlayerSide,
    BattleSideScreenState EnemySide,
    IReadOnlyList<BattleActionScreenState> Actions,
    IReadOnlyList<BattleTimelineStep> Timeline,
    IReadOnlyList<string> Log,
    IReadOnlyList<BattleNarrationLine> Narration,
    BattleNarrationLine? CurrentNarration,
    IReadOnlyList<BattleScreenToken> FieldTokens,
    BattleOutcome Outcome,
    bool IsPlaybackLocked,
    int TurnNumber = 1,
    bool IsChoosingReplacement = false,
    BattleSceneAssetReference? BattleBackground = null)
{
    public bool AreActionsEnabled => !IsPlaybackLocked && Outcome.Kind == BattleOutcomeKind.InProgress;

    public BattleCombatantScreenState Player => PlayerSide.Active;

    public BattleCombatantScreenState Enemy => EnemySide.Active;
}

public sealed record BattleNarrationLine(
    string Text,
    string? Explanation,
    BattleNarrationKind Kind,
    BattleEventKind? EventKind = null,
    string? SubjectId = null,
    string? TargetId = null,
    string? SourceId = null,
    string? DetailId = null,
    int? Value = null,
    int ReadDelayMilliseconds = BattlePresentationTimings.EventDelayMilliseconds)
{
    public bool HasExplanation => !string.IsNullOrWhiteSpace(Explanation);
}

public enum BattleNarrationKind
{
    Action,
    Result,
    Problem,
    State,
    Trait,
    Info,
}

public sealed record BattleSideScreenState(
    string SideId,
    BattleCombatantScreenState Active,
    IReadOnlyList<BattleCombatantScreenState> Team,
    IReadOnlyList<BattleScreenToken> Tokens)
{
    public IReadOnlyList<BattleCombatantScreenState> Reserves =>
        Team.Where(x => !string.Equals(x.BattleId, Active.BattleId, StringComparison.OrdinalIgnoreCase)).ToArray();
}

public sealed record BattleCombatantScreenState(
    string BattleId,
    string ArchetypeId,
    string DisplayName,
    string AffinitiesSummary,
    IReadOnlyList<BattleAffinityScreenState> Affinities,
    int CurrentHealth,
    int MaxHealth,
    CombatantAssetReference? FrontAsset,
    CombatantAssetReference? BackAsset,
    CombatantAssetReference? PortraitAsset,
    IReadOnlyList<BattleScreenToken> Tokens,
    IReadOnlyList<BattleStatStageScreenState> StatStages,
    double? DisplayedHealthPercentOverride = null,
    CombatantAssetReference? IconAsset = null,
    int? Level = null,
    string LevelLabel = "Lv.",
    bool ShowHealthText = true)
{
    public string HealthText => $"{CurrentHealth}/{MaxHealth}";

    public int HealthPercent => MaxHealth <= 0 ? 0 : (int)Math.Round(CurrentHealth * 100m / MaxHealth);

    public string HealthPercentText => $"{HealthPercent}%";

    public double HealthPercentage => MaxHealth <= 0 ? 0d : CurrentHealth * 100d / MaxHealth;

    public double DisplayedHealthPercent => DisplayedHealthPercentOverride ?? HealthPercentage;

    public bool IsDefeated => CurrentHealth <= 0;

    public bool HasLevel => Level is > 0;

    public string LevelText => HasLevel ? $"{LevelLabel} {Level}" : string.Empty;

    public string DisplayTitleText => HasLevel ? $"{DisplayName} {LevelText}" : DisplayName;

    public CombatantAssetReference? FrontDisplayAsset => FrontAsset ?? PortraitAsset ?? BackAsset;

    public CombatantAssetReference? BackDisplayAsset => BackAsset ?? PortraitAsset ?? FrontAsset;

    public CombatantAssetReference? IconDisplayAsset => IconAsset ?? PortraitAsset ?? FrontDisplayAsset;
}

/// <param name="Duration">Rounds the token has left, or null when it does not expire.</param>
public sealed record BattleScreenToken(string Id, string DisplayName, int Stacks, int? Duration);

public sealed record BattleAffinityScreenState(
    string Id,
    string DisplayName,
    string AccentColor,
    string ForegroundColor,
    string SeparatorAfter);

public sealed record BattleStatStageScreenState(string StatId, string DisplayName, int Stage)
{
    public string DisplayText => $"{DisplayName} {FormatStage(Stage)}";

    private static string FormatStage(int stage)
    {
        return stage > 0 ? $"+{stage}" : stage.ToString();
    }
}

public sealed record CombatantAssetReference(
    string AssetId,
    string SourcePath,
    string Kind,
    bool IsAnimated);

public sealed record BattleSceneAssetReference(
    string AssetId,
    string SourcePath,
    string Kind,
    bool IsAnimated);

public sealed record BattleActionScreenState(
    BattleActionKind Kind,
    string CommandId,
    string DisplayName,
    string Summary,
    bool IsEnabled,
    string? TechniqueId = null,
    string? IncomingCombatantId = null,
    BattleActionVisualStyle? VisualStyle = null,
    BattleActionResourceState? Resource = null,
    BattleMoveDetailScreenState? MoveDetails = null)
{
    /// <summary>Why the action cannot be chosen, when something in the battle blocks it.</summary>
    public string? BlockedReason { get; init; }

    public BattleActionScreenState(
        string techniqueId,
        string displayName,
        string summary,
        bool isEnabled,
        BattleActionVisualStyle? visualStyle = null,
        BattleActionResourceState? resource = null,
        BattleMoveDetailScreenState? moveDetails = null)
        : this(BattleActionKind.Technique, $"technique:{techniqueId}", displayName, summary, isEnabled, techniqueId, VisualStyle: visualStyle, Resource: resource, MoveDetails: moveDetails)
    {
    }
}

public sealed record BattleMoveDetailScreenState(
    string TechniqueId,
    string DisplayName,
    string Description,
    string Summary,
    IReadOnlyList<BattleMoveDetailLineScreenState> DetailLines,
    IReadOnlyList<string> EffectLines)
{
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);

    public bool HasEffects => EffectLines.Count > 0;
}

public sealed record BattleMoveDetailLineScreenState(string Label, string Value);

public sealed record BattleActionVisualStyle(
    string AccentColor,
    string? ForegroundColor = null);

public sealed record BattleActionResourceState(
    string Label,
    int Current,
    int Maximum,
    int Cost)
{
    public int RemainingUses => Cost <= 0 ? 0 : Math.Max(0, Current) / Cost;

    public int MaximumUses => Cost <= 0 ? 0 : Math.Max(0, Maximum) / Cost;
}

public enum BattleActionKind
{
    Technique,
    Switch,
    Replacement,
}

public sealed record BattleTimelineStep(
    BattleTimelineStepKind Kind,
    string Text,
    string? SubjectId = null,
    string? TargetId = null,
    string? SourceId = null,
    int? Value = null,
    int? BaseValue = null,
    int? FinalValue = null,
    string? DetailId = null,
    BattleEventKind? EventKind = null,
    BattleNarrationLine? Narration = null,
    BattleTimelineStepVisibility Visibility = BattleTimelineStepVisibility.Narrated)
{
    public bool IsNarrated => Visibility == BattleTimelineStepVisibility.Narrated && Narration is not null;
}

public sealed record BattlePresentationFrame(
    BattleScreenState State,
    int DelayMilliseconds,
    BattleHealthAnimation? HealthAnimation = null,
    BattleVisualCue? VisualCue = null,
    BattleVisualCue? AudioCue = null,
    bool ContinueVisualCueAfterDelay = false);

public sealed record BattleVisualCue(
    AnimationStep Root,
    string? SubjectId,
    string? TargetId,
    string? SourceId,
    IReadOnlyDictionary<string, PackAssetReference> Assets,
    IReadOnlyList<CalculationTrace> Calculations,
    string? SubjectArchetypeId = null,
    string? TargetArchetypeId = null);

public sealed record BattleHealthAnimation(
    string CombatantId,
    int DurationMilliseconds);

public enum BattleTimelineStepKind
{
    TechniqueUsed,
    ResourceFallback,
    Miss,
    NoEffect,
    ActionFailed,
    Damage,
    Healing,
    Knockout,
    Switch,
    Token,
    Trait,
    StatStage,
    Info,
}

public enum BattleTimelineStepVisibility
{
    Narrated,
    Silent,
}

public sealed record BattleOutcome(BattleOutcomeKind Kind, string Text)
{
    public static BattleOutcome InProgress { get; } = new(BattleOutcomeKind.InProgress, "Battle in progress");

    public static BattleOutcome PlayerWon { get; } = new(BattleOutcomeKind.PlayerWon, "Victory");

    public static BattleOutcome EnemyWon { get; } = new(BattleOutcomeKind.EnemyWon, "Defeat");

    public static BattleOutcome Draw { get; } = new(BattleOutcomeKind.Draw, "Draw");
}

public enum BattleOutcomeKind
{
    InProgress,
    PlayerWon,
    EnemyWon,
    Draw,
}
