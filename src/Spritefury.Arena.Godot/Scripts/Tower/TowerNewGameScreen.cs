using Godot;
using Spritefury.Arena.Game.Battle;
using Spritefury.Arena.Game.Packs;
using Spritefury.Arena.Game.Tower;
using Spritefury.Arena.Godot.UI;

namespace Spritefury.Arena.Godot.Tower;

/// <summary>New Tower run setup: save title, difficulty selector and 3-combatant starter roster picker.</summary>
public partial class TowerNewGameScreen : Control
{
    private const int TeamSize = TowerRunService.CombatTeamSize;

    private readonly LineEdit titleInput;
    private readonly List<(TowerDifficultyOption Option, Button Button)> difficultyButtons = [];
    private readonly LineEdit searchBox;
    private readonly Label summaryLabel;
    private readonly Button backButton;
    private readonly Button randomButton;
    private readonly Button clearButton;
    private readonly Button startButton;
    private readonly HBoxContainer selectedTeamStrip;
    private readonly GridContainer rosterGrid;
    private readonly List<RosterEntry> entries = [];
    private readonly List<RosterEntry> selectionOrder = [];

    private LoadedPackSession? session;
    private TowerDifficultyOption selectedDifficulty = TowerDifficultyOption.Default;
    private Random random = new();

    public TowerNewGameScreen()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var margin = new MarginContainer();
        margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 20);
        margin.AddThemeConstantOverride("margin_right", 20);
        margin.AddThemeConstantOverride("margin_top", 16);
        margin.AddThemeConstantOverride("margin_bottom", 16);
        AddChild(margin);

        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 12);
        margin.AddChild(root);

        // Header panel
        var headerPanel = new PanelContainer();
        headerPanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.Surface, ArenaTheme.Border, 1, 14, 18, 14));
        root.AddChild(headerPanel);

        var headerCol = new VBoxContainer();
        headerCol.AddThemeConstantOverride("separation", 10);
        headerPanel.AddChild(headerCol);

        var titleRow = new HBoxContainer();
        titleRow.AddThemeConstantOverride("separation", 12);
        headerCol.AddChild(titleRow);

        var titles = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        titles.AddChild(ArenaTheme.CreateLabel("Nueva partida · Torre de Batalla", 24, ArenaTheme.TextPrimary));
        titles.AddChild(ArenaTheme.CreateLabel(
            $"Elige {TeamSize} combatientes iniciales (#1 será el titular) y la dificultad de la IA.",
            14,
            ArenaTheme.TextSecondary,
            wrap: true));
        titleRow.AddChild(titles);

        summaryLabel = ArenaTheme.CreateLabel($"Seleccionados: 0/{TeamSize}", 18, ArenaTheme.FocusRing, HorizontalAlignment.Right);
        summaryLabel.VerticalAlignment = VerticalAlignment.Center;
        titleRow.AddChild(summaryLabel);

        // Name + difficulty row
        var configRow = new HBoxContainer();
        configRow.AddThemeConstantOverride("separation", 10);
        headerCol.AddChild(configRow);

        configRow.AddChild(ArenaTheme.CreateLabel("Nombre:", 14, ArenaTheme.TextSecondary));
        titleInput = new LineEdit
        {
            PlaceholderText = "Nombre de la partida",
            CustomMinimumSize = new Vector2(220, 38),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        titleInput.AddThemeFontSizeOverride("font_size", 15);
        titleInput.AddThemeStyleboxOverride("normal", ArenaTheme.PanelBox(ArenaTheme.SurfaceInset, ArenaTheme.Border, 1, 8, 10, 4));
        titleInput.AddThemeStyleboxOverride("focus", ArenaTheme.PanelBox(ArenaTheme.SurfaceInset, ArenaTheme.FocusRing, 2, 8, 10, 4));
        configRow.AddChild(titleInput);

        configRow.AddChild(ArenaTheme.CreateLabel("Dificultad:", 14, ArenaTheme.TextSecondary));
        foreach (var option in TowerDifficultyOption.Presets)
        {
            var btn = ArenaTheme.CreateSecondaryButton(option.Label, 14, new Vector2(92, 38));
            btn.Pressed += () => SelectDifficulty(option);
            configRow.AddChild(btn);
            difficultyButtons.Add((option, btn));
        }

        // Actions + filter row
        var controlsRow = new HBoxContainer();
        controlsRow.AddThemeConstantOverride("separation", 10);
        headerCol.AddChild(controlsRow);

        backButton = ArenaTheme.CreateSecondaryButton("← Volver", 15, new Vector2(115, 42));
        backButton.Pressed += () => BackRequested?.Invoke();
        controlsRow.AddChild(backButton);

        searchBox = new LineEdit
        {
            PlaceholderText = "Buscar combatiente o tipo…",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClearButtonEnabled = true,
            CustomMinimumSize = new Vector2(200, 42),
        };
        searchBox.AddThemeFontSizeOverride("font_size", 15);
        searchBox.AddThemeStyleboxOverride("normal", ArenaTheme.PanelBox(ArenaTheme.SurfaceInset, ArenaTheme.Border, 1, 10, 12, 6));
        searchBox.AddThemeStyleboxOverride("focus", ArenaTheme.PanelBox(ArenaTheme.SurfaceInset, ArenaTheme.FocusRing, 2, 10, 12, 6));
        searchBox.TextChanged += _ => ApplyFilter();
        controlsRow.AddChild(searchBox);

        randomButton = ArenaTheme.CreateAccentButton("🎲 Aleatorio", 15, new Vector2(130, 42));
        randomButton.Pressed += PickRandomTeam;
        controlsRow.AddChild(randomButton);

        clearButton = ArenaTheme.CreateSecondaryButton("Limpiar", 15, new Vector2(100, 42));
        clearButton.Pressed += ClearSelection;
        controlsRow.AddChild(clearButton);

        startButton = ArenaTheme.CreatePrimaryButton("Iniciar Torre 🏰", 16, new Vector2(175, 42));
        startButton.Pressed += EmitCreate;
        controlsRow.AddChild(startButton);

        // Selected team summary strip (always visible even when search filter is active)
        selectedTeamStrip = new HBoxContainer
        {
            CustomMinimumSize = new Vector2(0, 56),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        selectedTeamStrip.AddThemeConstantOverride("separation", 10);
        root.AddChild(selectedTeamStrip);

        // Roster grid
        var rosterPanel = new PanelContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        rosterPanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.Surface, ArenaTheme.BorderMuted, 1, 14, 14, 14));
        root.AddChild(rosterPanel);

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            FollowFocus = true,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        rosterPanel.AddChild(scroll);

        rosterGrid = new GridContainer { Columns = 4, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rosterGrid.AddThemeConstantOverride("h_separation", 10);
        rosterGrid.AddThemeConstantOverride("v_separation", 10);
        scroll.AddChild(rosterGrid);

        SelectDifficulty(TowerDifficultyOption.Default);
        Resized += UpdateGridColumns;
    }

    public event Action? BackRequested;

    public event Action<string, TowerDifficultyOption, BattleTeamSetup>? CreateRunRequested;

    public void Configure(LoadedPackSession packSession, string defaultTitle, Random rng)
    {
        session = packSession;
        random = rng;
        titleInput.Text = defaultTitle;
        searchBox.Text = string.Empty;
        SelectDifficulty(TowerDifficultyOption.Default);

        if (entries.Count == 0 || !ReferenceEquals(entries[0].Session, packSession))
        {
            RebuildRoster(packSession);
        }
        else
        {
            selectionOrder.Clear();
        }

        ApplyFilter();
        RefreshSelectionState();
        UpdateGridColumns();
    }

    public void FocusDefault()
    {
        var first = entries.FirstOrDefault(e => e.Card.Visible);
        if (first is not null)
        {
            first.ToggleButton.GrabFocus();
        }
        else
        {
            backButton.GrabFocus();
        }
    }

    private void SelectDifficulty(TowerDifficultyOption option)
    {
        selectedDifficulty = option;
        foreach (var (item, btn) in difficultyButtons)
        {
            ArenaTheme.StyleButton(btn, item == option ? ArenaTheme.Primary : ArenaTheme.Secondary, ArenaTheme.TextPrimary, 14);
        }
    }

    private void RebuildRoster(LoadedPackSession packSession)
    {
        selectionOrder.Clear();
        entries.Clear();
        foreach (var child in rosterGrid.GetChildren())
        {
            child.QueueFree();
        }

        foreach (var combatant in packSession.Combatants)
        {
            var entry = CreateEntry(packSession, combatant);
            entries.Add(entry);
            rosterGrid.AddChild(entry.Card);
        }
    }

    private RosterEntry CreateEntry(LoadedPackSession packSession, CombatantOption combatant)
    {
        var card = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(260, 108) };
        card.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.SurfaceInset, ArenaTheme.BorderMuted, 1, 12, 10, 10));

        var vbox = new VBoxContainer();
        vbox.AddThemeConstantOverride("separation", 6);
        card.AddChild(vbox);

        var toggleButton = new Button { SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 66) };
        ArenaTheme.StyleButton(toggleButton, ArenaTheme.SurfaceRaised, ArenaTheme.TextPrimary, 15, radius: 8, padH: 8, padV: 6);
        vbox.AddChild(toggleButton);

        var margin = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 8);
        margin.AddThemeConstantOverride("margin_right", 8);
        margin.AddThemeConstantOverride("margin_top", 6);
        margin.AddThemeConstantOverride("margin_bottom", 6);
        toggleButton.AddChild(margin);

        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 10);
        margin.AddChild(row);

        row.AddChild(new TextureRect
        {
            Texture = ArenaTheme.LoadTrimmedIcon(combatant.IconPreview?.SourcePath ?? combatant.AssetPreviews.FirstOrDefault()?.SourcePath),
            CustomMinimumSize = new Vector2(48, 48),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore,
        });

        var info = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore };
        info.AddThemeConstantOverride("separation", 4);
        var nameLabel = ArenaTheme.CreateLabel(combatant.DisplayName, 16, ArenaTheme.TextPrimary);
        nameLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        nameLabel.MouseFilter = MouseFilterEnum.Ignore;
        info.AddChild(nameLabel);

        var affRow = new HFlowContainer { MouseFilter = MouseFilterEnum.Ignore };
        affRow.AddThemeConstantOverride("h_separation", 4);
        affRow.AddThemeConstantOverride("v_separation", 2);
        foreach (var aff in combatant.Affinities)
        {
            affRow.AddChild(ArenaTheme.CreateBadge(aff.DisplayName, ArenaTheme.ParsePackColor(aff.AccentColor, ArenaTheme.Action), ArenaTheme.ParsePackColor(aff.ForegroundColor, ArenaTheme.TextPrimary), 10));
        }

        info.AddChild(affRow);
        row.AddChild(info);

        var badgePanel = new PanelContainer { Visible = false, SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore };
        badgePanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.Primary, ArenaTheme.FocusRing, 1, 999, 8, 3));
        var badgeLabel = ArenaTheme.CreateLabel("#1", 12, ArenaTheme.TextPrimary, HorizontalAlignment.Center);
        badgeLabel.MouseFilter = MouseFilterEnum.Ignore;
        badgePanel.AddChild(badgeLabel);
        row.AddChild(badgePanel);

        OptionButton? presetPicker = null;
        if (combatant.Presets.Count > 1)
        {
            presetPicker = new OptionButton
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = new Vector2(0, 30),
                ClipText = true,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            };
            presetPicker.AddThemeFontSizeOverride("font_size", 12);
            foreach (var preset in combatant.Presets)
            {
                presetPicker.AddItem(preset.FormatPickerLabel());
            }

            presetPicker.Selected = 0;
            vbox.AddChild(presetPicker);
        }
        else if (combatant.Presets.Count == 1)
        {
            var presetLabel = ArenaTheme.CreateLabel(combatant.Presets[0].DisplayName, 12, ArenaTheme.TextMuted);
            presetLabel.ClipText = true;
            presetLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            vbox.AddChild(presetLabel);
        }

        var presetDetailsLabel = ArenaTheme.CreateLabel(string.Empty, 11, ArenaTheme.TextSecondary, wrap: true);
        presetDetailsLabel.Visible = false;
        vbox.AddChild(presetDetailsLabel);

        var entry = new RosterEntry(packSession, combatant, card, toggleButton, badgePanel, badgeLabel, presetPicker, presetDetailsLabel);
        UpdatePresetDetails(entry);
        if (presetPicker is not null)
        {
            presetPicker.ItemSelected += _ =>
            {
                UpdatePresetDetails(entry);
                if (selectionOrder.Contains(entry))
                {
                    RebuildSelectedTeamStrip();
                }
            };
        }

        toggleButton.Pressed += () => ToggleEntry(entry);
        return entry;
    }

    private void ToggleEntry(RosterEntry entry)
    {
        if (selectionOrder.Contains(entry))
        {
            selectionOrder.Remove(entry);
        }
        else if (selectionOrder.Count < TeamSize)
        {
            selectionOrder.Add(entry);
        }

        RefreshSelectionState();
    }

    private void PickRandomTeam()
    {
        selectionOrder.Clear();
        var pool = entries.ToList();
        for (var i = pool.Count - 1; i > 0; i--)
        {
            var j = random.Next(i + 1);
            (pool[i], pool[j]) = (pool[j], pool[i]);
        }

        selectionOrder.AddRange(pool.Take(TeamSize));
        RefreshSelectionState();
        startButton.GrabFocus();
    }

    private void ClearSelection()
    {
        selectionOrder.Clear();
        RefreshSelectionState();
    }

    private void RefreshSelectionState()
    {
        var full = selectionOrder.Count >= TeamSize;
        foreach (var entry in entries)
        {
            var orderIndex = selectionOrder.IndexOf(entry);
            var isSelected = orderIndex >= 0;
            entry.BadgePanel.Visible = isSelected;
            if (isSelected)
            {
                entry.BadgeLabel.Text = orderIndex == 0 ? "#1 ★" : $"#{orderIndex + 1}";
            }

            entry.ToggleButton.Disabled = !isSelected && full;
            entry.Card.AddThemeStyleboxOverride(
                "panel",
                ArenaTheme.PanelBox(
                    isSelected ? new Color("#1B2D28") : ArenaTheme.SurfaceInset,
                    isSelected ? ArenaTheme.Primary : ArenaTheme.BorderMuted,
                    isSelected ? 2 : 1,
                    12,
                    10,
                    10));
        }

        summaryLabel.Text = $"Seleccionados: {selectionOrder.Count}/{TeamSize}";
        clearButton.Disabled = selectionOrder.Count == 0;
        var hasRivals = session is not null && session.Combatants.Count - selectionOrder.Count >= TeamSize;
        startButton.Disabled = selectionOrder.Count != TeamSize || !hasRivals;
        RebuildSelectedTeamStrip();
    }

    private void RebuildSelectedTeamStrip()
    {
        foreach (var child in selectedTeamStrip.GetChildren())
        {
            child.QueueFree();
        }

        for (var i = 0; i < TeamSize; i++)
        {
            var isLead = i == 0;
            var slotBadge = isLead ? "#1 ★" : $"#{i + 1}";
            var entry = i < selectionOrder.Count ? selectionOrder[i] : null;

            var slotPanel = new PanelContainer
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = new Vector2(0, 56),
            };
            slotPanel.AddThemeStyleboxOverride(
                "panel",
                ArenaTheme.PanelBox(
                    entry is not null ? new Color("#1B2D28") : ArenaTheme.Surface,
                    entry is not null ? (isLead ? ArenaTheme.FocusRing : ArenaTheme.Primary) : ArenaTheme.BorderMuted,
                    entry is not null ? 2 : 1,
                    10,
                    10,
                    6));

            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            slotPanel.AddChild(row);

            var badgeColor = entry is not null ? ArenaTheme.Primary : ArenaTheme.Secondary;
            var badge = ArenaTheme.CreateBadge(slotBadge, badgeColor, ArenaTheme.TextPrimary, 11);
            badge.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            row.AddChild(badge);

            if (entry is not null)
            {
                var iconPath = entry.Combatant.IconPreview?.SourcePath ?? entry.Combatant.AssetPreviews.FirstOrDefault()?.SourcePath;
                if (ArenaTheme.LoadTrimmedIcon(iconPath) is { } iconTex)
                {
                    row.AddChild(new TextureRect
                    {
                        Texture = iconTex,
                        CustomMinimumSize = new Vector2(32, 32),
                        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                        TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
                        MouseFilter = MouseFilterEnum.Ignore,
                    });
                }

                var textCol = new VBoxContainer
                {
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    Alignment = BoxContainer.AlignmentMode.Center,
                };
                textCol.AddThemeConstantOverride("separation", 1);

                var nameLabel = ArenaTheme.CreateLabel(entry.Combatant.DisplayName, 14, ArenaTheme.TextPrimary);
                nameLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                nameLabel.ClipText = true;
                nameLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
                textCol.AddChild(nameLabel);

                var selectedPreset = GetSelectedPreset(entry);
                var stripSummary = entry.Combatant.FormatMemberSummary(selectedPreset?.Id, entry.Session.Locale);
                if (!string.IsNullOrWhiteSpace(stripSummary))
                {
                    var subtitleLabel = ArenaTheme.CreateLabel(stripSummary, 11, ArenaTheme.TextSecondary);
                    subtitleLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                    subtitleLabel.ClipText = true;
                    subtitleLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
                    subtitleLabel.TooltipText = stripSummary;
                    textCol.AddChild(subtitleLabel);
                    slotPanel.TooltipText = $"{entry.Combatant.DisplayName} · {stripSummary}";
                }

                row.AddChild(textCol);

                var captured = entry;
                var removeBtn = ArenaTheme.CreateSecondaryButton("✕", 12, new Vector2(28, 28));
                removeBtn.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                removeBtn.TooltipText = $"Quitar a {entry.Combatant.DisplayName}";
                removeBtn.Pressed += () => ToggleEntry(captured);
                row.AddChild(removeBtn);
            }
            else
            {
                var placeholder = ArenaTheme.CreateLabel(isLead ? "Titular sin elegir" : "Sin elegir", 13, ArenaTheme.TextMuted);
                placeholder.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                placeholder.VerticalAlignment = VerticalAlignment.Center;
                row.AddChild(placeholder);
            }

            selectedTeamStrip.AddChild(slotPanel);
        }
    }

    private void ApplyFilter()
    {
        var query = searchBox.Text.Trim();
        foreach (var entry in entries)
        {
            entry.Card.Visible = string.IsNullOrWhiteSpace(query)
                                 || entry.Combatant.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                                 || entry.Combatant.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
                                 || entry.Combatant.AffinitiesSummary.Contains(query, StringComparison.OrdinalIgnoreCase)
                                 || entry.Combatant.TraitsSummary.Contains(query, StringComparison.OrdinalIgnoreCase)
                                 || entry.Combatant.Presets.Any(p =>
                                     p.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                                     || (p.StatProfileDisplayName?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
                                     || p.TraitsSummary.Contains(query, StringComparison.OrdinalIgnoreCase));
        }
    }

    private void UpdateGridColumns()
    {
        rosterGrid.Columns = Size.X switch
        {
            >= 1180 => 4,
            >= 860 => 3,
            >= 560 => 2,
            _ => 1,
        };
    }

    private void EmitCreate()
    {
        if (session is null || selectionOrder.Count != TeamSize)
        {
            return;
        }

        var members = selectionOrder
            .Select(entry => new BattleTeamMemberSetup(entry.Combatant.Id, GetSelectedPreset(entry)?.Id))
            .ToArray();

        var team = new BattleTeamSetup("player", members, members[0].ArchetypeId);
        var title = string.IsNullOrWhiteSpace(titleInput.Text) ? "Partida Torre" : titleInput.Text.Trim();
        CreateRunRequested?.Invoke(title, selectedDifficulty, team);
    }

    private static CombatantPresetOption? GetSelectedPreset(RosterEntry entry)
    {
        if (entry.PresetPicker is { } picker && picker.Selected >= 0 && picker.Selected < entry.Combatant.Presets.Count)
        {
            return entry.Combatant.Presets[picker.Selected];
        }

        return entry.Combatant.Presets.Count == 1 ? entry.Combatant.Presets[0] : null;
    }

    private static void UpdatePresetDetails(RosterEntry entry)
    {
        var preset = GetSelectedPreset(entry);
        var hasPicker = entry.PresetPicker is not null;
        var details = preset is not null
            ? (hasPicker ? preset.TraitsSummary : preset.FormatDetailsSummary(entry.Session.Locale))
            : entry.Combatant.TraitsSummary;
        entry.PresetDetailsLabel.Text = details;
        entry.PresetDetailsLabel.Visible = !string.IsNullOrWhiteSpace(details);

        var fullDetails = preset is not null
            ? preset.FormatDetailsSummary(entry.Session.Locale)
            : entry.Combatant.TraitsSummary;
        var techniques = preset?.TechniquesSummary ?? entry.Combatant.TechniquesSummary;
        var tooltip = string.IsNullOrWhiteSpace(fullDetails)
            ? $"Técnicas: {techniques}"
            : $"{fullDetails}\nTécnicas: {techniques}";
        entry.PresetDetailsLabel.TooltipText = tooltip;
        entry.Card.TooltipText = tooltip;
    }

    private sealed record RosterEntry(
        LoadedPackSession Session,
        CombatantOption Combatant,
        PanelContainer Card,
        Button ToggleButton,
        PanelContainer BadgePanel,
        Label BadgeLabel,
        OptionButton? PresetPicker,
        Label PresetDetailsLabel);
}
