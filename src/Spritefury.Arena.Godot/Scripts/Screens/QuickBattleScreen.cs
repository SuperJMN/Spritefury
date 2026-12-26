using Godot;
using Spritefury.Arena.Game.Battle;
using Spritefury.Arena.Godot.UI;

namespace Spritefury.Arena.Godot.Screens;

/// <summary>Quick battle setup: pick team size format (3 vs 3, 6 vs 6) and proceed to team selection or instant random match.</summary>
public partial class QuickBattleScreen : Control
{
    private readonly HBoxContainer modeButtonsRow = new();
    private readonly List<(QuickBattleMode Mode, Button Button)> modeButtons = [];
    private readonly Label instructionLabel;
    private readonly Button selectTeamButton;
    private readonly Button randomBattleButton;
    private readonly Button backButton;

    public QuickBattleScreen()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var center = new CenterContainer();
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(center);

        var card = new PanelContainer { CustomMinimumSize = new Vector2(580, 0) };
        card.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.Surface, ArenaTheme.Border, 1, 18, 32, 28));
        center.AddChild(card);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 16);
        card.AddChild(column);

        column.AddChild(ArenaTheme.CreateLabel("Batalla rápida", 30, ArenaTheme.TextPrimary, HorizontalAlignment.Center));
        column.AddChild(ArenaTheme.CreateLabel(
            "Elige el formato de combate. Después selecciona tu equipo y Arena generará el rival automáticamente.",
            15,
            ArenaTheme.TextSecondary,
            HorizontalAlignment.Center,
            wrap: true));

        var formatLabel = ArenaTheme.CreateLabel("Formato", 15, ArenaTheme.TextMuted, HorizontalAlignment.Center);
        column.AddChild(formatLabel);

        modeButtonsRow.Alignment = BoxContainer.AlignmentMode.Center;
        modeButtonsRow.AddThemeConstantOverride("separation", 12);
        column.AddChild(modeButtonsRow);

        foreach (var mode in QuickBattleMode.Presets)
        {
            var btn = ArenaTheme.CreateSecondaryButton(mode.Label, 18, new Vector2(150, 48));
            btn.Pressed += () => SelectMode(mode);
            modeButtonsRow.AddChild(btn);
            modeButtons.Add((mode, btn));
        }

        instructionLabel = ArenaTheme.CreateLabel(string.Empty, 15, ArenaTheme.TextSecondary, HorizontalAlignment.Center, wrap: true);
        column.AddChild(instructionLabel);

        var actionsRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        actionsRow.AddThemeConstantOverride("separation", 12);
        column.AddChild(actionsRow);

        backButton = ArenaTheme.CreateSecondaryButton("← Volver", 16, new Vector2(130, 48));
        backButton.Pressed += () => BackRequested?.Invoke();
        actionsRow.AddChild(backButton);

        randomBattleButton = ArenaTheme.CreateAccentButton("🎲 Batalla aleatoria", 16, new Vector2(180, 48));
        randomBattleButton.Pressed += () => RandomBattleRequested?.Invoke(SelectedMode);
        actionsRow.AddChild(randomBattleButton);

        selectTeamButton = ArenaTheme.CreatePrimaryButton("Selección de equipo →", 16, new Vector2(210, 48));
        selectTeamButton.Pressed += () => TeamSelectionRequested?.Invoke(SelectedMode);
        actionsRow.AddChild(selectTeamButton);

        SelectMode(QuickBattleMode.Default);
    }

    public QuickBattleMode SelectedMode { get; private set; } = QuickBattleMode.Default;

    public event Action? BackRequested;

    public event Action<QuickBattleMode>? TeamSelectionRequested;

    public event Action<QuickBattleMode>? RandomBattleRequested;

    public void SelectMode(QuickBattleMode mode)
    {
        SelectedMode = mode;
        instructionLabel.Text = $"Elige exactamente {mode.TeamSize} combatientes. El primero que marques saldrá de titular.";
        foreach (var (item, button) in modeButtons)
        {
            var isSelected = item == mode;
            ArenaTheme.StyleButton(button, isSelected ? ArenaTheme.Primary : ArenaTheme.Secondary, ArenaTheme.TextPrimary, 18);
        }
    }

    public void FocusDefault()
    {
        selectTeamButton.GrabFocus();
    }
}
