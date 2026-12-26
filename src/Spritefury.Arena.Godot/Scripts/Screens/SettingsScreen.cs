using Godot;
using Spritefury.Arena.Game.Packs;
using Spritefury.Arena.Game.Tower;
using Spritefury.Arena.Godot.Packs;
using Spritefury.Arena.Godot.Settings;
using Spritefury.Arena.Godot.UI;
using SuppaBattle.Content;

namespace Spritefury.Arena.Godot.Screens;

/// <summary>
/// Settings & Pack Management screen: live audio/graphics preferences, .fury installation/switching/removal,
/// installed content browser (combatants + sprites + techniques) and pack validation diagnostics.
/// </summary>
public partial class SettingsScreen : Control
{
    private enum SettingsTab
    {
        Preferences,
        Packs,
        Content,
        Diagnostics,
    }

    private readonly Dictionary<SettingsTab, Button> tabButtons = [];
    private readonly VBoxContainer tabBody;
    private readonly Label feedbackLabel;
    private readonly Button backButton;
    private readonly FileDialog importDialog;
    private readonly AndroidPackPicker? androidPicker;

    private ArenaSettings settings = ArenaSettings.CreateDefault();
    private LoadedPackSession? session;
    private string activePackRoot = string.Empty;
    private string installedPacksRoot = string.Empty;
    private SettingsTab activeTab = SettingsTab.Preferences;
    private string contentFilter = string.Empty;
    private string? selectedCombatantId;
    private string? pendingDeleteInstallId;

    public SettingsScreen()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var margin = new MarginContainer();
        margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 24);
        margin.AddThemeConstantOverride("margin_right", 24);
        margin.AddThemeConstantOverride("margin_top", 18);
        margin.AddThemeConstantOverride("margin_bottom", 18);
        AddChild(margin);

        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 12);
        margin.AddChild(root);

        // Header
        var headerPanel = new PanelContainer();
        headerPanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.Surface, ArenaTheme.Border, 1, 14, 18, 12));
        root.AddChild(headerPanel);

        var headerRow = new HBoxContainer();
        headerRow.AddThemeConstantOverride("separation", 12);
        headerPanel.AddChild(headerRow);

        var titleCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        titleCol.AddChild(ArenaTheme.CreateLabel("⚙ Configuración y packs", 26, ArenaTheme.TextPrimary));
        titleCol.AddChild(ArenaTheme.CreateLabel("Audio, rendimiento gráfico, instalación de paquetes .fury y diagnóstico.", 14, ArenaTheme.TextSecondary));
        headerRow.AddChild(titleCol);

        backButton = ArenaTheme.CreateSecondaryButton("← Volver", 15, new Vector2(120, 42));
        backButton.Pressed += () => BackRequested?.Invoke();
        headerRow.AddChild(backButton);

        // Tabs row
        var tabsRow = new HBoxContainer();
        tabsRow.AddThemeConstantOverride("separation", 8);
        root.AddChild(tabsRow);

        AddTabButton(tabsRow, SettingsTab.Preferences, "⚙ Audio y gráficos");
        AddTabButton(tabsRow, SettingsTab.Packs, "📦 Paquetes");
        AddTabButton(tabsRow, SettingsTab.Content, "📖 Contenido");
        AddTabButton(tabsRow, SettingsTab.Diagnostics, "ℹ Diagnóstico");

        feedbackLabel = ArenaTheme.CreateLabel(string.Empty, 14, ArenaTheme.FocusRing, HorizontalAlignment.Center, wrap: true);
        feedbackLabel.Visible = false;
        root.AddChild(feedbackLabel);

        // Scrollable tab content
        var bodyPanel = new PanelContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        bodyPanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.Surface, ArenaTheme.BorderMuted, 1, 14, 18, 16));
        root.AddChild(bodyPanel);

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true,
        };
        bodyPanel.AddChild(scroll);

        tabBody = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        tabBody.AddThemeConstantOverride("separation", 12);
        scroll.AddChild(tabBody);

        // FileDialog for importing .fury, and .suppapack from before the extension changed (UseNativeDialog enables native desktop pickers); Android uses its own picker.
        importDialog = new FileDialog
        {
            Title = "Seleccionar archivo .fury",
            FileMode = FileDialog.FileModeEnum.OpenFile,
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = true,
            Filters = ["*.fury, *.suppapack ; Paquetes Spritefury"],
            MinSize = new Vector2I(720, 480),
        };
        importDialog.FileSelected += path => ImportPackRequested?.Invoke(path);
        AddChild(importDialog);
        androidPicker = AndroidPackPicker.TryCreate(
            path => ImportPackRequested?.Invoke(path),
            reason => ShowFeedback($"Error al instalar el pack: {reason}.", isError: true));
    }

    public event Action? BackRequested;

    public event Action<ArenaSettings>? SettingsChanged;

    public event Action<string>? ImportPackRequested;

    public event Action<InstalledPackEntry>? ActivatePackRequested;

    public event Action<InstalledPackEntry, bool>? ToggleOverlayRequested;

    public event Action<InstalledPackEntry>? DeletePackRequested;

    public void Bind(
        ArenaSettings currentSettings,
        LoadedPackSession? currentSession,
        string packRoot,
        string installedRoot,
        string? feedback = null,
        bool isError = false)
    {
        settings = currentSettings;
        session = currentSession;
        activePackRoot = packRoot;
        installedPacksRoot = installedRoot;
        pendingDeleteInstallId = null;

        ShowFeedback(feedback, isError);
        UpdateTabButtons();
        RebuildTab();
    }

    private void ShowFeedback(string? feedback, bool isError)
    {
        feedbackLabel.Text = feedback ?? string.Empty;
        feedbackLabel.AddThemeColorOverride("font_color", isError ? ArenaTheme.HpLow : ArenaTheme.FocusRing);
        feedbackLabel.Visible = !string.IsNullOrWhiteSpace(feedback);
    }

    private void OpenImportPicker()
    {
        if (androidPicker is not null)
        {
            androidPicker.Open();
        }
        else
        {
            importDialog.PopupCentered();
        }
    }

    public void SelectTabForPreview(int index)
    {
        activeTab = (SettingsTab)Math.Clamp(index, 0, 3);
        UpdateTabButtons();
        RebuildTab();
    }

    public void FocusDefault() => backButton.GrabFocus();

    private void AddTabButton(HBoxContainer row, SettingsTab tab, string label)
    {
        var btn = ArenaTheme.CreateSecondaryButton(label, 15, new Vector2(160, 42));
        btn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        btn.Pressed += () =>
        {
            activeTab = tab;
            pendingDeleteInstallId = null;
            UpdateTabButtons();
            RebuildTab();
        };
        row.AddChild(btn);
        tabButtons[tab] = btn;
    }

    private void UpdateTabButtons()
    {
        foreach (var (tab, btn) in tabButtons)
        {
            ArenaTheme.StyleButton(btn, tab == activeTab ? ArenaTheme.Primary : ArenaTheme.Secondary, ArenaTheme.TextPrimary, 15);
        }
    }

    private void RebuildTab()
    {
        ClearChildren(tabBody);
        switch (activeTab)
        {
            case SettingsTab.Preferences:
                BuildPreferencesTab();
                break;
            case SettingsTab.Packs:
                BuildPacksTab();
                break;
            case SettingsTab.Content:
                BuildContentTab();
                break;
            case SettingsTab.Diagnostics:
                BuildDiagnosticsTab();
                break;
        }
    }

    private void BuildPreferencesTab()
    {
        // Audio card
        var audioCard = CreateSectionCard("Audio", out var audioCol);

        AddSliderRow(audioCol, "Volumen de música", settings.MusicVolume, val =>
        {
            settings = settings with { MusicVolume = val };
            SettingsChanged?.Invoke(settings);
        });

        AddSliderRow(audioCol, "Volumen de efectos", settings.SoundVolume, val =>
        {
            settings = settings with { SoundVolume = val };
            SettingsChanged?.Invoke(settings);
        });

        var muteCheck = new CheckButton
        {
            Text = "Silenciar todo el audio",
            ButtonPressed = settings.Muted,
        };
        muteCheck.AddThemeFontSizeOverride("font_size", 15);
        muteCheck.Toggled += muted =>
        {
            settings = settings with { Muted = muted };
            SettingsChanged?.Invoke(settings);
        };
        audioCol.AddChild(muteCheck);
        tabBody.AddChild(audioCard);

        // Graphics card
        var gfxCard = CreateSectionCard("Rendimiento y gráficos", out var gfxCol);
        gfxCol.AddChild(ArenaTheme.CreateLabel(
            "En dispositivos con GPU modesta (como Android TV), usar shaders al 50% y modo 720p mantiene los 60 FPS constantes.",
            13,
            ArenaTheme.TextSecondary,
            wrap: true));

        gfxCol.AddChild(ArenaTheme.CreateLabel("Resolución de shaders procedurales:", 14, ArenaTheme.TextPrimary));
        var shaderRow = new HBoxContainer();
        shaderRow.AddThemeConstantOverride("separation", 8);
        gfxCol.AddChild(shaderRow);

        var shaderPresets = new (string Label, float Scale)[]
        {
            ("Alta (100% · PC)", 1.0f),
            ("Media (50% · TV/Móvil)", 0.5f),
            ("Rápida (30% · Ultra fluida)", 0.3f),
        };
        foreach (var (label, scale) in shaderPresets)
        {
            var isSelected = Math.Abs(settings.ShaderScale - scale) < 0.05f;
            var btn = ArenaTheme.CreateSecondaryButton(label, 14, new Vector2(180, 40));
            ArenaTheme.StyleButton(btn, isSelected ? ArenaTheme.Primary : ArenaTheme.Secondary, ArenaTheme.TextPrimary, 14);
            btn.Pressed += () =>
            {
                settings = settings with { ShaderScale = scale };
                SettingsChanged?.Invoke(settings);
                RebuildTab();
            };
            shaderRow.AddChild(btn);
        }

        gfxCol.AddChild(ArenaTheme.CreateLabel("Modo de escalado de pantalla:", 14, ArenaTheme.TextPrimary));
        var stretchRow = new HBoxContainer();
        stretchRow.AddThemeConstantOverride("separation", 8);
        gfxCol.AddChild(stretchRow);

        var nativeBtn = ArenaTheme.CreateSecondaryButton("Nativo (nítido · PC)", 14, new Vector2(200, 40));
        ArenaTheme.StyleButton(nativeBtn, !settings.UseViewportStretch ? ArenaTheme.Primary : ArenaTheme.Secondary, ArenaTheme.TextPrimary, 14);
        nativeBtn.Pressed += () =>
        {
            settings = settings with { UseViewportStretch = false };
            SettingsChanged?.Invoke(settings);
            RebuildTab();
        };
        stretchRow.AddChild(nativeBtn);

        var fastBtn = ArenaTheme.CreateSecondaryButton("720p rápido (TV / Android)", 14, new Vector2(220, 40));
        ArenaTheme.StyleButton(fastBtn, settings.UseViewportStretch ? ArenaTheme.Primary : ArenaTheme.Secondary, ArenaTheme.TextPrimary, 14);
        fastBtn.Pressed += () =>
        {
            settings = settings with { UseViewportStretch = true };
            SettingsChanged?.Invoke(settings);
            RebuildTab();
        };
        stretchRow.AddChild(fastBtn);

        gfxCol.AddChild(ArenaTheme.CreateLabel("Efectos visuales de Maestría (aura y anillo):", 14, ArenaTheme.TextPrimary));
        var masteryRow = new HBoxContainer();
        masteryRow.AddThemeConstantOverride("separation", 8);
        gfxCol.AddChild(masteryRow);

        var masteryPresets = new (string Label, MasteryFeedbackLevel Level)[]
        {
            ("Desactivado", MasteryFeedbackLevel.Off),
            ("Reducido", MasteryFeedbackLevel.Reduced),
            ("Estándar", MasteryFeedbackLevel.Standard),
            ("Intenso", MasteryFeedbackLevel.Enhanced),
        };
        foreach (var (label, level) in masteryPresets)
        {
            var isSelected = settings.MasteryFeedback == level;
            var btn = ArenaTheme.CreateSecondaryButton(label, 14, new Vector2(138, 40));
            ArenaTheme.StyleButton(btn, isSelected ? ArenaTheme.Primary : ArenaTheme.Secondary, ArenaTheme.TextPrimary, 14);
            btn.Pressed += () =>
            {
                settings = settings with { MasteryFeedback = level };
                SettingsChanged?.Invoke(settings);
                RebuildTab();
            };
            masteryRow.AddChild(btn);
        }

        gfxCol.AddChild(ArenaTheme.CreateLabel(
            "La insignia M3+ y las estadísticas de Potencial siempre permanecen visibles aunque desactives el aura.",
            12,
            ArenaTheme.TextMuted,
            wrap: true));

        tabBody.AddChild(gfxCard);
    }

    private void BuildPacksTab()
    {
        var activeCard = CreateSectionCard("Paquete activo", out var activeCol);
        var packName = (!string.IsNullOrWhiteSpace(activePackRoot) ? ArenaInstallManifest.TryRead(activePackRoot)?.DisplayName : null)
                       ?? session?.Pack.Id
                       ?? "Ningún pack cargado";
        var summary = session is null
            ? "Sin sesión activa."
            : $"{session.SourcePacks.Count} fuentes · {session.Combatants.Count} combatientes · {session.Techniques.Count} técnicas · Jugable: {(session.IsPlayable ? "Sí" : "No")}";
        activeCol.AddChild(ArenaTheme.CreateLabel(packName, 17, ArenaTheme.FocusRing));
        activeCol.AddChild(ArenaTheme.CreateLabel(summary, 14, ArenaTheme.TextSecondary, wrap: true));
        activeCol.AddChild(ArenaTheme.CreateLabel($"Ruta: {activePackRoot}", 12, ArenaTheme.TextMuted, wrap: true));

        var installBtn = ArenaTheme.CreatePrimaryButton("+ Instalar archivo .fury…", 15, new Vector2(250, 44));
        installBtn.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        installBtn.Pressed += OpenImportPicker;
        activeCol.AddChild(installBtn);
        tabBody.AddChild(activeCard);

        var installedCard = CreateSectionCard("Paquetes base instalados en este dispositivo", out var installedCol);
        var entries = string.IsNullOrWhiteSpace(installedPacksRoot)
            ? Array.Empty<InstalledPackEntry>()
            : InstalledPackCatalog.List(installedPacksRoot);
        var baseEntries = entries.Where(x => x.Kind == InstalledPackKind.Base).ToArray();
        var overlayEntries = entries.Where(x => x.Kind == InstalledPackKind.Overlay).ToArray();

        if (baseEntries.Length == 0)
        {
            installedCol.AddChild(ArenaTheme.CreateLabel(
                "No hay paquetes base instalados en la carpeta de usuario (se está cargando la colección local del repositorio).",
                14,
                ArenaTheme.TextMuted,
                wrap: true));
        }
        else
        {
            foreach (var entry in baseEntries)
            {
                var isActive = string.Equals(
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(entry.RootDirectory)),
                    string.IsNullOrWhiteSpace(activePackRoot) ? string.Empty : Path.TrimEndingDirectorySeparator(Path.GetFullPath(activePackRoot)),
                    StringComparison.OrdinalIgnoreCase);

                var rowCard = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                rowCard.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.SurfaceInset, isActive ? ArenaTheme.Primary : ArenaTheme.BorderMuted, isActive ? 2 : 1, 10, 12, 10));
                installedCol.AddChild(rowCard);

                var row = new HBoxContainer();
                row.AddThemeConstantOverride("separation", 10);
                rowCard.AddChild(row);

                var info = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                var titleRow = new HBoxContainer();
                titleRow.AddThemeConstantOverride("separation", 8);
                titleRow.AddChild(ArenaTheme.CreateLabel(entry.DisplayName, 16, ArenaTheme.TextPrimary));
                if (isActive)
                {
                    titleRow.AddChild(ArenaTheme.CreateBadge("Activo", ArenaTheme.Primary, ArenaTheme.TextPrimary, 11));
                }

                info.AddChild(titleRow);
                info.AddChild(ArenaTheme.CreateLabel($"ID: {entry.InstallationId} · Fuentes: {entry.SourcePackIds.Count}", 12, ArenaTheme.TextMuted));
                row.AddChild(info);

                if (!isActive)
                {
                    var activateBtn = ArenaTheme.CreateAccentButton("Activar", 14, new Vector2(100, 38));
                    activateBtn.Pressed += () => ActivatePackRequested?.Invoke(entry);
                    row.AddChild(activateBtn);
                }

                var confirming = string.Equals(pendingDeleteInstallId, entry.InstallationId, StringComparison.OrdinalIgnoreCase);
                var deleteBtn = ArenaTheme.CreateDestructiveButton(confirming ? "¿Confirmar?" : "Borrar", 14, new Vector2(confirming ? 120 : 90, 38));
                deleteBtn.Pressed += () =>
                {
                    if (confirming)
                    {
                        pendingDeleteInstallId = null;
                        DeletePackRequested?.Invoke(entry);
                    }
                    else
                    {
                        pendingDeleteInstallId = entry.InstallationId;
                        RebuildTab();
                    }
                };
                row.AddChild(deleteBtn);
            }
        }

        tabBody.AddChild(installedCard);

        if (overlayEntries.Length > 0)
        {
            var overlaysCard = CreateSectionCard("Packs aditivos / mods instalados", out var overlaysCol);
            var enabledOverlays = settings.EnabledOverlayPackIds.ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var entry in overlayEntries)
            {
                var isEnabled = enabledOverlays.Contains(entry.InstallationId);
                var rowCard = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                rowCard.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.SurfaceInset, isEnabled ? ArenaTheme.Primary : ArenaTheme.BorderMuted, isEnabled ? 2 : 1, 10, 12, 10));
                overlaysCol.AddChild(rowCard);

                var row = new HBoxContainer();
                row.AddThemeConstantOverride("separation", 10);
                rowCard.AddChild(row);

                var info = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                var titleRow = new HBoxContainer();
                titleRow.AddThemeConstantOverride("separation", 8);
                titleRow.AddChild(ArenaTheme.CreateLabel(entry.DisplayName, 16, ArenaTheme.TextPrimary));
                titleRow.AddChild(ArenaTheme.CreateBadge("Aditivo", ArenaTheme.Secondary, ArenaTheme.TextPrimary, 11));
                if (isEnabled)
                {
                    titleRow.AddChild(ArenaTheme.CreateBadge("Activo", ArenaTheme.Primary, ArenaTheme.TextPrimary, 11));
                }

                info.AddChild(titleRow);
                var depsSuffix = entry.ExternalDependencies.Count == 0
                    ? string.Empty
                    : " · Requiere: " + string.Join(", ", entry.ExternalDependencies.Select(d => d.Id));
                info.AddChild(ArenaTheme.CreateLabel($"ID: {entry.InstallationId} · Fuentes: {entry.SourcePackIds.Count}{depsSuffix}", 12, ArenaTheme.TextMuted, wrap: true));
                row.AddChild(info);

                var toggleBtn = isEnabled
                    ? ArenaTheme.CreateSecondaryButton("Desactivar", 14, new Vector2(115, 38))
                    : ArenaTheme.CreateAccentButton("Activar", 14, new Vector2(100, 38));
                toggleBtn.Pressed += () => ToggleOverlayRequested?.Invoke(entry, !isEnabled);
                row.AddChild(toggleBtn);

                var confirming = string.Equals(pendingDeleteInstallId, entry.InstallationId, StringComparison.OrdinalIgnoreCase);
                var deleteBtn = ArenaTheme.CreateDestructiveButton(confirming ? "¿Confirmar?" : "Borrar", 14, new Vector2(confirming ? 120 : 90, 38));
                deleteBtn.Pressed += () =>
                {
                    if (confirming)
                    {
                        pendingDeleteInstallId = null;
                        DeletePackRequested?.Invoke(entry);
                    }
                    else
                    {
                        pendingDeleteInstallId = entry.InstallationId;
                        RebuildTab();
                    }
                };
                row.AddChild(deleteBtn);
            }

            tabBody.AddChild(overlaysCard);
        }
    }

    private void BuildContentTab()
    {
        if (session is null)
        {
            tabBody.AddChild(ArenaTheme.CreateLabel("No hay ningún pack cargado.", 15, ArenaTheme.TextMuted));
            return;
        }

        var resultsHost = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        resultsHost.AddThemeConstantOverride("separation", 10);

        var search = new LineEdit
        {
            Text = contentFilter,
            PlaceholderText = "Filtrar combatientes por nombre o tipo…",
            ClearButtonEnabled = true,
            CustomMinimumSize = new Vector2(0, 40),
        };
        search.AddThemeFontSizeOverride("font_size", 15);
        search.AddThemeStyleboxOverride("normal", ArenaTheme.PanelBox(ArenaTheme.SurfaceInset, ArenaTheme.Border, 1, 10, 12, 6));
        search.AddThemeStyleboxOverride("focus", ArenaTheme.PanelBox(ArenaTheme.SurfaceInset, ArenaTheme.FocusRing, 2, 10, 12, 6));
        search.TextChanged += text =>
        {
            contentFilter = text;
            RebuildContentResults(resultsHost);
        };
        tabBody.AddChild(search);
        tabBody.AddChild(resultsHost);

        RebuildContentResults(resultsHost);
    }

    private void RebuildContentResults(VBoxContainer resultsHost)
    {
        ClearChildren(resultsHost);
        if (session is null)
        {
            return;
        }

        var filtered = session.Combatants
            .Where(c => string.IsNullOrWhiteSpace(contentFilter)
                        || c.DisplayName.Contains(contentFilter.Trim(), StringComparison.OrdinalIgnoreCase)
                        || c.Id.Contains(contentFilter.Trim(), StringComparison.OrdinalIgnoreCase)
                        || c.AffinitiesSummary.Contains(contentFilter.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var selected = filtered.FirstOrDefault(c => string.Equals(c.Id, selectedCombatantId, StringComparison.OrdinalIgnoreCase))
                       ?? filtered.FirstOrDefault();
        selectedCombatantId = selected?.Id;

        var split = new HBoxContainer();
        split.AddThemeConstantOverride("separation", 12);
        resultsHost.AddChild(split);

        // Left list
        var listScroll = new ScrollContainer
        {
            CustomMinimumSize = new Vector2(320, 380),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        var listCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        listCol.AddThemeConstantOverride("separation", 6);
        listScroll.AddChild(listCol);
        split.AddChild(listScroll);

        foreach (var combatant in filtered)
        {
            var isCurrent = selected is not null && string.Equals(combatant.Id, selected.Id, StringComparison.OrdinalIgnoreCase);
            var btn = ArenaTheme.CreateSecondaryButton(combatant.DisplayName, 14, new Vector2(0, 44));
            btn.Alignment = HorizontalAlignment.Left;
            ArenaTheme.StyleButton(btn, isCurrent ? ArenaTheme.Primary : ArenaTheme.SurfaceInset, ArenaTheme.TextPrimary, 14);
            btn.Pressed += () =>
            {
                selectedCombatantId = combatant.Id;
                RebuildContentResults(resultsHost);
            };
            listCol.AddChild(btn);
        }

        // Right detail card
        var detailCard = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 380) };
        detailCard.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.SurfaceInset, ArenaTheme.BorderMuted, 1, 12, 16, 14));
        split.AddChild(detailCard);

        var detailCol = new VBoxContainer();
        detailCol.AddThemeConstantOverride("separation", 8);
        detailCard.AddChild(detailCol);

        if (selected is null)
        {
            detailCol.AddChild(ArenaTheme.CreateLabel("Sin resultados para el filtro actual.", 14, ArenaTheme.TextMuted));
        }
        else
        {
            detailCol.AddChild(ArenaTheme.CreateLabel($"{selected.DisplayName} ({selected.Id})", 20, ArenaTheme.TextPrimary));
            var affRow = new HFlowContainer();
            affRow.AddThemeConstantOverride("h_separation", 6);
            foreach (var aff in selected.Affinities)
            {
                affRow.AddChild(ArenaTheme.CreateBadge(aff.DisplayName, ArenaTheme.ParsePackColor(aff.AccentColor, ArenaTheme.Action), ArenaTheme.ParsePackColor(aff.ForegroundColor, ArenaTheme.TextPrimary), 12));
            }

            detailCol.AddChild(affRow);
            detailCol.AddChild(ArenaTheme.CreateLabel($"Estadísticas: {selected.StatsSummary}", 13, ArenaTheme.TextSecondary, wrap: true));
            detailCol.AddChild(ArenaTheme.CreateLabel($"Técnicas: {selected.TechniquesSummary}", 13, ArenaTheme.TextSecondary, wrap: true));
            if (selected.HasTraits)
            {
                detailCol.AddChild(ArenaTheme.CreateLabel($"Rasgos: {selected.TraitsSummary}", 13, ArenaTheme.TextSecondary, wrap: true));
            }

            if (selected.HasPresets)
            {
                detailCol.AddChild(ArenaTheme.CreateLabel($"Presets ({selected.Presets.Count})", 15, ArenaTheme.TextPrimary));
                foreach (var preset in selected.Presets)
                {
                    var presetCard = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                    presetCard.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.SurfaceRaised, ArenaTheme.BorderMuted, 1, 8, 10, 8));
                    var presetCol = new VBoxContainer();
                    presetCol.AddThemeConstantOverride("separation", 3);
                    presetCard.AddChild(presetCol);

                    presetCol.AddChild(ArenaTheme.CreateLabel(preset.DisplayName, 13, ArenaTheme.FocusRing, wrap: true));
                    var presetDetails = preset.FormatDetailsSummary(session.Locale);
                    if (!string.IsNullOrWhiteSpace(presetDetails))
                    {
                        presetCol.AddChild(ArenaTheme.CreateLabel(presetDetails, 12, ArenaTheme.TextSecondary, wrap: true));
                    }

                    presetCol.AddChild(ArenaTheme.CreateLabel($"Técnicas: {preset.TechniquesSummary}", 12, ArenaTheme.TextMuted, wrap: true));
                    detailCol.AddChild(presetCard);
                }
            }

            if (selected.AssetPreviews.Count > 0)
            {
                var previewsRow = new HFlowContainer();
                previewsRow.AddThemeConstantOverride("h_separation", 14);
                previewsRow.AddThemeConstantOverride("v_separation", 10);
                foreach (var preview in selected.AssetPreviews)
                {
                    var box = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
                    box.AddChild(new TextureRect
                    {
                        Texture = ArenaTheme.LoadTrimmedIcon(preview.SourcePath),
                        CustomMinimumSize = new Vector2(96, 96),
                        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                        TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
                    });
                    box.AddChild(ArenaTheme.CreateLabel(preview.Label, 12, ArenaTheme.TextMuted, HorizontalAlignment.Center));
                    previewsRow.AddChild(box);
                }

                detailCol.AddChild(previewsRow);
            }
        }
    }

    private void BuildDiagnosticsTab()
    {
        if (session is null)
        {
            tabBody.AddChild(ArenaTheme.CreateLabel("No hay ningún pack cargado.", 15, ArenaTheme.TextMuted));
            return;
        }

        var valCard = CreateSectionCard($"Validación ({session.ValidationIssues.Count} avisos/errores)", out var valCol);
        if (session.ValidationIssues.Count == 0)
        {
            valCol.AddChild(ArenaTheme.CreateLabel("✓ Sin errores ni advertencias de validación.", 14, ArenaTheme.HpHigh));
        }
        else
        {
            foreach (var issue in session.ValidationIssues)
            {
                var color = issue.Severity == ContentPackValidationSeverity.Error ? ArenaTheme.HpLow : ArenaTheme.HpMedium;
                valCol.AddChild(ArenaTheme.CreateLabel($"[{issue.Severity}] {issue.Message}", 13, color, wrap: true));
            }
        }

        tabBody.AddChild(valCard);

        var sourcesCard = CreateSectionCard($"Fuentes cargadas ({session.SourcePacks.Count})", out var sourcesCol);
        foreach (var source in session.SourcePacks)
        {
            var version = string.IsNullOrWhiteSpace(source.Version) ? "sin versión" : $"v{source.Version}";
            var deps = source.Dependencies.Count == 0
                ? string.Empty
                : " · deps: " + string.Join(", ", source.Dependencies.Select(d => d.Id));
            sourcesCol.AddChild(ArenaTheme.CreateLabel($"• {source.Id} · {version}{deps}", 14, ArenaTheme.TextSecondary, wrap: true));
        }

        sourcesCol.AddChild(ArenaTheme.CreateLabel($"ContentHash: {session.Pack.ContentHash}", 12, ArenaTheme.TextMuted, wrap: true));
        tabBody.AddChild(sourcesCard);
    }

    private static PanelContainer CreateSectionCard(string title, out VBoxContainer body)
    {
        var card = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        card.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.SurfaceRaised, ArenaTheme.BorderMuted, 1, 12, 16, 14));
        body = new VBoxContainer();
        body.AddThemeConstantOverride("separation", 10);
        body.AddChild(ArenaTheme.CreateLabel(title, 18, ArenaTheme.TextPrimary));
        card.AddChild(body);
        return card;
    }

    private static void AddSliderRow(VBoxContainer parent, string label, float initialValue, Action<float> onChanged)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);
        var text = ArenaTheme.CreateLabel(label, 15, ArenaTheme.TextPrimary);
        text.CustomMinimumSize = new Vector2(180, 0);
        var valueLabel = ArenaTheme.CreateLabel($"{Mathf.RoundToInt(initialValue * 100)}%", 14, ArenaTheme.FocusRing, HorizontalAlignment.Right);
        valueLabel.CustomMinimumSize = new Vector2(48, 0);

        var slider = new HSlider
        {
            MinValue = 0,
            MaxValue = 1,
            Step = 0.05,
            Value = initialValue,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(200, 28),
        };
        slider.ValueChanged += v =>
        {
            valueLabel.Text = $"{Mathf.RoundToInt((float)v * 100)}%";
            onChanged((float)v);
        };

        row.AddChild(text);
        row.AddChild(slider);
        row.AddChild(valueLabel);
        parent.AddChild(row);
    }

    private static void ClearChildren(Node parent)
    {
        foreach (var child in parent.GetChildren())
        {
            child.QueueFree();
        }
    }
}
