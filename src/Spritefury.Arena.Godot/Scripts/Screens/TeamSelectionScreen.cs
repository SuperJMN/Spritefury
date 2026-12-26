using Godot;
using Spritefury.Arena.Game.Battle;
using Spritefury.Arena.Game.Packs;
using Spritefury.Arena.Godot.UI;

namespace Spritefury.Arena.Godot.Screens;

/// <summary>
/// Responsive roster picker for quick battles: search filter, selection order badges (#1 titular, #2...),
/// preset selector when a combatant offers multiple builds, randomize/clear helpers and automatic rival generation.
/// </summary>
public partial class TeamSelectionScreen : Control
{
    private readonly Label titleLabel;
    private readonly Label instructionLabel;
    private readonly Label summaryLabel;
    private readonly LineEdit searchBox;
    private readonly Button backButton;
    private readonly Button randomButton;
    private readonly Button clearButton;
    private readonly Button startButton;
    private readonly GridContainer rosterGrid;
    private readonly List<CombatantEntry> entries = [];
    private readonly List<CombatantEntry> selectionOrder = [];

    private LoadedPackSession? session;
    private QuickBattleMode mode = QuickBattleMode.Default;
    private Random random = new();

    public TeamSelectionScreen()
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

        // Top header bar
        var headerPanel = new PanelContainer();
        headerPanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.Surface, ArenaTheme.Border, 1, 14, 18, 14));
        root.AddChild(headerPanel);

        var headerVbox = new VBoxContainer();
        headerVbox.AddThemeConstantOverride("separation", 10);
        headerPanel.AddChild(headerVbox);

        var topRow = new HBoxContainer();
        topRow.AddThemeConstantOverride("separation", 12);
        headerVbox.AddChild(topRow);

        var titleCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        titleCol.AddThemeConstantOverride("separation", 2);
        titleLabel = ArenaTheme.CreateLabel("Selección de equipo", 24, ArenaTheme.TextPrimary);
        instructionLabel = ArenaTheme.CreateLabel(string.Empty, 14, ArenaTheme.TextSecondary, wrap: true);
        titleCol.AddChild(titleLabel);
        titleCol.AddChild(instructionLabel);
        topRow.AddChild(titleCol);

        summaryLabel = ArenaTheme.CreateLabel("0/3", 20, ArenaTheme.FocusRing, HorizontalAlignment.Right);
        summaryLabel.VerticalAlignment = VerticalAlignment.Center;
        topRow.AddChild(summaryLabel);

        var controlsRow = new HBoxContainer();
        controlsRow.AddThemeConstantOverride("separation", 10);
        headerVbox.AddChild(controlsRow);

        backButton = ArenaTheme.CreateSecondaryButton("← Volver", 15, new Vector2(115, 42));
        backButton.Pressed += () => BackRequested?.Invoke();
        controlsRow.AddChild(backButton);

        searchBox = new LineEdit
        {
            PlaceholderText = "Buscar por nombre o tipo…",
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
        randomButton.Pressed += SelectRandomTeam;
        controlsRow.AddChild(randomButton);

        clearButton = ArenaTheme.CreateSecondaryButton("Limpiar", 15, new Vector2(105, 42));
        clearButton.Pressed += ClearSelection;
        controlsRow.AddChild(clearButton);

        startButton = ArenaTheme.CreatePrimaryButton("Empezar batalla ⚔️", 16, new Vector2(185, 42));
        startButton.Pressed += EmitStartBattle;
        controlsRow.AddChild(startButton);

        // Scrollable roster grid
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

        rosterGrid = new GridContainer
        {
            Columns = 4,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        rosterGrid.AddThemeConstantOverride("h_separation", 10);
        rosterGrid.AddThemeConstantOverride("v_separation", 10);
        scroll.AddChild(rosterGrid);

        Resized += UpdateGridColumns;
    }

    public event Action? BackRequested;

    public event Action<BattleTeamSetup, BattleTeamSetup>? BattleStartRequested;

    public void Configure(LoadedPackSession packSession, QuickBattleMode battleMode, Random rng)
    {
        session = packSession;
        mode = battleMode;
        random = rng;
        titleLabel.Text = $"Selección de equipo · {mode.Label}";
        instructionLabel.Text = $"Elige exactamente {mode.TeamSize} combatientes (#1 será el titular). El rival se generará automáticamente.";

        if (entries.Count == 0 || !ReferenceEquals(entries[0].Session, packSession))
        {
            RebuildRoster(packSession);
        }
        else
        {
            while (selectionOrder.Count > mode.TeamSize)
            {
                selectionOrder.RemoveAt(selectionOrder.Count - 1);
            }
        }

        searchBox.Text = string.Empty;
        ApplyFilter();
        RefreshSelectionState();
        UpdateGridColumns();
    }

    public void FocusDefault()
    {
        var firstVisible = entries.FirstOrDefault(e => e.Card.Visible);
        if (firstVisible is not null)
        {
            firstVisible.ToggleButton.GrabFocus();
        }
        else
        {
            backButton.GrabFocus();
        }
    }

    public (BattleTeamSetup Player, BattleTeamSetup Rival)? BuildRandomMatchup(LoadedPackSession packSession, QuickBattleMode battleMode, Random rng)
    {
        var available = packSession.Combatants.ToList();
        if (available.Count < battleMode.TeamSize * 2)
        {
            return null;
        }

        Shuffle(available, rng);
        var playerMembers = available.Take(battleMode.TeamSize).Select(ToDefaultMember).ToArray();
        var rivalMembers = available.Skip(battleMode.TeamSize).Take(battleMode.TeamSize).Select(ToDefaultMember).ToArray();
        return (
            new BattleTeamSetup("player", playerMembers, playerMembers[0].ArchetypeId),
            new BattleTeamSetup("rival", rivalMembers, rivalMembers[0].ArchetypeId));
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
            var entry = CreateCombatantCard(packSession, combatant);
            entries.Add(entry);
            rosterGrid.AddChild(entry.Card);
        }
    }

    private CombatantEntry CreateCombatantCard(LoadedPackSession packSession, CombatantOption combatant)
    {
        var card = new PanelContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(260, 108),
        };
        card.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.SurfaceInset, ArenaTheme.BorderMuted, 1, 12, 10, 10));

        var vbox = new VBoxContainer();
        vbox.AddThemeConstantOverride("separation", 6);
        card.AddChild(vbox);

        // Main clickable area
        var toggleButton = new Button
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 66),
            Text = string.Empty,
        };
        ArenaTheme.StyleButton(toggleButton, ArenaTheme.SurfaceRaised, ArenaTheme.TextPrimary, 15, radius: 8, padH: 8, padV: 6);
        vbox.AddChild(toggleButton);

        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        row.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        row.AddThemeConstantOverride("separation", 10);
        var innerMargin = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        innerMargin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        innerMargin.AddThemeConstantOverride("margin_left", 8);
        innerMargin.AddThemeConstantOverride("margin_right", 8);
        innerMargin.AddThemeConstantOverride("margin_top", 6);
        innerMargin.AddThemeConstantOverride("margin_bottom", 6);
        innerMargin.AddChild(row);
        toggleButton.AddChild(innerMargin);

        var iconRect = new TextureRect
        {
            Texture = ArenaTheme.LoadTrimmedIcon(combatant.IconPreview?.SourcePath ?? combatant.AssetPreviews.FirstOrDefault()?.SourcePath),
            CustomMinimumSize = new Vector2(48, 48),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        row.AddChild(iconRect);

        var infoCol = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        infoCol.AddThemeConstantOverride("separation", 4);
        var nameLabel = ArenaTheme.CreateLabel(combatant.DisplayName, 16, ArenaTheme.TextPrimary);
        nameLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        nameLabel.MouseFilter = MouseFilterEnum.Ignore;
        infoCol.AddChild(nameLabel);

        var affRow = new HFlowContainer { MouseFilter = MouseFilterEnum.Ignore };
        affRow.AddThemeConstantOverride("h_separation", 4);
        affRow.AddThemeConstantOverride("v_separation", 2);
        foreach (var affinity in combatant.Affinities)
        {
            var accent = ArenaTheme.ParsePackColor(affinity.AccentColor, ArenaTheme.Action);
            var fg = ArenaTheme.ParsePackColor(affinity.ForegroundColor, ArenaTheme.TextPrimary);
            affRow.AddChild(ArenaTheme.CreateBadge(affinity.DisplayName, accent, fg, 10));
        }

        infoCol.AddChild(affRow);
        row.AddChild(infoCol);

        var badgePanel = new PanelContainer
        {
            Visible = false,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        badgePanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.Primary, ArenaTheme.FocusRing, 1, 999, 8, 3));
        var badgeLabel = ArenaTheme.CreateLabel("#1", 12, ArenaTheme.TextPrimary, HorizontalAlignment.Center);
        badgeLabel.MouseFilter = MouseFilterEnum.Ignore;
        badgePanel.AddChild(badgeLabel);
        row.AddChild(badgePanel);

        // Optional preset picker + resolved statProfile & traits summary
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

        var entry = new CombatantEntry(packSession, combatant, card, toggleButton, badgePanel, badgeLabel, presetPicker, presetDetailsLabel);
        UpdatePresetDetails(entry);
        if (presetPicker is not null)
        {
            presetPicker.ItemSelected += _ => UpdatePresetDetails(entry);
        }

        toggleButton.Pressed += () => ToggleEntry(entry);
        return entry;
    }

    private void ToggleEntry(CombatantEntry entry)
    {
        if (selectionOrder.Contains(entry))
        {
            selectionOrder.Remove(entry);
        }
        else if (selectionOrder.Count < mode.TeamSize)
        {
            selectionOrder.Add(entry);
        }

        RefreshSelectionState();
    }

    private void SelectRandomTeam()
    {
        if (entries.Count == 0)
        {
            return;
        }

        selectionOrder.Clear();
        var pool = entries.ToList();
        Shuffle(pool, random);
        foreach (var entry in pool.Take(mode.TeamSize))
        {
            selectionOrder.Add(entry);
        }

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
        var full = selectionOrder.Count >= mode.TeamSize;
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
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

        summaryLabel.Text = $"Seleccionados: {selectionOrder.Count}/{mode.TeamSize}";
        clearButton.Disabled = selectionOrder.Count == 0;
        var hasEnoughRivals = session is not null && session.Combatants.Count - selectionOrder.Count >= mode.TeamSize;
        startButton.Disabled = selectionOrder.Count != mode.TeamSize || !hasEnoughRivals;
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
        var width = Size.X;
        rosterGrid.Columns = width switch
        {
            >= 1180 => 4,
            >= 860 => 3,
            >= 560 => 2,
            _ => 1,
        };
    }

    private void EmitStartBattle()
    {
        if (session is null || selectionOrder.Count != mode.TeamSize)
        {
            return;
        }

        var playerMembers = selectionOrder.Select(ToSelectedMember).ToArray();
        var selectedIds = playerMembers.Select(x => x.ArchetypeId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rivalPool = session.Combatants.Where(x => !selectedIds.Contains(x.Id)).ToList();
        if (rivalPool.Count < mode.TeamSize)
        {
            return;
        }

        Shuffle(rivalPool, random);
        var rivalMembers = rivalPool.Take(mode.TeamSize).Select(ToDefaultMember).ToArray();

        var playerTeam = new BattleTeamSetup("player", playerMembers, playerMembers[0].ArchetypeId);
        var rivalTeam = new BattleTeamSetup("rival", rivalMembers, rivalMembers[0].ArchetypeId);
        BattleStartRequested?.Invoke(playerTeam, rivalTeam);
    }

    private static CombatantPresetOption? GetSelectedPreset(CombatantEntry entry)
    {
        if (entry.PresetPicker is { } picker && picker.Selected >= 0 && picker.Selected < entry.Combatant.Presets.Count)
        {
            return entry.Combatant.Presets[picker.Selected];
        }

        return entry.Combatant.Presets.Count == 1 ? entry.Combatant.Presets[0] : null;
    }

    private static void UpdatePresetDetails(CombatantEntry entry)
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

    private static BattleTeamMemberSetup ToSelectedMember(CombatantEntry entry)
    {
        return new BattleTeamMemberSetup(entry.Combatant.Id, GetSelectedPreset(entry)?.Id);
    }

    private static BattleTeamMemberSetup ToDefaultMember(CombatantOption option) =>
        new(option.Id, option.Presets.FirstOrDefault()?.Id);

    private static void Shuffle<T>(IList<T> items, Random rng)
    {
        for (var i = items.Count - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
    }

    private sealed record CombatantEntry(
        LoadedPackSession Session,
        CombatantOption Combatant,
        PanelContainer Card,
        Button ToggleButton,
        PanelContainer BadgePanel,
        Label BadgeLabel,
        OptionButton? PresetPicker,
        Label PresetDetailsLabel);
}
