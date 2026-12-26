using Godot;
using Spritefury.Arena.Game.Packs;
using Spritefury.Arena.Godot.UI;
using SuppaBattle.Content;

namespace Spritefury.Arena.Godot.Screens;

/// <summary>Main menu screen with pack summary and primary entry actions.</summary>
public partial class HomeScreen : Control
{
    private readonly MenuShowcase showcase = new();
    private readonly Label packSummaryLabel;
    private readonly Label statusLabel;
    private readonly Button quickBattleButton;
    private readonly Button towerButton;
    private readonly Button explorerButton;
    private readonly Button settingsButton;
    private readonly Button quitButton;

    public HomeScreen()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        AddChild(showcase);

        var center = new CenterContainer();
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(center);

        var card = new PanelContainer { CustomMinimumSize = new Vector2(480, 0) };
        card.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.Surface, ArenaTheme.Border, 1, 18, 32, 28));
        center.AddChild(card);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 14);
        card.AddChild(column);

        var title = ArenaTheme.CreateLabel("Spritefury", 34, ArenaTheme.TextPrimary, HorizontalAlignment.Center, wrap: true);
        column.AddChild(title);

        packSummaryLabel = ArenaTheme.CreateLabel("Cargando packs…", 14, ArenaTheme.TextSecondary, HorizontalAlignment.Center, wrap: true);
        column.AddChild(packSummaryLabel);

        statusLabel = ArenaTheme.CreateLabel(string.Empty, 14, ArenaTheme.HpMedium, HorizontalAlignment.Center, wrap: true);
        statusLabel.Visible = false;
        column.AddChild(statusLabel);

        var spacer = new Control { CustomMinimumSize = new Vector2(0, 6) };
        column.AddChild(spacer);

        quickBattleButton = ArenaTheme.CreatePrimaryButton("⚔️  Batalla rápida", 20, new Vector2(360, 54));
        quickBattleButton.Pressed += () => QuickBattleRequested?.Invoke();
        column.AddChild(quickBattleButton);

        towerButton = ArenaTheme.CreatePrimaryButton("🏰  Torre de Batalla", 20, new Vector2(360, 54));
        towerButton.Pressed += () => TowerRequested?.Invoke();
        column.AddChild(towerButton);

        explorerButton = ArenaTheme.CreateSecondaryButton("▶  Explorador de animaciones", 18, new Vector2(360, 48));
        explorerButton.Pressed += () => AnimationExplorerRequested?.Invoke();
        column.AddChild(explorerButton);

        settingsButton = ArenaTheme.CreateSecondaryButton("⚙️  Configuración y packs", 18, new Vector2(360, 48));
        settingsButton.Pressed += () => SettingsRequested?.Invoke();
        column.AddChild(settingsButton);

        quitButton = ArenaTheme.CreateSecondaryButton("Salir", 16, new Vector2(360, 42));
        quitButton.Pressed += () => GetTree().Quit();
        column.AddChild(quitButton);
    }

    public event Action? QuickBattleRequested;

    public event Action? TowerRequested;

    public event Action? AnimationExplorerRequested;

    public event Action? SettingsRequested;

    public void BindSession(LoadedPackSession? session, string? errorMessage = null)
    {
        showcase.SetCast(session is { IsPlayable: true } ? session.Combatants : []);

        if (!string.IsNullOrWhiteSpace(errorMessage))
        {
            packSummaryLabel.Text = "No se pudieron cargar los packs";
            statusLabel.Text = errorMessage;
            statusLabel.Visible = true;
            SetPlayable(false);
            return;
        }

        if (session is null)
        {
            packSummaryLabel.Text = "Cargando packs…";
            statusLabel.Visible = false;
            SetPlayable(false);
            return;
        }

        var packCount = session.SourcePacks.Count;
        var packsText = packCount == 1 ? "1 pack" : $"{packCount} packs";
        packSummaryLabel.Text = $"{packsText} · {session.Combatants.Count} combatientes · {session.Techniques.Count} técnicas";

        if (!session.IsPlayable)
        {
            var prioritized = session.ValidationIssues
                .OrderByDescending(x => x.Severity == ContentPackValidationSeverity.Error)
                .Take(3)
                .ToArray();
            var hasUnsupportedSchema = prioritized.Any(x =>
                x.Severity == ContentPackValidationSeverity.Error
                && string.Equals(x.Code, "unsupported-schema-version", StringComparison.Ordinal));
            var heading = hasUnsupportedSchema
                ? "Pack incompatible con esta versión de Arena:"
                : "El pack no es jugable:";
            statusLabel.Text = heading + "\n" + string.Join("\n", prioritized.Select(x => x.Message));
            statusLabel.Visible = true;
            SetPlayable(false);
            return;
        }

        statusLabel.Visible = false;
        SetPlayable(true);
    }

    public void FocusDefault()
    {
        if (!quickBattleButton.Disabled)
        {
            quickBattleButton.GrabFocus();
        }
        else
        {
            settingsButton.GrabFocus();
        }
    }

    private void SetPlayable(bool playable)
    {
        quickBattleButton.Disabled = !playable;
        towerButton.Disabled = !playable;
        explorerButton.Disabled = !playable;
    }
}
