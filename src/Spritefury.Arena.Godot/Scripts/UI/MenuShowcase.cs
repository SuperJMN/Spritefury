using Godot;
using Spritefury.Arena.Game.Packs;
using Spritefury.Arena.Godot.Rendering;

namespace Spritefury.Arena.Godot.UI;

/// <summary>
/// Starfield backdrop that loops short action-movie shots of random combatants of the loaded packs: crash zooms, slow
/// push-ins, whip pans and face-offs with lens flares and camera shake.
/// </summary>
public partial class MenuShowcase : Control
{
    private const double FirstPauseSeconds = 2.5d;
    private const double PauseSeconds = 0.8d;
    private static readonly TimeSpan MaxReadWait = TimeSpan.FromSeconds(2);
    private const double RevealSeconds = 0.5d;
    private const double ExitSeconds = 0.3d;
    private const float DesignHeight = 720f;
    private const float SideX = 440f;
    private const float FloorY = 30f;
    private const float ShakePixels = 26f;
    private const float ShakeDecayPerSecond = 2.4f;

    private static readonly Vector2 ActorBox = new(330f, 400f);
    private static readonly Color Silhouette = new(0.03f, 0.03f, 0.08f);
    private static readonly Color WarmLight = new("#FF8A3C");
    private static readonly Color CoolLight = new("#2FB6D8");

    private readonly Random random = new();
    private readonly GradientTexture2D lightTexture = CreateLightTexture();
    private readonly CanvasItemMaterial additive = new() { BlendMode = CanvasItemMaterial.BlendModeEnum.Add };
    private readonly Queue<CombatantAssetPreview> upcoming = new();

    private IReadOnlyList<CombatantAssetPreview> cast = [];
    private CombatantAssetPreview? lastPreview;
    private Node2D? stage;
    private Tween? shot;
    private Shot? nextShot;
    private Task<SpriteClip[]>? nextClips;
    private double pause = FirstPauseSeconds;
    private float shake;

    public MenuShowcase()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        ClipContents = true;
        AddChild(new Starfield { Speed = 0.3f });
    }

    /// <summary>Replaces the combatants that can appear and drops the shot in progress, whose sprites may be gone.</summary>
    public void SetCast(IEnumerable<CombatantOption> combatants)
    {
        // The first preview is the front view or the portrait, whichever the pack has.
        cast = combatants
            .Select(combatant => combatant.AssetPreviews.FirstOrDefault())
            .OfType<CombatantAssetPreview>()
            .Where(preview => preview.IsAnimated)
            .ToArray();
        upcoming.Clear();
        nextClips = null;
        Cut(FirstPauseSeconds);
    }

    /// <summary>Does not let the engine shut down while a sprite is being read.</summary>
    public override void _ExitTree() => nextClips?.Wait(MaxReadWait);

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree())
        {
            if (stage is not null)
            {
                Cut(PauseSeconds);
            }

            return;
        }

        if (stage is not null)
        {
            shake = Math.Max(0f, shake - (ShakeDecayPerSecond * (float)delta));
            var reach = shake * shake * ShakePixels;
            stage.Position = (Size / 2f) + new Vector2(Jitter() * reach, Jitter() * reach);
            stage.RotationDegrees = Jitter() * shake * shake * 1.5f;
            return;
        }

        pause -= delta;
        if (cast.Count == 0)
        {
            return;
        }

        nextClips ??= PrepareNextShot();
        if (pause > 0d || !nextClips.IsCompleted)
        {
            return;
        }

        var clips = nextClips.Result;
        nextClips = null;
        if (clips.Length < nextShot!.Actors)
        {
            // A sprite could not be read: try again with the next combatants.
            pause = PauseSeconds;
            return;
        }

        Play(nextShot, clips);
    }

    /// <summary>Picks a shot other than the last one and reads its sprites in the background, so that the stars never stutter.</summary>
    private Task<SpriteClip[]> PrepareNextShot()
    {
        Shot[] shots =
        [
            new("push-in", 1, PushIn),
            new("crash-zoom", 1, CrashZoom),
            new("whip-pan", 1, WhipPan),
            new("face-off", 2, FaceOff),
        ];
        var candidates = shots.Where(shot => shot.Actors <= cast.Count && shot.Name != nextShot?.Name).ToArray();
        nextShot = candidates[random.Next(candidates.Length)];

        var paths = Enumerable.Range(0, nextShot.Actors).Select(_ => NextPreview().SourcePath).ToArray();
        return Task.Run(() => paths.Select(path => SpriteAssets.Read(path, animated: true)).OfType<SpriteClip>().ToArray());
    }

    private void Play(Shot next, SpriteClip[] clips)
    {
        stage = new Node2D { Position = Size / 2f, Scale = Vector2.One * (Size.Y / DesignHeight) };
        // The loop never ends: free the textures of each shot with it instead of leaving them to the garbage collector.
        stage.TreeExited += () =>
        {
            foreach (var texture in clips.SelectMany(clip => clip.Textures))
            {
                texture.Dispose();
            }
        };
        AddChild(stage);

        shot = CreateTween();
        next.Direct(shot, clips);
        shot.TweenCallback(Callable.From(() => Cut(PauseSeconds)));
    }

    /// <summary>A backlit silhouette lights up while the camera creeps towards it.</summary>
    private void PushIn(Tween tween, SpriteClip[] clips)
    {
        var side = RandomSide();
        var actor = AddActor(clips[0], side);
        actor.Position = new Vector2(side * SideX, FloorY);
        actor.Scale = Vector2.One * 0.85f;
        actor.RotationDegrees = side * 5f;
        var sprite = actor.Sprite;
        actor.Modulate = Colors.White with { A = 0f };
        sprite.Modulate = Silhouette;

        tween.Parallel().TweenProperty(actor, "modulate:a", 1f, RevealSeconds);
        tween.Parallel().TweenProperty(actor, "scale", Vector2.One * 1.3f, 4d);
        tween.Parallel().TweenProperty(actor, "rotation_degrees", side * -3f, 4d);
        tween.Parallel().TweenProperty(sprite, "modulate", Colors.White, 0.35d).SetDelay(1.1d);
        tween.Parallel().TweenCallback(Callable.From(() => Shake(0.7f))).SetDelay(1.1d);
        FlyPastCamera(tween, actor);
    }

    /// <summary>The combatant rushes in from the distance, stops dead in front of the camera and drifts in slow motion.</summary>
    private void CrashZoom(Tween tween, SpriteClip[] clips)
    {
        var side = RandomSide();
        var actor = AddActor(clips[0], side);
        actor.Position = new Vector2(side * 300f, -60f);
        actor.Scale = Vector2.One * 0.02f;
        actor.RotationDegrees = side * -25f;

        tween.TweenProperty(actor, "scale", Vector2.One * 1.15f, 0.4d).SetTrans(Tween.TransitionType.Expo).SetEase(Tween.EaseType.In);
        tween.Parallel().TweenProperty(actor, "position", new Vector2(side * SideX, FloorY), 0.4d)
            .SetTrans(Tween.TransitionType.Expo).SetEase(Tween.EaseType.In);
        tween.Parallel().TweenProperty(actor, "rotation_degrees", side * 4f, 0.4d);
        tween.TweenCallback(Callable.From(() => Shake(1f)));
        tween.TweenProperty(actor, "scale", Vector2.One * 1.32f, 3d);
        tween.Parallel().TweenProperty(actor, "rotation_degrees", side * -2f, 3d);
        FlyPastCamera(tween, actor);
    }

    /// <summary>Speed ramp: slow on one side of the menu, a whip behind it and slow again on the other.</summary>
    private void WhipPan(Tween tween, SpriteClip[] clips)
    {
        var side = RandomSide();
        var actor = AddActor(clips[0], side);
        actor.Position = new Vector2(side * 1000f, FloorY);
        actor.Scale = Vector2.One * 1.1f;
        actor.RotationDegrees = side * -6f;

        tween.TweenProperty(actor, "position:x", side * (SideX + 30f), 0.3d).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        tween.TweenProperty(actor, "position:x", side * (SideX - 30f), 1.8d);
        tween.Parallel().TweenProperty(actor, "scale", Vector2.One * 1.22f, 1.8d);
        tween.TweenProperty(actor, "position:x", side * -(SideX - 30f), 0.28d).SetTrans(Tween.TransitionType.Sine);
        tween.Parallel().TweenProperty(actor, "rotation_degrees", side * 6f, 0.28d);
        tween.TweenCallback(Callable.From(() =>
        {
            actor.Face(-side);
            Shake(0.8f);
        }));
        tween.TweenProperty(actor, "position:x", side * -(SideX + 20f), 1.8d);
        tween.Parallel().TweenProperty(actor, "scale", Vector2.One * 1.36f, 1.8d);
        FlyPastCamera(tween, actor);
    }

    /// <summary>Two combatants stare at each other across the menu.</summary>
    private void FaceOff(Tween tween, SpriteClip[] clips)
    {
        foreach (var (clip, side) in new[] { (clips[0], -1f), (clips[1], 1f) })
        {
            var actor = AddActor(clip, side);
            actor.Position = new Vector2(side * 1000f, FloorY);
            tween.Parallel().TweenProperty(actor, "position:x", side * (SideX + 40f), 0.35d)
                .SetTrans(Tween.TransitionType.Expo).SetEase(Tween.EaseType.Out);
            tween.Parallel().TweenProperty(actor, "position:x", side * (SideX - 25f), 3.4d).SetDelay(0.35d);
            tween.Parallel().TweenProperty(actor, "scale", Vector2.One * 1.25f, 3.4d).SetDelay(0.35d);
            tween.Parallel().TweenProperty(actor, "position:x", side * 1100f, ExitSeconds)
                .SetTrans(Tween.TransitionType.Expo).SetEase(Tween.EaseType.In).SetDelay(3.75d);
        }

        tween.Parallel().TweenCallback(Callable.From(() => Shake(0.9f))).SetDelay(0.3d);
    }

    private static void FlyPastCamera(Tween tween, Actor actor)
    {
        tween.TweenProperty(actor, "scale", Vector2.One * 3.6f, ExitSeconds).SetTrans(Tween.TransitionType.Expo).SetEase(Tween.EaseType.In);
        tween.Parallel().TweenProperty(actor, "modulate:a", 0f, ExitSeconds).SetEase(Tween.EaseType.In);
    }

    /// <summary>Adds a combatant to the stage, looking at the menu from the given side.</summary>
    private Actor AddActor(SpriteClip clip, float side)
    {
        var actor = new Actor(
            clip,
            CreateLight(CoolLight with { A = 0.5f }, new Vector2(2.6f, 2.6f)),
            CreateLight(WarmLight with { A = 0.85f }, new Vector2(4f, 0.06f)));
        actor.Face(side);
        stage!.AddChild(actor);
        return actor;
    }

    private CombatantAssetPreview NextPreview()
    {
        if (upcoming.Count == 0)
        {
            var order = cast.ToArray();
            random.Shuffle(order);
            if (order[0] == lastPreview)
            {
                (order[0], order[^1]) = (order[^1], order[0]);
            }

            foreach (var preview in order)
            {
                upcoming.Enqueue(preview);
            }
        }

        lastPreview = upcoming.Dequeue();
        return lastPreview;
    }

    private void Cut(double nextPause)
    {
        shot?.Kill();
        shot = null;
        stage?.QueueFree();
        stage = null;
        shake = 0f;
        pause = nextPause;
    }

    private void Shake(float strength) => shake = Math.Max(shake, strength);

    private float Jitter() => (random.NextSingle() * 2f) - 1f;

    private float RandomSide() => random.Next(2) == 0 ? -1f : 1f;

    private Sprite2D CreateLight(Color color, Vector2 scale) => new()
    {
        Texture = lightTexture,
        Material = additive,
        Modulate = color,
        Scale = scale,
        TextureFilter = TextureFilterEnum.Linear,
    };

    private static GradientTexture2D CreateLightTexture() => new()
    {
        Width = 256,
        Height = 256,
        Fill = GradientTexture2D.FillEnum.Radial,
        FillFrom = new Vector2(0.5f, 0.5f),
        FillTo = new Vector2(1f, 0.5f),
        Gradient = new Gradient
        {
            Offsets = [0f, 0.35f, 1f],
            Colors = [Colors.White, Colors.White with { A = 0.35f }, Colors.White with { A = 0f }],
        },
    };

    /// <summary>A camera move and how many combatants it needs.</summary>
    private sealed record Shot(string Name, int Actors, Action<Tween, SpriteClip[]> Direct);

    /// <summary>A combatant with its back light and the lens flare that crosses it.</summary>
    private sealed partial class Actor : Node2D
    {
        public Actor(SpriteClip clip, Sprite2D backLight, Sprite2D flare)
        {
            Sprite = new PackSprite { Clip = clip, BoxSize = ActorBox };
            flare.Position = new Vector2(0f, -ActorBox.Y * 0.3f);
            AddChild(backLight);
            AddChild(Sprite);
            AddChild(flare);
        }

        public PackSprite Sprite { get; }

        /// <summary>Sprites are drawn looking left, so the ones on the left are mirrored to look at the centre.</summary>
        public void Face(float side) => Sprite.Scale = new Vector2(side < 0f ? -1f : 1f, 1f);
    }
}
