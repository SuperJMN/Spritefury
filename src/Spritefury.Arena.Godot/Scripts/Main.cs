using System.Diagnostics;
using Godot;
using Spritefury.Arena.Game.Battle;
using Spritefury.Arena.Game.Packs;
using Spritefury.Arena.Game.Tower;
using Spritefury.Arena.Godot.Audio;
using Spritefury.Arena.Godot.Battle;
using Spritefury.Arena.Godot.Packs;
using Spritefury.Arena.Godot.Rendering;
using Spritefury.Arena.Godot.Screens;
using Spritefury.Arena.Godot.Settings;
using Spritefury.Arena.Godot.Tower;
using Spritefury.Arena.Godot.UI;
using SuppaBattle.Presentation;

namespace Spritefury.Arena.Godot;

public enum ArenaScreen
{
    Home,
    QuickBattle,
    TeamSelection,
    Battle,
    TowerSaves,
    TowerNewGame,
    TowerHub,
    TowerResult,
    Settings,
    AnimationExplorer,
}

/// <summary>Godot host shell: manages pack bootstrap, settings, navigation stack, contextual music, Tower runs and diagnostics.</summary>
public partial class Main : Control
{
    private readonly Stack<ArenaScreen> navigationStack = new();
    private readonly TowerSaveStore towerSaveStore = TowerSaveStore.CreateDefault();
    private readonly List<TowerSavedGame> towerSaves = [];

    private ArenaSettings settings = ArenaSettings.CreateDefault();
    private Random random = new();
    private AudioHost audio = null!;
    private HomeScreen homeScreen = null!;
    private QuickBattleScreen quickBattleScreen = null!;
    private TeamSelectionScreen teamSelectionScreen = null!;
    private BattleScreen battleScreen = null!;
    private TowerSaveSelectionScreen towerSavesScreen = null!;
    private TowerNewGameScreen towerNewGameScreen = null!;
    private TowerHubScreen towerHubScreen = null!;
    private TowerResultScreen towerResultScreen = null!;
    private SettingsScreen settingsScreen = null!;
    private AnimationExplorerScreen animationExplorerScreen = null!;
    private TitleScreen? titleScreen;

    private string? activePackRoot;
    private LoadedPackSession? session;
    private ArenaScreen currentScreen = ArenaScreen.Home;
    private int shotCounter;

    // Active Tower session context
    private TowerSavedGame? activeTowerSave;
    private TowerEncounter? activeTowerEncounter;
    private TowerTrainingEncounter? activeTowerTrainingEncounter;
    private TowerTrainingSession? activeTowerTrainingSession;
    private BattleOutcomeKind? lastBattleOutcome;

    public override void _Ready()
    {
        GetTree().QuitOnGoBack = false;
        RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);
        settings = ArenaSettingsStore.Load();

        // CLI flags override persisted settings for diagnostic/benchmark runs.
        var effectiveStretch = Argument("--stretch") ?? (settings.UseViewportStretch ? "viewport" : "canvas_items");
        GetTree().Root.ContentScaleMode = effectiveStretch == "viewport"
            ? Window.ContentScaleModeEnum.Viewport
            : Window.ContentScaleModeEnum.CanvasItems;

        if (int.TryParse(Argument("--seed"), out var seed))
        {
            random = new Random(seed);
        }

        TouchScrolling.Enable(GetTree());
        ArenaTheme.InstallSymbolFonts();
        BuildShell();
        ApplyAudioSettings();
        StartLastMenuMusic();
        _ = Boot();
    }

    public override void _ExitTree()
    {
        ActorNode.ClearCache();
        SpriteAssets.ClearCache();
        SkslTranslator.ClearCache();
        ArenaTheme.ClearIconCache();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMGoBackRequest)
        {
            HandleBackRequest(fromSystemBack: true);
        }
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!@event.IsActionPressed("ui_cancel"))
        {
            return;
        }

        if (HandleBackRequest(fromSystemBack: false))
        {
            GetViewport().SetInputAsHandled();
        }
    }

    private bool HandleBackRequest(bool fromSystemBack)
    {
        if (currentScreen == ArenaScreen.Battle)
        {
            if (battleScreen.IsExitConfirmOpen)
            {
                battleScreen.CloseExitConfirm();
                return true;
            }

            if (battleScreen.IsLogOpen)
            {
                battleScreen.CloseLog();
                return true;
            }

            if (battleScreen.IsFinished)
            {
                HandleReturnAfterBattle();
                return true;
            }

            return false;
        }

        if (currentScreen == ArenaScreen.TowerResult)
        {
            return false;
        }

        if (currentScreen == ArenaScreen.TowerHub && towerHubScreen.IsModalOpen)
        {
            towerHubScreen.CloseModal();
            return true;
        }

        if (navigationStack.Count > 0)
        {
            if (currentScreen == ArenaScreen.AnimationExplorer)
            {
                animationExplorerScreen.StopAndReset();
            }

            NavigateBack();
            return true;
        }

        if (fromSystemBack)
        {
            GetTree().Quit(0);
            return true;
        }

        return false;
    }

    private void BuildShell()
    {
        var backdrop = new ColorRect { Color = ArenaTheme.Background, MouseFilter = MouseFilterEnum.Ignore };
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(backdrop);

        audio = new AudioHost();
        AddChild(audio);

        var effectiveShaderScale = float.TryParse(Argument("--shader-scale"), System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : settings.ShaderScale;
        var showPerf = HasArgument("--perf") || HasArgument("--auto") || HasArgument("--verify-animations");

        homeScreen = new HomeScreen();
        homeScreen.QuickBattleRequested += () => NavigateTo(ArenaScreen.QuickBattle);
        homeScreen.TowerRequested += OpenTowerSaves;
        homeScreen.AnimationExplorerRequested += OpenAnimationExplorer;
        homeScreen.SettingsRequested += OpenSettings;
        AddChild(homeScreen);

        quickBattleScreen = new QuickBattleScreen { Visible = false };
        quickBattleScreen.BackRequested += NavigateBack;
        quickBattleScreen.TeamSelectionRequested += mode =>
        {
            if (session is null)
            {
                return;
            }

            teamSelectionScreen.Configure(session, mode, random);
            NavigateTo(ArenaScreen.TeamSelection);
        };
        quickBattleScreen.RandomBattleRequested += mode =>
        {
            if (session is null)
            {
                return;
            }

            if (teamSelectionScreen.BuildRandomMatchup(session, mode, random) is { } matchup)
            {
                StartQuickBattle(matchup.Player, matchup.Rival);
            }
        };
        AddChild(quickBattleScreen);

        teamSelectionScreen = new TeamSelectionScreen { Visible = false };
        teamSelectionScreen.BackRequested += NavigateBack;
        teamSelectionScreen.BattleStartRequested += StartQuickBattle;
        AddChild(teamSelectionScreen);

        battleScreen = new BattleScreen(audio, effectiveShaderScale, showPerf) { Visible = false };
        battleScreen.BattleFinished += outcome => lastBattleOutcome = outcome;
        battleScreen.BattleSpeedChanged += speed =>
        {
            settings = settings with { BattleSpeedMultiplier = ArenaSettings.NormalizeBattleSpeed(speed) };
            ArenaSettingsStore.Save(settings);
        };
        battleScreen.ReturnAfterBattleRequested += HandleReturnAfterBattle;
        battleScreen.ExitRequested += HandleExitBattle;
        AddChild(battleScreen);
        battleScreen.SetBattleSpeed(settings.BattleSpeedMultiplier);
        battleScreen.SetMasteryFeedbackLevel(settings.MasteryFeedback);

        towerSavesScreen = new TowerSaveSelectionScreen { Visible = false };
        towerSavesScreen.BackRequested += NavigateBack;
        towerSavesScreen.NewGameRequested += OpenTowerNewGame;
        towerSavesScreen.ContinueRequested += OpenTowerHub;
        towerSavesScreen.DeleteRequested += DeleteTowerSave;
        AddChild(towerSavesScreen);

        towerNewGameScreen = new TowerNewGameScreen { Visible = false };
        towerNewGameScreen.BackRequested += NavigateBack;
        towerNewGameScreen.CreateRunRequested += CreateTowerRun;
        AddChild(towerNewGameScreen);

        towerHubScreen = new TowerHubScreen { Visible = false };
        towerHubScreen.BackRequested += ReturnToTowerSaves;
        towerHubScreen.EnterBattleRequested += StartTowerEncounter;
        towerHubScreen.StartTrainingRequested += StartTowerTraining;
        towerHubScreen.DifficultyChanged += UpdateTowerDifficulty;
        towerHubScreen.RunMutated += ApplyTowerMutation;
        AddChild(towerHubScreen);

        towerResultScreen = new TowerResultScreen { Visible = false };
        towerResultScreen.ContinueToHubRequested += ReturnToTowerHub;
        towerResultScreen.NextBattleRequested += StartTowerEncounter;
        towerResultScreen.NextTrainingRoundRequested += ContinueTowerTrainingRound;
        towerResultScreen.RetireTrainingRequested += RetireTowerTraining;
        AddChild(towerResultScreen);

        settingsScreen = new SettingsScreen { Visible = false };
        settingsScreen.BackRequested += NavigateBack;
        settingsScreen.SettingsChanged += HandleSettingsChanged;
        settingsScreen.ImportPackRequested += path => _ = ImportPackArchive(path);
        settingsScreen.ActivatePackRequested += entry => _ = ActivateInstalledPack(entry);
        settingsScreen.ToggleOverlayRequested += (entry, enable) => _ = ToggleOverlayPack(entry, enable);
        settingsScreen.DeletePackRequested += entry => _ = DeleteInstalledPack(entry);
        AddChild(settingsScreen);

        animationExplorerScreen = new AnimationExplorerScreen(audio, effectiveShaderScale) { Visible = false };
        animationExplorerScreen.BackRequested += NavigateBack;
        animationExplorerScreen.SetMasteryFeedbackLevel(settings.MasteryFeedback);
        AddChild(animationExplorerScreen);

        ShowScreen(ArenaScreen.Home);

        if (StartsAtTitle())
        {
            titleScreen = new TitleScreen();
            AddChild(titleScreen);
        }
    }

    /// <summary>Diagnostic runs, which open a given screen or capture it, go straight to it.</summary>
    private static bool StartsAtTitle() =>
        !HasArgument("--auto")
        && !HasArgument("--check-shaders")
        && !HasArgument("--verify-animations")
        && !HasArgument("--capture-screens")
        && !HasArgument("--capture-tower")
        && !HasArgument("--capture-phase45")
        && Argument("--capture-moves") is null
        && Argument("--screen") is null
        && Argument("--player") is null
        && Argument("--rival") is null;

    private async Task Boot()
    {
        try
        {
            GD.Print($"[display] window={DisplayServer.WindowGetSize()} screen={DisplayServer.ScreenGetSize()} refresh={DisplayServer.ScreenGetRefreshRate():0.0} vsync={DisplayServer.WindowGetVsyncMode()} viewport={GetViewport().GetVisibleRect().Size} stretch={GetTree().Root.ContentScaleMode} arch={System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture} runtime={System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

            var watch = Stopwatch.StartNew();
            var root = await Task.Run(() => PackBootstrap.ResolveRoot(_ => { }, settings.SelectedInstalledPackId));
            await SyncBundledExpansions(root);
            var installMs = watch.ElapsedMilliseconds;
            await LoadPackFromRoot(root, installMs);

            if (session is not { IsPlayable: true })
            {
                return;
            }

            if (HasArgument("--check-shaders"))
            {
                await CheckShaders();
                return;
            }

            if (HasArgument("--verify-animations"))
            {
                await VerifyAnimations(Argument("--shot-dir"));
                return;
            }

            if (Argument("--capture-moves") is { Length: > 0 } captureMoves)
            {
                await CaptureMoves(captureMoves, Argument("--shot-dir") ?? "/tmp/spritefury-moves");
                return;
            }

            if (HasArgument("--capture-screens"))
            {
                await CaptureScreens(Argument("--shot-dir") ?? "/tmp/spritefury-screens");
                return;
            }

            if (HasArgument("--capture-tower"))
            {
                await CaptureTowerScreens(Argument("--shot-dir") ?? "/tmp/spritefury-tower");
                return;
            }

            if (HasArgument("--capture-phase45"))
            {
                await CapturePhase45Screens(Argument("--shot-dir") ?? "/tmp/spritefury-phase45");
                return;
            }

            if (Argument("--shot-dir") is { } shotDir)
            {
                Directory.CreateDirectory(shotDir);
                var shots = new global::Godot.Timer { WaitTime = 0.4d, Autostart = true };
                shots.Timeout += () => GetViewport().GetTexture().GetImage().SavePng(Path.Combine(shotDir, $"shot-{shotCounter++:000}.png"));
                AddChild(shots);
            }

            if (HasArgument("--auto") || Argument("--player") is not null || Argument("--rival") is not null || Argument("--screen") == "battle")
            {
                battleScreen.AutoPlay = HasArgument("--auto");
                StartSeededBattle(Argument("--player"), Argument("--rival"));
                return;
            }

            switch (Argument("--screen")?.ToLowerInvariant())
            {
                case "quick":
                    NavigateTo(ArenaScreen.QuickBattle);
                    break;
                case "team":
                    teamSelectionScreen.Configure(session, QuickBattleMode.Default, random);
                    NavigateTo(ArenaScreen.TeamSelection);
                    break;
                case "tower":
                    OpenTowerSaves();
                    break;
                case "settings":
                    OpenSettings();
                    break;
                case "explorer":
                    OpenAnimationExplorer();
                    break;
                default:
                    SyncMenuMusic(ArenaScreen.Home);
                    homeScreen.FocusDefault();
                    break;
            }
        }
        catch (Exception exception)
        {
            GD.PrintErr(exception.ToString());
            homeScreen.BindSession(null, exception.Message);
        }
        finally
        {
            titleScreen?.MarkReady();
            titleScreen = null;
        }
    }

    private async Task SyncBundledExpansions(string root)
    {
        try
        {
            var handled = settings.HandledBundledExpansions ?? new Dictionary<string, string>();
            var enabled = settings.EnabledOverlayPackIds;
            var sync = await Task.Run(() => PackBootstrap.SyncExpansions(root, handled, enabled));
            foreach (var failure in sync.Failures)
            {
                GD.PushWarning($"Could not install a bundled expansion: {failure}");
            }

            settings = settings with
            {
                EnabledOverlayPackIds = sync.EnabledOverlayIds,
                HandledBundledExpansions = sync.HandledArchives,
            };
            ArenaSettingsStore.Save(settings);
        }
        catch (Exception exception)
        {
            GD.PushWarning($"Could not prepare the bundled expansions: {exception.Message}");
        }
    }

    private async Task<IReadOnlyList<string>> LoadPackFromRoot(string root, long resolveMs = 0)
    {
        var watch = Stopwatch.StartNew();
        var result = await Task.Run(() =>
            InstalledPackCatalog.LoadWithCompatibleOverlays(
                root,
                PackBootstrap.InstalledPacksRoot,
                settings.EnabledOverlayPackIds,
                "es"));

        if (result.DroppedOverlayIds.Count > 0)
        {
            GD.PushWarning($"Disabled incompatible/conflicting overlays for '{root}': {string.Join(", ", result.DroppedOverlayIds)}.");
            settings = settings with { EnabledOverlayPackIds = result.ActiveOverlayIds };
            ArenaSettingsStore.Save(settings);
        }

        ApplyLoadedSession(root, result.Session, resolveMs, watch.ElapsedMilliseconds);
        return result.DroppedOverlayIds;
    }

    private void ApplyLoadedSession(string root, LoadedPackSession loaded, long resolveMs = 0, long loadMs = 0)
    {
        activePackRoot = root;
        session = loaded;
        GD.Print($"[boot] packRoot={root} resolveMs={resolveMs} loadMs={loadMs} sources={session.SourcePacks.Count} combatants={session.Combatants.Count} playable={session.IsPlayable}");

        SpriteAssets.ClearCache();
        SkslTranslator.ClearCache();
        ArenaTheme.ClearIconCache();

        homeScreen.BindSession(session);
        activeTowerSave = null;
        activeTowerEncounter = null;
        activeTowerTrainingEncounter = null;
        activeTowerTrainingSession = null;
        ReloadTowerSaves();
        if (session.IsPlayable)
        {
            animationExplorerScreen.LoadSession(session);
        }

        SyncMenuMusic(currentScreen);
        RememberMenuMusic();
    }

    // ---- Settings & Packs ----

    private void OpenSettings()
    {
        settingsScreen.Bind(settings, session, activePackRoot ?? string.Empty, PackBootstrap.InstalledPacksRoot);
        NavigateTo(ArenaScreen.Settings);
    }

    private void OpenAnimationExplorer()
    {
        if (session is null)
        {
            return;
        }

        animationExplorerScreen.LoadSession(session);
        NavigateTo(ArenaScreen.AnimationExplorer);
    }

    private void HandleSettingsChanged(ArenaSettings updated)
    {
        // The screen edits a copy that can predate a pack change, such as the startup sync: Main owns those fields.
        settings = updated with
        {
            SelectedInstalledPackId = settings.SelectedInstalledPackId,
            EnabledOverlayPackIds = settings.EnabledOverlayPackIds,
            HandledBundledExpansions = settings.HandledBundledExpansions,
            LastMainMenuThemePath = settings.LastMainMenuThemePath,
        };
        ArenaSettingsStore.Save(settings);
        ApplyAudioSettings();
        battleScreen.SetShaderScale(settings.ShaderScale);
        battleScreen.SetMasteryFeedbackLevel(settings.MasteryFeedback);
        animationExplorerScreen.SetShaderScale(settings.ShaderScale);
        animationExplorerScreen.SetMasteryFeedbackLevel(settings.MasteryFeedback);
        GetTree().Root.ContentScaleMode = settings.UseViewportStretch
            ? Window.ContentScaleModeEnum.Viewport
            : Window.ContentScaleModeEnum.CanvasItems;
    }

    private void ApplyAudioSettings()
    {
        var muted = settings.Muted || HasArgument("--mute");
        audio.SetVolumes(settings.MusicVolume, settings.SoundVolume, muted);
    }

    private async Task ImportPackArchive(string archivePath)
    {
        try
        {
            settingsScreen.Bind(settings, session, activePackRoot ?? string.Empty, PackBootstrap.InstalledPacksRoot, $"Instalando {Path.GetFileName(archivePath)}…");
            var targetBaseRoot = activePackRoot;
            var currentActiveOverlays = settings.EnabledOverlayPackIds;
            var installed = await Task.Run(() =>
                new PackArchiveInstaller().Install(archivePath, PackBootstrap.InstalledPacksRoot, targetBaseRoot, currentActiveOverlays, locale: "es"));
            if (installed.Kind == InstalledPackKind.Overlay)
            {
                if (string.IsNullOrWhiteSpace(activePackRoot))
                {
                    settingsScreen.Bind(settings, session, string.Empty, PackBootstrap.InstalledPacksRoot, $"Pack aditivo «{installed.DisplayName}» instalado.");
                    return;
                }

                var candidateOverlays = ArenaSettings.NormalizeEnabledOverlayPackIds(
                    settings.EnabledOverlayPackIds.Append(installed.InstallationId));
                var watch = Stopwatch.StartNew();
                var candidateSession = await Task.Run(() =>
                    InstalledPackCatalog.LoadComposedSession(activePackRoot, PackBootstrap.InstalledPacksRoot, candidateOverlays, "es"));
                var errors = candidateSession.ValidationIssues
                    .Where(issue => issue.Severity == SuppaBattle.Content.ContentPackValidationSeverity.Error)
                    .Select(issue => issue.Message)
                    .ToArray();
                if (errors.Length > 0 || !candidateSession.IsPlayable)
                {
                    var reason = errors.Length > 0
                        ? string.Join("; ", errors)
                        : "la sesión compuesta no es jugable";
                    settingsScreen.Bind(
                        settings,
                        session,
                        activePackRoot,
                        PackBootstrap.InstalledPacksRoot,
                        $"Pack aditivo «{installed.DisplayName}» instalado, pero no se pudo activar con el pack base y mods actuales: {reason}",
                        isError: true);
                    return;
                }

                settings = settings with { EnabledOverlayPackIds = candidateOverlays };
                ArenaSettingsStore.Save(settings);
                ApplyLoadedSession(activePackRoot, candidateSession, loadMs: watch.ElapsedMilliseconds);
                settingsScreen.Bind(settings, session, activePackRoot, PackBootstrap.InstalledPacksRoot, $"Pack aditivo «{installed.DisplayName}» instalado y activado.");
                return;
            }

            settings = settings with { SelectedInstalledPackId = installed.InstallationId };
            ArenaSettingsStore.Save(settings);
            var dropped = await LoadPackFromRoot(installed.RootDirectory);
            var message = dropped.Count == 0
                ? $"Pack «{installed.DisplayName}» instalado y activado."
                : $"Pack «{installed.DisplayName}» instalado y activado (se desactivaron mods incompatibles: {string.Join(", ", dropped)}).";
            settingsScreen.Bind(settings, session, activePackRoot ?? string.Empty, PackBootstrap.InstalledPacksRoot, message);
        }
        catch (Exception exception)
        {
            GD.PrintErr(exception.ToString());
            settingsScreen.Bind(settings, session, activePackRoot ?? string.Empty, PackBootstrap.InstalledPacksRoot, $"Error al instalar el pack: {exception.Message}", isError: true);
        }
    }

    private async Task ActivateInstalledPack(InstalledPackEntry entry)
    {
        if (entry.Kind == InstalledPackKind.Overlay)
        {
            await ToggleOverlayPack(entry, enable: true);
            return;
        }

        try
        {
            settings = settings with { SelectedInstalledPackId = entry.InstallationId };
            ArenaSettingsStore.Save(settings);
            var dropped = await LoadPackFromRoot(entry.RootDirectory);
            var message = dropped.Count == 0
                ? $"Pack activo cambiado a «{entry.DisplayName}»."
                : $"Pack activo cambiado a «{entry.DisplayName}» (se desactivaron mods incompatibles: {string.Join(", ", dropped)}).";
            settingsScreen.Bind(settings, session, activePackRoot ?? string.Empty, PackBootstrap.InstalledPacksRoot, message);
        }
        catch (Exception exception)
        {
            GD.PrintErr(exception.ToString());
            settingsScreen.Bind(settings, session, activePackRoot ?? string.Empty, PackBootstrap.InstalledPacksRoot, $"Error al cargar el pack: {exception.Message}", isError: true);
        }
    }

    private async Task ToggleOverlayPack(InstalledPackEntry entry, bool enable)
    {
        if (string.IsNullOrWhiteSpace(activePackRoot))
        {
            return;
        }

        try
        {
            var candidateOverlays = enable
                ? ArenaSettings.NormalizeEnabledOverlayPackIds(settings.EnabledOverlayPackIds.Append(entry.InstallationId))
                : settings.EnabledOverlayPackIds
                    .Where(id => !string.Equals(id, entry.InstallationId, StringComparison.OrdinalIgnoreCase))
                    .ToArray();

            var watch = Stopwatch.StartNew();
            var candidateSession = await Task.Run(() =>
                InstalledPackCatalog.LoadComposedSession(activePackRoot, PackBootstrap.InstalledPacksRoot, candidateOverlays, "es"));
            var errors = candidateSession.ValidationIssues
                .Where(issue => issue.Severity == SuppaBattle.Content.ContentPackValidationSeverity.Error)
                .Select(issue => issue.Message)
                .ToArray();
            if (errors.Length > 0 || !candidateSession.IsPlayable)
            {
                var reason = errors.Length > 0
                    ? string.Join("; ", errors)
                    : "la sesión compuesta no es jugable";
                var actionVerb = enable ? "activar" : "desactivar";
                settingsScreen.Bind(
                    settings,
                    session,
                    activePackRoot,
                    PackBootstrap.InstalledPacksRoot,
                    $"No se puede {actionVerb} «{entry.DisplayName}»: {reason}",
                    isError: true);
                return;
            }

            settings = settings with { EnabledOverlayPackIds = candidateOverlays };
            ArenaSettingsStore.Save(settings);
            ApplyLoadedSession(activePackRoot, candidateSession, loadMs: watch.ElapsedMilliseconds);
            var message = enable
                ? $"Pack aditivo «{entry.DisplayName}» activado."
                : $"Pack aditivo «{entry.DisplayName}» desactivado.";
            settingsScreen.Bind(settings, session, activePackRoot, PackBootstrap.InstalledPacksRoot, message);
        }
        catch (Exception exception)
        {
            GD.PrintErr(exception.ToString());
            settingsScreen.Bind(settings, session, activePackRoot ?? string.Empty, PackBootstrap.InstalledPacksRoot, $"Error al actualizar el pack aditivo: {exception.Message}", isError: true);
        }
    }

    private async Task DeleteInstalledPack(InstalledPackEntry entry)
    {
        try
        {
            var wasEnabledOverlay = entry.Kind == InstalledPackKind.Overlay
                                    && settings.EnabledOverlayPackIds.Contains(entry.InstallationId, StringComparer.OrdinalIgnoreCase);
            var wasActive = entry.Kind == InstalledPackKind.Base
                            && activePackRoot is not null
                            && string.Equals(
                                Path.TrimEndingDirectorySeparator(Path.GetFullPath(entry.RootDirectory)),
                                Path.TrimEndingDirectorySeparator(Path.GetFullPath(activePackRoot)),
                                StringComparison.OrdinalIgnoreCase);

            await Task.Run(() =>
            {
                if (Directory.Exists(entry.RootDirectory))
                {
                    Directory.Delete(entry.RootDirectory, recursive: true);
                }
            });

            IReadOnlyList<string> droppedOverlays = [];
            if (wasEnabledOverlay)
            {
                settings = settings with
                {
                    EnabledOverlayPackIds = settings.EnabledOverlayPackIds
                        .Where(id => !string.Equals(id, entry.InstallationId, StringComparison.OrdinalIgnoreCase))
                        .ToArray(),
                };
                ArenaSettingsStore.Save(settings);
                if (!string.IsNullOrWhiteSpace(activePackRoot))
                {
                    droppedOverlays = await LoadPackFromRoot(activePackRoot);
                }
            }
            else if (string.Equals(settings.SelectedInstalledPackId, entry.InstallationId, StringComparison.OrdinalIgnoreCase))
            {
                settings = settings with { SelectedInstalledPackId = null };
                ArenaSettingsStore.Save(settings);
            }

            if (wasActive)
            {
                var fallback = await Task.Run(() => PackBootstrap.ResolveRoot(_ => { }, null));
                droppedOverlays = await LoadPackFromRoot(fallback);
            }

            var feedback = droppedOverlays.Count == 0
                ? $"Pack «{entry.DisplayName}» eliminado."
                : $"Pack «{entry.DisplayName}» eliminado (se desactivaron mods incompatibles: {string.Join(", ", droppedOverlays)}).";
            settingsScreen.Bind(settings, session, activePackRoot ?? string.Empty, PackBootstrap.InstalledPacksRoot, feedback);
        }
        catch (Exception exception)
        {
            GD.PrintErr(exception.ToString());
            settingsScreen.Bind(settings, session, activePackRoot ?? string.Empty, PackBootstrap.InstalledPacksRoot, $"Error al borrar el pack: {exception.Message}", isError: true);
        }
    }

    // ---- Tower flow ----

    private void ReloadTowerSaves()
    {
        towerSaves.Clear();
        if (activePackRoot is not null && session is not null)
        {
            towerSaves.AddRange(towerSaveStore.Load(activePackRoot, session));
        }
    }

    private void PersistTowerSaves()
    {
        if (activePackRoot is not null && session is not null)
        {
            towerSaveStore.Save(activePackRoot, session, towerSaves);
        }
    }

    private void OpenTowerSaves()
    {
        if (session is null)
        {
            return;
        }

        ReloadTowerSaves();
        towerSavesScreen.BindSaves(towerSaves);
        NavigateTo(ArenaScreen.TowerSaves);
    }

    private void OpenTowerNewGame()
    {
        if (session is null)
        {
            return;
        }

        var nextNumber = towerSaves.Count + 1;
        towerNewGameScreen.Configure(session, $"Partida {nextNumber}", random);
        NavigateTo(ArenaScreen.TowerNewGame);
    }

    private void CreateTowerRun(string title, TowerDifficultyOption difficulty, BattleTeamSetup team)
    {
        if (session is null)
        {
            return;
        }

        var run = TowerRunService.Start(session, team, System.Environment.TickCount);
        var save = new TowerSavedGame($"tower-{Guid.NewGuid():N}", title, difficulty, run, DateTimeOffset.UtcNow);
        save.AddLog($"Torre iniciada con {save.RosterText} (dificultad {difficulty.Label}).");
        towerSaves.Insert(0, save);
        PersistTowerSaves();

        activeTowerSave = save;
        activeTowerEncounter = null;
        activeTowerTrainingEncounter = null;
        activeTowerTrainingSession = null;

        if (navigationStack.Count > 0 && currentScreen == ArenaScreen.TowerNewGame)
        {
            navigationStack.Pop();
        }

        towerHubScreen.Bind(save, "¡Partida creada! Prepárate para la Planta 1.");
        ShowScreen(ArenaScreen.TowerHub);
    }

    private void OpenTowerHub(TowerSavedGame save)
    {
        activeTowerSave = save;
        activeTowerEncounter = null;
        activeTowerTrainingEncounter = null;
        activeTowerTrainingSession = null;
        towerHubScreen.Bind(save);
        NavigateTo(ArenaScreen.TowerHub);
    }

    private void ReturnToTowerSaves()
    {
        activeTowerEncounter = null;
        activeTowerTrainingEncounter = null;
        activeTowerTrainingSession = null;
        towerSavesScreen.BindSaves(towerSaves);
        navigationStack.Clear();
        navigationStack.Push(ArenaScreen.Home);
        ShowScreen(ArenaScreen.TowerSaves);
    }

    private void ReturnToTowerHub()
    {
        if (activeTowerSave is null)
        {
            ReturnToTowerSaves();
            return;
        }

        towerHubScreen.Bind(activeTowerSave);
        ShowScreen(ArenaScreen.TowerHub);
    }

    private void DeleteTowerSave(TowerSavedGame save)
    {
        towerSaves.Remove(save);
        if (ReferenceEquals(activeTowerSave, save))
        {
            activeTowerSave = null;
        }

        PersistTowerSaves();
        towerSavesScreen.BindSaves(towerSaves);
        towerSavesScreen.FocusDefault();
    }

    private void UpdateTowerDifficulty(TowerDifficultyOption difficulty)
    {
        if (activeTowerSave is null)
        {
            return;
        }

        activeTowerSave.Update(activeTowerSave.Run, difficulty);
        activeTowerSave.AddLog($"Dificultad cambiada a {difficulty.Label}.");
        PersistTowerSaves();
        towerHubScreen.Bind(activeTowerSave, $"Dificultad actualizada a {difficulty.Label}.");
    }

    private void ApplyTowerMutation(TowerRunState updatedRun, string message)
    {
        if (activeTowerSave is null)
        {
            return;
        }

        activeTowerSave.Update(updatedRun);
        activeTowerSave.AddLog(message);
        PersistTowerSaves();
        towerHubScreen.Bind(activeTowerSave, message);
    }

    private void StartTowerEncounter()
    {
        if (session is null || activeTowerSave is null || !TowerRunService.CanBeginEncounter(activeTowerSave.Run))
        {
            return;
        }

        var encounter = TowerRunService.BeginEncounter(activeTowerSave.Run, random.Next());
        activeTowerEncounter = encounter;
        activeTowerTrainingEncounter = null;
        activeTowerTrainingSession = null;
        lastBattleOutcome = null;

        var background = TowerBattlefieldResolver.Resolve(session, encounter.Run.Floor);
        var contextInfo = BuildTowerContextInfo(encounter.Run);
        ShowScreen(ArenaScreen.Battle);
        battleScreen.StartBattle(
            session,
            encounter.PlayerTeam,
            encounter.RivalTeam,
            random,
            backgroundOverride: background,
            musicOverride: session.BattleTheme,
            allowRematch: false,
            opponentStrategy: activeTowerSave.Difficulty.CreateStrategy(),
            seedOverride: encounter.Seed,
            returnButtonLabel: "Continuar →",
            contextInfo: contextInfo,
            exitConfirmationMessage: "Si te retiras ahora, cancelarás el combate actual, retrocederás un paso en la planta y se reiniciará tu racha de victorias.");
    }

    private static BattleContextInfo BuildTowerContextInfo(TowerRunState run)
    {
        var floorName = TowerSavedGame.ResolveFloorName(run, run.Floor);
        var stepName = TowerSavedGame.ResolveStepName(run, run.Floor, run.StepIndex);
        var floorPart = string.IsNullOrWhiteSpace(floorName)
            ? $"Planta {run.Floor}/{run.Configuration.FloorCount}"
            : $"Planta {run.Floor}/{run.Configuration.FloorCount} · {floorName}";
        var (text, style) = run.CurrentStepKind switch
        {
            TowerStepKind.Boss => ($"👑 {floorPart} · Jefe", BattleContextStyle.Boss),
            TowerStepKind.Elite => ($"★ {floorPart} · Élite", BattleContextStyle.Elite),
            _ => ($"🏰 {floorPart} · Combate {run.StepNumber}/{run.Configuration.StepsPerFloor}", BattleContextStyle.Normal),
        };
        var tooltip = string.IsNullOrWhiteSpace(stepName) ? text : $"{text} ({stepName})";
        return new BattleContextInfo(text, style, tooltip);
    }

    private void StartTowerTraining()
    {
        if (session is null || activeTowerSave is null || !TowerTrainingService.CanStartTraining(activeTowerSave.Run))
        {
            return;
        }

        var training = TowerTrainingService.BeginTraining(activeTowerSave.Run, random.Next());
        StartTowerTrainingRound(training);
    }

    private void StartTowerTrainingRound(TowerTrainingEncounter training)
    {
        if (session is null || activeTowerSave is null)
        {
            return;
        }

        activeTowerEncounter = null;
        activeTowerTrainingSession = training.Session;
        activeTowerTrainingEncounter = training;
        lastBattleOutcome = null;

        var rivalNames = string.Join(", ", training.RivalTeam.ArchetypeIds.Select(id => TowerSavedGame.ResolveCombatantName(session, id)));
        activeTowerSave.AddLog($"Entrenamiento ronda {training.RoundNumber}/{TowerTrainingService.MaxVictories} contra {rivalNames}.");

        var background = TowerBattlefieldResolver.ResolveTraining(session);
        var trainingContext = new BattleContextInfo(
            $"⚡ Entrenamiento · Ronda {training.RoundNumber}/{TowerTrainingService.MaxVictories}",
            BattleContextStyle.Training);
        var trainingExitMessage = training.Session.Bank > 0
            ? $"Si te retiras ahora, esta ronda contará como derrota y perderás la mitad del bote acumulado (cobrarías {TowerSavedGame.FormatCoins(TowerTrainingService.GetDefeatPayout(training.Session.Bank))} de {TowerSavedGame.FormatCoins(training.Session.Bank)})."
            : "Si te retiras ahora, el entrenamiento terminará sin recompensa.";
        ShowScreen(ArenaScreen.Battle);
        battleScreen.StartBattle(
            session,
            training.PlayerTeam,
            training.RivalTeam,
            random,
            backgroundOverride: background,
            musicOverride: session.TowerTrainingTheme,
            allowRematch: false,
            opponentStrategy: activeTowerSave.Difficulty.CreateStrategy(),
            seedOverride: training.Seed,
            playerCarryover: training.Session.PlayerCarryover,
            postTurnEffects: [TowerTrainingReserveRecoveryEffect.Instance],
            returnButtonLabel: "Continuar →",
            contextInfo: trainingContext,
            exitConfirmationMessage: trainingExitMessage);
    }

    private void ContinueTowerTrainingRound()
    {
        if (activeTowerTrainingSession is not { CanStartNextRound: true } trainingSession)
        {
            ReturnToTowerHub();
            return;
        }

        StartTowerTrainingRound(TowerTrainingService.BeginNextRound(trainingSession));
    }

    private void RetireTowerTraining()
    {
        if (activeTowerTrainingSession is not { IsFinished: false } trainingSession)
        {
            ReturnToTowerHub();
            return;
        }

        var resolution = TowerTrainingService.Retire(trainingSession);
        FinishTowerTraining(resolution);
    }

    private void HandleReturnAfterBattle()
    {
        if (activeTowerEncounter is not null)
        {
            var outcome = ToTowerOutcome(lastBattleOutcome ?? BattleOutcomeKind.Draw);
            ResolveTowerBattle(outcome);
            return;
        }

        if (activeTowerTrainingEncounter is not null)
        {
            var outcome = ToTowerOutcome(lastBattleOutcome ?? BattleOutcomeKind.Draw);
            ResolveTowerTrainingBattle(outcome);
            return;
        }

        battleScreen.CancelActiveBattle();
        NavigateBack();
    }

    private void HandleExitBattle()
    {
        if (activeTowerEncounter is not null)
        {
            var outcome = battleScreen.IsFinished
                ? ToTowerOutcome(lastBattleOutcome ?? BattleOutcomeKind.Draw)
                : TowerBattleOutcome.Forfeit;
            ResolveTowerBattle(outcome);
            return;
        }

        if (activeTowerTrainingEncounter is not null)
        {
            var outcome = battleScreen.IsFinished
                ? ToTowerOutcome(lastBattleOutcome ?? BattleOutcomeKind.Draw)
                : TowerBattleOutcome.Forfeit;
            ResolveTowerTrainingBattle(outcome);
            return;
        }

        NavigateBack();
    }

    private void ResolveTowerBattle(TowerBattleOutcome outcome)
    {
        if (activeTowerEncounter is not { } encounter || activeTowerSave is null)
        {
            ReturnToTowerHub();
            return;
        }

        var summary = battleScreen.CreateTowerBattleSummary(outcome);
        battleScreen.CancelActiveBattle();
        var resolution = TowerRunService.ResolveBattle(encounter, summary);
        activeTowerEncounter = null;
        lastBattleOutcome = null;

        activeTowerSave.Update(resolution.Run);
        var logLine = resolution.Outcome == TowerBattleOutcome.Victory
            ? $"Planta {encounter.Run.Floor} ({TowerSavedGame.FormatStepKind(encounter.StepKind)}): victoria (+{TowerSavedGame.FormatCoins(resolution.CoinsAwarded)})."
            : $"Planta {encounter.Run.Floor} ({TowerSavedGame.FormatStepKind(encounter.StepKind)}): {FormatOutcomeSpanish(resolution.Outcome)} (+{TowerSavedGame.FormatCoins(resolution.CoinsAwarded)}).";
        activeTowerSave.AddLog(logLine);
        foreach (var progression in resolution.MasteryProgressions)
        {
            if (progression.PotentialRankIncreased)
            {
                activeTowerSave.AddLog($"{progression.CombatantName} subió a Potencial P{progression.NewPotentialRank} (BST {progression.BaseBst} → {progression.EffectiveBst}).");
            }

            if (progression.HasTechniqueUnlock)
            {
                var mode = progression.AutoEquipped ? "aprendió automáticamente" : "desbloqueó gratis en la Tienda";
                activeTowerSave.AddLog($"{progression.CombatantName} {mode} {progression.UnlockedTechniqueName} por Maestría.");
            }
        }

        PersistTowerSaves();

        towerResultScreen.ShowBattleResolution(resolution);
        ShowScreen(ArenaScreen.TowerResult);
    }

    private void ResolveTowerTrainingBattle(TowerBattleOutcome outcome)
    {
        if (activeTowerTrainingEncounter is not { } training || activeTowerSave is null)
        {
            ReturnToTowerHub();
            return;
        }

        var carryover = outcome == TowerBattleOutcome.Victory
            ? battleScreen.CapturePlayerTeamCarryover(TowerTrainingCarryoverPolicy.CarryoverTokenTag)
            : null;
        battleScreen.CancelActiveBattle();
        var resolution = TowerTrainingService.ResolveBattle(training.Session, outcome, carryover);
        activeTowerTrainingEncounter = null;
        lastBattleOutcome = null;

        if (resolution.EndReason == TowerTrainingEndReason.Checkpoint)
        {
            activeTowerTrainingSession = resolution.Session;
            activeTowerSave.AddLog($"Entrenamiento: ronda {resolution.Victories}/{TowerTrainingService.MaxVictories} superada (bote: {TowerSavedGame.FormatCoins(resolution.Bank)}).");
            towerResultScreen.ShowTrainingCheckpoint(resolution);
            ShowScreen(ArenaScreen.TowerResult);
            return;
        }

        FinishTowerTraining(resolution);
    }

    private void FinishTowerTraining(TowerTrainingResolution resolution)
    {
        activeTowerTrainingSession = null;
        activeTowerTrainingEncounter = null;
        if (activeTowerSave is not null)
        {
            activeTowerSave.Update(resolution.Run);
            activeTowerSave.AddLog($"Entrenamiento finalizado ({TowerSavedGame.FormatRounds(resolution.Victories)}): +{TowerSavedGame.FormatCoins(resolution.CoinsPaid)}.");
            PersistTowerSaves();
        }

        towerResultScreen.ShowTrainingFinished(resolution);
        ShowScreen(ArenaScreen.TowerResult);
    }

    private static TowerBattleOutcome ToTowerOutcome(BattleOutcomeKind kind) => kind switch
    {
        BattleOutcomeKind.PlayerWon => TowerBattleOutcome.Victory,
        BattleOutcomeKind.EnemyWon => TowerBattleOutcome.Defeat,
        _ => TowerBattleOutcome.Draw,
    };

    private static string FormatOutcomeSpanish(TowerBattleOutcome outcome) => outcome switch
    {
        TowerBattleOutcome.Victory => "victoria",
        TowerBattleOutcome.Defeat => "derrota",
        TowerBattleOutcome.Draw => "empate",
        TowerBattleOutcome.Forfeit => "retirada",
        _ => outcome.ToString(),
    };

    // ---- Navigation & Quick Battle ----

    private void NavigateTo(ArenaScreen target)
    {
        if (currentScreen != target)
        {
            navigationStack.Push(currentScreen);
        }

        ShowScreen(target);
    }

    private void NavigateBack()
    {
        if (currentScreen == ArenaScreen.Battle)
        {
            battleScreen.CancelActiveBattle();
        }

        var target = navigationStack.Count > 0 ? navigationStack.Pop() : ArenaScreen.Home;
        ShowScreen(target);
    }

    private void StartQuickBattle(BattleTeamSetup playerTeam, BattleTeamSetup rivalTeam)
    {
        if (session is null)
        {
            return;
        }

        activeTowerEncounter = null;
        activeTowerTrainingEncounter = null;
        activeTowerTrainingSession = null;
        lastBattleOutcome = null;

        NavigateTo(ArenaScreen.Battle);
        battleScreen.StartBattle(session, playerTeam, rivalTeam, random);
    }

    private void ShowScreen(ArenaScreen screen)
    {
        currentScreen = screen;
        homeScreen.Visible = screen == ArenaScreen.Home;
        quickBattleScreen.Visible = screen == ArenaScreen.QuickBattle;
        teamSelectionScreen.Visible = screen == ArenaScreen.TeamSelection;
        battleScreen.Visible = screen == ArenaScreen.Battle;
        towerSavesScreen.Visible = screen == ArenaScreen.TowerSaves;
        towerNewGameScreen.Visible = screen == ArenaScreen.TowerNewGame;
        towerHubScreen.Visible = screen == ArenaScreen.TowerHub;
        towerResultScreen.Visible = screen == ArenaScreen.TowerResult;
        settingsScreen.Visible = screen == ArenaScreen.Settings;
        animationExplorerScreen.Visible = screen == ArenaScreen.AnimationExplorer;

        SyncMenuMusic(screen);

        switch (screen)
        {
            case ArenaScreen.Home:
                homeScreen.FocusDefault();
                break;
            case ArenaScreen.QuickBattle:
                quickBattleScreen.FocusDefault();
                break;
            case ArenaScreen.TeamSelection:
                teamSelectionScreen.FocusDefault();
                break;
            case ArenaScreen.TowerSaves:
                towerSavesScreen.FocusDefault();
                break;
            case ArenaScreen.TowerNewGame:
                towerNewGameScreen.FocusDefault();
                break;
            case ArenaScreen.TowerHub:
                towerHubScreen.FocusDefault();
                break;
            case ArenaScreen.TowerResult:
                towerResultScreen.FocusDefault();
                break;
            case ArenaScreen.Settings:
                settingsScreen.FocusDefault();
                break;
            case ArenaScreen.AnimationExplorer:
                animationExplorerScreen.FocusDefault();
                break;
        }
    }

    /// <summary>
    /// Plays the menu theme of the previous run with the title, before the packs that hold it are loaded. Once they are,
    /// <see cref="SyncMenuMusic"/> goes on with it or changes it.
    /// </summary>
    private void StartLastMenuMusic()
    {
        if (titleScreen is not null && File.Exists(settings.LastMainMenuThemePath))
        {
            audio.PlayMusic(settings.LastMainMenuThemePath);
        }
    }

    private void RememberMenuMusic()
    {
        var path = session?.MainMenuTheme?.SourcePath;
        if (path != settings.LastMainMenuThemePath)
        {
            settings = settings with { LastMainMenuThemePath = path };
            ArenaSettingsStore.Save(settings);
        }
    }

    private void SyncMenuMusic(ArenaScreen screen)
    {
        if (session is null || screen == ArenaScreen.Battle)
        {
            return;
        }

        var isTowerScreen = screen is ArenaScreen.TowerSaves or ArenaScreen.TowerNewGame or ArenaScreen.TowerHub or ArenaScreen.TowerResult;
        var theme = isTowerScreen
            ? session.TowerTheme ?? session.MainMenuTheme
            : session.MainMenuTheme;
        if (theme is not null)
        {
            audio.PlayMusic(theme.SourcePath);
        }
    }

    private void StartSeededBattle(string? preferredPlayer, string? preferredRival)
    {
        if (session is null)
        {
            return;
        }

        var ids = session.Combatants.Select(x => x.Id).ToList();
        string Pick(string? preferred, params string[] excluded)
        {
            if (preferred is not null && ids.Contains(preferred, StringComparer.OrdinalIgnoreCase) && !excluded.Contains(preferred, StringComparer.OrdinalIgnoreCase))
            {
                return preferred;
            }

            var pool = ids.Except(excluded, StringComparer.OrdinalIgnoreCase).ToArray();
            return pool[random.Next(pool.Length)];
        }

        var player1 = Pick(preferredPlayer);
        var rival1 = Pick(preferredRival, player1);
        var player2 = Pick(null, player1, rival1);
        var rival2 = Pick(null, player1, rival1, player2);
        StartQuickBattle(
            new BattleTeamSetup("player", [player1, player2], player1),
            new BattleTeamSetup("rival", [rival1, rival2], rival1));
    }

    // ---- Diagnostics ----

    private async Task CaptureScreens(string shotDir)
    {
        Directory.CreateDirectory(shotDir);

        ShowScreen(ArenaScreen.Home);
        await WaitFrames(3);
        SaveShot(shotDir, "01-home.png");

        NavigateTo(ArenaScreen.QuickBattle);
        await WaitFrames(3);
        SaveShot(shotDir, "02-quick-battle.png");

        teamSelectionScreen.Configure(session!, QuickBattleMode.Default, random);
        NavigateTo(ArenaScreen.TeamSelection);
        await WaitFrames(4);
        SaveShot(shotDir, "03-team-selection.png");

        StartSeededBattle(Argument("--player"), Argument("--rival"));
        await WaitFrames(5);
        SaveShot(shotDir, "04-battle.png");

        GD.Print($"[capture] saved 4 screen captures to {shotDir}");
        GetTree().Quit(0);
    }

    private async Task CaptureTowerScreens(string shotDir)
    {
        Directory.CreateDirectory(shotDir);

        var starterSpecs = new (int MasteryPoints, string[] Unlocked)[]
        {
            (28, []), // M10 / P6 Pata Negra underdog
            (13, []), // M6 / P3 -> winning grants 14 -> P4 Potential Rank-Up + free shop move unlock!
            (4, []),  // M3 / P1 -> badge visible
        };
        var starterMembers = session!.Combatants
            .Take(3)
            .Select((c, idx) => new BattleTeamMemberSetup(
                c.Id,
                c.Presets.FirstOrDefault()?.Id,
                masteryPoints: starterSpecs[idx].MasteryPoints,
                unlockedTechniqueIds: starterSpecs[idx].Unlocked))
            .ToArray();
        var starterTeam = new BattleTeamSetup("player", starterMembers, starterMembers[0].ArchetypeId);
        var demoRun = TowerRunService.Start(session, starterTeam, seed: 42);
        var enc = TowerRunService.BeginEncounter(demoRun, 7);
        var participants = enc.PlayerTeam.Members
            .Select(m => new TowerBattleParticipantSummary(
                m.ArchetypeId,
                TowerSavedGame.ResolveCombatantName(session, m.ArchetypeId),
                TowerBattleSide.Player,
                IsDefeated: false,
                CurrentHealth: 110,
                MaximumHealth: 120,
                Contributed: true))
            .Concat(enc.RivalTeam.Members.Select(m => new TowerBattleParticipantSummary(
                m.ArchetypeId,
                TowerSavedGame.ResolveCombatantName(session, m.ArchetypeId),
                TowerBattleSide.Rival,
                IsDefeated: true,
                CurrentHealth: 0,
                MaximumHealth: 120,
                Contributed: true)))
            .ToArray();
        var summary = new TowerBattleSummary(TowerBattleOutcome.Victory, TurnCount: 4, participants);
        var resolution = TowerRunService.ResolveBattle(enc, summary);
        var demoReserveMember = resolution.Run.Opponents.LastOrDefault() is { } reserveOpt
            ? new BattleTeamMemberSetup(reserveOpt.Id, reserveOpt.Presets.FirstOrDefault()?.Id, levelOverride: 50)
            : null;
        var hubRun = resolution.Run with
        {
            Coins = 85,
            ReserveMembers = demoReserveMember is null ? [] : [demoReserveMember],
            Opponents = demoReserveMember is null
                ? resolution.Run.Opponents
                : resolution.Run.Opponents.Where(x => !string.Equals(x.Id, demoReserveMember.ArchetypeId, StringComparison.OrdinalIgnoreCase)).ToArray(),
        };
        var demoSave = new TowerSavedGame("demo", "Partida de prueba", TowerDifficultyOption.Hard, hubRun, DateTimeOffset.UtcNow);
        demoSave.AddLog($"Planta 1 (Normal): victoria (+{TowerSavedGame.FormatCoins(resolution.CoinsAwarded)}).");

        towerSavesScreen.BindSaves([demoSave]);
        ShowScreen(ArenaScreen.TowerSaves);
        await WaitFrames(4);
        SaveShot(shotDir, "01-tower-saves.png");

        towerNewGameScreen.Configure(session, "Nueva Aventura", random);
        ShowScreen(ArenaScreen.TowerNewGame);
        await WaitFrames(4);
        SaveShot(shotDir, "02-tower-new-game.png");

        towerHubScreen.Bind(demoSave, "Bienvenido a la Torre de Batalla.");
        ShowScreen(ArenaScreen.TowerHub);
        await WaitFrames(4);
        SaveShot(shotDir, "03-tower-hub.png");

        towerHubScreen.OpenMasteryModalForPreview(hubRun.PlayerTeam.Members[0]);
        await WaitFrames(3);
        SaveShot(shotDir, "03b-tower-hub-mastery-modal.png");
        towerHubScreen.CloseModal();

        towerHubScreen.SelectTabForPreview(1);
        await WaitFrames(3);
        SaveShot(shotDir, "04-tower-hub-shop.png");

        towerHubScreen.SelectTabForPreview(2);
        await WaitFrames(3);
        SaveShot(shotDir, "05-tower-hub-recruit.png");

        var replacementOffer = TowerShopService.GetOffers(hubRun)
            .OrderByDescending(o => o.IsMasteryUnlock)
            .FirstOrDefault(o => TowerShopService.RequiresTechniqueReplacement(hubRun, o));
        if (replacementOffer is not null)
        {
            towerHubScreen.SelectTabForPreview(1);
            towerHubScreen.OpenMoveReplacementModalForPreview(replacementOffer);
            await WaitFrames(3);
            SaveShot(shotDir, "06-tower-hub-replace-modal.png");
            towerHubScreen.CloseModal();
        }

        if (demoReserveMember is not null)
        {
            towerHubScreen.SelectTabForPreview(0);
            towerHubScreen.OpenReserveSwapModalForPreview(demoReserveMember);
            await WaitFrames(3);
            SaveShot(shotDir, "07-tower-hub-swap-modal.png");
            towerHubScreen.CloseModal();
        }

        towerResultScreen.ShowBattleResolution(resolution);
        ShowScreen(ArenaScreen.TowerResult);
        await WaitFrames(4);
        SaveShot(shotDir, "08-tower-reward.png");

        var trainingRun = resolution.Run with { ConsecutiveDefeatsAtCurrentNode = 2, DefeatStreakFloor = resolution.Run.Floor, DefeatStreakStepIndex = resolution.Run.StepIndex };
        var trainingEnc = TowerTrainingService.BeginTraining(trainingRun, 9);
        var trainingRes = TowerTrainingService.ResolveBattle(trainingEnc.Session, TowerBattleOutcome.Victory);
        towerResultScreen.ShowTrainingCheckpoint(trainingRes);
        ShowScreen(ArenaScreen.TowerResult);
        await WaitFrames(4);
        SaveShot(shotDir, "09-tower-training-checkpoint.png");

        var bossRun = resolution.Run with { StepIndex = resolution.Run.Configuration.StepsPerFloor - 1 };
        var bossEnc = TowerRunService.BeginEncounter(bossRun, 11);
        ShowScreen(ArenaScreen.Battle);
        battleScreen.StartBattle(
            session,
            bossEnc.PlayerTeam,
            bossEnc.RivalTeam,
            random,
            backgroundOverride: TowerBattlefieldResolver.Resolve(session, bossEnc.Run.Floor),
            allowRematch: false,
            seedOverride: bossEnc.Seed,
            returnButtonLabel: "Continuar →",
            contextInfo: BuildTowerContextInfo(bossEnc.Run));
        await WaitFrames(8);
        SaveShot(shotDir, "10-tower-boss-battle.png");

        GD.Print($"[capture-tower] saved tower screen captures to {shotDir}");
        GetTree().Quit(0);
    }

    private async Task CapturePhase45Screens(string shotDir)
    {
        Directory.CreateDirectory(shotDir);

        settingsScreen.Bind(settings, session, activePackRoot ?? string.Empty, PackBootstrap.InstalledPacksRoot);
        ShowScreen(ArenaScreen.Settings);
        await WaitFrames(3);
        SaveShot(shotDir, "01-settings-audio-gfx.png");

        settingsScreen.SelectTabForPreview(2);
        await WaitFrames(4);
        SaveShot(shotDir, "02-settings-content.png");

        animationExplorerScreen.LoadSession(session!);
        animationExplorerScreen.SetMasteryPreviewForCapture(true);
        ShowScreen(ArenaScreen.AnimationExplorer);
        await WaitFrames(8);
        SaveShot(shotDir, "03-animation-explorer.png");

        GD.Print($"[capture-phase45] saved 3 captures to {shotDir}");
        GetTree().Quit(0);
    }

    private void SaveShot(string dir, string name) =>
        GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name));

    private async Task WaitFrames(int count)
    {
        for (var i = 0; i < count; i++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }

    private async Task CheckShaders()
    {
        var shaders = session!.Assets.Values
            .Where(x => x.SourcePath.EndsWith(".sksl", StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.Id, StringComparer.Ordinal)
            .ToArray();
        foreach (var asset in shaders)
        {
            GD.Print($"[shader] compiling {asset.Id} ({Path.GetFileName(asset.SourcePath)})");
            var material = new ShaderMaterial { Shader = SkslTranslator.Load(asset.SourcePath) };
            material.SetShaderParameter("width", 800f);
            material.SetShaderParameter("height", 450f);
            material.SetShaderParameter("progress", 0.5f);
            material.SetShaderParameter("intensity", 1f);
            var quad = new ColorRect { Size = new Vector2(800, 450), Material = material };
            AddChild(quad);
            await WaitFrames(3);
            quad.QueueFree();
        }

        GD.Print("[shader] compiling built-in mastery aura shader");
        var masteryQuad = new ColorRect
        {
            Size = new Vector2(292, 292),
            Material = MasteryAuraNode.CreateCheckMaterial(),
        };
        AddChild(masteryQuad);
        await WaitFrames(3);
        masteryQuad.QueueFree();

        GD.Print($"[shader] checked {shaders.Length + 1} shaders");
        GetTree().Quit();
    }

    private async Task VerifyAnimations(string? shotDir)
    {
        if (!string.IsNullOrWhiteSpace(shotDir))
        {
            Directory.CreateDirectory(shotDir);
        }

        battleScreen.SetBattleSpeed(1f);
        StartSeededBattle(Argument("--player"), Argument("--rival"));
        await WaitFrames(3);

        var player = battleScreen.AnimationPlayer;
        player.SpeedMultiplier = 1f;
        var targetStepTypes = new Type[]
        {
            typeof(BurrowActorStep),
            typeof(EmergeActorStep),
            typeof(ArcProjectileStep),
            typeof(ArcProjectileBarrageStep),
            typeof(ProjectileFlockStep),
            typeof(ConvergeSpritePairStep),
            typeof(RisingParticlesStep),
            typeof(OrbitSpritesStep),
            typeof(TrailStep),
            typeof(TintActorStep),
            typeof(FlashStep),
            typeof(ShaderEffectStep),
        };

        var animations = session!.Pack.Presentation.Animations;
        var chosen = new List<(string Label, AnimationDefinition Animation)>();
        var seenAnimIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var stepType in targetStepTypes)
        {
            var match = animations.FirstOrDefault(a => ContainsStep(a.Root, s => s.GetType() == stepType) && seenAnimIds.Add(a.Id))
                        ?? animations.FirstOrDefault(a => ContainsStep(a.Root, s => s.GetType() == stepType));
            if (match is not null)
            {
                chosen.Add((stepType.Name, match));
            }
        }

        var particleShaderAnim = animations.FirstOrDefault(a =>
            ContainsStep(a.Root, s => (s is ProjectileBarrageStep pb && !string.IsNullOrWhiteSpace(pb.ParticleShaderAssetId))
                                      || (s is ArcProjectileBarrageStep ab && !string.IsNullOrWhiteSpace(ab.ParticleShaderAssetId))));
        if (particleShaderAnim is not null && seenAnimIds.Add(particleShaderAnim.Id))
        {
            chosen.Add(("ParticleShader", particleShaderAnim));
        }

        foreach (var (label, anim) in chosen)
        {
            player.ResetBattleVisuals();
            var cue = new BattleVisualCue(anim.Root, "player:0", "rival:0", anim.Id, session.Assets, []);
            GD.Print($"[verify] playing {label} -> {anim.Id}");
            var playTask = player.Play(cue);
            if (!string.IsNullOrWhiteSpace(shotDir))
            {
                await ToSignal(GetTree().CreateTimer(0.28d), SceneTreeTimer.SignalName.Timeout);
                SaveShot(shotDir, $"anim-{label}-{anim.Id}-a.png");
            }

            await playTask;
        }

        player.ResetBattleVisuals();
        foreach (var def in session.Pack.Presentation.VisualAttachments)
        {
            PackAssetReference? asset = !string.IsNullOrWhiteSpace(def.AssetId) && session.Assets.TryGetValue(def.AssetId, out var resolved)
                ? resolved
                : null;
            AnimationStep? animStep = !string.IsNullOrWhiteSpace(def.AnimationId)
                ? session.Pack.Presentation.Animations.FirstOrDefault(x => string.Equals(x.Id, def.AnimationId, StringComparison.OrdinalIgnoreCase))?.Root
                : null;
            var ownerId = def.Scope == VisualAttachmentScope.Field ? "field" : "rival:0";
            var attachment = new BattleVisualAttachment(
                def.Id, def.TokenId, def.Scope, ownerId, asset, animStep, session.Assets,
                def.Target, def.Layer, def.Loop, def.Kind, def.Color, def.Opacity, def.SpriteCluster);

            GD.Print($"[verify] mounting attachment {def.Id} ({def.Kind})");
            player.SetVisualAttachments([attachment]);
            await ToSignal(GetTree().CreateTimer(0.30d), SceneTreeTimer.SignalName.Timeout);
            if (!string.IsNullOrWhiteSpace(shotDir))
            {
                SaveShot(shotDir, $"attach-{def.Kind}-{def.Id}.png");
            }

            player.ClearVisualAttachments();
        }

        GD.Print($"[verify] unimplemented={player.UnimplementedSteps.Count} attachmentsChecked={session.Pack.Presentation.VisualAttachments.Count}");
        GetTree().Quit(player.UnimplementedSteps.Count == 0 ? 0 : 1);
    }

    private async Task CaptureMoves(string moveCsv, string shotDir)
    {
        Directory.CreateDirectory(shotDir);
        StartSeededBattle(Argument("--player"), Argument("--rival"));
        await WaitFrames(4);

        var player = battleScreen.AnimationPlayer;
        var anims = session!.Pack.Presentation.Animations
            .ToDictionary(a => a.Id, StringComparer.OrdinalIgnoreCase);

        foreach (var moveId in moveCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!anims.TryGetValue(moveId, out var anim))
            {
                GD.PrintErr($"[capture-moves] animation not found: {moveId}");
                continue;
            }

            player.ResetBattleVisuals();
            await WaitFrames(2);
            var cue = new BattleVisualCue(anim.Root, "player:0", "rival:0", anim.Id, session.Assets, []);
            GD.Print($"[capture-moves] capturing {anim.Id}");
            var playTask = player.Play(cue);
            await ToSignal(GetTree().CreateTimer(0.32d), SceneTreeTimer.SignalName.Timeout);
            SaveShot(shotDir, $"{anim.Id}-a.png");
            await ToSignal(GetTree().CreateTimer(0.24d), SceneTreeTimer.SignalName.Timeout);
            SaveShot(shotDir, $"{anim.Id}-b.png");
            await playTask;
        }

        GD.Print($"[capture-moves] done -> {shotDir}");
        GetTree().Quit(0);
    }

    private static bool ContainsStep(AnimationStep root, Func<AnimationStep, bool> predicate) =>
        EnumerateSteps(root).Any(predicate);

    private static IEnumerable<AnimationStep> EnumerateSteps(AnimationStep step)
    {
        yield return step;
        switch (step)
        {
            case SequenceStep sequence:
                foreach (var child in sequence.Steps.SelectMany(EnumerateSteps)) yield return child;
                break;
            case ParallelStep parallel:
                foreach (var child in parallel.Steps.SelectMany(EnumerateSteps)) yield return child;
                break;
            case RepeatStep repeat:
                foreach (var child in EnumerateSteps(repeat.Step)) yield return child;
                break;
            case FeatureGateStep gate:
                foreach (var child in EnumerateSteps(gate.Step)) yield return child;
                if (gate.Fallback is not null) foreach (var child in EnumerateSteps(gate.Fallback)) yield return child;
                break;
            case CalculationSwitchStep sw:
                foreach (var child in sw.Branches.SelectMany(b => EnumerateSteps(b.Step))) yield return child;
                if (sw.Default is not null) foreach (var child in EnumerateSteps(sw.Default)) yield return child;
                break;
        }
    }

    private static bool HasArgument(string name) =>
        OS.GetCmdlineArgs().Concat(OS.GetCmdlineUserArgs()).Any(x => x == name);

    private static string? Argument(string name) =>
        OS.GetCmdlineArgs().Concat(OS.GetCmdlineUserArgs())
            .FirstOrDefault(x => x.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..];
}
