using System.Reflection;
using SuppaBattle.Presentation;

namespace Spritefury.Arena.Tests;

public sealed class BattlePresentationTimingsTests
{
    [Theory]
    [InlineData(100, 0, 100, 4000)]
    [InlineData(100, 75, 100, 1000)]
    [InlineData(100, 99, 100, 40)]
    [InlineData(1000, 750, 1000, 1000)]
    [InlineData(50, 50, 100, 0)]
    [InlineData(50, 0, 0, 0)]
    public void Health_animation_duration_scales_with_health_percentage(
        int fromHealth,
        int toHealth,
        int maxHealth,
        int expectedMilliseconds)
    {
        var duration = BattlePresentationTimings.CalculateHealthAnimationDurationMilliseconds(fromHealth, toHealth, maxHealth);

        Assert.Equal(expectedMilliseconds, duration);
    }

    [Fact]
    public void Actor_animation_pause_step_has_no_timeline_duration()
    {
        var duration = StepDurationMilliseconds(new SetActorAnimationPausedStep(ActorAnchor.User, true));

        Assert.Equal(0, duration);
    }

    private static int StepDurationMilliseconds(AnimationStep step)
    {
        var method = typeof(BattlePresentationBuilder)
                         .GetMethod("StepDurationMilliseconds", BindingFlags.NonPublic | BindingFlags.Static)
                     ?? throw new InvalidOperationException("StepDurationMilliseconds was not found.");

        return (int)(method.Invoke(null, [step])
                     ?? throw new InvalidOperationException("StepDurationMilliseconds returned null."));
    }
}
