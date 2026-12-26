using Godot;
using Spritefury.Arena.Game.Battle;
using Spritefury.Arena.Game.Tower;
using Spritefury.Arena.Godot.UI;

namespace Spritefury.Arena.Godot.Battle;

/// <summary>
/// Combatant status HUD card: name/level, mastery badge (M3+), affinity chips, animated dynamic-colour HP bar,
/// team pips (alive/fainted/active), stat stage badges and active status token chips.
/// </summary>
public partial class BattleStatusCard : PanelContainer
{
    private readonly Label titleLabel;
    private readonly PanelContainer masteryBadgePanel;
    private readonly Label masteryBadgeLabel;
    private readonly HBoxContainer teamPips = new();
    private readonly HFlowContainer affinitiesRow = new();
    private readonly ProgressBar healthBar;
    private readonly StyleBoxFlat healthFill;
    private readonly Label healthLabel;
    private readonly HFlowContainer badgesRow = new();
    private readonly bool alignRight;

    public BattleStatusCard(bool alignRight = false)
    {
        this.alignRight = alignRight;
        CustomMinimumSize = new Vector2(310, 0);
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(ArenaTheme.SurfaceOverlay, ArenaTheme.Border, 1, 12, 12, 10));

        var root = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        root.AddThemeConstantOverride("separation", 6);
        AddChild(root);

        var header = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        header.AddThemeConstantOverride("separation", 6);
        titleLabel = ArenaTheme.CreateLabel(string.Empty, 18, ArenaTheme.TextPrimary, outline: true);
        titleLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        titleLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        titleLabel.MouseFilter = MouseFilterEnum.Ignore;
        header.AddChild(titleLabel);

        masteryBadgePanel = new PanelContainer
        {
            Visible = false,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        masteryBadgeLabel = ArenaTheme.CreateLabel(string.Empty, 11, new Color("#0D1821"), HorizontalAlignment.Center, outline: false);
        masteryBadgeLabel.MouseFilter = MouseFilterEnum.Ignore;
        masteryBadgePanel.AddChild(masteryBadgeLabel);
        header.AddChild(masteryBadgePanel);

        teamPips.MouseFilter = MouseFilterEnum.Ignore;
        teamPips.Alignment = BoxContainer.AlignmentMode.End;
        teamPips.AddThemeConstantOverride("separation", 4);
        header.AddChild(teamPips);
        root.AddChild(header);

        affinitiesRow.MouseFilter = MouseFilterEnum.Ignore;
        affinitiesRow.AddThemeConstantOverride("h_separation", 6);
        affinitiesRow.AddThemeConstantOverride("v_separation", 4);
        root.AddChild(affinitiesRow);

        healthFill = ArenaTheme.PanelBox(ArenaTheme.HpHigh, Colors.Transparent, 0, 6, 0, 0);
        healthBar = new ProgressBar
        {
            MinValue = 0,
            MaxValue = 100,
            Value = 100,
            ShowPercentage = false,
            CustomMinimumSize = new Vector2(0, 12),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        healthBar.AddThemeStyleboxOverride("background", ArenaTheme.PanelBox(ArenaTheme.HpTrack, ArenaTheme.BorderMuted, 1, 6, 0, 0));
        healthBar.AddThemeStyleboxOverride("fill", healthFill);
        root.AddChild(healthBar);

        healthLabel = ArenaTheme.CreateLabel(
            string.Empty,
            13,
            ArenaTheme.TextSecondary,
            alignRight ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            outline: true);
        healthLabel.MouseFilter = MouseFilterEnum.Ignore;
        root.AddChild(healthLabel);

        badgesRow.MouseFilter = MouseFilterEnum.Ignore;
        badgesRow.AddThemeConstantOverride("h_separation", 5);
        badgesRow.AddThemeConstantOverride("v_separation", 4);
        root.AddChild(badgesRow);
    }

    public ProgressBar HealthBar => healthBar;

    public void UpdateHealthColor(double percent)
    {
        healthFill.BgColor = ArenaTheme.HealthColorForPercent(percent);
    }

    public void Bind(BattleSideScreenState side, TowerMasteryVisualProfile? masteryProfile = null)
    {
        var combatant = side.Active;
        titleLabel.Text = combatant.DisplayTitleText;

        UpdateMasteryBadge(masteryProfile);

        var hpPercent = combatant.DisplayedHealthPercent;
        healthBar.Value = hpPercent;
        UpdateHealthColor(hpPercent);
        healthLabel.Text = combatant.ShowHealthText
            ? $"{combatant.HealthText} ({combatant.HealthPercentText})"
            : combatant.HealthPercentText;

        RebuildTeamPips(side);
        RebuildAffinities(combatant.Affinities);
        RebuildBadges(combatant, side.Tokens);
    }

    private void UpdateMasteryBadge(TowerMasteryVisualProfile? profile)
    {
        if (profile?.ShowsBadge != true)
        {
            masteryBadgePanel.Visible = false;
            return;
        }

        var accent = ArenaTheme.ParsePackColor(profile.AuraColor, new Color("#8DEEFF"));
        var luminance = 0.2126f * accent.R + 0.7152f * accent.G + 0.0722f * accent.B;
        var textColor = luminance >= 0.45f ? new Color("#101D28") : Colors.White;
        var borderColor = luminance >= 0.45f ? accent.Lightened(0.35f) : accent.Lightened(0.45f);

        masteryBadgePanel.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(accent, borderColor, 1, 999, 7, 1));
        masteryBadgeLabel.Text = profile.BadgeText;
        masteryBadgeLabel.AddThemeColorOverride("font_color", textColor);
        masteryBadgePanel.TooltipText = profile.BstBonus > 0
            ? $"Maestría {profile.BadgeText} · Potencial P{profile.PotentialRank} · BST {profile.BaseBst} → {profile.EffectiveBst} (+{profile.BstBonus})"
            : $"Maestría {profile.BadgeText} · Potencial P{profile.PotentialRank}";
        masteryBadgePanel.Visible = true;
    }

    private void RebuildTeamPips(BattleSideScreenState side)
    {
        ClearChildren(teamPips);
        foreach (var member in side.Team)
        {
            var isActive = string.Equals(member.BattleId, side.Active.BattleId, StringComparison.OrdinalIgnoreCase);
            var pip = new PanelContainer
            {
                CustomMinimumSize = new Vector2(isActive ? 12 : 10, isActive ? 12 : 10),
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
                MouseFilter = MouseFilterEnum.Ignore,
                TooltipText = $"{member.DisplayName} ({member.HealthPercentText})",
            };
            var color = member.IsDefeated
                ? new Color("#3A424B")
                : isActive
                    ? ArenaTheme.FocusRing
                    : ArenaTheme.HpHigh;
            pip.AddThemeStyleboxOverride("panel", ArenaTheme.PanelBox(color, ArenaTheme.Border, 1, 999, 0, 0));
            teamPips.AddChild(pip);
        }
    }

    private void RebuildAffinities(IReadOnlyList<BattleAffinityScreenState> affinities)
    {
        ClearChildren(affinitiesRow);
        affinitiesRow.Visible = affinities.Count > 0;
        foreach (var affinity in affinities)
        {
            var accent = ArenaTheme.ParsePackColor(affinity.AccentColor, ArenaTheme.Action);
            var fg = ArenaTheme.ParsePackColor(affinity.ForegroundColor, ArenaTheme.TextPrimary);
            affinitiesRow.AddChild(ArenaTheme.CreateBadge(affinity.DisplayName, accent, fg, 11));
        }
    }

    private void RebuildBadges(BattleCombatantScreenState combatant, IReadOnlyList<BattleScreenToken> sideTokens)
    {
        ClearChildren(badgesRow);
        foreach (var stage in combatant.StatStages)
        {
            var color = stage.Stage > 0 ? new Color("#2E7D66") : new Color("#8B323C");
            badgesRow.AddChild(ArenaTheme.CreateBadge(stage.DisplayText, color, ArenaTheme.TextPrimary, 11));
        }

        foreach (var token in combatant.IsDefeated ? [] : combatant.Tokens)
        {
            var label = FormatToken(token);
            badgesRow.AddChild(ArenaTheme.CreateBadge(label, new Color("#7D5A2E"), ArenaTheme.TextPrimary, 11));
        }

        foreach (var token in sideTokens)
        {
            var label = FormatToken(token);
            badgesRow.AddChild(ArenaTheme.CreateBadge($"Equipo: {label}", new Color("#315D75"), ArenaTheme.TextPrimary, 11));
        }

        badgesRow.Visible = badgesRow.GetChildCount() > 0;
    }

    private static string FormatToken(BattleScreenToken token)
    {
        var text = token.DisplayName;
        if (token.Stacks > 1)
        {
            text += $" ×{token.Stacks}";
        }

        if (token.Duration is > 0)
        {
            text += $" ({token.Duration}t)";
        }

        return text;
    }

    private static void ClearChildren(Node parent)
    {
        foreach (var child in parent.GetChildren())
        {
            child.QueueFree();
        }
    }
}
