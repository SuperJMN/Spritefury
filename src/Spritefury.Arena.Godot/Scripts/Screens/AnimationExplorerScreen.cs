using Godot;
using Spritefury.Arena.Game.Battle;
using Spritefury.Arena.Game.Packs;
using Spritefury.Arena.Game.Tower;
using Spritefury.Arena.Godot.Audio;
using Spritefury.Arena.Godot.Battle;
using Spritefury.Arena.Godot.UI;
using SuppaBattle.Presentation;

namespace Spritefury.Arena.Godot.Screens;

/// <summary>
/// Interactive Animation Explorer: lets the user pick any player/rival combatant pair, invert attacker,
/// and play any pack animation, toggle persistent visual attachments, or preview individual animation primitives.
/// </summary>
public partial class AnimationExplorerScreen : Control
{
    private const string PlayerPreviewId = "player-preview";
    private const string RivalPreviewId = "rival-preview";

    private enum CatalogTab
    {
        PackAnimations,
        Attachments,
        Primitives,
    }

    private readonly AudioHost audio;
    private readonly float initialShaderScale;

    private Control stageFrame = null!;
    private BattleStage stage = null!;
    private GodotBattleAnimationPlayer animationPlayer = null!;
    private OptionButton playerPicker = null!;
    private OptionButton enemyPicker = null!;
    private CheckButton invertToggle = null!;
    private CheckButton masteryPreviewToggle = null!;
    private PanelContainer masteryBadgeOverlay = null!;
    private Button playButton = null!;
    private Button resetButton = null!;
    private Button backButton = null!;
    private LineEdit searchBox = null!;
    private Label statusLabel = null!;
    private VBoxContainer catalogList = null!;
    private readonly Dictionary<CatalogTab, Button> tabButtons = [];

    private LoadedPackSession? session;
    private MasteryFeedbackLevel masteryFeedbackLevel = MasteryFeedbackLevel.Standard;
    private CatalogTab activeTab = CatalogTab.PackAnimations;
    private readonly List<ExplorerEntry> packEntries = [];
    private readonly List<ExplorerEntry> primitiveEntries = [];
    private readonly HashSet<string> mountedAttachmentIds = new(StringComparer.OrdinalIgnoreCase);
    private ExplorerEntry? selectedEntry;
    private CancellationTokenSource? playbackCts;
    private bool isPlaying;

    public AnimationExplorerScreen(AudioHost audio, float shaderScale)
    {
        this.audio = audio;
        initialShaderScale = shaderScale;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    public event Action? BackRequested;

    public override void _Ready()
    {
        BuildUi();
        BuildPrimitiveEntries();
    }

    public override void _ExitTree()
    {
        CancelPlayback();
        animationPlayer?.Dispose();
    }

    public void LoadSession(LoadedPackSession packSession)
    {
        CancelPlayback();
        session = packSession;
        mountedAttachmentIds.Clear();

        playerPicker.Clear();
        enemyPicker.Clear();
        foreach (var combatant in packSession.Combatants)
        {
            playerPicker.AddItem(combatant.DisplayName);
            enemyPicker.AddItem(combatant.DisplayName);
        }

        if (packSession.Combatants.Count > 0)
        {
            playerPicker.Selected = 0;
            enemyPicker.Selected = packSession.Combatants.Count > 1 ? 1 : 0;
        }

        var techniqueNames = packSession.Techniques.ToDictionary(x => x.Id, x => x.DisplayName, StringComparer.OrdinalIgnoreCase);
        packEntries.Clear();
        foreach (var anim in packSession.Pack.Presentation.Animations.OrderBy(a => a.Id, StringComparer.OrdinalIgnoreCase))
        {
            var displayName = techniqueNames.TryGetValue(anim.Id, out var techName)
                ? $"{techName} ({anim.Id})"
                : anim.Id;
            packEntries.Add(new ExplorerEntry(anim.Id, displayName, anim.Root));
        }

        selectedEntry = packEntries.FirstOrDefault() ?? primitiveEntries.FirstOrDefault();
        searchBox.Text = string.Empty;
        ApplyCombatantsToStage();
        UpdateTabButtons();
        RebuildCatalog();
        statusLabel.Text = $"Cargadas {packEntries.Count} animaciones, {packSession.Pack.Presentation.VisualAttachments.Count} adornos y {primitiveEntries.Count} primitivas.";
    }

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
        ApplyMasteryPreview();
    }

    public void SetMasteryPreviewForCapture(bool enabled)
    {
        if (masteryPreviewToggle is not null)
        {
            masteryPreviewToggle.ButtonPressed = enabled;
        }

        ApplyMasteryPreview();
    }

    public void StopAndReset()
    {
        CancelPlayback();
        mountedAttachmentIds.Clear();
        animationPlayer?.ResetBattleVisuals();
        ApplyCombatantsToStage();
    }

    public void FocusDefault() => playButton.GrabFocus();

    private void BuildUi()
    {
        var margin = new MarginContainer();
        margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 16);
        margin.AddThemeConstantOverride("margin_right", 16);
        margin.AddThemeConstantOverride("margin_top", 12);
        margin.AddThemeConstantOverride("margin_bottom", 12);
        AddChild(margin);

        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 10);
        margin.AddChild(root);

        // Top toolbar
        var topPanel = new PanelContainer();
        topPanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.Surface, ArenaTheme.Border, 1, 12, 14, 10));
        root.AddChild(topPanel);

        var topRow = new HBoxContainer();
        topRow.AddThemeConstantOverride("separation", 10);
        topPanel.AddChild(topRow);

        backButton = ArenaTheme.CreateSecondaryButton("← Volver", 14, new Vector2(105, 38));
        backButton.Pressed += () =>
        {
            StopAndReset();
            BackRequested?.Invoke();
        };
        topRow.AddChild(backButton);

        topRow.AddChild(ArenaTheme.CreateLabel("Jugador:", 13, ArenaTheme.TextSecondary));
        playerPicker = new OptionButton { CustomMinimumSize = new Vector2(138, 38) };
        playerPicker.AddThemeFontSizeOverride("font_size", 13);
        playerPicker.ItemSelected += _ => ApplyCombatantsToStage();
        topRow.AddChild(playerPicker);

        topRow.AddChild(ArenaTheme.CreateLabel("Rival:", 13, ArenaTheme.TextSecondary));
        enemyPicker = new OptionButton { CustomMinimumSize = new Vector2(138, 38) };
        enemyPicker.AddThemeFontSizeOverride("font_size", 13);
        enemyPicker.ItemSelected += _ => ApplyCombatantsToStage();
        topRow.AddChild(enemyPicker);

        invertToggle = new CheckButton { Text = "⇄ Invertir" };
        invertToggle.AddThemeFontSizeOverride("font_size", 13);
        topRow.AddChild(invertToggle);

        masteryPreviewToggle = new CheckButton { Text = "✨ Maestría M10" };
        masteryPreviewToggle.AddThemeFontSizeOverride("font_size", 13);
        masteryPreviewToggle.TooltipText = "Previsualiza aura, anillo e insignia de Maestría M10 (Pata Negra) en ambos combatientes.";
        masteryPreviewToggle.Toggled += _ => ApplyMasteryPreview();
        topRow.AddChild(masteryPreviewToggle);

        var spacer = new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        topRow.AddChild(spacer);

        resetButton = ArenaTheme.CreateSecondaryButton("↺ Reiniciar", 13, new Vector2(106, 38));
        resetButton.Pressed += StopAndReset;
        topRow.AddChild(resetButton);

        playButton = ArenaTheme.CreatePrimaryButton("▶ Reproducir", 14, new Vector2(134, 38));
        playButton.Pressed += () => _ = PlaySelected();
        topRow.AddChild(playButton);

        // Main split: left catalog, right stage + status
        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 12);
        root.AddChild(body);

        var leftPanel = new PanelContainer { CustomMinimumSize = new Vector2(360, 0), SizeFlagsVertical = SizeFlags.ExpandFill };
        leftPanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.Surface, ArenaTheme.BorderMuted, 1, 12, 12, 12));
        body.AddChild(leftPanel);

        var leftCol = new VBoxContainer();
        leftCol.AddThemeConstantOverride("separation", 8);
        leftPanel.AddChild(leftCol);

        var tabsRow = new HBoxContainer();
        tabsRow.AddThemeConstantOverride("separation", 6);
        leftCol.AddChild(tabsRow);

        AddTabButton(tabsRow, CatalogTab.PackAnimations, "Animaciones");
        AddTabButton(tabsRow, CatalogTab.Attachments, "Adornos");
        AddTabButton(tabsRow, CatalogTab.Primitives, "Primitivas");

        searchBox = new LineEdit
        {
            PlaceholderText = "Filtrar por nombre o ID…",
            ClearButtonEnabled = true,
            CustomMinimumSize = new Vector2(0, 36),
        };
        searchBox.AddThemeFontSizeOverride("font_size", 14);
        searchBox.AddThemeStyleboxOverride("normal", ArenaTheme.PanelBox(ArenaTheme.SurfaceInset, ArenaTheme.Border, 1, 8, 10, 4));
        searchBox.AddThemeStyleboxOverride("focus", ArenaTheme.PanelBox(ArenaTheme.SurfaceInset, ArenaTheme.FocusRing, 2, 8, 10, 4));
        searchBox.TextChanged += _ => RebuildCatalog();
        leftCol.AddChild(searchBox);

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true,
        };
        catalogList = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        catalogList.AddThemeConstantOverride("separation", 5);
        scroll.AddChild(catalogList);
        leftCol.AddChild(scroll);

        // Right column: stage + status bar
        var rightCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        rightCol.AddThemeConstantOverride("separation", 8);
        body.AddChild(rightCol);

        var stageCard = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        stageCard.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.Background, ArenaTheme.Border, 1, 12, 4, 4));
        rightCol.AddChild(stageCard);

        var aspect = new AspectRatioContainer
        {
            Ratio = BattleStage.SceneWidth / BattleStage.SceneHeight,
            StretchMode = AspectRatioContainer.StretchModeEnum.Fit,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        stageCard.AddChild(aspect);

        stageFrame = new Control { ClipContents = true };
        aspect.AddChild(stageFrame);

        stage = new BattleStage();
        stageFrame.AddChild(stage);

        masteryBadgeOverlay = new PanelContainer
        {
            Visible = false,
            MouseFilter = MouseFilterEnum.Ignore,
            Position = new Vector2(14, 14),
        };
        masteryBadgeOverlay.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(new Color("#8DEEFF"), new Color("#D6FAFF"), 1, 999, 10, 4));
        var badgeOverlayLabel = ArenaTheme.CreateLabel("✨ M10 · P6 · Aura Pata Negra (Intenso)", 12, new Color("#0D1821"), HorizontalAlignment.Center, outline: false);
        badgeOverlayLabel.MouseFilter = MouseFilterEnum.Ignore;
        masteryBadgeOverlay.AddChild(badgeOverlayLabel);
        stageFrame.AddChild(masteryBadgeOverlay);

        stageFrame.Resized += FitStageToFrame;
        Callable.From(FitStageToFrame).CallDeferred();

        animationPlayer = new GodotBattleAnimationPlayer(stage, audio) { ShaderScale = initialShaderScale };

        var statusPanel = new PanelContainer();
        statusPanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.Surface, ArenaTheme.BorderMuted, 1, 10, 14, 8));
        statusLabel = ArenaTheme.CreateLabel("Selecciona una animación para previsualizarla.", 14, ArenaTheme.TextSecondary, HorizontalAlignment.Center, wrap: true);
        statusPanel.AddChild(statusLabel);
        rightCol.AddChild(statusPanel);
    }

    private void AddTabButton(HBoxContainer row, CatalogTab tab, string label)
    {
        var btn = ArenaTheme.CreateSecondaryButton(label, 13, new Vector2(90, 36));
        btn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        btn.Pressed += () =>
        {
            activeTab = tab;
            UpdateTabButtons();
            RebuildCatalog();
        };
        row.AddChild(btn);
        tabButtons[tab] = btn;
    }

    private void UpdateTabButtons()
    {
        foreach (var (tab, btn) in tabButtons)
        {
            ArenaTheme.StyleButton(btn, tab == activeTab ? ArenaTheme.Primary : ArenaTheme.Secondary, ArenaTheme.TextPrimary, 13);
        }
    }

    private void RebuildCatalog()
    {
        foreach (var child in catalogList.GetChildren())
        {
            child.QueueFree();
        }

        var query = searchBox.Text.Trim();
        if (activeTab == CatalogTab.Attachments)
        {
            if (session is null)
            {
                return;
            }

            foreach (var def in session.Pack.Presentation.VisualAttachments)
            {
                if (!string.IsNullOrWhiteSpace(query) && !def.Id.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var active = mountedAttachmentIds.Contains(def.Id);
                var btn = ArenaTheme.CreateSecondaryButton($"{(active ? "✓ " : "")}{def.Id} ({def.Kind})", 13, new Vector2(0, 38));
                btn.Alignment = HorizontalAlignment.Left;
                ArenaTheme.StyleButton(btn, active ? ArenaTheme.Primary : ArenaTheme.SurfaceInset, ArenaTheme.TextPrimary, 13);
                btn.Pressed += () => ToggleAttachment(def);
                catalogList.AddChild(btn);
            }

            return;
        }

        var source = activeTab == CatalogTab.PackAnimations ? packEntries : primitiveEntries;
        foreach (var entry in source)
        {
            if (!string.IsNullOrWhiteSpace(query)
                && !entry.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                && !entry.Id.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var isSelected = selectedEntry is not null && string.Equals(selectedEntry.Id, entry.Id, StringComparison.OrdinalIgnoreCase);
            var btn = ArenaTheme.CreateSecondaryButton(entry.DisplayName, 13, new Vector2(0, 38));
            btn.Alignment = HorizontalAlignment.Left;
            ArenaTheme.StyleButton(btn, isSelected ? ArenaTheme.Primary : ArenaTheme.SurfaceInset, ArenaTheme.TextPrimary, 13);
            btn.Pressed += () =>
            {
                selectedEntry = entry;
                RebuildCatalog();
                _ = PlaySelected();
            };
            catalogList.AddChild(btn);
        }
    }

    private void ToggleAttachment(VisualAttachmentDefinition def)
    {
        if (session is null)
        {
            return;
        }

        if (!mountedAttachmentIds.Add(def.Id))
        {
            mountedAttachmentIds.Remove(def.Id);
        }

        var targetOwner = invertToggle.ButtonPressed ? PlayerPreviewId : RivalPreviewId;
        var activeList = new List<BattleVisualAttachment>();
        foreach (var item in session.Pack.Presentation.VisualAttachments)
        {
            if (!mountedAttachmentIds.Contains(item.Id))
            {
                continue;
            }

            PackAssetReference? asset = !string.IsNullOrWhiteSpace(item.AssetId) && session.Assets.TryGetValue(item.AssetId, out var resolved)
                ? resolved
                : null;
            AnimationStep? anim = !string.IsNullOrWhiteSpace(item.AnimationId)
                ? session.Pack.Presentation.Animations.FirstOrDefault(a => string.Equals(a.Id, item.AnimationId, StringComparison.OrdinalIgnoreCase))?.Root
                : null;
            var ownerId = item.Scope == VisualAttachmentScope.Field ? "field" : targetOwner;
            activeList.Add(new BattleVisualAttachment(
                item.Id, item.TokenId, item.Scope, ownerId, asset, anim, session.Assets,
                item.Target, item.Layer, item.Loop, item.Kind, item.Color, item.Opacity, item.SpriteCluster));
        }

        animationPlayer.SetVisualAttachments(activeList);
        statusLabel.Text = activeList.Count == 0
            ? "Sin adornos persistentes montados."
            : "Adornos activos: " + string.Join(", ", activeList.Select(a => a.Id));
        RebuildCatalog();
    }

    private async Task PlaySelected()
    {
        if (selectedEntry is null || session is null || isPlaying)
        {
            return;
        }

        CancelPlayback();
        playbackCts = new CancellationTokenSource();
        var ct = playbackCts.Token;
        isPlaying = true;
        playButton.Disabled = true;

        try
        {
            var playerOpt = SelectedCombatant(playerPicker);
            var enemyOpt = SelectedCombatant(enemyPicker);
            var inverted = invertToggle.ButtonPressed;
            var subject = inverted ? enemyOpt : playerOpt;
            var target = inverted ? playerOpt : enemyOpt;

            statusLabel.Text = $"Reproduciendo: {selectedEntry.DisplayName}";
            var cue = new BattleVisualCue(
                selectedEntry.Root,
                inverted ? RivalPreviewId : PlayerPreviewId,
                inverted ? PlayerPreviewId : RivalPreviewId,
                selectedEntry.Id,
                session.Assets,
                [],
                subject?.Id,
                target?.Id);
            await animationPlayer.Play(cue, ct);
            statusLabel.Text = $"Completado: {selectedEntry.DisplayName}";
        }
        catch (OperationCanceledException)
        {
            statusLabel.Text = "Reproducción cancelada.";
        }
        catch (Exception exception)
        {
            statusLabel.Text = $"Error al reproducir: {exception.Message}";
            GD.PrintErr(exception.ToString());
        }
        finally
        {
            isPlaying = false;
            playButton.Disabled = false;
        }
    }

    private void CancelPlayback()
    {
        if (playbackCts is not null)
        {
            playbackCts.Cancel();
            playbackCts.Dispose();
            playbackCts = null;
        }

        isPlaying = false;
    }

    private void ApplyCombatantsToStage()
    {
        if (session is null || stage is null)
        {
            return;
        }

        stage.SetBackground(session.BattleBackground?.SourcePath, animated: false);
        var playerOpt = SelectedCombatant(playerPicker);
        var enemyOpt = SelectedCombatant(enemyPicker);
        var playerAsset = FindPreview(playerOpt, "Back", "Espalda", "back")
                          ?? FindPreview(playerOpt, "Portrait", "Retrato", "portrait")
                          ?? FindPreview(playerOpt, "Front", "Frente", "front")
                          ?? playerOpt?.AssetPreviews.FirstOrDefault();
        var enemyAsset = FindPreview(enemyOpt, "Front", "Frente", "front")
                         ?? FindPreview(enemyOpt, "Portrait", "Retrato", "portrait")
                         ?? FindPreview(enemyOpt, "Back", "Espalda", "back")
                         ?? enemyOpt?.AssetPreviews.FirstOrDefault();
        stage.Player.SetAsset(playerAsset?.SourcePath, playerAsset?.IsAnimated ?? false);
        stage.Enemy.SetAsset(enemyAsset?.SourcePath, enemyAsset?.IsAnimated ?? false);
        ApplyMasteryPreview();
    }

    private void ApplyMasteryPreview()
    {
        if (session is null || stage is null)
        {
            return;
        }

        var enabled = masteryPreviewToggle is not null && masteryPreviewToggle.ButtonPressed;
        if (masteryBadgeOverlay is not null)
        {
            masteryBadgeOverlay.Visible = enabled;
        }

        if (!enabled)
        {
            stage.Player.SetMasteryProfile(null, masteryFeedbackLevel);
            stage.Enemy.SetMasteryProfile(null, masteryFeedbackLevel);
            return;
        }

        var maxPoints = TowerPotentialCalculator.GetMasteryPointsForVisualRank(TowerPotentialCalculator.MaxVisualRank);
        var ruleset = session.Pack.Ruleset;
        var playerOpt = SelectedCombatant(playerPicker);
        var enemyOpt = SelectedCombatant(enemyPicker);

        var playerProfile = playerOpt is not null
            ? TowerPotentialCalculator.CreateVisualProfile(ruleset, ruleset.GetCombatantArchetype(playerOpt.Id), maxPoints)
            : null;
        var enemyProfile = enemyOpt is not null
            ? TowerPotentialCalculator.CreateVisualProfile(ruleset, ruleset.GetCombatantArchetype(enemyOpt.Id), maxPoints)
            : null;

        // Diagnostic preview always elevates feedback to Enhanced so the full M10 Aura & Ring can be inspected cleanly.
        stage.Player.SetMasteryProfile(playerProfile, MasteryFeedbackLevel.Enhanced);
        stage.Enemy.SetMasteryProfile(enemyProfile, MasteryFeedbackLevel.Enhanced);
    }

    private CombatantOption? SelectedCombatant(OptionButton picker) =>
        session is not null && picker.Selected >= 0 && picker.Selected < session.Combatants.Count
            ? session.Combatants[picker.Selected]
            : null;

    private static CombatantAssetPreview? FindPreview(CombatantOption? option, string englishLabel, string spanishLabel, string idHint) =>
        option?.AssetPreviews.FirstOrDefault(x =>
            string.Equals(x.Label, englishLabel, StringComparison.OrdinalIgnoreCase)
            || string.Equals(x.Label, spanishLabel, StringComparison.OrdinalIgnoreCase)
            || x.AssetId.Contains(idHint, StringComparison.OrdinalIgnoreCase));

    private void FitStageToFrame()
    {
        if (stageFrame.Size.X <= 0 || stageFrame.Size.Y <= 0)
        {
            return;
        }

        stage.Scale = new Vector2(stageFrame.Size.X / BattleStage.SceneWidth, stageFrame.Size.Y / BattleStage.SceneHeight);
    }

    private void BuildPrimitiveEntries()
    {
        primitiveEntries.Clear();
        primitiveEntries.AddRange(
        [
            new ExplorerEntry("prim-lunge", "Embestida y regreso (Lunge + Return)", new SequenceStep([
                new LungeActorStep(ActorAnchor.User, 44m, 160, AnimationEasing.CubicEaseOut),
                new FlashStep(ActorAnchor.Target, "#FFFFFF", 180, 0.8m),
                new ShakeActorStep(ActorAnchor.Target, 10m, 4, 260),
                new ReturnActorStep(ActorAnchor.User, 200, AnimationEasing.CubicEaseOut),
            ])),
            new ExplorerEntry("prim-tint", "Tinte multiplicativo (TintActor)", new TintActorStep(ActorAnchor.Target, "#8A4FFF", 0.75m, 350, 120, 200)),
            new ExplorerEntry("prim-sparkle", "Estallido de destellos (SparkleBurst)", new SparkleBurstStep(ActorAnchor.Target, 18, 18m, 92m, 550, 18, "#FFE680", "front-actors")),
            new ExplorerEntry("prim-rising", "Partículas ascendentes (RisingParticles)", new RisingParticlesStep(null, ActorAnchor.User, 18, 14m, 54m, 120m, 650, 22, "#62E699", "front-actors")),
            new ExplorerEntry("prim-beam", "Rayo directo (Beam)", new BeamStep(ActorAnchor.ProjectileOrigin, ActorAnchor.TargetCenter, "#56D8FF", 18m, 420, "front-actors")),
            new ExplorerEntry("prim-trail", "Estela veloz (Trail)", new TrailStep(ActorAnchor.UserFront, ActorAnchor.TargetCenter, "#FFF2A3", 16m, 380, 0.45m, 10, "front-actors")),
            new ExplorerEntry("prim-barrage", "Ráfaga de orbes (ProjectileBarrage)", new ProjectileBarrageStep(null, ActorAnchor.ProjectileOrigin, ActorAnchor.TargetCenter, 12, 18m, 65m, 30, 480, AnimationEasing.CubicEaseOut, "#FF8A4C", "front-actors")),
            new ExplorerEntry("prim-camera", "Cámara (Zoom + ShakeCamera)", new ParallelStep([
                new ZoomCameraStep(ActorAnchor.Scene, 1.12m, 260),
                new ShakeCameraStep(ActorAnchor.Scene, 10m, 420),
            ])),
        ]);
    }

    private sealed record ExplorerEntry(string Id, string DisplayName, AnimationStep Root);
}
