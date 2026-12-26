namespace Spritefury.Arena.Game.Battle;

public static class BattlePresentationTimings
{
    public const int EventDelayMilliseconds = 1000;
    public const int IntroDelayMilliseconds = 400;
    public const int PostAnimationDelayMilliseconds = 500;
    public const int FullHealthAnimationDurationMilliseconds = 4000;

    public static int CalculateHealthAnimationDurationMilliseconds(int fromHealth, int toHealth, int maxHealth)
    {
        if (maxHealth <= 0)
        {
            return 0;
        }

        var healthDelta = Math.Abs(fromHealth - toHealth);
        if (healthDelta == 0)
        {
            return 0;
        }

        return (int)Math.Round(healthDelta * FullHealthAnimationDurationMilliseconds / (double)maxHealth);
    }
}
