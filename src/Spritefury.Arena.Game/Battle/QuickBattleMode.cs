namespace Spritefury.Arena.Game.Battle;

public sealed record QuickBattleMode(int TeamSize)
{
    public string Label => $"{TeamSize} vs {TeamSize}";

    public static QuickBattleMode ThreeVsThree { get; } = new(3);

    public static QuickBattleMode SixVsSix { get; } = new(6);

    public static QuickBattleMode Default => ThreeVsThree;

    public static IReadOnlyList<QuickBattleMode> Presets { get; } =
    [
        ThreeVsThree,
        SixVsSix,
    ];
}
