using Godot;
using Spritefury.Arena.Game.Tower;
using Spritefury.Arena.Godot.UI;

namespace Spritefury.Arena.Godot.Tower;

/// <summary>Tower entry screen: continue an existing save, start a new run or delete an old save.</summary>
public partial class TowerSaveSelectionScreen : Control
{
    private readonly VBoxContainer savesList;
    private readonly Button newGameButton;
    private readonly Button backButton;
    private readonly List<Button> saveButtons = [];
    private string? pendingDeleteId;

    public TowerSaveSelectionScreen()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var margin = new MarginContainer();
        margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 28);
        margin.AddThemeConstantOverride("margin_right", 28);
        margin.AddThemeConstantOverride("margin_top", 22);
        margin.AddThemeConstantOverride("margin_bottom", 22);
        AddChild(margin);

        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 14);
        margin.AddChild(root);

        // Header
        var headerPanel = new PanelContainer();
        headerPanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.Surface, ArenaTheme.Border, 1, 14, 20, 16));
        root.AddChild(headerPanel);

        var headerRow = new HBoxContainer();
        headerRow.AddThemeConstantOverride("separation", 12);
        headerPanel.AddChild(headerRow);

        var titleCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        titleCol.AddThemeConstantOverride("separation", 3);
        titleCol.AddChild(ArenaTheme.CreateLabel("🏰 Torre de Batalla", 28, ArenaTheme.TextPrimary));
        titleCol.AddChild(ArenaTheme.CreateLabel(
            "Escala las 20 plantas, gana monedas, mejora tu equipo y recluta rivales vencidos.",
            14,
            ArenaTheme.TextSecondary,
            wrap: true));
        headerRow.AddChild(titleCol);

        backButton = ArenaTheme.CreateSecondaryButton("← Volver", 15, new Vector2(120, 44));
        backButton.Pressed += () => BackRequested?.Invoke();
        headerRow.AddChild(backButton);

        newGameButton = ArenaTheme.CreatePrimaryButton("+ Nueva partida", 16, new Vector2(180, 44));
        newGameButton.Pressed += () => NewGameRequested?.Invoke();
        headerRow.AddChild(newGameButton);

        // Saves container
        var listPanel = new PanelContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        listPanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.Surface, ArenaTheme.BorderMuted, 1, 14, 16, 16));
        root.AddChild(listPanel);

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true,
        };
        listPanel.AddChild(scroll);

        savesList = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        savesList.AddThemeConstantOverride("separation", 10);
        scroll.AddChild(savesList);
    }

    public event Action? BackRequested;

    public event Action? NewGameRequested;

    public event Action<TowerSavedGame>? ContinueRequested;

    public event Action<TowerSavedGame>? DeleteRequested;

    public void BindSaves(IReadOnlyList<TowerSavedGame> saves)
    {
        pendingDeleteId = null;
        RebuildList(saves);
    }

    public void FocusDefault()
    {
        var first = saveButtons.FirstOrDefault(b => !b.Disabled && IsInstanceValid(b));
        if (first is not null)
        {
            first.GrabFocus();
        }
        else
        {
            newGameButton.GrabFocus();
        }
    }

    private void RebuildList(IReadOnlyList<TowerSavedGame> saves)
    {
        saveButtons.Clear();
        foreach (var child in savesList.GetChildren())
        {
            child.QueueFree();
        }

        if (saves.Count == 0)
        {
            var pad = new MarginContainer();
            pad.AddThemeConstantOverride("margin_top", 48);
            pad.AddChild(ArenaTheme.CreateLabel(
                "Todavía no tienes partidas guardadas de la Torre.\nPulsa «Nueva partida» para elegir tu equipo inicial de 3 combatientes.",
                16,
                ArenaTheme.TextSecondary,
                HorizontalAlignment.Center,
                wrap: true));
            savesList.AddChild(pad);
            return;
        }

        foreach (var save in saves)
        {
            var card = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            card.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.SurfaceInset, ArenaTheme.Border, 1, 12, 16, 14));
            savesList.AddChild(card);

            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 14);
            card.AddChild(row);

            // Team icons strip
            var iconsRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
            iconsRow.AddThemeConstantOverride("separation", 6);
            if (save.IsAvailable)
            {
                foreach (var member in save.Run.PlayerTeam.Members)
                {
                    var opt = save.Run.Session.Combatants.FirstOrDefault(c => string.Equals(c.Id, member.ArchetypeId, StringComparison.OrdinalIgnoreCase));
                    var tex = ArenaTheme.LoadTrimmedIcon(opt?.IconPreview?.SourcePath ?? opt?.AssetPreviews.FirstOrDefault()?.SourcePath);
                    iconsRow.AddChild(new TextureRect
                    {
                        Texture = tex,
                        CustomMinimumSize = new Vector2(44, 44),
                        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                        TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
                    });
                }
            }

            row.AddChild(iconsRow);

            var info = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            info.AddThemeConstantOverride("separation", 4);
            var titleRow = new HBoxContainer();
            titleRow.AddThemeConstantOverride("separation", 8);
            titleRow.AddChild(ArenaTheme.CreateLabel(save.Title, 19, ArenaTheme.TextPrimary));
            titleRow.AddChild(ArenaTheme.CreateBadge(save.Difficulty.Label, ArenaTheme.Action, ArenaTheme.TextPrimary, 12));
            info.AddChild(titleRow);

            info.AddChild(ArenaTheme.CreateLabel(save.ProgressText, 14, save.IsAvailable ? ArenaTheme.FocusRing : ArenaTheme.HpLow, wrap: true));
            info.AddChild(ArenaTheme.CreateLabel($"Equipo: {save.RosterText}", 13, ArenaTheme.TextSecondary, wrap: true));
            info.AddChild(ArenaTheme.CreateLabel($"Última jugada: {save.LastPlayedAt.ToLocalTime():dd/MM/yyyy HH:mm}", 12, ArenaTheme.TextMuted));
            row.AddChild(info);

            var actions = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
            actions.AddThemeConstantOverride("separation", 8);
            row.AddChild(actions);

            var isConfirmingDelete = string.Equals(pendingDeleteId, save.Id, StringComparison.Ordinal);
            var deleteBtn = ArenaTheme.CreateDestructiveButton(isConfirmingDelete ? "¿Confirmar borrado?" : "Eliminar", 14, new Vector2(isConfirmingDelete ? 165 : 100, 42));
            deleteBtn.Pressed += () =>
            {
                if (string.Equals(pendingDeleteId, save.Id, StringComparison.Ordinal))
                {
                    pendingDeleteId = null;
                    DeleteRequested?.Invoke(save);
                }
                else
                {
                    pendingDeleteId = save.Id;
                    RebuildList(saves);
                }
            };
            actions.AddChild(deleteBtn);

            var continueBtn = ArenaTheme.CreatePrimaryButton("Continuar →", 15, new Vector2(145, 42));
            continueBtn.Disabled = !save.IsAvailable;
            continueBtn.Pressed += () => ContinueRequested?.Invoke(save);
            actions.AddChild(continueBtn);
            saveButtons.Add(continueBtn);
        }
    }
}
