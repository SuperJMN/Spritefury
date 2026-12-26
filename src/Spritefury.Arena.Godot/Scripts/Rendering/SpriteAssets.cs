using System.Text.Json;
using Godot;

namespace Spritefury.Arena.Godot.Rendering;

/// <summary>Frames of a pack sprite: a static image, a GIF or an atlas with a sidecar JSON.</summary>
public sealed class SpriteClip
{
    public required Texture2D[] Textures { get; init; }

    public required Rect2[] Regions { get; init; }

    public required double[] DelaysSeconds { get; init; }

    public required Vector2 FrameSize { get; init; }

    /// <summary>Natural pixel size used to lay actors out on the stage.</summary>
    public required Vector2 Footprint { get; init; }

    public int FrameCount => Regions.Length;

    public Texture2D TextureAt(int frame) => Textures.Length == 1 ? Textures[0] : Textures[frame];
}

public static class SpriteAssets
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly Dictionary<(string Path, bool Animated), SpriteClip?> Cache = new();

    public static SpriteClip? Load(string? sourcePath, bool animated)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
        {
            return null;
        }

        var key = (sourcePath, animated);
        if (Cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var clip = Read(sourcePath, animated);
        Cache[key] = clip;
        return clip;
    }

    /// <summary>Reads a sprite without keeping it, for one that is shown once.</summary>
    public static SpriteClip? Read(string sourcePath, bool animated)
    {
        if (!File.Exists(sourcePath))
        {
            return null;
        }

        try
        {
            return (animated ? LoadAtlas(sourcePath) : null)
                   ?? (IsGif(sourcePath) ? LoadGif(sourcePath, animated) : LoadStatic(sourcePath));
        }
        catch (Exception exception)
        {
            GD.PushWarning($"Could not load sprite '{sourcePath}': {exception.Message}");
            return null;
        }
    }

    public static void ClearCache() => Cache.Clear();

    private static bool IsGif(string path) =>
        string.Equals(Path.GetExtension(path), ".gif", StringComparison.OrdinalIgnoreCase);

    private static SpriteClip? LoadAtlas(string sourcePath)
    {
        var metadataPath = Path.Combine(
            Path.GetDirectoryName(sourcePath) ?? string.Empty,
            $"{Path.GetFileNameWithoutExtension(sourcePath)}.json");
        if (!File.Exists(metadataPath))
        {
            return null;
        }

        var metadata = JsonSerializer.Deserialize<AtlasMetadata>(File.ReadAllText(metadataPath), JsonOptions);
        if (metadata is null)
        {
            return null;
        }

        var texture = LoadTexture(sourcePath);
        if (texture is null)
        {
            return null;
        }

        Rect2[] regions;
        double[] delays;
        if (metadata.Frames is { Count: > 0 } frames)
        {
            regions = frames.Select(f => new Rect2(f.X, f.Y, f.Width, f.Height)).ToArray();
            delays = frames.Select(f => Delay(f.DurationMs)).ToArray();
        }
        else
        {
            if (metadata.FrameWidth <= 0 || metadata.FrameHeight <= 0 || metadata.Columns <= 0 || metadata.FrameCount <= 0)
            {
                return null;
            }

            regions = new Rect2[metadata.FrameCount];
            delays = new double[metadata.FrameCount];
            for (var i = 0; i < metadata.FrameCount; i++)
            {
                regions[i] = new Rect2(
                    i % metadata.Columns * metadata.FrameWidth,
                    i / metadata.Columns * metadata.FrameHeight,
                    metadata.FrameWidth,
                    metadata.FrameHeight);
                var duration = metadata.DurationsMs is { } all && i < all.Count
                    ? all[i]
                    : metadata.DurationOverrides is { } overrides && overrides.TryGetValue(i, out var custom)
                        ? custom
                        : metadata.DefaultDurationMs;
                delays[i] = Delay(duration);
            }
        }

        var frameSize = new Vector2(regions.Max(r => r.Size.X), regions.Max(r => r.Size.Y));
        return new SpriteClip
        {
            Textures = [texture],
            Regions = regions,
            DelaysSeconds = delays,
            FrameSize = frameSize,
            Footprint = frameSize,
        };
    }

    private static SpriteClip? LoadStatic(string sourcePath)
    {
        var image = Image.LoadFromFile(sourcePath);
        if (image is null || image.IsEmpty())
        {
            return null;
        }

        var size = new Vector2(image.GetWidth(), image.GetHeight());
        var used = image.GetUsedRect();
        return new SpriteClip
        {
            Textures = [ImageTexture.CreateFromImage(image)],
            Regions = [new Rect2(Vector2.Zero, size)],
            DelaysSeconds = [0.1d],
            FrameSize = size,
            Footprint = used.Size.X > 0 && used.Size.Y > 0 ? used.Size : size,
        };
    }

    private static SpriteClip LoadGif(string sourcePath, bool animated)
    {
        var gif = GifDecoder.Decode(sourcePath, allFrames: animated);
        var count = gif.Frames.Count;
        var textures = new Texture2D[count];
        var regions = new Rect2[count];
        var delays = new double[count];
        var size = new Vector2(gif.Width, gif.Height);
        var footprint = size;
        for (var i = 0; i < count; i++)
        {
            var frame = gif.Frames[i];
            var image = Image.CreateFromData(gif.Width, gif.Height, false, Image.Format.Rgba8, frame.RgbaPixels);
            if (i == 0)
            {
                var used = image.GetUsedRect();
                if (used.Size.X > 0 && used.Size.Y > 0)
                {
                    footprint = used.Size;
                }
            }

            textures[i] = ImageTexture.CreateFromImage(image);
            regions[i] = new Rect2(Vector2.Zero, size);
            delays[i] = frame.DelaySeconds;
        }

        return new SpriteClip
        {
            Textures = textures,
            Regions = regions,
            DelaysSeconds = delays,
            FrameSize = size,
            Footprint = footprint,
        };
    }

    private static Texture2D? LoadTexture(string path)
    {
        var image = Image.LoadFromFile(path);
        return image is null || image.IsEmpty() ? null : ImageTexture.CreateFromImage(image);
    }

    private static double Delay(int durationMs) => (durationMs > 0 ? durationMs : 100) / 1000d;

    private sealed class AtlasMetadata
    {
        public IReadOnlyList<AtlasFrame>? Frames { get; init; }

        public int FrameWidth { get; init; }

        public int FrameHeight { get; init; }

        public int Columns { get; init; }

        public int FrameCount { get; init; }

        public int DefaultDurationMs { get; init; }

        public IReadOnlyDictionary<int, int>? DurationOverrides { get; init; }

        public IReadOnlyList<int>? DurationsMs { get; init; }
    }

    private sealed record AtlasFrame(int X, int Y, int Width, int Height, int DurationMs);
}

/// <summary>Draws a <see cref="SpriteClip"/> centred on the node, fitted into <see cref="BoxSize"/>.</summary>
public partial class PackSprite : Node2D
{
    private SpriteClip? clip;
    private int frame;
    private double elapsed;
    private float bottomClipPixels;

    public Vector2 BoxSize { get; set; } = new(64, 64);

    public bool Fill { get; set; }

    public bool Paused { get; set; }

    public bool Loop { get; set; } = true;

    public float BottomClipPixels
    {
        get => bottomClipPixels;
        set
        {
            var clamped = Math.Max(0f, value);
            if (Math.Abs(clamped - bottomClipPixels) < 0.001f)
            {
                return;
            }

            bottomClipPixels = clamped;
            QueueRedraw();
        }
    }

    public SpriteClip? Clip
    {
        get => clip;
        set
        {
            clip = value;
            frame = 0;
            elapsed = 0;
            QueueRedraw();
        }
    }

    public override void _Process(double delta)
    {
        if (clip is null || clip.FrameCount <= 1 || Paused)
        {
            return;
        }

        elapsed += delta;
        var changed = false;
        while (elapsed >= clip.DelaysSeconds[frame])
        {
            elapsed -= clip.DelaysSeconds[frame];
            if (frame + 1 >= clip.FrameCount)
            {
                if (!Loop)
                {
                    elapsed = 0;
                    break;
                }

                frame = 0;
            }
            else
            {
                frame++;
            }

            changed = true;
        }

        if (changed)
        {
            QueueRedraw();
        }
    }

    public bool TryGetCurrentDrawFrame(out Texture2D texture, out Rect2 region, out Vector2 destSize, out float bottomClipRatio)
    {
        if (clip is null || clip.FrameCount == 0)
        {
            texture = null!;
            region = default;
            destSize = Vector2.Zero;
            bottomClipRatio = 0f;
            return false;
        }

        var safeFrame = Math.Clamp(frame, 0, clip.FrameCount - 1);
        region = clip.Regions[safeFrame];
        texture = clip.TextureAt(safeFrame);
        destSize = BoxSize;
        if (!Fill && region.Size.X > 0 && region.Size.Y > 0)
        {
            var scale = Math.Min(BoxSize.X / region.Size.X, BoxSize.Y / region.Size.Y);
            destSize = region.Size * scale;
        }

        bottomClipRatio = 0f;
        if (bottomClipPixels > 0.001f && destSize.Y > 0.001f)
        {
            var destTop = -destSize.Y / 2f;
            var destBottom = destSize.Y / 2f;
            var clipBottom = BoxSize.Y / 2f - bottomClipPixels;
            if (clipBottom <= destTop)
            {
                bottomClipRatio = 1f;
            }
            else if (clipBottom < destBottom)
            {
                bottomClipRatio = Math.Clamp((destBottom - clipBottom) / destSize.Y, 0f, 1f);
            }
        }

        return true;
    }

    public override void _Draw()
    {
        if (clip is null)
        {
            return;
        }

        var region = clip.Regions[frame];
        var size = BoxSize;
        if (!Fill)
        {
            var scale = Math.Min(BoxSize.X / region.Size.X, BoxSize.Y / region.Size.Y);
            size = region.Size * scale;
        }

        var destTop = -size.Y / 2f;
        var destBottom = size.Y / 2f;
        var srcRegion = region;

        if (bottomClipPixels > 0.001f)
        {
            var clipBottom = BoxSize.Y / 2f - bottomClipPixels;
            if (clipBottom <= destTop)
            {
                return;
            }

            if (clipBottom < destBottom && size.Y > 0.001f)
            {
                var visibleHeight = clipBottom - destTop;
                var ratio = Math.Clamp(visibleHeight / size.Y, 0f, 1f);
                size = new Vector2(size.X, visibleHeight);
                srcRegion = new Rect2(region.Position.X, region.Position.Y, region.Size.X, region.Size.Y * ratio);
            }
        }

        DrawTextureRectRegion(clip.TextureAt(frame), new Rect2(-size.X / 2f, destTop, size.X, size.Y), srcRegion);
    }
}

/// <summary>Procedural particle used when a step has no sprite asset.</summary>
public partial class ProceduralShape : Node2D
{
    public Vector2 Dimensions { get; set; } = new(16, 16);

    public float Size
    {
        get => Dimensions.X;
        set => Dimensions = new Vector2(value, value);
    }

    public Color Fill { get; set; } = Colors.Gold;

    public bool Star { get; set; }

    public override void _Draw()
    {
        var rx = Math.Max(0.5f, Dimensions.X / 2f);
        var ry = Math.Max(0.5f, Dimensions.Y / 2f);
        if (!Star)
        {
            if (Math.Abs(rx - ry) < 0.01f)
            {
                DrawCircle(Vector2.Zero, rx, Fill with { A = 0.9f });
                DrawArc(Vector2.Zero, rx, 0, Mathf.Tau, 24, new Color("#FFF2A3"), 2f, true);
                return;
            }

            var ellipse = SampleEllipse(rx, ry, 28);
            DrawColoredPolygon(ellipse, Fill with { A = 0.9f });
            DrawPolyline([.. ellipse, ellipse[0]], new Color("#FFF2A3"), 2f, true);
            return;
        }

        var points = new Vector2[10];
        for (var i = 0; i < 10; i++)
        {
            var angle = -Mathf.Pi / 2f + i * Mathf.Pi / 5f;
            var factor = i % 2 == 0 ? 1f : 0.42f;
            points[i] = new Vector2(Mathf.Cos(angle) * rx * factor, Mathf.Sin(angle) * ry * factor);
        }

        DrawColoredPolygon(points, Fill with { A = 0.95f });
        DrawPolyline([.. points, points[0]], Colors.White, 1.5f, true);
    }

    public static Vector2[] SampleEllipse(float rx, float ry, int segments)
    {
        var points = new Vector2[segments];
        for (var i = 0; i < segments; i++)
        {
            var angle = Mathf.Tau * i / segments;
            points[i] = new Vector2(Mathf.Cos(angle) * rx, Mathf.Sin(angle) * ry);
        }

        return points;
    }
}

/// <summary>Centred shader quad for per-particle SkSL shaders (pivots around its centre for scale/rotation).</summary>
public partial class ShaderQuadNode : Node2D
{
    private readonly ShaderMaterial material;

    public ShaderQuadNode(ShaderMaterial material, float width, float height)
    {
        this.material = material;
        var quad = new ColorRect
        {
            Position = new Vector2(-width / 2f, -height / 2f),
            Size = new Vector2(width, height),
            Material = material,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        AddChild(quad);
    }

    public void SetProgress(float progress)
    {
        material.SetShaderParameter("progress", progress);
    }
}
