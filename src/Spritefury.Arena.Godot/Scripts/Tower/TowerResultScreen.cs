using Godot;
using Spritefury.Arena.Game.Tower;
using Spritefury.Arena.Godot.UI;

namespace Spritefury.Arena.Godot.Tower;

/// <summary>
/// Presents Tower battle rewards, Training round checkpoints (Next Round vs Cash Out)
/// and final Training summaries.
/// </summary>
public partial class TowerResultScreen : Control
{
    private readonly Label headlineLabel;
    private readonly Label subtitleLabel;
    private readonly VBoxContainer detailsBox;
    private readonly HBoxContainer buttonsRow;
    private Button? defaultFocusButton;

    public TowerResultScreen()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var center = new CenterContainer();
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(center);

        var card = new PanelContainer { CustomMinimumSize = new Vector2(580, 0) };
        card.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.Surface, ArenaTheme.Border, 1, 18, 30, 26));
        center.AddChild(card);

        var col = new VBoxContainer();
        col.AddThemeConstantOverride("separation", 14);
        card.AddChild(col);

        headlineLabel = ArenaTheme.CreateLabel(string.Empty, 28, ArenaTheme.TextPrimary, HorizontalAlignment.Center, wrap: true);
        subtitleLabel = ArenaTheme.CreateLabel(string.Empty, 15, ArenaTheme.TextSecondary, HorizontalAlignment.Center, wrap: true);
        col.AddChild(headlineLabel);
        col.AddChild(subtitleLabel);

        var detailPanel = new PanelContainer();
        detailPanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.SurfaceInset, ArenaTheme.BorderMuted, 1, 12, 16, 14));
        detailsBox = new VBoxContainer();
        detailsBox.AddThemeConstantOverride("separation", 6);
        detailPanel.AddChild(detailsBox);
        col.AddChild(detailPanel);

        buttonsRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        buttonsRow.AddThemeConstantOverride("separation", 12);
        col.AddChild(buttonsRow);
    }

    public event Action? ContinueToHubRequested;

    public event Action? NextBattleRequested;

    public event Action? NextTrainingRoundRequested;

    public event Action? RetireTrainingRequested;

    public void ShowBattleResolution(TowerBattleResolution resolution)
    {
        ClearBoxes();
        headlineLabel.Text = resolution.Outcome switch
        {
            TowerBattleOutcome.Victory => resolution.Run.IsCompleted ? "🏆 ¡Torre completada!" : "⚔️ ¡Combate superado!",
            TowerBattleOutcome.Defeat => "💀 Derrota en la Torre",
            TowerBattleOutcome.Draw => "⚖️ Combate en empate",
            TowerBattleOutcome.Forfeit => "🏳️ Retirada del combate",
            _ => "Resultado de la Torre",
        };
        var floorName = TowerSavedGame.ResolveFloorName(resolution.Run, resolution.Run.Floor);
        var floorPart = string.IsNullOrWhiteSpace(floorName)
            ? $"Planta {resolution.Run.Floor}"
            : $"Planta {resolution.Run.Floor} · {floorName}";
        subtitleLabel.Text = resolution.Run.IsCompleted
            ? "Has conquistado todas las plantas de la Torre de Batalla."
            : resolution.Advanced
                ? $"Avanzas a {floorPart}, Combate {resolution.Run.StepNumber}/{resolution.Run.Configuration.StepsPerFloor}."
                : $"Permaneces en {floorPart}, Combate {resolution.Run.StepNumber}/{resolution.Run.Configuration.StepsPerFloor}.";

        var coinsText = resolution.StreakBonus > 0
            ? $"+{TowerSavedGame.FormatCoins(resolution.CoinsAwarded)} ({resolution.BaseCoins} base + {resolution.StreakBonus} bonus por racha)"
            : $"+{TowerSavedGame.FormatCoins(resolution.CoinsAwarded)}";
        detailsBox.AddChild(ArenaTheme.CreateLabel($"🪙 Recompensa: {coinsText}", 16, ArenaTheme.HpMedium));
        detailsBox.AddChild(ArenaTheme.CreateLabel($"Saldo total: {TowerSavedGame.FormatCoins(resolution.Run.Coins)} · Racha actual: {resolution.Run.CurrentWinStreak}", 14, ArenaTheme.TextPrimary));

        if (resolution.Summary.PlayerParticipants.Count > 0)
        {
            detailsBox.AddChild(ArenaTheme.CreateLabel(
                $"Tu equipo ({TowerSavedGame.FormatTurns(resolution.Summary.TurnCount)}): " + string.Join(" · ",
                    resolution.Summary.PlayerParticipants.Select(p => p.IsDefeated ? $"{p.DisplayName} (KO)" : $"{p.DisplayName} ({p.CurrentHealth}/{p.MaximumHealth})")),
                13,
                ArenaTheme.TextSecondary,
                wrap: true));
        }

        if (resolution.MasteryProgressions.Count > 0)
        {
            BuildMasterySection(resolution.MasteryProgressions);
        }

        if (TowerTrainingService.CanStartTraining(resolution.Run))
        {
            detailsBox.AddChild(ArenaTheme.CreateLabel(
                "💡 Entrenamiento desbloqueado en el mapa: puedes encadenar combates para conseguir monedas y reforzar tu equipo.",
                13,
                ArenaTheme.FocusRing,
                wrap: true));
        }

        if (resolution.Outcome == TowerBattleOutcome.Victory && TowerRunService.CanBeginEncounter(resolution.Run))
        {
            var hubBtn = ArenaTheme.CreateSecondaryButton("Ir a la Torre", 15, new Vector2(180, 48));
            hubBtn.Pressed += () => ContinueToHubRequested?.Invoke();
            buttonsRow.AddChild(hubBtn);

            var nextBattleBtn = ArenaTheme.CreatePrimaryButton("⚔️ Siguiente combate →", 16, new Vector2(240, 48));
            nextBattleBtn.Pressed += () => NextBattleRequested?.Invoke();
            buttonsRow.AddChild(nextBattleBtn);
            defaultFocusButton = nextBattleBtn;
        }
        else
        {
            var continueBtn = ArenaTheme.CreatePrimaryButton("Continuar a la Torre →", 16, new Vector2(220, 48));
            continueBtn.Pressed += () => ContinueToHubRequested?.Invoke();
            buttonsRow.AddChild(continueBtn);
            defaultFocusButton = continueBtn;
        }
    }

    public void ShowTrainingCheckpoint(TowerTrainingResolution resolution)
    {
        ClearBoxes();
        var nextRound = resolution.Session.NextRoundNumber;
        var defeatPayout = TowerTrainingService.GetDefeatPayout(resolution.Bank);

        headlineLabel.Text = $"⚡ Ronda {resolution.Victories}/{TowerTrainingService.MaxVictories} superada";
        subtitleLabel.Text = "Retírate para asegurar el bote o arriesga (si caes, cobras la mitad).";

        detailsBox.AddChild(ArenaTheme.CreateLabel($"🪙 Ganado en esta ronda: +{TowerSavedGame.FormatCoins(resolution.LastReward)}", 15, ArenaTheme.HpHigh));
        detailsBox.AddChild(ArenaTheme.CreateLabel($"💰 Bote acumulado: {TowerSavedGame.FormatCoins(resolution.Bank)}", 18, ArenaTheme.HpMedium));
        detailsBox.AddChild(ArenaTheme.CreateLabel(
            $"Si caes en la ronda {nextRound}, cobrarás la mitad del bote ({TowerSavedGame.FormatCoins(defeatPayout)}).",
            13,
            ArenaTheme.TextSecondary,
            wrap: true));
        detailsBox.AddChild(ArenaTheme.CreateLabel(
            "PS y PP se mantienen entre rondas; la reserva recupera PS cada turno.",
            12,
            ArenaTheme.TextMuted,
            wrap: true));

        if (!resolution.Session.PlayerCarryover.IsEmpty)
        {
            var membersText = string.Join(" · ", resolution.Session.PlayerCarryover.Members.Select(m =>
            {
                var name = TowerSavedGame.ResolveCombatantName(resolution.Run.Session, m.ArchetypeId);
                return m.IsDefeated ? $"{name} (KO)" : $"{name} ({m.CurrentHealth}/{m.MaximumHealth})";
            }));
            detailsBox.AddChild(ArenaTheme.CreateLabel($"Estado del equipo: {membersText}", 13, ArenaTheme.TextPrimary, wrap: true));
        }

        var retireBtn = ArenaTheme.CreateSecondaryButton($"💰 Retirarse (+{resolution.Bank})", 15, new Vector2(200, 48));
        retireBtn.Pressed += () => RetireTrainingRequested?.Invoke();
        buttonsRow.AddChild(retireBtn);

        var nextBtn = ArenaTheme.CreatePrimaryButton($"⚔️ Siguiente ronda ({nextRound}/{TowerTrainingService.MaxVictories})", 15, new Vector2(240, 48));
        nextBtn.Pressed += () => NextTrainingRoundRequested?.Invoke();
        buttonsRow.AddChild(nextBtn);
        defaultFocusButton = nextBtn;
    }

    public void ShowTrainingFinished(TowerTrainingResolution resolution)
    {
        ClearBoxes();
        headlineLabel.Text = resolution.EndReason switch
        {
            TowerTrainingEndReason.Completed => "🏆 ¡Entrenamiento completado!",
            TowerTrainingEndReason.Retired => "💰 Retirada con bote asegurado",
            _ => "⚡ Fin del entrenamiento",
        };
        subtitleLabel.Text = $"Completaste {resolution.Victories} de {TowerTrainingService.MaxVictories} rondas de entrenamiento.";

        detailsBox.AddChild(ArenaTheme.CreateLabel($"🪙 Recompensa cobrada: +{TowerSavedGame.FormatCoins(resolution.CoinsPaid)}", 18, ArenaTheme.HpMedium));
        detailsBox.AddChild(ArenaTheme.CreateLabel($"Saldo total en la Torre: {TowerSavedGame.FormatCoins(resolution.Run.Coins)}", 14, ArenaTheme.TextPrimary));

        var backBtn = ArenaTheme.CreatePrimaryButton("Volver a la Torre →", 16, new Vector2(220, 48));
        backBtn.Pressed += () => ContinueToHubRequested?.Invoke();
        buttonsRow.AddChild(backBtn);
        defaultFocusButton = backBtn;
    }

    public void FocusDefault()
    {
        defaultFocusButton?.GrabFocus();
    }

    private void BuildMasterySection(IReadOnlyList<TowerMasteryProgression> progressions)
    {
        var panel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var hasPotentialRankUp = progressions.Any(p => p.PotentialRankIncreased);
        panel.AddThemeStyleboxOverride(
            "panel",
            ArenaTheme.PanelBox(
                new Color("#14232E"),
                hasPotentialRankUp ? new Color("#8DEEFF") : ArenaTheme.Border,
                hasPotentialRankUp ? 2 : 1,
                10,
                12,
                10));
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 5);
        panel.AddChild(box);

        // Celebrate Potential Rank-ups prominently
        foreach (var p in progressions.Where(x => x.PotentialRankIncreased))
        {
            var bstText = p.BstBonus > 0
                ? $" · BST {p.BaseBst} → {p.EffectiveBst} (+{p.BstBonus})"
                : string.Empty;
            box.AddChild(ArenaTheme.CreateLabel(
                $"🌟 ¡Subida de Potencial! {p.CombatantName}: P{p.PreviousPotentialRank} → P{p.NewPotentialRank}{bstText}",
                15,
                new Color("#8DEEFF"),
                wrap: true));
        }

        // Visual milestone notifications (M3 badge, M5 ring, M7 aura)
        foreach (var p in progressions.Where(x => x.VisualRankIncreased && x.NewVisualRank is 3 or 5 or 7 or 10))
        {
            var milestone = p.NewVisualRank switch
            {
                3 => "insignia M3 en combate",
                5 => "anillo de Maestría en el suelo",
                7 => "aura Pata Negra activada",
                10 => "Maestría máxima M10 (Pata Negra)",
                _ => $"rango visual M{p.NewVisualRank}",
            };
            box.AddChild(ArenaTheme.CreateLabel(
                $"✨ {p.CombatantName} alcanzó M{p.NewVisualRank}: {milestone}.",
                13,
                new Color("#FFF1A8"),
                wrap: true));
        }

        // Mastery points summary for all contributing members
        var summaryParts = progressions.Select(p =>
            $"{p.CombatantName} ({p.NewMasteryPoints} · M{p.NewVisualRank} · P{p.NewPotentialRank})");
        box.AddChild(ArenaTheme.CreateLabel(
            "✨ Maestría +1: " + string.Join(", ", summaryParts),
            13,
            ArenaTheme.TextPrimary,
            wrap: true));

        // Mastery technique unlocks
        foreach (var p in progressions.Where(x => x.HasTechniqueUnlock))
        {
            var unlockText = p.AutoEquipped
                ? $"📘 {p.CombatantName} aprendió automáticamente {p.UnlockedTechniqueName} por Maestría."
                : $"📘 {p.CombatantName} desbloqueó {p.UnlockedTechniqueName} por Maestría (gratis en la Tienda).";
            box.AddChild(ArenaTheme.CreateLabel(unlockText, 13, ArenaTheme.HpHigh, wrap: true));
        }

        detailsBox.AddChild(panel);
    }

    private void ClearBoxes()
    {
        foreach (var child in detailsBox.GetChildren())
        {
            child.QueueFree();
        }

        foreach (var child in buttonsRow.GetChildren())
        {
            child.QueueFree();
        }

        defaultFocusButton = null;
    }
}
