using Godot;
using Spritefury.Arena.Game.Tower;
using Spritefury.Arena.Godot.Rendering;

namespace Spritefury.Arena.Godot.Battle;

public sealed record ActorLayoutProfile(
    float CenterX,
    float GroundY,
    float PixelScale,
    float MinHeight,
    float MaxWidth,
    float MaxHeight,
    float FallbackWidth,
    float FallbackHeight)
{
    // Same numbers as BattleActorSpriteLayoutProfile in the Avalonia host.
    public static ActorLayoutProfile Enemy { get; } = new(605f, 244f, 3.2f, 96f, 280f, 240f, 210f, 170f);

    public static ActorLayoutProfile Player { get; } = new(216f, 416f, 3.45f, 108f, 320f, 260f, 260f, 188f);
}

public partial class ActorNode : Node2D
{
    private const string EffectShader = """
        shader_type canvas_item;
        uniform vec4 tint_color : source_color = vec4(1.0);
        uniform float tint_amount = 0.0;
        uniform vec4 flash_color : source_color = vec4(1.0);
        uniform float flash_amount = 0.0;
        void fragment()
        {
            vec4 c = COLOR;
            // Matches SkiaEffectRuntime.CreateTintFilter (multiplicative color matrix)
            c.rgb *= mix(vec3(1.0), tint_color.rgb, tint_amount);
            // Matches SkiaEffectRuntime.CreateFlashFilter (interpolating toward flash color)
            c.rgb = mix(c.rgb, flash_color.rgb, flash_amount);
            COLOR = c;
        }
        """;

    private static Shader? sharedShader;

    public static void ClearCache()
    {
        sharedShader = null;
        MasteryAuraNode.ClearCache();
    }

    private readonly ActorLayoutProfile profile;
    private readonly MasteryRingNode masteryRing = new();
    private readonly PackSprite sprite = new();
    private readonly MasteryAuraNode masteryAura;
    private readonly ShaderMaterial material;
    private TowerMasteryVisualProfile? masteryProfile;
    private MasteryFeedbackLevel masteryFeedbackLevel = MasteryFeedbackLevel.Standard;
    private string? assetKey;
    private Vector2 offset;
    private Vector2 actorScale = Vector2.One;
    private float rotationDegrees;
    private float opacity = 1f;

    public ActorNode(ActorLayoutProfile profile, bool isPlayerSide)
    {
        this.profile = profile;
        IsPlayerSide = isPlayerSide;
        sharedShader ??= new Shader { Code = EffectShader };
        material = new ShaderMaterial { Shader = sharedShader };
        sprite.Material = material;
        masteryAura = new MasteryAuraNode(sprite);
        AddChild(masteryRing);
        AddChild(masteryAura);
        AddChild(sprite);
        Layout(null);
    }

    public event Action? TransformChanged;

    public bool IsPlayerSide { get; }

    public Vector2 BaseCenter { get; private set; }

    public Vector2 BoxSize { get; private set; }

    /// <summary>Base actor rect without render offset (used for step anchors).</summary>
    public Rect2 HostRect => new(BaseCenter - BoxSize / 2f, BoxSize);

    /// <summary>Current actor rect including render offset (used for persistent visual attachments).</summary>
    public Rect2 CurrentHostRect => new(BaseCenter + offset - BoxSize / 2f, BoxSize);

    public Vector2 Offset
    {
        get => offset;
        set
        {
            offset = value;
            Position = BaseCenter + offset;
            TransformChanged?.Invoke();
        }
    }

    public Vector2 ActorScale
    {
        get => actorScale;
        set
        {
            actorScale = value;
            Scale = value;
            TransformChanged?.Invoke();
        }
    }

    public float ActorRotation
    {
        get => rotationDegrees;
        set
        {
            rotationDegrees = value;
            RotationDegrees = value;
            TransformChanged?.Invoke();
        }
    }

    public float Opacity
    {
        get => opacity;
        set
        {
            opacity = Math.Clamp(value, 0f, 1f);
            Modulate = new Color(1, 1, 1, opacity);
        }
    }

    public float BottomClipPixels
    {
        get => sprite.BottomClipPixels;
        set
        {
            sprite.BottomClipPixels = value;
            SyncMasteryVisuals();
        }
    }

    public bool AnimationPaused
    {
        get => sprite.Paused;
        set => sprite.Paused = value;
    }

    public void SetMasteryProfile(TowerMasteryVisualProfile? visualProfile, MasteryFeedbackLevel feedbackLevel)
    {
        masteryProfile = visualProfile;
        masteryFeedbackLevel = feedbackLevel;
        SyncMasteryVisuals();
    }

    public void SetMasteryFeedbackLevel(MasteryFeedbackLevel feedbackLevel)
    {
        masteryFeedbackLevel = feedbackLevel;
        SyncMasteryVisuals();
    }

    public void SetAsset(string? path, bool animated)
    {
        var key = $"{path}|{animated}";
        if (key == assetKey)
        {
            return;
        }

        assetKey = key;
        var clip = SpriteAssets.Load(path, animated);
        sprite.Clip = clip;
        Layout(clip);
    }

    public void SetFlash(Color color, float amount)
    {
        material.SetShaderParameter("flash_color", color);
        material.SetShaderParameter("flash_amount", Math.Clamp(amount, 0f, 1f));
    }

    public void SetTint(Color color, float amount)
    {
        material.SetShaderParameter("tint_color", color);
        material.SetShaderParameter("tint_amount", Math.Clamp(amount, 0f, 1f));
    }

    public void ResetVisual()
    {
        offset = Vector2.Zero;
        Position = BaseCenter;
        actorScale = Vector2.One;
        Scale = Vector2.One;
        rotationDegrees = 0f;
        RotationDegrees = 0f;
        BottomClipPixels = 0f;
        Opacity = 1f;
        Visible = true;
        SetFlash(Colors.White, 0f);
        SetTint(Colors.White, 0f);
        TransformChanged?.Invoke();
    }

    private void Layout(SpriteClip? clip)
    {
        var width = profile.FallbackWidth;
        var height = profile.FallbackHeight;
        if (clip is { Footprint: { X: > 0, Y: > 0 } natural })
        {
            var scale = Math.Max(profile.PixelScale, profile.MinHeight / natural.Y);
            scale = Math.Min(scale, profile.MaxHeight / natural.Y);
            scale = Math.Min(scale, profile.MaxWidth / natural.X);
            width = natural.X * scale;
            height = natural.Y * scale;
        }

        BoxSize = new Vector2(width, height);
        BaseCenter = new Vector2(profile.CenterX, profile.GroundY - height / 2f);
        sprite.BoxSize = BoxSize;
        sprite.QueueRedraw();
        SyncMasteryVisuals();
        Position = BaseCenter + offset;
        TransformChanged?.Invoke();
    }

    private void SyncMasteryVisuals()
    {
        masteryRing.Configure(masteryProfile, masteryFeedbackLevel, BoxSize, sprite.BottomClipPixels);
        masteryAura.Configure(masteryProfile, masteryFeedbackLevel);
    }
}
