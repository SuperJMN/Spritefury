using Godot;

namespace Spritefury.Arena.Godot.UI;

/// <summary>Dark sky with colored stars flying towards the viewer.</summary>
public partial class Starfield : Control
{
    private const int StarCount = 260;
    private const float NearDepth = 0.06f;
    private const float MaxFrameSeconds = 0.05f;

    public static readonly Color Sky = new("#070512");

    private static readonly Color[] StarColors =
    [
        new("#FFFFFF"),
        new("#9FD0FF"),
        new("#8F7BFF"),
        new("#FFE04A"),
        new("#FF8A3C"),
        new("#FF5470"),
        new("#5CF0D0"),
    ];

    private readonly Random random = new();
    private readonly Star[] stars = new Star[StarCount];

    public Starfield()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        for (var i = 0; i < stars.Length; i++)
        {
            var depth = NearDepth + (random.NextSingle() * (1f - NearDepth));
            var star = CreateStar(depth);
            stars[i] = star with { Direction = star.Direction * depth };
        }
    }

    /// <summary>Depth covered per second, where 1 is the whole field.</summary>
    public float Speed { get; set; } = 0.18f;

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree())
        {
            return;
        }

        var step = Speed * Math.Min((float)delta, MaxFrameSeconds);
        for (var i = 0; i < stars.Length; i++)
        {
            var depth = stars[i].Depth - step;
            var star = stars[i] with { Depth = depth };
            stars[i] = depth > NearDepth && IsInView(star) ? star : CreateStar(1f);
        }

        QueueRedraw();
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), Sky);
        var center = Size / 2f;
        foreach (var star in stars)
        {
            var closeness = 1f - star.Depth;
            var position = center + (star.Direction * Size / star.Depth);
            var tail = center + (star.Direction * Size / (star.Depth + (Speed * 0.09f)));
            var side = 2f + (closeness * closeness * 6f);
            var color = star.Color with { A = Math.Min(1f, 0.3f + (closeness * 1.1f)) };
            DrawLine(tail, position, color with { A = color.A * 0.35f }, side * 0.7f);
            DrawRect(new Rect2(position - new Vector2(side / 2f, side / 2f), new Vector2(side, side)), color);
        }
    }

    private static bool IsInView(Star star) =>
        Math.Max(Math.Abs(star.Direction.X), Math.Abs(star.Direction.Y)) <= 0.55f * star.Depth;

    private Star CreateStar(float depth) => new(
        new Vector2(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f),
        depth,
        StarColors[random.Next(StarColors.Length)]);

    private readonly record struct Star(Vector2 Direction, float Depth, Color Color);
}
