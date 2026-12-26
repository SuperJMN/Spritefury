using Godot;
using Spritefury.Arena.Godot.UI;

namespace Spritefury.Arena.Godot.Screens;

/// <summary>
/// Startup title: the logo over a starfield while the packs load. It leaves on its own once the game is ready and the
/// logo has been seen; any key or touch leaves as soon as the game is ready.
/// </summary>
public partial class TitleScreen : Control
{
    private const double SlideSeconds = 0.4d;
    private const double MinimumSeconds = 3d;
    private const double FadeSeconds = 0.4d;
    private const float CruiseSpeed = 0.18f;
    private const float WarpSpeed = 1.3f;
    private const float LogoWidthRatio = 0.72f;
    private const float LogoHeightRatio = 0.72f;

    private readonly Starfield starfield = new() { Speed = WarpSpeed };
    private readonly Control logo = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly Control lines = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly TextureRect topLine;
    private readonly TextureRect bottomLine;
    private readonly ColorRect flash;
    private readonly Label loadingLabel;
    private readonly Vector2 logoSize;

    private double elapsed;
    private bool isReady;
    private bool skipRequested;
    private bool isLeaving;

    public TitleScreen()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        AddChild(starfield);

        topLine = CreateLine("res://Assets/logo-sprite.png");
        bottomLine = CreateLine("res://Assets/logo-fury.png");
        logoSize = topLine.Texture.GetSize();
        logo.Size = logoSize;
        logo.PivotOffset = logoSize / 2f;
        lines.PivotOffset = logoSize / 2f;
        lines.AddChild(bottomLine);
        lines.AddChild(topLine);
        logo.AddChild(lines);
        AddChild(logo);

        flash = new ColorRect { Color = Colors.White with { A = 0f }, MouseFilter = MouseFilterEnum.Ignore };
        flash.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(flash);

        loadingLabel = ArenaTheme.CreateLabel("Cargando…", 16, ArenaTheme.TextSecondary, HorizontalAlignment.Center);
        loadingLabel.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomWide);
        loadingLabel.OffsetTop = -56;
        loadingLabel.OffsetBottom = -24;
        loadingLabel.Visible = false;
        AddChild(loadingLabel);
    }

    /// <summary>The game behind the title can be shown.</summary>
    public void MarkReady() => isReady = true;

    public override void _Ready()
    {
        Resized += FitLogo;
        FitLogo();

        topLine.Position = new Vector2(-logoSize.X * 2f, 0f);
        bottomLine.Position = new Vector2(logoSize.X * 2f, 0f);

        var entrance = CreateTween();
        entrance.TweenInterval(0.25d);
        entrance.TweenProperty(topLine, "position:x", 0f, SlideSeconds).SetTrans(Tween.TransitionType.Expo).SetEase(Tween.EaseType.In);
        entrance.Parallel().TweenProperty(bottomLine, "position:x", 0f, SlideSeconds).SetTrans(Tween.TransitionType.Expo).SetEase(Tween.EaseType.In);
        entrance.TweenCallback(Callable.From(Impact));
    }

    public override void _Process(double delta)
    {
        elapsed += delta;
        loadingLabel.Visible = !isReady && elapsed > MinimumSeconds;
        if (isReady && !isLeaving && (skipRequested || elapsed >= MinimumSeconds))
        {
            Leave();
        }
    }

    public override void _Input(InputEvent @event)
    {
        if (@event is InputEventKey or InputEventMouseButton or InputEventScreenTouch or InputEventJoypadButton)
        {
            skipRequested |= @event.IsPressed();
            GetViewport().SetInputAsHandled();
        }
    }

    private static TextureRect CreateLine(string path) => new()
    {
        Texture = GD.Load<Texture2D>(path),
        MouseFilter = MouseFilterEnum.Ignore,
    };

    private void FitLogo()
    {
        var scale = Math.Min(Size.X * LogoWidthRatio / logoSize.X, Size.Y * LogoHeightRatio / logoSize.Y);
        logo.Scale = new Vector2(scale, scale);
        logo.Position = (Size - logoSize) / 2f;
    }

    private void Impact()
    {
        var settle = CreateTween().SetParallel();
        flash.Color = Colors.White with { A = 0.45f };
        settle.TweenProperty(flash, "color:a", 0f, 0.35d);
        settle.TweenProperty(starfield, "Speed", CruiseSpeed, 0.9d).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);

        // The bounce has its own node: FitLogo owns the scale of the logo, which a resize can change meanwhile.
        lines.Scale = Vector2.One * 1.12f;
        settle.TweenProperty(lines, "scale", Vector2.One, 0.45d).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
    }

    private void Leave()
    {
        isLeaving = true;
        var fade = CreateTween();
        fade.TweenProperty(this, "modulate:a", 0f, FadeSeconds);
        fade.TweenCallback(Callable.From(QueueFree));
    }
}
