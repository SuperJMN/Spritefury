using Godot;
using Spritefury.Arena.Game.Battle;
using Spritefury.Arena.Game.Packs;
using Spritefury.Arena.Game.Tower;
using Spritefury.Arena.Godot.UI;
using SuppaBattle.Core;

namespace Spritefury.Arena.Godot.Tower;

/// <summary>
/// Active Tower run hub: 20-floor progress map on the left, live run status bar,
/// Enter Combat / Training actions, and integrated Team / Shop / Recruitment / History tabs.
/// </summary>
public partial class TowerHubScreen : Control
{
    private enum HubTab
    {
        Team,
        Shop,
        Recruit,
        History,
    }

    private readonly Label titleLabel;
    private readonly Label statusLabel;
    private readonly Label coinsLabel;
    private readonly Label streakLabel;
    private readonly Label feedbackLabel;
    private readonly OptionButton difficultyPicker;
    private readonly Control towerArtHost;
    private readonly PanelContainer towerFloorBadge;
    private readonly Label towerFloorBadgeLabel;
    private readonly VBoxContainer floorList;
    private readonly ScrollContainer floorScroll;
    private readonly Button enterBattleButton;
    private readonly Button trainingButton;
    private readonly Label trainingHintLabel;
    private readonly Button backButton;
    private readonly Dictionary<HubTab, Button> tabButtons = [];
    private readonly VBoxContainer tabContent;
    private readonly ColorRect modalOverlay;
    private readonly CenterContainer modalCenter;
    private readonly PanelContainer modalCard;
    private readonly Label modalTitleLabel;
    private readonly VBoxContainer modalBody;
    private readonly Button modalCancelButton;

    private TowerSavedGame? currentSave;
    private HubTab activeTab = HubTab.Team;
    private int currentFloorNumber = 1;
    private int totalFloors = 20;

    public TowerHubScreen()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var margin = new MarginContainer();
        margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 20);
        margin.AddThemeConstantOverride("margin_right", 20);
        margin.AddThemeConstantOverride("margin_top", 14);
        margin.AddThemeConstantOverride("margin_bottom", 14);
        AddChild(margin);

        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 12);
        margin.AddChild(root);

        // Top status bar
        var topPanel = new PanelContainer();
        topPanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.Surface, ArenaTheme.Border, 1, 14, 18, 12));
        root.AddChild(topPanel);

        var topRow = new HBoxContainer();
        topRow.AddThemeConstantOverride("separation", 14);
        topPanel.AddChild(topRow);

        var titleCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        titleCol.AddThemeConstantOverride("separation", 2);
        titleLabel = ArenaTheme.CreateLabel("Torre de Batalla", 22, ArenaTheme.TextPrimary);
        statusLabel = ArenaTheme.CreateLabel(string.Empty, 14, ArenaTheme.TextSecondary);
        statusLabel.ClipText = true;
        statusLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        titleCol.AddChild(titleLabel);
        titleCol.AddChild(statusLabel);
        topRow.AddChild(titleCol);

        coinsLabel = ArenaTheme.CreateLabel("🪙 0", 18, ArenaTheme.HpMedium);
        coinsLabel.VerticalAlignment = VerticalAlignment.Center;
        topRow.AddChild(coinsLabel);

        streakLabel = ArenaTheme.CreateLabel("🔥 Racha 0", 16, ArenaTheme.FocusRing);
        streakLabel.VerticalAlignment = VerticalAlignment.Center;
        topRow.AddChild(streakLabel);

        difficultyPicker = new OptionButton { CustomMinimumSize = new Vector2(120, 38) };
        difficultyPicker.AddThemeFontSizeOverride("font_size", 14);
        foreach (var preset in TowerDifficultyOption.Presets)
        {
            difficultyPicker.AddItem(preset.Label);
        }

        difficultyPicker.ItemSelected += index =>
        {
            if (currentSave is null || index < 0 || index >= TowerDifficultyOption.Presets.Count)
            {
                return;
            }

            var chosen = TowerDifficultyOption.Presets[(int)index];
            if (chosen != currentSave.Difficulty)
            {
                DifficultyChanged?.Invoke(chosen);
            }
        };
        topRow.AddChild(difficultyPicker);

        backButton = ArenaTheme.CreateSecondaryButton("← Partidas", 14, new Vector2(120, 38));
        backButton.Pressed += () => BackRequested?.Invoke();
        topRow.AddChild(backButton);

        // Feedback strip: fixed height always allocated so showing/hiding messages never shifts the tabs below
        var feedbackSlot = new Control
        {
            CustomMinimumSize = new Vector2(0, 24),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClipContents = true,
        };
        feedbackLabel = ArenaTheme.CreateLabel(string.Empty, 14, ArenaTheme.FocusRing, HorizontalAlignment.Center);
        feedbackLabel.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        feedbackLabel.VerticalAlignment = VerticalAlignment.Center;
        feedbackLabel.ClipText = true;
        feedbackLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        feedbackSlot.AddChild(feedbackLabel);
        root.AddChild(feedbackSlot);

        // Main 2-column body
        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 14);
        root.AddChild(body);

        // Left column: Tower graphic + 20-floor progress map + combat actions
        var leftPanel = new PanelContainer { CustomMinimumSize = new Vector2(432, 0), SizeFlagsVertical = SizeFlags.ExpandFill };
        leftPanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.Surface, ArenaTheme.BorderMuted, 1, 14, 14, 14));
        body.AddChild(leftPanel);

        var leftCol = new VBoxContainer();
        leftCol.AddThemeConstantOverride("separation", 10);
        leftPanel.AddChild(leftCol);

        leftCol.AddChild(ArenaTheme.CreateLabel("Mapa de la Torre", 17, ArenaTheme.TextPrimary, HorizontalAlignment.Center));

        var mapSplit = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        mapSplit.AddThemeConstantOverride("separation", 10);
        leftCol.AddChild(mapSplit);

        towerArtHost = new Control
        {
            CustomMinimumSize = new Vector2(114, 300),
            SizeFlagsVertical = SizeFlags.ExpandFill,
            ClipContents = true,
        };
        var towerTexture = LoadBundledTexture("res://Assets/tower.png");
        if (towerTexture is not null)
        {
            var towerImage = new TextureRect
            {
                Texture = towerTexture,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            towerImage.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            towerArtHost.AddChild(towerImage);
        }

        towerFloorBadge = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
        towerFloorBadge.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(new Color("#F5C451"), new Color("#FFF2A3"), 2, 10, 10, 4));
        towerFloorBadgeLabel = ArenaTheme.CreateLabel("P01", 13, new Color("#3C2608"), HorizontalAlignment.Center, outline: false);
        towerFloorBadge.AddChild(towerFloorBadgeLabel);
        towerArtHost.AddChild(towerFloorBadge);
        towerArtHost.Resized += PositionTowerBadge;
        mapSplit.AddChild(towerArtHost);

        floorScroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        floorList = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        floorList.AddThemeConstantOverride("separation", 5);
        floorScroll.AddChild(floorList);
        mapSplit.AddChild(floorScroll);

        enterBattleButton = ArenaTheme.CreatePrimaryButton("⚔️ Entrar al combate", 16, new Vector2(0, 50));
        enterBattleButton.ClipText = true;
        enterBattleButton.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        enterBattleButton.Pressed += () => EnterBattleRequested?.Invoke();
        leftCol.AddChild(enterBattleButton);

        trainingButton = ArenaTheme.CreateAccentButton("⚡ Entrenar", 15, new Vector2(0, 42));
        trainingButton.Pressed += () => StartTrainingRequested?.Invoke();
        leftCol.AddChild(trainingButton);

        trainingHintLabel = ArenaTheme.CreateLabel(string.Empty, 12, ArenaTheme.TextMuted, HorizontalAlignment.Center, wrap: true);
        leftCol.AddChild(trainingHintLabel);

        // Right column: tabs + content
        var rightPanel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        rightPanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.Surface, ArenaTheme.BorderMuted, 1, 14, 16, 14));
        body.AddChild(rightPanel);

        var rightCol = new VBoxContainer();
        rightCol.AddThemeConstantOverride("separation", 12);
        rightPanel.AddChild(rightCol);

        var tabsRow = new HBoxContainer();
        tabsRow.AddThemeConstantOverride("separation", 8);
        rightCol.AddChild(tabsRow);

        AddTabButton(tabsRow, HubTab.Team, "👥 Equipo");
        AddTabButton(tabsRow, HubTab.Shop, "🛒 Tienda");
        AddTabButton(tabsRow, HubTab.Recruit, "🤝 Reclutar");
        AddTabButton(tabsRow, HubTab.History, "📜 Historial");

        var contentScroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true,
        };
        tabContent = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        tabContent.AddThemeConstantOverride("separation", 10);
        contentScroll.AddChild(tabContent);
        rightCol.AddChild(contentScroll);

        // Shared in-screen modal overlay (Move Replacement & Reserve Swap)
        modalOverlay = new ColorRect
        {
            Color = new Color(0f, 0f, 0f, 0.72f),
            Visible = false,
            MouseFilter = MouseFilterEnum.Stop,
        };
        modalOverlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(modalOverlay);

        modalCenter = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        modalCenter.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        modalOverlay.AddChild(modalCenter);

        modalCard = new PanelContainer { CustomMinimumSize = new Vector2(640, 0) };
        modalCard.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.Surface, ArenaTheme.Border, 1, 16, 22, 18));
        modalCenter.AddChild(modalCard);

        var modalCol = new VBoxContainer { CustomMinimumSize = new Vector2(596, 0) };
        modalCol.AddThemeConstantOverride("separation", 12);
        modalCard.AddChild(modalCol);

        modalTitleLabel = ArenaTheme.CreateLabel(string.Empty, 20, ArenaTheme.TextPrimary, HorizontalAlignment.Center, wrap: true);
        modalTitleLabel.CustomMinimumSize = new Vector2(596, 0);
        modalCol.AddChild(modalTitleLabel);

        modalBody = new VBoxContainer { CustomMinimumSize = new Vector2(596, 0) };
        modalBody.AddThemeConstantOverride("separation", 8);
        modalCol.AddChild(modalBody);

        var modalFooter = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        modalCancelButton = ArenaTheme.CreateSecondaryButton("Cancelar", 15, new Vector2(160, 42));
        modalCancelButton.Pressed += CloseModal;
        modalFooter.AddChild(modalCancelButton);
        modalCol.AddChild(modalFooter);
    }

    public bool IsModalOpen => modalOverlay.Visible;

    public void CloseModal()
    {
        if (!modalOverlay.Visible)
        {
            return;
        }

        modalOverlay.Visible = false;
        ClearChildren(modalBody);
        FocusDefault();
    }

    public event Action? BackRequested;

    public event Action? EnterBattleRequested;

    public event Action? StartTrainingRequested;

    public event Action<TowerDifficultyOption>? DifficultyChanged;

    public event Action<TowerRunState, string>? RunMutated;

    public void Bind(TowerSavedGame save, string? feedback = null)
    {
        currentSave = save;
        var run = save.Run;

        var floorName = TowerSavedGame.ResolveFloorName(run, run.Floor);
        var stepName = TowerSavedGame.ResolveStepName(run, run.Floor, run.StepIndex);
        var stepKindLabel = TowerSavedGame.FormatStepKind(run.CurrentStepKind);

        titleLabel.Text = $"🏰 {save.Title}";
        if (run.IsCompleted)
        {
            statusLabel.Text = $"¡Torre completada! · {TowerSavedGame.FormatCombats(run.EncounterCount)} · Mejor racha: {run.BestWinStreak}";
        }
        else
        {
            var floorText = string.IsNullOrWhiteSpace(floorName)
                ? $"Planta {run.Floor}/{run.Configuration.FloorCount}"
                : $"Planta {run.Floor}/{run.Configuration.FloorCount} · {floorName}";
            var stepDetail = string.IsNullOrWhiteSpace(stepName)
                ? stepKindLabel
                : $"{stepKindLabel}: {stepName}";
            statusLabel.Text = $"{floorText} · Combate {run.StepNumber}/{run.Configuration.StepsPerFloor} ({stepDetail})";
        }

        statusLabel.TooltipText = statusLabel.Text;
        coinsLabel.Text = $"🪙 {TowerSavedGame.FormatCoins(run.Coins)}";
        streakLabel.Text = $"🔥 Racha {run.CurrentWinStreak} (máx. {run.BestWinStreak})";

        var diffIndex = TowerDifficultyOption.Presets.ToList().FindIndex(x => x == save.Difficulty);
        if (diffIndex >= 0 && difficultyPicker.Selected != diffIndex)
        {
            difficultyPicker.Selected = diffIndex;
        }

        feedbackLabel.Text = string.IsNullOrWhiteSpace(feedback) ? string.Empty : feedback.Trim();
        feedbackLabel.TooltipText = feedbackLabel.Text;

        enterBattleButton.Disabled = !TowerRunService.CanBeginEncounter(run);
        if (run.IsCompleted)
        {
            enterBattleButton.Text = "🏆 Torre completada";
            enterBattleButton.TooltipText = "Has completado todas las plantas de la Torre.";
        }
        else
        {
            var prefix = run.CurrentStepKind == TowerStepKind.Boss ? "👑 Jefe" : $"⚔️ Combate {run.StepNumber}/{run.Configuration.StepsPerFloor}";
            enterBattleButton.Text = string.IsNullOrWhiteSpace(stepName)
                ? $"{prefix} ({stepKindLabel})"
                : $"{prefix} · {stepName}";
            enterBattleButton.TooltipText = statusLabel.Text;
        }

        var canTrain = TowerTrainingService.CanStartTraining(run);
        trainingButton.Disabled = !canTrain;
        trainingButton.TooltipText = "PS y PP se mantienen entre rondas; la reserva recupera PS cada turno. Retírate para asegurar el bote o arriesga (si caes, cobras la mitad).";
        if (canTrain)
        {
            trainingHintLabel.Text = "PS y PP se mantienen entre rondas; la reserva recupera PS cada turno.\nRetírate para asegurar el bote o arriesga (si caes, cobras la mitad).";
        }
        else if (run.ConsecutiveDefeatsAtCurrentNode > 0)
        {
            var remaining = Math.Max(1, TowerTrainingService.RequiredConsecutiveDefeats - run.ConsecutiveDefeatsAtCurrentNode);
            var needText = remaining == 1 ? "1 derrota más" : $"{remaining} derrotas más";
            trainingHintLabel.Text = $"Falta {needText} en este combate para entrenar.\nPS y PP se mantienen entre rondas; retírate para asegurar el bote.";
        }
        else
        {
            trainingHintLabel.Text = $"Se desbloquea tras {TowerTrainingService.RequiredConsecutiveDefeats} derrotas seguidas aquí.\nPS y PP se mantienen entre rondas; la reserva recupera PS cada turno.";
        }

        if (modalOverlay.Visible)
        {
            modalOverlay.Visible = false;
            ClearChildren(modalBody);
        }

        RebuildFloorMap(run);
        UpdateTabHeaders(run);
        RebuildTabContent(save);
    }

    public void SelectTabForPreview(int tabIndex)
    {
        activeTab = tabIndex switch
        {
            1 => HubTab.Shop,
            2 => HubTab.Recruit,
            3 => HubTab.History,
            _ => HubTab.Team,
        };
        if (currentSave is not null)
        {
            UpdateTabHeaders(currentSave.Run);
            RebuildTabContent(currentSave);
        }
    }

    public void OpenMoveReplacementModalForPreview(TowerShopOffer offer)
    {
        if (currentSave is not null)
        {
            OpenMoveReplacementModal(currentSave.Run, offer);
        }
    }

    public void OpenReserveSwapModalForPreview(BattleTeamMemberSetup reserveMember)
    {
        if (currentSave is not null)
        {
            OpenReserveSwapModal(currentSave.Run, reserveMember);
        }
    }

    public void OpenMasteryModalForPreview(BattleTeamMemberSetup member)
    {
        if (currentSave is not null)
        {
            OpenMasteryDetailModal(currentSave.Run, member);
        }
    }

    public void FocusDefault()
    {
        if (!enterBattleButton.Disabled)
        {
            enterBattleButton.GrabFocus();
        }
        else
        {
            backButton.GrabFocus();
        }
    }

    private void AddTabButton(HBoxContainer row, HubTab tab, string label)
    {
        var btn = ArenaTheme.CreateSecondaryButton(label, 15, new Vector2(130, 40));
        btn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        btn.Pressed += () =>
        {
            activeTab = tab;
            if (currentSave is not null)
            {
                UpdateTabHeaders(currentSave.Run);
                RebuildTabContent(currentSave);
            }
        };
        row.AddChild(btn);
        tabButtons[tab] = btn;
    }

    private void UpdateTabHeaders(TowerRunState run)
    {
        var shopCount = TowerShopService.GetOffers(run).Count;
        var recruitCount = TowerRecruitmentService.GetCandidates(run).Count;
        tabButtons[HubTab.Team].Text = $"👥 Equipo ({run.PlayerTeam.Members.Count}/{TowerRunService.CombatTeamSize})";
        tabButtons[HubTab.Shop].Text = $"🛒 Tienda ({shopCount})";
        tabButtons[HubTab.Recruit].Text = $"🤝 Reclutar ({recruitCount})";
        tabButtons[HubTab.History].Text = "📜 Historial";

        foreach (var (tab, btn) in tabButtons)
        {
            ArenaTheme.StyleButton(btn, tab == activeTab ? ArenaTheme.Primary : ArenaTheme.Secondary, ArenaTheme.TextPrimary, 14);
        }
    }

    private void RebuildFloorMap(TowerRunState run)
    {
        ClearChildren(floorList);
        Control? currentFloorControl = null;

        for (var floor = run.Configuration.FloorCount; floor >= 1; floor--)
        {
            var isCompleted = run.IsCompleted || floor < run.Floor;
            var isCurrent = !run.IsCompleted && floor == run.Floor;

            var floorName = TowerSavedGame.ResolveFloorName(run, floor);
            var rowPanel = new PanelContainer
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                TooltipText = string.IsNullOrWhiteSpace(floorName) ? $"Planta {floor:00}" : $"Planta {floor:00} · {floorName}",
            };
            var bg = isCurrent ? new Color("#1D332B") : isCompleted ? new Color("#15201D") : ArenaTheme.SurfaceInset;
            var border = isCurrent ? ArenaTheme.FocusRing : isCompleted ? ArenaTheme.Primary : ArenaTheme.BorderMuted;
            rowPanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(bg, border, isCurrent ? 2 : 1, 8, 10, 6));
            floorList.AddChild(rowPanel);

            var rowCol = new VBoxContainer();
            rowCol.AddThemeConstantOverride("separation", 2);
            rowPanel.AddChild(rowCol);

            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 6);
            rowCol.AddChild(row);

            var icon = isCompleted ? "✓" : isCurrent ? "▶" : "·";
            var labelColor = isCurrent ? ArenaTheme.FocusRing : isCompleted ? ArenaTheme.HpHigh : ArenaTheme.TextMuted;
            var floorLabel = ArenaTheme.CreateLabel($"{icon} Planta {floor:00}", 13, labelColor);
            floorLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(floorLabel);

            // Step pips for this floor
            var pips = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
            pips.AddThemeConstantOverride("separation", 4);
            for (var s = 0; s < run.Configuration.StepsPerFloor; s++)
            {
                var stepKind = run.Configuration.StepKindFor(floor, s);
                var stepDone = isCompleted || (isCurrent && s < run.StepIndex);
                var stepNow = isCurrent && s == run.StepIndex;
                var pipColor = stepDone ? ArenaTheme.HpHigh : stepNow ? ArenaTheme.HpMedium : new Color("#2D3640");
                var pipText = stepKind switch { TowerStepKind.Boss => "J", TowerStepKind.Elite => "E", _ => "N" };
                pips.AddChild(ArenaTheme.CreateBadge(pipText, pipColor, ArenaTheme.TextPrimary, 10));
            }

            row.AddChild(pips);

            if (!string.IsNullOrWhiteSpace(floorName))
            {
                var themeColor = isCurrent ? ArenaTheme.TextPrimary : isCompleted ? ArenaTheme.TextSecondary : ArenaTheme.TextMuted;
                var themeLabel = ArenaTheme.CreateLabel(floorName, 11, themeColor);
                themeLabel.ClipText = true;
                themeLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
                rowCol.AddChild(themeLabel);
            }
            if (isCurrent)
            {
                currentFloorControl = rowPanel;
            }
        }

        currentFloorNumber = run.IsCompleted ? run.Configuration.FloorCount : run.Floor;
        totalFloors = Math.Max(1, run.Configuration.FloorCount);
        towerFloorBadgeLabel.Text = run.IsCompleted ? "FIN" : $"P{currentFloorNumber:00}";
        Callable.From(PositionTowerBadge).CallDeferred();

        if (currentFloorControl is not null)
        {
            _ = ScrollToFloorAfterLayout(currentFloorControl);
        }
    }

    private void PositionTowerBadge()
    {
        if (!IsInstanceValid(towerArtHost) || !IsInstanceValid(towerFloorBadge))
        {
            return;
        }

        var hostSize = towerArtHost.Size;
        if (hostSize.X <= 0 || hostSize.Y <= 0)
        {
            return;
        }

        var badgeSize = towerFloorBadge.GetCombinedMinimumSize();
        var progress = totalFloors <= 1 ? 0f : Math.Clamp((currentFloorNumber - 1f) / (totalFloors - 1f), 0f, 1f);
        // Bottom entrance sits around 8% above bottom, crown sits around 12% below top
        var bottomY = hostSize.Y - badgeSize.Y - Math.Max(12f, hostSize.Y * 0.06f);
        var topY = Math.Max(14f, hostSize.Y * 0.12f);
        var y = bottomY - progress * Math.Max(0f, bottomY - topY);
        var x = Math.Max(4f, (hostSize.X - badgeSize.X) / 2f);
        towerFloorBadge.Position = new Vector2(x, y);
    }

    private static Texture2D? LoadBundledTexture(string resPath)
    {
        if (ResourceLoader.Exists(resPath) && GD.Load<Texture2D>(resPath) is { } imported)
        {
            return imported;
        }

        if (!global::Godot.FileAccess.FileExists(resPath))
        {
            return null;
        }

        var bytes = global::Godot.FileAccess.GetFileAsBytes(resPath);
        if (bytes.Length == 0)
        {
            return null;
        }

        var image = new Image();
        return image.LoadPngFromBuffer(bytes) == Error.Ok ? ImageTexture.CreateFromImage(image) : null;
    }

    private async Task ScrollToFloorAfterLayout(Control target)
    {
        if (!IsInsideTree())
        {
            return;
        }

        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (IsInstanceValid(floorScroll) && IsInstanceValid(target))
        {
            floorScroll.EnsureControlVisible(target);
        }
    }

    private void RebuildTabContent(TowerSavedGame save)
    {
        ClearChildren(tabContent);
        switch (activeTab)
        {
            case HubTab.Team:
                BuildTeamTab(save.Run);
                break;
            case HubTab.Shop:
                BuildShopTab(save.Run);
                break;
            case HubTab.Recruit:
                BuildRecruitTab(save.Run);
                break;
            case HubTab.History:
                BuildHistoryTab(save);
                break;
        }
    }

    private void BuildTeamTab(TowerRunState run)
    {
        tabContent.AddChild(ArenaTheme.CreateLabel(
            $"Equipo activo ({run.PlayerTeam.Members.Count}/{TowerRunService.CombatTeamSize})",
            17,
            ArenaTheme.TextPrimary));

        foreach (var member in run.PlayerTeam.Members)
        {
            var isLead = string.Equals(member.ArchetypeId, run.PlayerTeam.InitialArchetypeId, StringComparison.OrdinalIgnoreCase);
            tabContent.AddChild(BuildMemberCard(run, member, isActive: true, isLead));
        }

        tabContent.AddChild(ArenaTheme.CreateLabel($"Reserva ({run.ReserveMembers.Count})", 17, ArenaTheme.TextPrimary));
        if (run.ReserveMembers.Count == 0)
        {
            tabContent.AddChild(ArenaTheme.CreateLabel(
                "No hay combatientes en la reserva. Puedes reclutar rivales vencidos o mover miembros aquí.",
                14,
                ArenaTheme.TextMuted,
                wrap: true));
            return;
        }

        foreach (var member in run.ReserveMembers)
        {
            tabContent.AddChild(BuildMemberCard(run, member, isActive: false, isLead: false));
        }
    }

    private PanelContainer BuildMemberCard(TowerRunState run, BattleTeamMemberSetup member, bool isActive, bool isLead)
    {
        var option = run.Session.Combatants.FirstOrDefault(x => string.Equals(x.Id, member.ArchetypeId, StringComparison.OrdinalIgnoreCase));
        var level = TowerShopService.GetCurrentLevel(run, member);
        var mastery = TowerMasteryService.GetMemberSummary(run, member);
        var techniqueNames = TowerShopService.GetSelectedTechniqueIds(run, member)
            .Select(id => run.Session.Techniques.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase))?.DisplayName ?? id)
            .ToArray();

        var card = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        card.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.SurfaceInset, isLead ? ArenaTheme.Primary : ArenaTheme.BorderMuted, isLead ? 2 : 1, 10, 12, 10));

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);
        card.AddChild(row);

        row.AddChild(new TextureRect
        {
            Texture = ArenaTheme.LoadTrimmedIcon(option?.IconPreview?.SourcePath ?? option?.AssetPreviews.FirstOrDefault()?.SourcePath),
            CustomMinimumSize = new Vector2(52, 52),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
        });

        var info = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        info.AddThemeConstantOverride("separation", 4);

        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 8);
        var name = option?.DisplayName ?? member.ArchetypeId;
        header.AddChild(ArenaTheme.CreateLabel(level is { } lv ? $"{name} · Nv. {lv}" : name, 16, ArenaTheme.TextPrimary));
        if (mastery.VisualProfile.ShowsBadge)
        {
            var badgeColor = ArenaTheme.ParsePackColor(mastery.VisualProfile.AuraColor, new Color("#8DEEFF"));
            var badgePanel = new PanelContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter };
            badgePanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(badgeColor, badgeColor.Lightened(0.35f), 1, 999, 7, 1));
            badgePanel.AddChild(ArenaTheme.CreateLabel(mastery.VisualProfile.BadgeText, 11, new Color("#0D1821"), HorizontalAlignment.Center));
            header.AddChild(badgePanel);
        }

        if (isLead)
        {
            header.AddChild(ArenaTheme.CreateBadge("★ Titular", ArenaTheme.Primary, ArenaTheme.TextPrimary, 11));
        }

        info.AddChild(header);

        if (option is not null)
        {
            var affRow = new HFlowContainer();
            affRow.AddThemeConstantOverride("h_separation", 4);
            foreach (var aff in option.Affinities)
            {
                affRow.AddChild(ArenaTheme.CreateBadge(aff.DisplayName, ArenaTheme.ParsePackColor(aff.AccentColor, ArenaTheme.Action), ArenaTheme.ParsePackColor(aff.ForegroundColor, ArenaTheme.TextPrimary), 10));
            }

            info.AddChild(affRow);
        }

        var progressPart = mastery.NextPotentialThreshold is { } nextThreshold
            ? $"({mastery.MasteryPoints}/{nextThreshold})"
            : "(Máx.)";
        var bstPart = mastery.BstBonus > 0
            ? $" · BST {mastery.BaseBst} → {mastery.EffectiveBst} (+{mastery.BstBonus})"
            : string.Empty;
        var masteryText = mastery.MasteryPoints > 0
            ? $"✨ M{mastery.VisualRank} · Potencial P{mastery.PotentialRank} {progressPart}{bstPart}"
            : $"✨ Maestría 0 · Potencial P0 {progressPart}";
        var masteryColor = mastery.BstBonus > 0 ? new Color("#8DEEFF") : ArenaTheme.FocusRing;
        info.AddChild(ArenaTheme.CreateLabel(masteryText, 12, masteryColor, wrap: true));

        var memberPresetSummary = option?.FormatMemberSummary(member.PresetId, run.Session.Locale);
        if (!string.IsNullOrWhiteSpace(memberPresetSummary))
        {
            info.AddChild(ArenaTheme.CreateLabel(memberPresetSummary, 12, ArenaTheme.TextSecondary, wrap: true));
        }

        info.AddChild(ArenaTheme.CreateLabel("Técnicas: " + string.Join(" · ", techniqueNames), 12, ArenaTheme.TextSecondary, wrap: true));
        row.AddChild(info);

        var actions = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        actions.AddThemeConstantOverride("separation", 6);
        row.AddChild(actions);

        var masteryBtn = ArenaTheme.CreateSecondaryButton("📊 Maestría", 12, new Vector2(98, 36));
        masteryBtn.TooltipText = "Ver desglose de Maestría, Potencial y estadísticas efectivas.";
        masteryBtn.Pressed += () => OpenMasteryDetailModal(run, member);
        actions.AddChild(masteryBtn);

        if (isActive)
        {
            if (TowerTeamManagementService.CanSetLead(run, member.ArchetypeId))
            {
                var leadBtn = ArenaTheme.CreateAccentButton("★ Titular", 13, new Vector2(96, 36));
                leadBtn.Pressed += () =>
                {
                    var updated = TowerTeamManagementService.SetLead(run, member.ArchetypeId);
                    RunMutated?.Invoke(updated, $"{name} ahora es el titular del equipo.");
                };
                actions.AddChild(leadBtn);
            }

            if (TowerTeamManagementService.CanMoveToReserve(run, member.ArchetypeId))
            {
                var reserveBtn = ArenaTheme.CreateSecondaryButton("↓ Reserva", 13, new Vector2(96, 36));
                reserveBtn.Pressed += () =>
                {
                    var updated = TowerTeamManagementService.MoveToReserve(run, member.ArchetypeId);
                    RunMutated?.Invoke(updated, $"{name} movido a la reserva.");
                };
                actions.AddChild(reserveBtn);
            }
        }
        else if (run.PlayerTeam.Members.Count < TowerRunService.CombatTeamSize)
        {
            var activateBtn = ArenaTheme.CreatePrimaryButton("↑ Al activo", 13, new Vector2(114, 36));
            activateBtn.Disabled = !TowerTeamManagementService.CanMoveToActive(run, member.ArchetypeId);
            activateBtn.Pressed += () =>
            {
                var updated = TowerTeamManagementService.MoveToActive(run, member.ArchetypeId);
                RunMutated?.Invoke(updated, $"{name} incorporado al equipo activo.");
            };
            actions.AddChild(activateBtn);
        }
        else
        {
            var swapBtn = ArenaTheme.CreatePrimaryButton("⇄ Al activo", 13, new Vector2(114, 36));
            swapBtn.Disabled = run.IsCompleted || run.PlayerTeam.Members.Count == 0;
            swapBtn.TooltipText = "Intercambia este miembro con uno del equipo activo.";
            swapBtn.Pressed += () => OpenReserveSwapModal(run, member);
            actions.AddChild(swapBtn);
        }

        return card;
    }

    private void BuildShopTab(TowerRunState run)
    {
        var offers = TowerShopService.GetOffers(run);
        if (offers.Count == 0)
        {
            tabContent.AddChild(ArenaTheme.CreateLabel("No hay mejoras disponibles en la tienda ahora mismo.", 15, ArenaTheme.TextMuted));
            return;
        }

        var masteryTechOffers = offers.Where(x => x.Kind == TowerShopOfferKind.TeachTechnique && x.IsMasteryUnlock).ToArray();
        var levelOffers = offers.Where(x => x.Kind == TowerShopOfferKind.LevelUp).ToArray();
        var paidTechOffers = offers.Where(x => x.Kind == TowerShopOfferKind.TeachTechnique && !x.IsMasteryUnlock).ToArray();

        if (masteryTechOffers.Length > 0)
        {
            tabContent.AddChild(ArenaTheme.CreateLabel("✨ Desbloqueos gratuitos por Maestría", 16, new Color("#8DEEFF")));
            foreach (var offer in masteryTechOffers)
            {
                tabContent.AddChild(BuildShopOfferCard(run, offer));
            }
        }

        if (levelOffers.Length > 0)
        {
            tabContent.AddChild(ArenaTheme.CreateLabel($"Subir de nivel (+{TowerShopService.LevelUpAmount} Nv. · {TowerSavedGame.FormatCoins(TowerShopService.LevelUpCost)})", 16, ArenaTheme.TextPrimary));
            foreach (var offer in levelOffers)
            {
                tabContent.AddChild(BuildShopOfferCard(run, offer));
            }
        }

        if (paidTechOffers.Length > 0)
        {
            tabContent.AddChild(ArenaTheme.CreateLabel($"Enseñar nuevas técnicas ({TowerSavedGame.FormatCoins(TowerShopService.TeachTechniqueCost)})", 16, ArenaTheme.TextPrimary));
            foreach (var offer in paidTechOffers)
            {
                tabContent.AddChild(BuildShopOfferCard(run, offer));
            }
        }
    }

    private PanelContainer BuildShopOfferCard(TowerRunState run, TowerShopOffer offer)
    {
        var card = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var borderColor = offer.IsMasteryUnlock ? new Color("#8DEEFF") : ArenaTheme.BorderMuted;
        card.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.SurfaceInset, borderColor, offer.IsMasteryUnlock ? 2 : 1, 10, 12, 10));

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);
        card.AddChild(row);

        var info = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        info.AddThemeConstantOverride("separation", 3);
        if (offer.Kind == TowerShopOfferKind.LevelUp)
        {
            info.AddChild(ArenaTheme.CreateLabel($"{offer.CombatantName}: Nv. {offer.CurrentLevel} → Nv. {offer.NextLevel}", 15, ArenaTheme.TextPrimary));
            info.AddChild(ArenaTheme.CreateLabel("Aumenta todas sus estadísticas derivadas para los siguientes pisos.", 12, ArenaTheme.TextSecondary));
        }
        else
        {
            var titleRow = new HBoxContainer();
            titleRow.AddThemeConstantOverride("separation", 8);
            titleRow.AddChild(ArenaTheme.CreateLabel($"{offer.CombatantName} aprende {offer.TechniqueName}", 15, ArenaTheme.TextPrimary));
            if (offer.IsMasteryUnlock)
            {
                titleRow.AddChild(ArenaTheme.CreateBadge("✨ Gratis · Maestría", new Color("#2E8FA6"), ArenaTheme.TextPrimary, 11));
            }

            info.AddChild(titleRow);
            var techSummary = run.Session.Techniques.FirstOrDefault(t => string.Equals(t.Id, offer.TechniqueId, StringComparison.OrdinalIgnoreCase))?.Summary;
            if (!string.IsNullOrWhiteSpace(techSummary))
            {
                info.AddChild(ArenaTheme.CreateLabel(techSummary, 12, ArenaTheme.TextSecondary, wrap: true));
            }
        }

        row.AddChild(info);

        var btnLabel = offer.IsMasteryUnlock ? "✨ Gratis" : $"🪙 {offer.Cost}";
        var buyBtn = ArenaTheme.CreatePrimaryButton(btnLabel, 14, new Vector2(118, 38));
        buyBtn.Disabled = !TowerShopService.CanPurchase(run, offer);
        buyBtn.Pressed += () =>
        {
            if (TowerShopService.RequiresTechniqueReplacement(run, offer))
            {
                OpenMoveReplacementModal(run, offer);
                return;
            }

            var purchase = TowerShopService.Purchase(run, offer);
            var msg = offer.Kind == TowerShopOfferKind.LevelUp
                ? $"{offer.CombatantName} subió a Nv. {offer.NextLevel} (-{TowerSavedGame.FormatCoins(offer.Cost)})."
                : offer.IsMasteryUnlock
                    ? $"{offer.CombatantName} aprendió {offer.TechniqueName} (desbloqueo gratuito de Maestría)."
                    : $"{offer.CombatantName} aprendió {offer.TechniqueName} (-{TowerSavedGame.FormatCoins(offer.Cost)}).";
            RunMutated?.Invoke(purchase.Run, msg);
        };
        row.AddChild(buyBtn);
        return card;
    }

    private void BuildRecruitTab(TowerRunState run)
    {
        var candidates = TowerRecruitmentService.GetCandidates(run);
        if (candidates.Count == 0)
        {
            tabContent.AddChild(ArenaTheme.CreateLabel(
                "Todavía no hay rivales reclutables. Los rivales que derrotes en la Torre aparecerán aquí.",
                14,
                ArenaTheme.TextMuted,
                wrap: true));
            return;
        }

        var placementText = run.PlayerTeam.Members.Count < TowerRecruitmentService.ActiveRosterLimit
            ? "Se unirá al equipo activo."
            : "Se añadirá a la reserva (equipo activo completo).";
        tabContent.AddChild(ArenaTheme.CreateLabel($"Rivales derrotados ({candidates.Count}) · {placementText}", 15, ArenaTheme.TextSecondary, wrap: true));

        foreach (var candidate in candidates)
        {
            var option = run.Session.Combatants.FirstOrDefault(x => string.Equals(x.Id, candidate.ArchetypeId, StringComparison.OrdinalIgnoreCase));
            var previewMember = new BattleTeamMemberSetup(
                candidate.ArchetypeId,
                candidate.PresetId,
                candidate.LevelOverride,
                candidate.SelectedTechniqueIds);
            var effectiveLevel = candidate.LevelOverride ?? TowerShopService.GetCurrentLevel(run, previewMember);
            var techniqueNames = TowerShopService.GetSelectedTechniqueIds(run, previewMember)
                .Select(id => run.Session.Techniques.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase))?.DisplayName ?? id)
                .ToArray();

            var card = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            card.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.SurfaceInset, ArenaTheme.BorderMuted, 1, 10, 12, 10));

            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 12);
            card.AddChild(row);

            row.AddChild(new TextureRect
            {
                Texture = ArenaTheme.LoadTrimmedIcon(option?.IconPreview?.SourcePath ?? option?.AssetPreviews.FirstOrDefault()?.SourcePath),
                CustomMinimumSize = new Vector2(52, 52),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            });

            var info = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            info.AddThemeConstantOverride("separation", 4);
            var levelText = effectiveLevel is { } lv ? $" · Nv. {lv}" : string.Empty;
            info.AddChild(ArenaTheme.CreateLabel($"{candidate.CombatantName}{levelText}", 15, ArenaTheme.TextPrimary));

            if (option is not null && option.Affinities.Count > 0)
            {
                var affRow = new HFlowContainer();
                affRow.AddThemeConstantOverride("h_separation", 4);
                foreach (var aff in option.Affinities)
                {
                    affRow.AddChild(ArenaTheme.CreateBadge(
                        aff.DisplayName,
                        ArenaTheme.ParsePackColor(aff.AccentColor, ArenaTheme.Action),
                        ArenaTheme.ParsePackColor(aff.ForegroundColor, ArenaTheme.TextPrimary),
                        10));
                }

                info.AddChild(affRow);
            }

            var candidatePresetSummary = option?.FormatMemberSummary(candidate.PresetId, run.Session.Locale);
            if (!string.IsNullOrWhiteSpace(candidatePresetSummary))
            {
                info.AddChild(ArenaTheme.CreateLabel(candidatePresetSummary, 12, ArenaTheme.TextSecondary, wrap: true));
            }

            if (techniqueNames.Length > 0)
            {
                info.AddChild(ArenaTheme.CreateLabel("Técnicas: " + string.Join(" · ", techniqueNames), 12, ArenaTheme.TextSecondary, wrap: true));
            }

            info.AddChild(ArenaTheme.CreateLabel(
                $"Vencido en Planta {candidate.SourceFloor}, Combate {candidate.SourceStepNumber} ({TowerSavedGame.FormatStepKind(candidate.SourceStepKind)})",
                11,
                ArenaTheme.TextMuted));
            row.AddChild(info);

            var recruitBtn = ArenaTheme.CreatePrimaryButton($"Reclutar · 🪙 {candidate.Cost}", 14, new Vector2(150, 38));
            recruitBtn.Disabled = !TowerRecruitmentService.CanRecruit(run, candidate);
            recruitBtn.Pressed += () =>
            {
                var purchase = TowerRecruitmentService.Recruit(run, candidate);
                var where = purchase.Placement == TowerRecruitmentPlacement.ActiveRoster ? "al equipo activo" : "a la reserva";
                RunMutated?.Invoke(purchase.Run, $"{candidate.CombatantName} reclutado y enviado {where} (-{TowerSavedGame.FormatCoins(candidate.Cost)}).");
            };
            row.AddChild(recruitBtn);
            tabContent.AddChild(card);
        }
    }

    private void OpenMoveReplacementModal(TowerRunState run, TowerShopOffer offer)
    {
        if (string.IsNullOrWhiteSpace(offer.TechniqueId)
            || !run.Session.Pack.Ruleset.TryGetTechnique(offer.TechniqueId, out var newTech))
        {
            return;
        }

        var member = run.PlayerTeam.Members.FirstOrDefault(x =>
            string.Equals(x.ArchetypeId, offer.ArchetypeId, StringComparison.OrdinalIgnoreCase));
        if (member is null)
        {
            return;
        }

        ClearChildren(modalBody);
        modalCancelButton.Text = "Cancelar";
        modalTitleLabel.Text = $"Reemplazar técnica de {offer.CombatantName}";

        // New technique summary panel
        var newTechPanel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        newTechPanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.SurfaceInset, ArenaTheme.FocusRing, 1, 10, 14, 10));
        var newTechCol = new VBoxContainer();
        newTechCol.AddThemeConstantOverride("separation", 5);
        newTechPanel.AddChild(newTechCol);

        var newHeader = new HBoxContainer();
        newHeader.AddThemeConstantOverride("separation", 8);
        var newTechName = newTech.GetDisplayName(run.Session.Locale);
        newHeader.AddChild(ArenaTheme.CreateLabel($"Nueva: {newTechName}", 16, ArenaTheme.FocusRing));
        AddTechniqueAffinityBadge(newHeader, run.Session, newTech);
        newHeader.AddChild(ArenaTheme.CreateBadge(FormatCategorySpanish(newTech.CategoryId), ArenaTheme.Secondary, ArenaTheme.TextPrimary, 11));
        newTechCol.AddChild(newHeader);

        var costText = offer.IsMasteryUnlock ? "Gratis · Maestría" : $"🪙 {offer.Cost}";
        var costLabel = ArenaTheme.CreateLabel(
            $"{FormatTechniqueMetrics(newTech)} · Coste: {costText}",
            13,
            offer.IsMasteryUnlock ? new Color("#8DEEFF") : ArenaTheme.TextPrimary,
            wrap: true);
        costLabel.CustomMinimumSize = new Vector2(560, 0);
        newTechCol.AddChild(costLabel);

        var description = newTech.GetDescription(run.Session.Locale);
        if (!string.IsNullOrWhiteSpace(description))
        {
            var descLabel = ArenaTheme.CreateLabel(description, 12, ArenaTheme.TextSecondary, wrap: true);
            descLabel.CustomMinimumSize = new Vector2(560, 0);
            newTechCol.AddChild(descLabel);
        }

        modalBody.AddChild(newTechPanel);
        modalBody.AddChild(ArenaTheme.CreateLabel("Elige qué técnica actual olvidar (límite de 4):", 14, ArenaTheme.TextSecondary));

        var equippedIds = TowerShopService.GetSelectedTechniqueIds(run, member);
        foreach (var equippedId in equippedIds)
        {
            var hasDef = run.Session.Pack.Ruleset.TryGetTechnique(equippedId, out var oldTech);
            var oldName = hasDef
                ? oldTech!.GetDisplayName(run.Session.Locale)
                : run.Session.Techniques.FirstOrDefault(t => string.Equals(t.Id, equippedId, StringComparison.OrdinalIgnoreCase))?.DisplayName ?? equippedId;
            var affName = hasDef ? ResolveAffinityName(run.Session, oldTech!.AffinityId) : string.Empty;
            var details = hasDef
                ? $"{oldName}  ·  {affName}  ·  {FormatCategorySpanish(oldTech!.CategoryId)}  ·  {FormatTechniqueMetrics(oldTech)}"
                : oldName;

            var btn = new Button
            {
                Text = $"↺  {details}",
                Alignment = HorizontalAlignment.Left,
                CustomMinimumSize = new Vector2(0, 46),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                ClipText = true,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                TooltipText = details,
            };
            var accentColor = hasDef ? ResolveAffinityColor(run.Session, oldTech!.AffinityId, ArenaTheme.Secondary) : ArenaTheme.Secondary;
            var buttonBase = ArenaTheme.SurfaceRaised.Lerp(accentColor, 0.24f);
            ArenaTheme.StyleButton(btn, buttonBase, ArenaTheme.TextPrimary, 14, 10, 14, 10);

            var capturedOldId = equippedId;
            var capturedOldName = oldName;
            btn.Pressed += () =>
            {
                var purchase = TowerShopService.Purchase(run, offer, replaceTechniqueId: capturedOldId);
                modalOverlay.Visible = false;
                ClearChildren(modalBody);
                var costNote = offer.IsMasteryUnlock
                    ? "desbloqueo gratuito de Maestría"
                    : $"-{TowerSavedGame.FormatCoins(offer.Cost)}";
                RunMutated?.Invoke(
                    purchase.Run,
                    $"{offer.CombatantName} olvidó {capturedOldName} y aprendió {newTechName} ({costNote}).");
            };
            modalBody.AddChild(btn);
        }

        ShowModal();
    }

    private void OpenReserveSwapModal(TowerRunState run, BattleTeamMemberSetup reserveMember)
    {
        ClearChildren(modalBody);
        modalCancelButton.Text = "Cancelar";
        var reserveOption = run.Session.Combatants.FirstOrDefault(x => string.Equals(x.Id, reserveMember.ArchetypeId, StringComparison.OrdinalIgnoreCase));
        var reserveName = reserveOption?.DisplayName ?? reserveMember.ArchetypeId;
        var reserveLevel = TowerShopService.GetCurrentLevel(run, reserveMember);
        var reserveHeader = reserveLevel is { } rlv ? $"{reserveName} (Nv. {rlv})" : reserveName;

        modalTitleLabel.Text = "¿A quién envías a la reserva?";
        var swapIntro = ArenaTheme.CreateLabel(
            $"{reserveHeader} entrará al equipo activo en su lugar.",
            14,
            ArenaTheme.TextSecondary,
            HorizontalAlignment.Center,
            wrap: true);
        swapIntro.CustomMinimumSize = new Vector2(560, 0);
        modalBody.AddChild(swapIntro);

        foreach (var activeMember in run.PlayerTeam.Members)
        {
            var option = run.Session.Combatants.FirstOrDefault(x => string.Equals(x.Id, activeMember.ArchetypeId, StringComparison.OrdinalIgnoreCase));
            var activeName = option?.DisplayName ?? activeMember.ArchetypeId;
            var activeLevel = TowerShopService.GetCurrentLevel(run, activeMember);
            var isLead = string.Equals(activeMember.ArchetypeId, run.PlayerTeam.InitialArchetypeId, StringComparison.OrdinalIgnoreCase);

            var rowPanel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            rowPanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.SurfaceInset, isLead ? ArenaTheme.Primary : ArenaTheme.BorderMuted, 1, 10, 12, 8));

            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 10);
            rowPanel.AddChild(row);

            row.AddChild(new TextureRect
            {
                Texture = ArenaTheme.LoadTrimmedIcon(option?.IconPreview?.SourcePath ?? option?.AssetPreviews.FirstOrDefault()?.SourcePath),
                CustomMinimumSize = new Vector2(42, 42),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            });

            var info = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            info.AddThemeConstantOverride("separation", 3);
            var head = new HBoxContainer();
            head.AddThemeConstantOverride("separation", 6);
            head.AddChild(ArenaTheme.CreateLabel(activeLevel is { } alv ? $"{activeName} · Nv. {alv}" : activeName, 15, ArenaTheme.TextPrimary));
            if (isLead)
            {
                head.AddChild(ArenaTheme.CreateBadge("★ Titular", ArenaTheme.Primary, ArenaTheme.TextPrimary, 10));
            }

            info.AddChild(head);

            if (option is not null && option.Affinities.Count > 0)
            {
                var affRow = new HFlowContainer();
                affRow.AddThemeConstantOverride("h_separation", 4);
                foreach (var aff in option.Affinities)
                {
                    affRow.AddChild(ArenaTheme.CreateBadge(
                        aff.DisplayName,
                        ArenaTheme.ParsePackColor(aff.AccentColor, ArenaTheme.Action),
                        ArenaTheme.ParsePackColor(aff.ForegroundColor, ArenaTheme.TextPrimary),
                        10));
                }

                info.AddChild(affRow);
            }

            row.AddChild(info);

            var capturedActiveId = activeMember.ArchetypeId;
            var capturedActiveName = activeName;
            var swapBtn = ArenaTheme.CreatePrimaryButton("⇄ Enviar", 13, new Vector2(110, 36));
            swapBtn.Pressed += () =>
            {
                var updated = TowerTeamManagementService.SwapWithActive(run, reserveMember.ArchetypeId, capturedActiveId);
                modalOverlay.Visible = false;
                ClearChildren(modalBody);
                RunMutated?.Invoke(updated, $"{reserveName} entró al equipo activo por {capturedActiveName}.");
            };
            row.AddChild(swapBtn);
            modalBody.AddChild(rowPanel);
        }

        ShowModal();
    }

    private void OpenMasteryDetailModal(TowerRunState run, BattleTeamMemberSetup member)
    {
        ClearChildren(modalBody);
        modalCancelButton.Text = "Cerrar";

        var summary = TowerMasteryService.GetMemberSummary(run, member);
        var option = run.Session.Combatants.FirstOrDefault(x => string.Equals(x.Id, member.ArchetypeId, StringComparison.OrdinalIgnoreCase));
        modalTitleLabel.Text = $"✨ Maestría y Potencial · {summary.CombatantName}";

        // Overview card: sprite, ranks, progress and BST summary
        var overviewPanel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        overviewPanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.SurfaceInset, new Color("#8DEEFF"), 1, 12, 14, 12));
        var overviewRow = new HBoxContainer();
        overviewRow.AddThemeConstantOverride("separation", 14);
        overviewPanel.AddChild(overviewRow);

        overviewRow.AddChild(new TextureRect
        {
            Texture = ArenaTheme.LoadTrimmedIcon(option?.IconPreview?.SourcePath ?? option?.AssetPreviews.FirstOrDefault()?.SourcePath),
            CustomMinimumSize = new Vector2(56, 56),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
        });

        var overviewCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        overviewCol.AddThemeConstantOverride("separation", 4);

        var rankHeader = new HBoxContainer();
        rankHeader.AddThemeConstantOverride("separation", 8);
        rankHeader.AddChild(ArenaTheme.CreateLabel($"Maestría {summary.MasteryPoints} pts", 16, ArenaTheme.TextPrimary));
        var visualBadgeColor = ArenaTheme.ParsePackColor(summary.VisualProfile.AuraColor, new Color("#8DEEFF"));
        var visualBadge = new PanelContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter };
        visualBadge.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(visualBadgeColor, visualBadgeColor.Lightened(0.3f), 1, 999, 8, 2));
        visualBadge.AddChild(ArenaTheme.CreateLabel($"M{summary.VisualRank}", 11, new Color("#0D1821"), HorizontalAlignment.Center));
        rankHeader.AddChild(visualBadge);
        rankHeader.AddChild(ArenaTheme.CreateBadge($"Potencial P{summary.PotentialRank}", ArenaTheme.Primary, ArenaTheme.TextPrimary, 11));
        overviewCol.AddChild(rankHeader);

        var nextText = summary.IsMaxPotentialRank
            ? "¡Potencial máximo (P6) alcanzado!"
            : $"Siguiente rango P{summary.PotentialRank + 1}: {summary.MasteryPoints}/{summary.NextPotentialThreshold} (faltan {summary.PointsToNextPotentialRank})";
        overviewCol.AddChild(ArenaTheme.CreateLabel(nextText, 13, ArenaTheme.TextSecondary));

        var bstSummary = summary.BstBonus > 0
            ? $"BST base {summary.BaseBst} → BST efectivo {summary.EffectiveBst} (+{summary.BstBonus})"
            : summary.BaseBst >= TowerPotentialCalculator.TargetEffectiveBst
                ? $"BST base {summary.BaseBst} (ya en rango élite ≥ {TowerPotentialCalculator.TargetEffectiveBst})"
                : $"BST base {summary.BaseBst} · Escala hacia ~{TowerPotentialCalculator.TargetEffectiveBst} BST al subir Potencial";
        overviewCol.AddChild(ArenaTheme.CreateLabel(bstSummary, 14, new Color("#8DEEFF")));

        overviewRow.AddChild(overviewCol);
        modalBody.AddChild(overviewPanel);

        // Per-stat comparison bars
        var statsPanel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        statsPanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.SurfaceInset, ArenaTheme.BorderMuted, 1, 10, 14, 10));
        var statsCol = new VBoxContainer();
        statsCol.AddThemeConstantOverride("separation", 6);
        statsPanel.AddChild(statsCol);

        var barScaleMax = Math.Max(160, summary.Stats.Count > 0 ? summary.Stats.Max(s => s.EffectiveValue) : 160);
        foreach (var stat in summary.Stats)
        {
            var statRow = new HBoxContainer();
            statRow.AddThemeConstantOverride("separation", 10);

            var label = ArenaTheme.CreateLabel(FormatStatNameSpanish(stat.StatId), 13, ArenaTheme.TextSecondary);
            label.CustomMinimumSize = new Vector2(78, 0);
            statRow.AddChild(label);

            var baseNum = ArenaTheme.CreateLabel(stat.BaseValue.ToString(), 13, ArenaTheme.TextMuted, HorizontalAlignment.Right);
            baseNum.CustomMinimumSize = new Vector2(34, 0);
            statRow.AddChild(baseNum);

            var track = new PanelContainer
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
                CustomMinimumSize = new Vector2(220, 14),
            };
            track.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(new Color("#18212A"), ArenaTheme.BorderMuted, 1, 6, 0, 0));

            var barHost = new Control
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.ExpandFill,
                CustomMinimumSize = new Vector2(220, 12),
                ClipContents = true,
            };
            var baseRatio = Math.Clamp((float)stat.BaseValue / barScaleMax, 0f, 1f);
            var effRatio = Math.Clamp((float)stat.EffectiveValue / barScaleMax, 0f, 1f);

            if (stat.Bonus > 0)
            {
                var bonusFill = new ColorRect
                {
                    Color = new Color("#5CE1E6"),
                    AnchorLeft = 0f,
                    AnchorTop = 0f,
                    AnchorRight = effRatio,
                    AnchorBottom = 1f,
                    MouseFilter = MouseFilterEnum.Ignore,
                };
                barHost.AddChild(bonusFill);
            }

            var baseFill = new ColorRect
            {
                Color = new Color("#3B6E8C"),
                AnchorLeft = 0f,
                AnchorTop = 0f,
                AnchorRight = baseRatio,
                AnchorBottom = 1f,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            barHost.AddChild(baseFill);
            track.AddChild(barHost);
            statRow.AddChild(track);

            var effText = stat.Bonus > 0 ? $"{stat.EffectiveValue} (+{stat.Bonus})" : stat.EffectiveValue.ToString();
            var effLabel = ArenaTheme.CreateLabel(
                effText,
                13,
                stat.Bonus > 0 ? new Color("#8DEEFF") : ArenaTheme.TextPrimary,
                HorizontalAlignment.Right);
            effLabel.CustomMinimumSize = new Vector2(96, 0);
            statRow.AddChild(effLabel);

            statsCol.AddChild(statRow);
        }

        modalBody.AddChild(statsPanel);

        // Compact in-game explanation of the Mastery rules
        var rulesPanel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rulesPanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.SurfaceRaised, ArenaTheme.BorderMuted, 1, 10, 12, 8));
        var rulesCol = new VBoxContainer();
        rulesCol.AddThemeConstantOverride("separation", 3);
        rulesPanel.AddChild(rulesCol);
        rulesCol.AddChild(ArenaTheme.CreateLabel("Cómo funciona la Maestría", 13, ArenaTheme.FocusRing));
        var rulesLabel = ArenaTheme.CreateLabel(
            "• Participar en una victoria de Torre (usar ≥1 técnica) otorga +1 Maestría.\n" +
            "• Umbrales de Potencial (P0–P6): 0 / 2 / 5 / 9 / 14 / 20 / 28. Los combatientes con menor BST reciben mayor impulso hacia ~600 BST.\n" +
            "• Cada 2 puntos desbloquea una técnica nueva (se equipa sola si hay hueco o queda gratis en la Tienda).\n" +
            "• Hitos visuales en combate: insignia M3+, anillo M5+ y aura Pata Negra M7+.",
            12,
            ArenaTheme.TextSecondary,
            wrap: true);
        rulesLabel.CustomMinimumSize = new Vector2(560, 0);
        rulesCol.AddChild(rulesLabel);
        modalBody.AddChild(rulesPanel);

        ShowModal();
    }

    private void ShowModal()
    {
        modalOverlay.Visible = true;
        modalCenter.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        modalCard.ResetSize();
        modalCancelButton.GrabFocus();
    }

    private static string FormatStatNameSpanish(string statId) => statId.ToLowerInvariant() switch
    {
        "hp" or "health" or "vitality" => "PS",
        "attack" or "force" => "Ataque",
        "defense" or "guard" => "Defensa",
        "specialattack" or "focus" => "At. Esp.",
        "specialdefense" or "ward" => "Def. Esp.",
        "speed" or "tempo" => "Velocidad",
        _ => statId,
    };

    private static void AddTechniqueAffinityBadge(HBoxContainer parent, LoadedPackSession session, TechniqueDefinition technique)
    {
        if (string.IsNullOrWhiteSpace(technique.AffinityId))
        {
            return;
        }

        var style = session.Pack.Presentation.AffinityStyles.FirstOrDefault(x =>
            string.Equals(x.AffinityId, technique.AffinityId, StringComparison.OrdinalIgnoreCase));
        var name = ResolveAffinityName(session, technique.AffinityId);
        parent.AddChild(ArenaTheme.CreateBadge(
            name,
            ArenaTheme.ParsePackColor(style?.AccentColor, ArenaTheme.Action),
            ArenaTheme.ParsePackColor(style?.ForegroundColor, ArenaTheme.TextPrimary),
            11));
    }

    private static string ResolveAffinityName(LoadedPackSession session, string? affinityId)
    {
        if (string.IsNullOrWhiteSpace(affinityId))
        {
            return "Sin afinidad";
        }

        return session.Pack.Ruleset.FindAffinity(affinityId)?.GetDisplayName(session.Locale) ?? affinityId;
    }

    private static Color ResolveAffinityColor(LoadedPackSession session, string? affinityId, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(affinityId))
        {
            return fallback;
        }

        var style = session.Pack.Presentation.AffinityStyles.FirstOrDefault(x =>
            string.Equals(x.AffinityId, affinityId, StringComparison.OrdinalIgnoreCase));
        return ArenaTheme.ParsePackColor(style?.AccentColor, fallback);
    }

    private static string FormatCategorySpanish(string categoryId) => categoryId.ToLowerInvariant() switch
    {
        "physical" => "Físico",
        "special" => "Especial",
        "utility" or "status" => "Estado",
        _ => categoryId,
    };

    private static string FormatTechniqueMetrics(TechniqueDefinition technique)
    {
        var powerText = technique.Power > 0 ? $"Pot. {technique.Power}" : "Sin daño";
        var accText = technique.BypassAccuracyCheck ? "Prec. ∞" : $"Prec. {technique.Accuracy}";
        return technique.Priority != 0
            ? $"{powerText} · {accText} · Prio. {(technique.Priority > 0 ? "+" : "")}{technique.Priority}"
            : $"{powerText} · {accText}";
    }

    private void BuildHistoryTab(TowerSavedGame save)
    {
        if (save.Log.Count == 0)
        {
            tabContent.AddChild(ArenaTheme.CreateLabel("Sin eventos registrados todavía.", 14, ArenaTheme.TextMuted));
            return;
        }

        foreach (var entry in save.Log)
        {
            tabContent.AddChild(ArenaTheme.CreateLabel($"• {entry}", 14, ArenaTheme.TextSecondary, wrap: true));
        }
    }

    private static void ClearChildren(Node parent)
    {
        foreach (var child in parent.GetChildren())
        {
            parent.RemoveChild(child);
            child.QueueFree();
        }
    }
}
