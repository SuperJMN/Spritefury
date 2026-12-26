using Godot;
using Spritefury.Arena.Game.Packs;
using Spritefury.Arena.Godot.Rendering;
using SuppaBattle.Presentation;

namespace Spritefury.Arena.Godot.Battle;

/// <summary>
/// Persistent animated hexagonal energy dome for <see cref="VisualAttachmentKind.Shield"/>
/// (e.g. Protect). Uses a lightweight procedural canvas_item shader driven by TIME so the
/// barrier breathes, shimmers, and sweeps specular highlights continuously at 60 fps.
/// </summary>
public partial class ShieldAttachmentNode : Node2D
{
    private const float QuadWidth = 172f;
    private const float QuadHeight = 152f;

    private static Shader? cachedShader;

    private const string ShieldShaderCode = """
        shader_type canvas_item;
        render_mode blend_premul_alpha, unshaded;

        uniform vec4 accent_color = vec4(1.0, 0.87, 0.27, 1.0);
        uniform float base_opacity = 0.58;

        float hex_edge(vec2 uv)
        {
            uv.x *= 1.1547;
            float is_odd = mod(floor(uv.x), 2.0);
            uv.y += is_odd * 0.5;
            vec2 f = abs(fract(uv) - 0.5);
            float d = max(f.x * 1.5 + f.y, f.y * 2.0);
            return smoothstep(0.78, 0.95, d);
        }

        void fragment()
        {
            vec2 p = (UV - 0.5) * 2.0;
            float pulse = 1.0 + 0.025 * sin(TIME * 3.1);
            vec2 ep = vec2(p.x / (0.86 * pulse), p.y / (0.84 * pulse));
            float r = length(ep);
            if (r > 1.14)
            {
                COLOR = vec4(0.0);
            }
            else
            {
                float inside = 1.0 - smoothstep(0.90, 1.0, r);
                float fresnel = pow(clamp(r, 0.0, 1.0), 2.4) * inside;
                float outer_rim = 1.0 - smoothstep(0.018, 0.085, abs(r - 0.96));
                float inner_rim = (1.0 - smoothstep(0.012, 0.045, abs(r - 0.82))) * 0.45;
                float outer_glow = (1.0 - smoothstep(0.95, 1.14, r)) * 0.26;

                // Spherical warp for hexagonal dome cells
                float z = sqrt(max(1.0 - r * r * 0.65, 0.15));
                vec2 hex_uv = (ep / z) * 4.2 + vec2(TIME * 0.18, -TIME * 0.35);
                float hex = hex_edge(hex_uv) * inside;

                // Diagonal specular sheen sweeping across the dome
                float sweep_cycle = fract(TIME * 0.42);
                float sweep_pos = mix(-1.7, 1.7, sweep_cycle);
                float sweep = (1.0 - smoothstep(0.0, 0.26, abs((ep.x * 0.85 + ep.y * 0.65) - sweep_pos))) * inside;

                float fill = inside * (0.14 + 0.30 * fresnel) + hex * (0.28 + 0.36 * fresnel);
                float rim = outer_rim * 0.92 + inner_rim + outer_glow;
                float alpha = clamp((fill * (0.55 + base_opacity * 0.75) + rim + sweep * 0.42), 0.0, 1.0) * COLOR.a;

                vec3 base_col = accent_color.rgb;
                vec3 bright_col = mix(base_col, vec3(1.0, 0.99, 0.94), 0.72);
                vec3 col = mix(base_col, bright_col, clamp(outer_rim * 0.65 + hex * 0.30 + sweep * 0.85, 0.0, 1.0));
                COLOR = vec4(col * alpha, alpha);
            }
        }
        """;

    public ShieldAttachmentNode(Color accent, float opacity)
    {
        cachedShader ??= new Shader { Code = ShieldShaderCode };
        var material = new ShaderMaterial { Shader = cachedShader };
        material.SetShaderParameter("accent_color", accent);
        material.SetShaderParameter("base_opacity", Math.Clamp(opacity, 0.15f, 1f));

        var quad = new ColorRect
        {
            Size = new Vector2(QuadWidth, QuadHeight),
            Position = new Vector2(-QuadWidth * 0.5f, -QuadHeight * 0.5f),
            Material = material,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        AddChild(quad);
        Modulate = new Color(1f, 1f, 1f, 0.96f);
    }
}

/// <summary>
/// Persistent organic bobbing sprite cluster for <see cref="VisualAttachmentKind.SpriteCluster"/>
/// (e.g. Leech Seed), enhanced with subtle vine rings, vital emerald drain motes, and gentle sway.
/// </summary>
public partial class SpriteClusterAttachmentNode : Node2D
{
    private readonly SpriteClusterVisualDefinition cluster;
    private readonly ClusterChild[] children;
    private readonly MoteSeed[] motes;
    private double elapsedMs;

    public SpriteClusterAttachmentNode(PackAssetReference? asset, SpriteClusterVisualDefinition cluster)
    {
        this.cluster = cluster;
        Modulate = new Color(1f, 1f, 1f, Math.Clamp((float)cluster.Opacity, 0f, 1f));

        var baseSize = Math.Max(1f, (float)cluster.SizePixels);
        var placements = cluster.Sprites.Count == 0
            ? [new SpriteClusterSpriteDefinition(0m, 0m)]
            : cluster.Sprites;

        var list = new List<ClusterChild>(placements.Count);
        foreach (var spriteDef in placements)
        {
            var size = baseSize * Math.Max(0.01f, (float)spriteDef.Scale);
            var visual = GodotBattleAnimationPlayer.CreateEffectVisual(asset, size, animated: false);
            AddChild(visual);
            list.Add(new ClusterChild(visual, (float)spriteDef.OffsetX, (float)spriteDef.OffsetY, (float)spriteDef.Phase));
        }

        children = list.ToArray();
        motes =
        [
            new(-24f, 14f, 0.05f, 3.0f),
            new(-10f, 18f, 0.24f, 2.4f),
            new(6f, 16f, 0.47f, 3.2f),
            new(20f, 12f, 0.68f, 2.6f),
            new(-18f, 4f, 0.83f, 2.2f),
            new(14f, 2f, 0.35f, 2.5f),
        ];

        ApplySpritePositions(0d);
    }

    public override void _Process(double delta)
    {
        elapsedMs += delta * 1000d;
        var duration = Math.Max(1d, cluster.BobDurationMs > 0 ? cluster.BobDurationMs : 1400);
        ApplySpritePositions(elapsedMs / duration);
        QueueRedraw();
    }

    public override void _Draw()
    {
        var t = (float)(elapsedMs / 1000d);

        // Subtle organic emerald vine rings embracing the host
        var ringPulse = 0.22f + 0.08f * MathF.Sin(t * 2.6f);
        var vineColor = new Color(0.24f, 0.78f, 0.32f, ringPulse);
        var glowColor = new Color(0.55f, 0.98f, 0.50f, ringPulse * 0.75f);

        var ring1 = ProceduralShape.SampleEllipse(34f, 12f, 32);
        for (var i = 0; i < ring1.Length; i++)
        {
            ring1[i] = new Vector2(ring1[i].X, ring1[i].Y + 14f + MathF.Sin(t * 2.2f + i * 0.4f) * 1.4f);
        }
        DrawPolyline([.. ring1, ring1[0]], vineColor, 2.4f, true);

        // Soft glowing aura behind each anchored seed
        foreach (var child in children)
        {
            var seedPulse = 0.26f + 0.12f * MathF.Sin(t * 3.8f + child.Phase * 6.283f);
            DrawCircle(child.Visual.Position, 9.5f, new Color(0.32f, 0.86f, 0.38f, seedPulse * 0.55f));
            DrawCircle(child.Visual.Position, 5.5f, new Color(0.70f, 1.0f, 0.62f, seedPulse * 0.45f));
        }

        // Rising vital energy motes being siphoned from the seeds
        foreach (var mote in motes)
        {
            var cycle = (t * 0.55f + mote.Phase) % 1f;
            var riseY = mote.BaseY - cycle * 44f;
            var swayX = mote.BaseX + MathF.Sin(cycle * 6.283f + mote.Phase * 9f) * 5f;
            var alpha = MathF.Sin(cycle * MathF.PI) * 0.75f;
            var pos = new Vector2(swayX, riseY);
            DrawCircle(pos, mote.Radius * 1.6f, new Color(0.30f, 0.88f, 0.38f, alpha * 0.35f));
            DrawCircle(pos, mote.Radius * 0.85f, new Color(0.84f, 1.0f, 0.74f, alpha));
        }
    }

    private void ApplySpritePositions(double elapsedPhase)
    {
        var bobPixels = Math.Max(0d, (double)cluster.BobPixels);
        foreach (var child in children)
        {
            var phase = (elapsedPhase + child.Phase) * 2d * Math.PI;
            var bobY = bobPixels <= 0d ? 0d : Math.Sin(phase) * bobPixels;
            var bobX = bobPixels <= 0d ? 0d : Math.Cos(phase * 0.7d) * bobPixels * 0.45d;
            child.Visual.Position = new Vector2((float)(child.OffsetX + bobX), (float)(child.OffsetY + bobY));
            child.Visual.Rotation = (float)(Math.Sin(phase) * 0.14d);
            var breathe = (float)(1.0d + 0.08d * Math.Sin(phase * 1.2d));
            child.Visual.Scale = new Vector2(breathe, breathe);
        }
    }

    private sealed record ClusterChild(Node2D Visual, float OffsetX, float OffsetY, float Phase);
    private sealed record MoteSeed(float BaseX, float BaseY, float Phase, float Radius);
}
