using System.Diagnostics;
using Godot;
using Spritefury.Arena.Game.Battle;
using Spritefury.Arena.Game.Packs;
using Spritefury.Arena.Game.Tower;
using Spritefury.Arena.Godot.Audio;
using Spritefury.Arena.Godot.Battle;
using Spritefury.Arena.Godot.UI;

namespace Spritefury.Arena.Godot.Screens;

public enum BattleContextStyle
{
    Normal,
    Elite,
    Boss,
    Training,
}

public sealed record BattleContextInfo(
    string Text,
    BattleContextStyle Style = BattleContextStyle.Normal,
    string? Tooltip = null);

/// <summary>
/// Full battle screen: aspect-fitted 16:9 BattleStage, complete enemy/player status HUDs,
/// field tokens, narration bar, affinity-styled moves with live move detail panel,
/// reserve switch cards with icons, collapsible combat log and outcome controls.
/// </summary>
public partial class BattleScreen : Control
{
    private const float NarrationInnerHeight = 52f;
    private const float DockFixedHeight = 134f;
    private const float BottomTrayFixedHeight = 232f;

    private readonly AudioHost audio;
    private readonly float shaderScale;
    private readonly bool showPerfOverlay;
    private readonly List<double> frameTimesMs = [];

    private Control stageFrame = null!;
    private BattleStage stage = null!;
    private GodotBattleAnimationPlayer animationPlayer = null!;
    private BattleStatusCard enemyCard = null!;
    private BattleStatusCard playerCard = null!;
    private HFlowContainer fieldTokensRow = null!;
    private PanelContainer contextBadgePanel = null!;
    private Label contextBadgeLabel = null!;
    private Label narrationLabel = null!;
    private Label explanationLabel = null!;
    private Label perfLabel = null!;
    private Control actionArea = null!;
    private GridContainer movesGrid = null!;
    private PanelContainer moveDetailPanel = null!;
    private ScrollContainer moveDetailScroll = null!;
    private VBoxContainer moveDetailBox = null!;
    private VBoxContainer switchList = null!;
    private PanelContainer outcomeBar = null!;
    private Label outcomeLabel = null!;
    private Button rematchButton = null!;
    private Button backAfterBattleButton = null!;
    private Button speedToggleButton = null!;
    private Button logToggleButton = null!;
    private Button exitButton = null!;
    private CheckButton autoToggle = null!;
    private PanelContainer logOverlay = null!;
    private VBoxContainer logEntries = null!;
    private ScrollContainer logScroll = null!;
    private ColorRect exitConfirmOverlay = null!;
    private CenterContainer exitConfirmCenter = null!;
    private PanelContainer exitConfirmCard = null!;
    private Label exitConfirmMessageLabel = null!;
    private Button cancelExitButton = null!;
    private Button confirmExitButton = null!;

    private LoadedPackSession? session;
    private BattleSession? battle;
    private BattleTeamSetup? lastPlayerTeam;
    private BattleTeamSetup? lastRivalTeam;
    private readonly Dictionary<string, TowerMasteryVisualProfile> playerMasteryProfiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TowerMasteryVisualProfile> rivalMasteryProfiles = new(StringComparer.OrdinalIgnoreCase);
    private MasteryFeedbackLevel masteryFeedbackLevel = MasteryFeedbackLevel.Standard;
    private BattleSceneAssetReference? lastBackground;
    private PackAssetReference? lastMusic;
    private bool lastAllowRematch = true;
    private IBattleOpponentStrategy? lastOpponentStrategy;
    private BattleContextInfo? lastContext;
    private string? lastReturnButtonLabel;
    private string? exitConfirmationMessage;
    private float battleSpeedMultiplier = 1f;
    private Random random = new();
    private CancellationTokenSource? battleCts;
    private bool busy;
    private bool measuring;
    private int turnCounter;
    private string lastPerfLine = string.Empty;
    private double perfLabelElapsed;
    private ulong lastFrameUsec;
    private double renderCpuMs;
    private double shaderMs;
    private int shaderFrames;
    private double idleMs;
    private int idleFrames = -1;
    private int gc0;
    private int gc1;
    private string hitchNote = string.Empty;

    public BattleScreen(AudioHost audio, float shaderScale, bool showPerfOverlay = false)
    {
        this.audio = audio;
        this.shaderScale = shaderScale;
        this.showPerfOverlay = showPerfOverlay;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    public override void _Ready()
    {
        BuildUi();
    }

    public event Action? ExitRequested;

    public event Action? ReturnAfterBattleRequested;

    public event Action<BattleOutcomeKind>? BattleFinished;

    public event Action<float>? BattleSpeedChanged;

    public GodotBattleAnimationPlayer AnimationPlayer => animationPlayer;

    public bool IsLogOpen => logOverlay.Visible;

    public bool IsExitConfirmOpen => exitConfirmOverlay.Visible;

    public bool IsFinished => battle is not null && battle.ScreenState.Outcome.Kind != BattleOutcomeKind.InProgress;

    public float BattleSpeedMultiplier => battleSpeedMultiplier;

    public bool AutoPlay
    {
        get => autoToggle.ButtonPressed;
        set => autoToggle.ButtonPressed = value;
    }

    public TowerBattleSummary CreateTowerBattleSummary(TowerBattleOutcome outcome) =>
        battle?.CreateTowerBattleSummary(outcome) ?? TowerBattleSummary.FromOutcome(outcome);

    public BattleTeamCarryover? CapturePlayerTeamCarryover(string tokenCarryoverTag) =>
        battle?.CapturePlayerTeamCarryover(tokenCarryoverTag);

    public void SetShaderScale(float scale)
    {
        if (animationPlayer is not null)
        {
            animationPlayer.ShaderScale = Math.Clamp(scale, 0.25f, 1f);
        }
    }

    public void SetMasteryFeedbackLevel(MasteryFeedbackLevel level)
    {
        masteryFeedbackLevel = level;
        if (stage is not null)
        {
            stage.Player.SetMasteryFeedbackLevel(level);
            stage.Enemy.SetMasteryFeedbackLevel(level);
        }
    }

    public void SetBattleSpeed(float multiplier, bool notify = false)
    {
        battleSpeedMultiplier = multiplier >= 1.5f ? 2f : 1f;
        if (animationPlayer is not null)
        {
            animationPlayer.SpeedMultiplier = battleSpeedMultiplier;
        }

        UpdateSpeedButtonVisual();
        if (notify)
        {
            BattleSpeedChanged?.Invoke(battleSpeedMultiplier);
        }
    }

    public void CloseExitConfirm()
    {
        if (!exitConfirmOverlay.Visible)
        {
            return;
        }

        exitConfirmOverlay.Visible = false;
        RestorePrimaryFocus();
    }

    public void CloseLog()
    {
        logOverlay.Visible = false;
        RestorePrimaryFocus();
    }

    private void RestorePrimaryFocus()
    {
        if (outcomeBar.Visible)
        {
            (rematchButton.Visible ? rematchButton : backAfterBattleButton).GrabFocus();
            return;
        }

        foreach (var child in movesGrid.GetChildren())
        {
            if (child is Button { Disabled: false } button)
            {
                button.GrabFocus();
                return;
            }
        }

        foreach (var child in switchList.GetChildren())
        {
            if (child is Button { Disabled: false } button)
            {
                button.GrabFocus();
                return;
            }
        }
    }

    public void StartBattle(
        LoadedPackSession packSession,
        BattleTeamSetup playerTeam,
        BattleTeamSetup rivalTeam,
        Random rng,
        BattleSceneAssetReference? backgroundOverride = null,
        PackAssetReference? musicOverride = null,
        bool allowRematch = true,
        IBattleOpponentStrategy? opponentStrategy = null,
        int? seedOverride = null,
        BattleTeamCarryover? playerCarryover = null,
        IReadOnlyList<IBattleTurnStateEffect>? postTurnEffects = null,
        string? returnButtonLabel = null,
        BattleContextInfo? contextInfo = null,
        string? exitConfirmationMessage = null)
    {
        CancelActiveBattle();
        session = packSession;
        lastPlayerTeam = playerTeam;
        lastRivalTeam = rivalTeam;
        random = rng;
        lastBackground = backgroundOverride ?? (packSession.BattleBackground is { } asset
            ? new BattleSceneAssetReference(asset.Id, asset.SourcePath, asset.Kind, IsAnimated: false)
            : null);
        lastMusic = musicOverride;
        lastAllowRematch = allowRematch;
        lastOpponentStrategy = opponentStrategy;
        lastContext = contextInfo;
        lastReturnButtonLabel = returnButtonLabel;
        this.exitConfirmationMessage = exitConfirmationMessage;

        battleCts = new CancellationTokenSource();
        RebuildMasteryProfiles(packSession, playerTeam, rivalTeam);
        animationPlayer.ResetBattleVisuals();
        animationPlayer.SpeedMultiplier = battleSpeedMultiplier;
        battle = BattleSession.Start(
            packSession,
            playerTeam,
            rivalTeam,
            opponentStrategy: opponentStrategy,
            seed: seedOverride ?? rng.Next(),
            battleBackground: lastBackground,
            playerCarryover: playerCarryover,
            postTurnEffects: postTurnEffects);

        var theme = musicOverride ?? packSession.BattleTheme;
        if (theme is not null)
        {
            audio.PlayMusic(theme.SourcePath);
        }

        ApplyContextBadge(contextInfo);
        rematchButton.Visible = allowRematch;
        backAfterBattleButton.Text = returnButtonLabel ?? "← Volver";
        logOverlay.Visible = false;
        exitConfirmOverlay.Visible = false;
        GD.Print($"[battle] {string.Join(",", playerTeam.Members.Select(x => x.ArchetypeId))} vs {string.Join(",", rivalTeam.Members.Select(x => x.ArchetypeId))}");
        if (battle.OpeningPlayback is { } opening)
        {
            busy = true;
            _ = PlayOpening(battle, opening, battleCts.Token);
            return;
        }

        busy = false;
        ApplyState(battle.ScreenState);
        ScheduleAutoTurn();
    }

    private async Task PlayOpening(BattleSession openedBattle, BattleTurnPlayback opening, CancellationToken ct)
    {
        try
        {
            await PlayFrames(opening, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception exception)
        {
            GD.PrintErr(exception.ToString());
        }

        if (ct.IsCancellationRequested || !ReferenceEquals(battle, openedBattle))
        {
            return;
        }

        busy = false;
        ApplyState(openedBattle.ScreenState);
        ScheduleAutoTurn();
    }

    public void CancelActiveBattle()
    {
        measuring = false;
        busy = false;
        if (exitConfirmOverlay is not null)
        {
            exitConfirmOverlay.Visible = false;
        }

        if (battleCts is not null)
        {
            battleCts.Cancel();
            battleCts.Dispose();
            battleCts = null;
        }

        animationPlayer?.ResetBattleVisuals();
    }

    public override void _ExitTree()
    {
        CancelActiveBattle();
        animationPlayer?.Dispose();
    }

    public override void _Process(double delta)
    {
        if (!Visible)
        {
            return;
        }

        var now = Time.GetTicksUsec();
        var realDelta = lastFrameUsec == 0 ? delta : (now - lastFrameUsec) / 1_000_000d;
        lastFrameUsec = now;
        delta = realDelta;

        var viewportRid = GetViewport().GetViewportRid();
        if (measuring)
        {
            frameTimesMs.Add(delta * 1000d);
            if (animationPlayer.ActiveShaderEffects > 0)
            {
                shaderMs += delta * 1000d;
                shaderFrames++;
            }

            renderCpuMs += RenderingServer.ViewportGetMeasuredRenderTimeCpu(viewportRid) + RenderingServer.GetFrameSetupTimeCpu();
            if (delta > 0.05d)
            {
                GD.Print($"[hitch] ms={delta * 1000d:0} gc0={GC.CollectionCount(0) - gc0} gc1={GC.CollectionCount(1) - gc1} steps={string.Join(">", animationPlayer.RecentSteps)} note={hitchNote}");
            }

            gc0 = GC.CollectionCount(0);
            gc1 = GC.CollectionCount(1);
            hitchNote = string.Empty;
        }
        else if (idleFrames >= 0)
        {
            idleMs += delta * 1000d;
            idleFrames++;
        }

        if (!showPerfOverlay)
        {
            return;
        }

        perfLabelElapsed += delta;
        if (perfLabelElapsed < 0.5d)
        {
            return;
        }

        perfLabelElapsed = 0d;
        var unimplemented = animationPlayer.UnimplementedSteps.Count == 0
            ? string.Empty
            : $"\nSin portar: {string.Join(", ", animationPlayer.UnimplementedSteps.Select(x => $"{x.Key}×{x.Value}"))}";
        perfLabel.Text = $"{Engine.GetFramesPerSecond():0} FPS · {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame)} draw calls\n{lastPerfLine}{unimplemented}";
    }

    private async Task RunCommand(BattleCommand command, string label)
    {
        if (battle is null || busy || battleCts is null)
        {
            return;
        }

        var ct = battleCts.Token;
        busy = true;
        RefreshActions(battle.ScreenState);
        try
        {
            var watch = Stopwatch.StartNew();
            var current = battle;
            var playback = await Task.Run(() => current.ChooseCommand(command), ct);
            var simulationMs = watch.Elapsed.TotalMilliseconds;

            frameTimesMs.Clear();
            renderCpuMs = shaderMs = 0d;
            shaderFrames = 0;
            gc0 = GC.CollectionCount(0);
            gc1 = GC.CollectionCount(1);
            measuring = true;
            await PlayFrames(playback, ct);
            measuring = false;
            ReportTurn(label, simulationMs);
        }
        catch (OperationCanceledException)
        {
            measuring = false;
            return;
        }
        catch (Exception exception)
        {
            measuring = false;
            GD.PrintErr(exception.ToString());
            narrationLabel.Text = exception.Message;
        }

        if (ct.IsCancellationRequested || battle is null)
        {
            return;
        }

        busy = false;
        ApplyState(battle.ScreenState);
        if (battle.ScreenState.Outcome.Kind != BattleOutcomeKind.InProgress)
        {
            BattleFinished?.Invoke(battle.ScreenState.Outcome.Kind);
        }

        ScheduleAutoTurn();
    }

    private async Task PlayFrames(BattleTurnPlayback playback, CancellationToken ct)
    {
        var activeCue = Task.CompletedTask;
        foreach (var frame in playback.PlaybackFrames)
        {
            ct.ThrowIfCancellationRequested();
            ApplyState(frame.State);
            if (frame.VisualCue is { } cue)
            {
                await activeCue;
                activeCue = animationPlayer.Play(cue, ct);
            }

            if (frame.AudioCue is { } audioCue)
            {
                await animationPlayer.Play(audioCue, ct);
            }

            if (frame.HealthAnimation is { } health)
            {
                await AnimateHealth(frame.State, health, ct);
            }

            if (frame.DelayMilliseconds > 0)
            {
                await DelayMs(frame.DelayMilliseconds, ct);
            }

            if (!frame.ContinueVisualCueAfterDelay)
            {
                await activeCue;
            }
        }

        await activeCue;
    }

    private async Task AnimateHealth(BattleScreenState state, BattleHealthAnimation animation, CancellationToken ct)
    {
        var combatant = state.GetCombatant(animation.CombatantId);
        var card = string.Equals(combatant.BattleId, state.Player.BattleId, StringComparison.OrdinalIgnoreCase) ? playerCard
            : string.Equals(combatant.BattleId, state.Enemy.BattleId, StringComparison.OrdinalIgnoreCase) ? enemyCard
            : null;
        if (card is null || animation.DurationMilliseconds <= 0)
        {
            return;
        }

        var start = card.HealthBar.Value;
        var target = combatant.HealthPercentage;
        var scaledDuration = Math.Max(1d, animation.DurationMilliseconds / (double)battleSpeedMultiplier);
        var startTick = Time.GetTicksUsec();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var progress = Math.Clamp((Time.GetTicksUsec() - startTick) / 1000d / scaledDuration, 0d, 1d);
            var current = start + (target - start) * progress;
            card.HealthBar.Value = current;
            card.UpdateHealthColor(current);
            if (progress >= 1d)
            {
                break;
            }

            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }

    private async Task DelayMs(int durationMs, CancellationToken ct)
    {
        var scaledDuration = durationMs / (double)battleSpeedMultiplier;
        var start = Time.GetTicksUsec();
        while ((Time.GetTicksUsec() - start) / 1000d < scaledDuration)
        {
            ct.ThrowIfCancellationRequested();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }

    private void ReportTurn(string label, double simulationMs)
    {
        if (frameTimesMs.Count == 0)
        {
            return;
        }

        var sorted = frameTimesMs.OrderBy(x => x).ToArray();
        var average = sorted.Average();
        var p99 = sorted[(int)Math.Min(sorted.Length - 1, sorted.Length * 0.99)];
        lastPerfLine = $"Turno {++turnCounter}: media {average:0.0} ms · p99 {p99:0.0} · máx {sorted[^1]:0.0}";
        var median = sorted[sorted.Length / 2];
        var idle = idleFrames > 0 ? idleMs / idleFrames : 0d;
        GD.Print($"[perf] turn={turnCounter} action={label} frames={sorted.Length} avgMs={average:0.00} medianMs={median:0.00} p99Ms={p99:0.00} maxMs={sorted[^1]:0.00} over20={sorted.Count(x => x > 20d)} over34={sorted.Count(x => x > 34d)} over50={sorted.Count(x => x > 50d)} shaderFrames={shaderFrames} shaderAvgMs={(shaderFrames > 0 ? shaderMs / shaderFrames : 0d):0.0} renderCpuMs={renderCpuMs / sorted.Length:0.00} idleMs={idle:0.00} simMs={simulationMs:0.0}");
        idleMs = 0d;
        idleFrames = 0;
    }

    private void ScheduleAutoTurn()
    {
        if (!autoToggle.ButtonPressed || battle is null)
        {
            return;
        }

        var timer = GetTree().CreateTimer(0.35d / battleSpeedMultiplier);
        timer.Timeout += () =>
        {
            if (!Visible || !autoToggle.ButtonPressed || battle is null || busy)
            {
                return;
            }

            var state = battle.ScreenState;
            if (state.Outcome.Kind != BattleOutcomeKind.InProgress)
            {
                if (session is not null && lastPlayerTeam is not null && lastRivalTeam is not null)
                {
                    StartBattle(session, lastPlayerTeam, lastRivalTeam, random, lastBackground);
                }

                return;
            }

            var options = state.Actions.Where(x => x.IsEnabled && x.Kind != BattleActionKind.Switch).ToArray();
            if (options.Length == 0)
            {
                options = state.Actions.Where(x => x.IsEnabled).ToArray();
            }

            if (options.Length > 0)
            {
                var action = options[random.Next(options.Length)];
                _ = RunCommand(ToCommand(action), action.CommandId);
            }
        };
    }

    private void ApplyState(BattleScreenState state)
    {
        hitchNote += "state;";
        stage.SetBackground(state.BattleBackground?.SourcePath, state.BattleBackground?.IsAnimated ?? false);
        stage.Player.SetAsset(state.Player.BackDisplayAsset?.SourcePath, state.Player.BackDisplayAsset?.IsAnimated ?? false);
        stage.Enemy.SetAsset(state.Enemy.FrontDisplayAsset?.SourcePath, state.Enemy.FrontDisplayAsset?.IsAnimated ?? false);

        playerMasteryProfiles.TryGetValue(state.Player.ArchetypeId, out var playerMastery);
        rivalMasteryProfiles.TryGetValue(state.Enemy.ArchetypeId, out var rivalMastery);
        stage.Player.SetMasteryProfile(playerMastery, masteryFeedbackLevel);
        stage.Enemy.SetMasteryProfile(rivalMastery, masteryFeedbackLevel);

        if (session is not null)
        {
            animationPlayer.SetVisualAttachments(BattleVisualAttachmentProjector.Project(session, state));
        }

        if (state.Player.IsDefeated)
        {
            animationPlayer.RemoveActorSurface(stage.Player);
        }

        if (state.Enemy.IsDefeated)
        {
            animationPlayer.RemoveActorSurface(stage.Enemy);
        }

        playerCard.Bind(state.PlayerSide, playerMastery);
        enemyCard.Bind(state.EnemySide, rivalMastery);
        RebuildFieldTokens(state.FieldTokens);
        RebuildLog(state.Log);

        if (state.Outcome.Kind != BattleOutcomeKind.InProgress)
        {
            narrationLabel.Text = FormatOutcomeHeadline(state.Outcome);
            explanationLabel.Visible = false;
        }
        else if (state.CurrentNarration is { } line)
        {
            narrationLabel.Text = line.Text;
            explanationLabel.Text = line.Explanation ?? string.Empty;
            explanationLabel.Visible = line.HasExplanation;
        }
        else
        {
            narrationLabel.Text = state.IsChoosingReplacement
                ? "Elige el siguiente combatiente para entrar en combate."
                : state.Log.LastOrDefault() ?? $"Turno {state.TurnNumber} · ¿Qué hará {state.Player.DisplayName}?";
            explanationLabel.Visible = false;
        }

        RefreshActions(state);
    }

    private void RebuildMasteryProfiles(LoadedPackSession packSession, BattleTeamSetup playerTeam, BattleTeamSetup rivalTeam)
    {
        playerMasteryProfiles.Clear();
        rivalMasteryProfiles.Clear();
        var ruleset = packSession.Pack.Ruleset;

        foreach (var member in playerTeam.Members)
        {
            if (member.MasteryPoints > 0)
            {
                playerMasteryProfiles[member.ArchetypeId] = TowerMasteryService.CreateVisualProfile(ruleset, member);
            }
        }

        foreach (var member in rivalTeam.Members)
        {
            if (member.MasteryPoints > 0)
            {
                rivalMasteryProfiles[member.ArchetypeId] = TowerMasteryService.CreateVisualProfile(ruleset, member);
            }
        }
    }

    private void RebuildFieldTokens(IReadOnlyList<BattleScreenToken> tokens)
    {
        ClearChildren(fieldTokensRow);
        foreach (var token in tokens)
        {
            var text = token.Duration is > 0 ? $"{token.DisplayName} ({token.Duration}t)" : token.DisplayName;
            fieldTokensRow.AddChild(ArenaTheme.CreateBadge(text, new Color("#315D75"), ArenaTheme.TextPrimary, 12));
        }

        fieldTokensRow.Visible = tokens.Count > 0;
    }

    private void RebuildLog(IReadOnlyList<string> lines)
    {
        ClearChildren(logEntries);
        foreach (var entry in lines)
        {
            logEntries.AddChild(ArenaTheme.CreateLabel($"• {entry}", 14, ArenaTheme.TextSecondary, wrap: true));
        }

        Callable.From(() =>
        {
            if (IsInstanceValid(logScroll))
            {
                logScroll.ScrollVertical = (int)logScroll.GetVScrollBar().MaxValue;
            }
        }).CallDeferred();
    }

    private void RefreshActions(BattleScreenState state)
    {
        ClearChildren(movesGrid);
        ClearChildren(switchList);

        var isFinished = !busy && state.Outcome.Kind != BattleOutcomeKind.InProgress;
        if (isFinished && exitConfirmOverlay.Visible)
        {
            exitConfirmOverlay.Visible = false;
        }

        outcomeBar.Visible = isFinished;
        actionArea.Visible = !isFinished;

        if (isFinished)
        {
            outcomeLabel.Text = FormatOutcomeHeadline(state.Outcome);
            (rematchButton.Visible ? rematchButton : backAfterBattleButton).GrabFocus();
            return;
        }

        if (busy)
        {
            ShowMoveDetailMessage("Resolviendo turno…");
            return;
        }

        var moveActions = state.Actions.Where(x => x.Kind == BattleActionKind.Technique).ToArray();
        var switchActions = state.Actions.Where(x => x.Kind is BattleActionKind.Switch or BattleActionKind.Replacement).ToArray();

        Button? firstFocus = null;
        BattleMoveDetailScreenState? initialDetail = null;

        foreach (var action in moveActions)
        {
            var btn = CreateMoveButton(action);
            btn.Pressed += () => _ = RunCommand(ToCommand(action), action.CommandId);
            if (action.MoveDetails is { } details)
            {
                initialDetail ??= action.IsEnabled ? details : null;
                btn.FocusEntered += () => ShowMoveDetails(details);
                btn.MouseEntered += () => ShowMoveDetails(details);
            }

            movesGrid.AddChild(btn);
            if (firstFocus is null && !btn.Disabled)
            {
                firstFocus = btn;
            }
        }

        var reserveLookup = state.PlayerSide.Team.ToDictionary(x => x.BattleId, StringComparer.OrdinalIgnoreCase);
        foreach (var action in switchActions)
        {
            reserveLookup.TryGetValue(action.IncomingCombatantId ?? string.Empty, out var combatant);
            var btn = CreateSwitchButton(action, combatant);
            btn.Pressed += () => _ = RunCommand(ToCommand(action), action.CommandId);
            btn.FocusEntered += () => ShowSwitchDetails(action, combatant);
            btn.MouseEntered += () => ShowSwitchDetails(action, combatant);
            switchList.AddChild(btn);
            if (firstFocus is null && !btn.Disabled)
            {
                firstFocus = btn;
            }
        }

        if (state.IsChoosingReplacement)
        {
            ShowMoveDetailMessage("Tu combatiente ha caído.\nElige un relevo del equipo para continuar.");
        }
        else if (initialDetail is not null)
        {
            ShowMoveDetails(initialDetail);
        }
        else
        {
            ShowMoveDetailMessage("Elige una acción para este turno.");
        }

        firstFocus?.GrabFocus();
    }

    private Button CreateMoveButton(BattleActionScreenState action)
    {
        var button = new Button
        {
            Disabled = !action.IsEnabled,
            CustomMinimumSize = new Vector2(200, 62),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            TooltipText = action.Summary,
        };

        var accent = action.VisualStyle is { } style
            ? ArenaTheme.ParsePackColor(style.AccentColor, ArenaTheme.Action)
            : ArenaTheme.Action;
        // A blocked button turns dark, where the dark text of some packs cannot be read.
        var fg = action.BlockedReason is not null
            ? ArenaTheme.TextPrimary
            : action.VisualStyle is { ForegroundColor: { Length: > 0 } fgHex }
            ? ArenaTheme.ParsePackColor(fgHex, ArenaTheme.TextPrimary)
            : ArenaTheme.TextPrimary;
        ArenaTheme.StyleButton(button, accent.Darkened(0.18f), fg, 16, radius: 10, padH: 12, padV: 8);

        var margin = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 12);
        margin.AddThemeConstantOverride("margin_right", 12);
        margin.AddThemeConstantOverride("margin_top", 6);
        margin.AddThemeConstantOverride("margin_bottom", 6);
        button.AddChild(margin);

        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 8);
        margin.AddChild(row);

        var nameLabel = ArenaTheme.CreateLabel(action.DisplayName, 17, fg, outline: false);
        nameLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        nameLabel.VerticalAlignment = VerticalAlignment.Center;
        nameLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        nameLabel.MouseFilter = MouseFilterEnum.Ignore;
        if (action.BlockedReason is { } reason)
        {
            // Touch screens have no hover, so the reason has to be on the button itself.
            button.TooltipText = reason;
            var text = new VBoxContainer
            {
                MouseFilter = MouseFilterEnum.Ignore,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Alignment = BoxContainer.AlignmentMode.Center,
            };
            text.AddThemeConstantOverride("separation", 0);
            text.AddChild(nameLabel);
            var reasonLabel = ArenaTheme.CreateLabel(reason, 12, fg, outline: false);
            reasonLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            reasonLabel.MouseFilter = MouseFilterEnum.Ignore;
            text.AddChild(reasonLabel);
            row.AddChild(text);
            row.Modulate = new Color(1f, 1f, 1f, 0.75f);
        }
        else
        {
            row.AddChild(nameLabel);
        }

        if (action.Resource is { } res)
        {
            var resLabel = ArenaTheme.CreateLabel($"{res.RemainingUses}/{res.MaximumUses}", 12, fg with { A = 0.85f }, HorizontalAlignment.Right);
            resLabel.VerticalAlignment = VerticalAlignment.Bottom;
            resLabel.MouseFilter = MouseFilterEnum.Ignore;
            row.AddChild(resLabel);
        }

        return button;
    }

    private Button CreateSwitchButton(BattleActionScreenState action, BattleCombatantScreenState? combatant)
    {
        var tooltip = action.Summary;
        if (combatant is { IsDefeated: false, Tokens.Count: > 0 })
        {
            tooltip = $"{tooltip} · Estados: {string.Join(", ", combatant.Tokens.Select(FormatTokenBadge))}";
        }

        var button = new Button
        {
            Disabled = !action.IsEnabled,
            CustomMinimumSize = new Vector2(215, 62),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            TooltipText = tooltip,
        };
        var baseColor = action.Kind == BattleActionKind.Replacement ? ArenaTheme.Primary : ArenaTheme.Secondary;
        ArenaTheme.StyleButton(button, baseColor, ArenaTheme.TextPrimary, 14, radius: 10, padH: 10, padV: 4);

        var margin = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 8);
        margin.AddThemeConstantOverride("margin_right", 10);
        margin.AddThemeConstantOverride("margin_top", 3);
        margin.AddThemeConstantOverride("margin_bottom", 3);
        button.AddChild(margin);

        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 8);
        margin.AddChild(row);

        if (combatant?.IconDisplayAsset is { } iconAsset && ArenaTheme.LoadTrimmedIcon(iconAsset.SourcePath) is { } iconTex)
        {
            row.AddChild(new TextureRect
            {
                Texture = iconTex,
                CustomMinimumSize = new Vector2(36, 36),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
                MouseFilter = MouseFilterEnum.Ignore,
            });
        }

        var info = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        info.AddThemeConstantOverride("separation", 2);
        var prefix = action.Kind == BattleActionKind.Replacement ? "→ " : "⇄ ";
        var title = ArenaTheme.CreateLabel(prefix + (combatant?.DisplayName ?? action.DisplayName), 14, ArenaTheme.TextPrimary);
        title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        title.MouseFilter = MouseFilterEnum.Ignore;
        info.AddChild(title);

        if (combatant is not null)
        {
            var subRow = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            subRow.AddThemeConstantOverride("separation", 5);

            var hpColor = combatant.IsDefeated ? ArenaTheme.TextMuted : ArenaTheme.HealthColorForPercent(combatant.HealthPercentage);
            var sub = ArenaTheme.CreateLabel(combatant.IsDefeated ? "Debilitado" : $"{combatant.HealthText} ({combatant.HealthPercentText})", 12, hpColor);
            sub.MouseFilter = MouseFilterEnum.Ignore;
            subRow.AddChild(sub);

            if (!combatant.IsDefeated && combatant.Tokens.Count > 0)
            {
                var firstBadge = FormatTokenBadge(combatant.Tokens[0]);
                var badgeText = combatant.Tokens.Count > 1 ? $"{firstBadge} +{combatant.Tokens.Count - 1}" : firstBadge;
                var badge = ArenaTheme.CreateBadge(badgeText, new Color("#7D5A2E"), ArenaTheme.TextPrimary, 10);
                badge.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                subRow.AddChild(badge);
            }

            info.AddChild(subRow);
        }

        row.AddChild(info);
        return button;
    }

    private static string FormatTokenBadge(BattleScreenToken token)
    {
        var text = token.DisplayName;
        if (token.Stacks > 1)
        {
            text += $" ×{token.Stacks}";
        }

        if (token.Duration is > 0)
        {
            text += $" ({token.Duration}t)";
        }

        return text;
    }

    private void ShowMoveDetails(BattleMoveDetailScreenState details)
    {
        ClearChildren(moveDetailBox);
        moveDetailScroll.ScrollVertical = 0;
        moveDetailBox.AddChild(ArenaTheme.CreateLabel(details.DisplayName, 15, ArenaTheme.TextPrimary, wrap: true));

        if (details.DetailLines.Count > 0)
        {
            var meta = string.Join(" · ", details.DetailLines.Select(x => $"{x.Label}: {x.Value}"));
            moveDetailBox.AddChild(ArenaTheme.CreateLabel(meta, 12, ArenaTheme.FocusRing, wrap: true));
        }

        if (details.HasDescription)
        {
            moveDetailBox.AddChild(ArenaTheme.CreateLabel(details.Description, 12, ArenaTheme.TextSecondary, wrap: true));
        }

        if (details.HasEffects)
        {
            foreach (var effect in details.EffectLines)
            {
                moveDetailBox.AddChild(ArenaTheme.CreateLabel($"• {effect}", 12, ArenaTheme.TextMuted, wrap: true));
            }
        }
    }

    private void ShowSwitchDetails(BattleActionScreenState action, BattleCombatantScreenState? combatant)
    {
        ClearChildren(moveDetailBox);
        moveDetailScroll.ScrollVertical = 0;
        if (combatant is null)
        {
            moveDetailBox.AddChild(ArenaTheme.CreateLabel(action.DisplayName, 15, ArenaTheme.TextPrimary));
            moveDetailBox.AddChild(ArenaTheme.CreateLabel(action.Summary, 12, ArenaTheme.TextSecondary, wrap: true));
            return;
        }

        moveDetailBox.AddChild(ArenaTheme.CreateLabel(combatant.DisplayTitleText, 15, ArenaTheme.TextPrimary));
        if (!string.IsNullOrWhiteSpace(combatant.AffinitiesSummary))
        {
            moveDetailBox.AddChild(ArenaTheme.CreateLabel(combatant.AffinitiesSummary, 12, ArenaTheme.FocusRing, wrap: true));
        }

        moveDetailBox.AddChild(ArenaTheme.CreateLabel($"Salud: {combatant.HealthText} ({combatant.HealthPercentText})", 12, ArenaTheme.TextSecondary));
        if (combatant.Tokens.Count > 0)
        {
            moveDetailBox.AddChild(ArenaTheme.CreateLabel("Estados: " + string.Join(", ", combatant.Tokens.Select(FormatTokenBadge)), 12, ArenaTheme.HpMedium, wrap: true));
        }
    }

    private void ShowMoveDetailMessage(string message)
    {
        ClearChildren(moveDetailBox);
        moveDetailScroll.ScrollVertical = 0;
        moveDetailBox.AddChild(ArenaTheme.CreateLabel(message, 14, ArenaTheme.TextSecondary, wrap: true));
    }

    private static string FormatOutcomeHeadline(BattleOutcome outcome) => outcome.Kind switch
    {
        BattleOutcomeKind.PlayerWon => "🏆 ¡Victoria!",
        BattleOutcomeKind.EnemyWon => "💀 Derrota",
        BattleOutcomeKind.Draw => "⚖️ Empate",
        _ => outcome.Text,
    };

    private static BattleCommand ToCommand(BattleActionScreenState action) => action.Kind switch
    {
        BattleActionKind.Technique => BattleCommand.UseTechnique(action.TechniqueId!),
        BattleActionKind.Switch => BattleCommand.SwitchTo(action.IncomingCombatantId!),
        _ => BattleCommand.ReplaceWith(action.IncomingCombatantId!),
    };

    private void BuildUi()
    {
        var root = new VBoxContainer();
        root.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        root.AddThemeConstantOverride("separation", 0);
        AddChild(root);

        // Top section: 16:9 stage centered in available space
        var stageArea = new Control { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        root.AddChild(stageArea);

        var aspect = new AspectRatioContainer
        {
            Ratio = BattleStage.SceneWidth / BattleStage.SceneHeight,
            StretchMode = AspectRatioContainer.StretchModeEnum.Fit,
        };
        aspect.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        stageArea.AddChild(aspect);

        stageFrame = new Control { ClipContents = true };
        aspect.AddChild(stageFrame);

        stage = new BattleStage();
        stageFrame.AddChild(stage);
        stageFrame.Resized += FitStageToFrame;
        Callable.From(FitStageToFrame).CallDeferred();

        animationPlayer = new GodotBattleAnimationPlayer(stage, audio)
        {
            ShaderScale = shaderScale,
        };

        // HUD overlays anchored to stageFrame
        enemyCard = new BattleStatusCard(alignRight: false);
        var enemyAnchor = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        enemyAnchor.SetAnchorsAndOffsetsPreset(LayoutPreset.TopLeft);
        enemyAnchor.AddThemeConstantOverride("margin_left", 14);
        enemyAnchor.AddThemeConstantOverride("margin_top", 12);
        enemyAnchor.AddChild(enemyCard);
        stageFrame.AddChild(enemyAnchor);

        fieldTokensRow = new HFlowContainer { MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        fieldTokensRow.SetAnchorsAndOffsetsPreset(LayoutPreset.CenterTop);
        fieldTokensRow.OffsetTop = 12;
        fieldTokensRow.OffsetLeft = -80;
        fieldTokensRow.OffsetRight = 240;
        fieldTokensRow.AddThemeConstantOverride("h_separation", 6);
        stageFrame.AddChild(fieldTokensRow);

        var topRightAnchor = new MarginContainer();
        topRightAnchor.SetAnchorsAndOffsetsPreset(LayoutPreset.TopRight);
        topRightAnchor.GrowHorizontal = GrowDirection.Begin;
        topRightAnchor.AddThemeConstantOverride("margin_right", 14);
        topRightAnchor.AddThemeConstantOverride("margin_top", 12);
        stageArea.AddChild(topRightAnchor);

        var topRightCol = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Begin };
        topRightCol.AddThemeConstantOverride("separation", 6);
        topRightAnchor.AddChild(topRightCol);

        var topRightRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        topRightRow.AddThemeConstantOverride("separation", 8);
        topRightCol.AddChild(topRightRow);

        speedToggleButton = ArenaTheme.CreateSecondaryButton("⏩ 1x", 13, new Vector2(68, 34));
        speedToggleButton.TooltipText = "Cambiar velocidad de combate (1x / 2x)";
        speedToggleButton.Pressed += () => SetBattleSpeed(battleSpeedMultiplier >= 1.5f ? 1f : 2f, notify: true);
        topRightRow.AddChild(speedToggleButton);

        logToggleButton = ArenaTheme.CreateSecondaryButton("📜 Registro", 13, new Vector2(106, 34));
        logToggleButton.Pressed += () => logOverlay.Visible = !logOverlay.Visible;
        topRightRow.AddChild(logToggleButton);

        exitButton = ArenaTheme.CreateDestructiveButton("✕ Salir", 13, new Vector2(84, 34));
        exitButton.Pressed += HandleExitButtonPressed;
        topRightRow.AddChild(exitButton);

        // Optional battle context badge (Tower floor/boss or Training round) right under top-right controls
        contextBadgePanel = new PanelContainer
        {
            Visible = false,
            SizeFlagsHorizontal = SizeFlags.ShrinkEnd,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        contextBadgeLabel = ArenaTheme.CreateLabel(string.Empty, 12, ArenaTheme.TextPrimary, HorizontalAlignment.Right, outline: true);
        contextBadgeLabel.MouseFilter = MouseFilterEnum.Ignore;
        contextBadgePanel.AddChild(contextBadgeLabel);
        topRightCol.AddChild(contextBadgePanel);

        perfLabel = ArenaTheme.CreateLabel(string.Empty, 12, ArenaTheme.TextPrimary, HorizontalAlignment.Right, outline: true);
        perfLabel.Visible = showPerfOverlay;
        topRightCol.AddChild(perfLabel);

        playerCard = new BattleStatusCard(alignRight: true);
        var playerAnchor = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        playerAnchor.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomRight);
        playerAnchor.GrowHorizontal = GrowDirection.Begin;
        playerAnchor.GrowVertical = GrowDirection.Begin;
        playerAnchor.AddThemeConstantOverride("margin_right", 14);
        playerAnchor.AddThemeConstantOverride("margin_bottom", 12);
        playerAnchor.AddChild(playerCard);
        stageFrame.AddChild(playerAnchor);

        // Bottom tray: locked total height so stage NEVER shifts vertically during combat
        var bottomTray = new PanelContainer
        {
            CustomMinimumSize = new Vector2(0, BottomTrayFixedHeight),
            SizeFlagsVertical = SizeFlags.ShrinkEnd,
        };
        bottomTray.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.Surface, ArenaTheme.Border, 1, 0, 16, 10));
        root.AddChild(bottomTray);

        var bottomCol = new VBoxContainer();
        bottomCol.AddThemeConstantOverride("separation", 8);
        bottomTray.AddChild(bottomCol);

        // Narration bar: fixed 2-line inner slot with clipping so 1 vs 2 lines never shifts layout
        var narrationPanel = new PanelContainer();
        narrationPanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.SurfaceInset, ArenaTheme.BorderMuted, 1, 10, 14, 7));
        bottomCol.AddChild(narrationPanel);

        var narrationClipHost = new Control
        {
            CustomMinimumSize = new Vector2(0, NarrationInnerHeight),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClipContents = true,
        };
        narrationPanel.AddChild(narrationClipHost);

        var narrationCol = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        narrationCol.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        narrationCol.AddThemeConstantOverride("separation", 2);
        narrationClipHost.AddChild(narrationCol);

        narrationLabel = ArenaTheme.CreateLabel("¿Qué quieres hacer?", 17, ArenaTheme.TextPrimary, HorizontalAlignment.Center, wrap: true);
        narrationLabel.MaxLinesVisible = 2;
        explanationLabel = ArenaTheme.CreateLabel(string.Empty, 12, ArenaTheme.TextSecondary, HorizontalAlignment.Center, wrap: true);
        explanationLabel.MaxLinesVisible = 1;
        explanationLabel.Visible = false;
        narrationCol.AddChild(narrationLabel);
        narrationCol.AddChild(explanationLabel);

        // Fixed-height dock slot hosting actionArea OR outcomeBar with identical dimensions
        var dockSlot = new Control
        {
            CustomMinimumSize = new Vector2(0, DockFixedHeight),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClipContents = true,
        };
        bottomCol.AddChild(dockSlot);

        // Action area: moves + scrollable details + scrollable switches
        var actionsRow = new HBoxContainer();
        actionsRow.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        actionsRow.AddThemeConstantOverride("separation", 12);
        actionArea = actionsRow;
        dockSlot.AddChild(actionsRow);

        var movesScroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 1.9f,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true,
        };
        movesGrid = new GridContainer
        {
            Columns = 2,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        movesGrid.AddThemeConstantOverride("h_separation", 8);
        movesGrid.AddThemeConstantOverride("v_separation", 8);
        movesScroll.AddChild(movesGrid);
        actionsRow.AddChild(movesScroll);

        moveDetailPanel = new PanelContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 1.2f,
            CustomMinimumSize = new Vector2(240, 0),
        };
        moveDetailPanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.SurfaceInset, ArenaTheme.BorderMuted, 1, 10, 10, 8));
        moveDetailScroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        moveDetailBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        moveDetailBox.AddThemeConstantOverride("separation", 4);
        moveDetailScroll.AddChild(moveDetailBox);
        moveDetailPanel.AddChild(moveDetailScroll);
        actionsRow.AddChild(moveDetailPanel);

        var switchScroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 1.0f,
            CustomMinimumSize = new Vector2(220, 0),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true,
        };
        switchList = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        switchList.AddThemeConstantOverride("separation", 6);
        switchScroll.AddChild(switchList);
        actionsRow.AddChild(switchScroll);

        // Outcome bar (replaces actionArea inside dockSlot with identical fixed height)
        outcomeBar = new PanelContainer { Visible = false };
        outcomeBar.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        outcomeBar.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.SurfaceRaised, ArenaTheme.Border, 1, 12, 18, 14));
        dockSlot.AddChild(outcomeBar);

        var outcomeRow = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        outcomeRow.AddThemeConstantOverride("separation", 16);
        outcomeBar.AddChild(outcomeRow);

        outcomeLabel = ArenaTheme.CreateLabel(string.Empty, 24, ArenaTheme.TextPrimary);
        outcomeLabel.VerticalAlignment = VerticalAlignment.Center;
        outcomeRow.AddChild(outcomeLabel);

        rematchButton = ArenaTheme.CreatePrimaryButton("🔁 Revancha", 17, new Vector2(160, 46));
        rematchButton.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        rematchButton.Pressed += () =>
        {
            if (session is not null && lastPlayerTeam is not null && lastRivalTeam is not null)
            {
                StartBattle(
                    session,
                    lastPlayerTeam,
                    lastRivalTeam,
                    random,
                    backgroundOverride: lastBackground,
                    musicOverride: lastMusic,
                    allowRematch: lastAllowRematch,
                    opponentStrategy: lastOpponentStrategy,
                    returnButtonLabel: lastReturnButtonLabel,
                    contextInfo: lastContext,
                    exitConfirmationMessage: exitConfirmationMessage);
            }
        };
        outcomeRow.AddChild(rematchButton);

        backAfterBattleButton = ArenaTheme.CreateSecondaryButton("← Volver", 17, new Vector2(160, 46));
        backAfterBattleButton.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        backAfterBattleButton.Pressed += () =>
        {
            if (ReturnAfterBattleRequested is not null)
            {
                ReturnAfterBattleRequested.Invoke();
            }
            else
            {
                CancelActiveBattle();
                ExitRequested?.Invoke();
            }
        };
        outcomeRow.AddChild(backAfterBattleButton);

        // Hidden auto toggle (still wired for --auto diagnostics)
        autoToggle = new CheckButton { Text = "Auto", Visible = showPerfOverlay };
        autoToggle.Toggled += _ => ScheduleAutoTurn();
        topRightRow.AddChild(autoToggle);

        // Collapsible combat log overlay
        logOverlay = new PanelContainer { Visible = false };
        logOverlay.SetAnchorsAndOffsetsPreset(LayoutPreset.RightWide);
        logOverlay.OffsetLeft = -420;
        logOverlay.OffsetTop = 58;
        logOverlay.OffsetRight = -14;
        logOverlay.OffsetBottom = -(BottomTrayFixedHeight + 8f);
        logOverlay.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.SurfaceOverlay, ArenaTheme.Border, 1, 14, 14, 12));
        AddChild(logOverlay);

        var logCol = new VBoxContainer();
        logCol.AddThemeConstantOverride("separation", 8);
        logOverlay.AddChild(logCol);

        var logHeader = new HBoxContainer();
        var logTitle = ArenaTheme.CreateLabel("Registro de combate", 16, ArenaTheme.TextPrimary);
        logTitle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var closeLogBtn = ArenaTheme.CreateSecondaryButton("✕", 14, new Vector2(36, 30));
        closeLogBtn.Pressed += CloseLog;
        logHeader.AddChild(logTitle);
        logHeader.AddChild(closeLogBtn);
        logCol.AddChild(logHeader);

        logScroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        logEntries = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        logEntries.AddThemeConstantOverride("separation", 4);
        logScroll.AddChild(logEntries);
        logCol.AddChild(logScroll);

        // In-screen exit confirmation modal for active Tower / Training battles
        exitConfirmOverlay = new ColorRect
        {
            Visible = false,
            Color = new Color(0.02f, 0.03f, 0.05f, 0.72f),
            MouseFilter = MouseFilterEnum.Stop,
        };
        exitConfirmOverlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(exitConfirmOverlay);

        exitConfirmCenter = new CenterContainer();
        exitConfirmCenter.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        exitConfirmOverlay.AddChild(exitConfirmCenter);

        exitConfirmCard = new PanelContainer { CustomMinimumSize = new Vector2(460, 0) };
        exitConfirmCard.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.Surface, ArenaTheme.Destructive, 2, 16, 24, 22));
        exitConfirmCenter.AddChild(exitConfirmCard);

        var confirmCol = new VBoxContainer { CustomMinimumSize = new Vector2(412, 0) };
        confirmCol.AddThemeConstantOverride("separation", 14);
        exitConfirmCard.AddChild(confirmCol);

        confirmCol.AddChild(ArenaTheme.CreateLabel("¿Confirmar retirada?", 22, ArenaTheme.TextPrimary, HorizontalAlignment.Center));
        exitConfirmMessageLabel = ArenaTheme.CreateLabel(string.Empty, 14, ArenaTheme.TextSecondary, HorizontalAlignment.Center, wrap: true);
        exitConfirmMessageLabel.CustomMinimumSize = new Vector2(412, 0);
        confirmCol.AddChild(exitConfirmMessageLabel);

        var confirmButtons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        confirmButtons.AddThemeConstantOverride("separation", 12);
        confirmCol.AddChild(confirmButtons);

        cancelExitButton = ArenaTheme.CreateSecondaryButton("Cancelar", 15, new Vector2(140, 44));
        cancelExitButton.Pressed += CloseExitConfirm;
        confirmButtons.AddChild(cancelExitButton);

        confirmExitButton = ArenaTheme.CreateDestructiveButton("Confirmar retirada", 15, new Vector2(190, 44));
        confirmExitButton.Pressed += () =>
        {
            exitConfirmOverlay.Visible = false;
            CancelActiveBattle();
            ExitRequested?.Invoke();
        };
        confirmButtons.AddChild(confirmExitButton);

        UpdateSpeedButtonVisual();
    }

    private void HandleExitButtonPressed()
    {
        if (!IsFinished && !string.IsNullOrWhiteSpace(exitConfirmationMessage))
        {
            exitConfirmMessageLabel.Text = exitConfirmationMessage;
            exitConfirmOverlay.Visible = true;
            exitConfirmCenter.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            exitConfirmCard.ResetSize();
            cancelExitButton.GrabFocus();
            return;
        }

        CancelActiveBattle();
        ExitRequested?.Invoke();
    }

    private void UpdateSpeedButtonVisual()
    {
        if (speedToggleButton is null)
        {
            return;
        }

        var isFast = battleSpeedMultiplier >= 1.5f;
        speedToggleButton.Text = isFast ? "⏩ 2x" : "⏩ 1x";
        ArenaTheme.StyleButton(
            speedToggleButton,
            isFast ? ArenaTheme.Primary : ArenaTheme.Secondary,
            ArenaTheme.TextPrimary,
            13,
            radius: 10,
            padH: 10,
            padV: 6);
    }

    private void ApplyContextBadge(BattleContextInfo? info)
    {
        if (info is null || string.IsNullOrWhiteSpace(info.Text))
        {
            contextBadgePanel.Visible = false;
            return;
        }

        var (bg, border, textColor) = info.Style switch
        {
            BattleContextStyle.Boss => (new Color(0.42f, 0.11f, 0.16f, 0.92f), new Color("#E05252"), new Color("#FFE5E5")),
            BattleContextStyle.Elite => (new Color(0.36f, 0.27f, 0.08f, 0.92f), new Color("#E8B84B"), new Color("#FFF3C4")),
            BattleContextStyle.Training => (new Color(0.09f, 0.25f, 0.32f, 0.92f), new Color("#58C4DC"), new Color("#E2F7FC")),
            _ => (ArenaTheme.SurfaceOverlay, ArenaTheme.Border, ArenaTheme.TextPrimary),
        };

        contextBadgePanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(bg, border, 1, 999, 12, 4));
        contextBadgeLabel.Text = info.Text;
        contextBadgeLabel.AddThemeColorOverride("font_color", textColor);
        contextBadgePanel.TooltipText = info.Tooltip ?? info.Text;
        contextBadgePanel.Visible = true;
    }

    private void FitStageToFrame()
    {
        if (stageFrame.Size.X <= 0 || stageFrame.Size.Y <= 0)
        {
            return;
        }

        stage.Scale = new Vector2(
            stageFrame.Size.X / BattleStage.SceneWidth,
            stageFrame.Size.Y / BattleStage.SceneHeight);
    }

    private static void ClearChildren(Node parent)
    {
        foreach (var child in parent.GetChildren())
        {
            child.QueueFree();
        }
    }
}
