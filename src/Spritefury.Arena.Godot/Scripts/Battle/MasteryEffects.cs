using Godot;
using Spritefury.Arena.Game.Tower;
using Spritefury.Arena.Godot.Rendering;
using Spritefury.Arena.Godot.UI;

namespace Spritefury.Arena.Godot.Battle;

/// <summary>
/// Silhouette-hugging "Pata Negra" Mystic Neon Aura shader rendered behind an actor's sprite at M7+.
/// Samples the active animation frame inside its exact atlas UV bounds with generous outer padding
/// so the glow never clips to a box and never bleeds into neighboring atlas frames.
/// </summary>
public partial class MasteryAuraNode : Node2D
{
    private const float AuraPadding = 56f;

    public const string AuraShaderCode = """
        shader_type canvas_item;

        uniform sampler2D sprite_tex : filter_nearest, repeat_disable;
        uniform vec4 region_uv = vec4(0.0, 0.0, 1.0, 1.0);
        uniform vec2 sprite_size = vec2(128.0, 128.0);
        uniform vec2 pad_size = vec2(56.0, 56.0);
        uniform vec3 aura_tint : source_color = vec3(0.55, 0.93, 1.0);
        uniform float intensity = 1.0;
        uniform float rank = 10.0;
        uniform float tuneability = 1.0;
        uniform float motion = 1.0;
        uniform float time_sec = 0.0;
        uniform float bottom_clip_ratio = 0.0;
        uniform float use_sprite_tex = 1.0;

        float sat(float v) {
            return clamp(v, 0.0, 1.0);
        }

        float mysticHash(vec2 p) {
            p = fract(p * vec2(123.34, 456.21));
            p += dot(p, p + 45.32);
            return fract(p.x * p.y);
        }

        float mysticNoise(vec2 p) {
            vec2 cell = floor(p);
            vec2 local = fract(p);
            float a = mysticHash(cell);
            float b = mysticHash(cell + vec2(1.0, 0.0));
            float c = mysticHash(cell + vec2(0.0, 1.0));
            float d = mysticHash(cell + vec2(1.0, 1.0));
            vec2 curve = local * local * (3.0 - 2.0 * local);
            return mix(a, b, curve.x) +
                (c - a) * curve.y * (1.0 - curve.x) +
                (d - b) * curve.x * curve.y;
        }

        float mysticFbm(vec2 p) {
            float total = 0.0;
            float amplitude = 0.5;
            for (int i = 0; i < 4; i++) {
                total += amplitude * mysticNoise(p);
                p *= 2.0;
                amplitude *= 0.5;
            }
            return total;
        }

        float contentAlphaAt(vec2 px) {
            vec2 u = px / max(sprite_size, vec2(1.0));
            if (u.x < 0.0 || u.y < 0.0 || u.x > 1.0 || u.y > (1.0 - bottom_clip_ratio)) {
                return 0.0;
            }
            if (use_sprite_tex < 0.5) {
                float d = length((u - vec2(0.5)) * 2.0);
                return 1.0 - smoothstep(0.55, 0.72, d);
            }
            vec2 atlas_uv = region_uv.xy + u * region_uv.zw;
            return texture(sprite_tex, atlas_uv).a;
        }

        float softExpandedAlpha(vec2 px, float radius) {
            float r = max(radius, 1.0);
            float weighted = contentAlphaAt(px) * 1.35;
            float total_w = 1.35;
            for (int i = 0; i < 16; i++) {
                float angle = float(i) / 16.0 * 6.2831853;
                vec2 dir = vec2(cos(angle), sin(angle));
                for (int j = 1; j <= 4; j++) {
                    float step_t = float(j) / 4.0;
                    float sample_r = r * step_t;
                    float w = pow(1.0 - step_t * 0.72, 1.35);
                    weighted += contentAlphaAt(px + dir * sample_r) * w;
                    total_w += w;
                }
            }
            return sat(weighted / max(total_w, 0.001) * 3.35);
        }

        vec3 mysticNeonColor(float flame_noise, float streaks, float hot_edge) {
            vec3 cyan = vec3(0.02, 0.95, 1.00);
            vec3 violet = vec3(0.65, 0.16, 1.00);
            vec3 magenta = vec3(1.00, 0.08, 0.76);
            vec3 hot_white = vec3(0.90, 1.00, 1.00);
            vec3 neon = mix(cyan, violet, flame_noise);
            neon = mix(neon, magenta, streaks * 0.55);
            neon = mix(neon, aura_tint, 0.20);
            return mix(neon, hot_white, hot_edge * 0.60);
        }

        void fragment() {
            vec2 quad_size = sprite_size + pad_size * 2.0;
            vec2 quad_px = UV * quad_size;
            vec2 px = quad_px - pad_size;
            vec2 c_uv = px / max(sprite_size, vec2(1.0));

            // Smooth outer quad margin fade so the aura never reveals a hard rectangular box edge.
            float edge_dist = min(min(quad_px.x, quad_size.x - quad_px.x), min(quad_px.y, quad_size.y - quad_px.y));
            float edge_fade = smoothstep(0.0, 14.0, edge_dist);

            float rank_strength = clamp((rank - 6.0) / 4.0, 0.0, 1.0);
            float tuned01 = sat((tuneability - 0.35) / 1.0);
            float motion_val = clamp(motion, 0.0, 1.5);
            float amount = clamp(intensity, 0.0, 3.0) * (0.76 + rank_strength * 0.42);

            float alpha = contentAlphaAt(px);
            float t = time_sec * min(motion_val, 1.25);
            float upward = sat(1.0 - c_uv.y);

            float flame_noise =
                mysticFbm(vec2(c_uv.x * 7.5, c_uv.y * 4.8 - t * 0.90)) * 0.65 +
                mysticFbm(vec2(c_uv.x * 16.0 + 4.0, c_uv.y * 10.0 - t * 1.65)) * 0.35;
            float flicker = mix(1.0, 0.80 + 0.20 * sin(t * 3.8 + flame_noise * 7.5), sat(motion_val));
            float vertical_bias = smoothstep(0.10, 1.0, upward);
            float flame_lift = flame_noise * vertical_bias * (0.84 + rank_strength * 0.38);

            float radius_scale = mix(0.80, 1.18, rank_strength) * (0.92 + tuned01 * 0.16);
            float base_radius = (7.0 + flame_lift * 11.0) * radius_scale;
            float outer_radius = (18.0 + flame_lift * 26.0) * radius_scale;

            vec2 warped = px;
            warped.y += flame_noise * 18.0 * vertical_bias;
            warped.x += (mysticNoise(vec2(c_uv.y * 13.0, t * 0.7)) - 0.5) * 4.5 * (0.35 + sat(motion_val) * 0.65);

            float inner = softExpandedAlpha(warped, base_radius);
            float outer = softExpandedAlpha(warped, outer_radius);
            float outside = 1.0 - smoothstep(0.05, 0.45, alpha);

            float contour = pow(smoothstep(0.03, 0.54, outer), 1.28);
            float hot_edge = pow(smoothstep(0.32, 0.88, inner), 1.25) * outside * 0.55;
            float streaks = mysticFbm(vec2(c_uv.x * 22.0, c_uv.y * 16.0 - t * 2.1));
            streaks = smoothstep(0.32, 1.0, streaks) * smoothstep(0.05, 0.95, upward);

            float cloudy = mix(0.75, 1.20, flame_noise) * mix(0.84, 1.22, streaks);
            float aura = contour * outside * cloudy * flicker * mix(0.76, 1.25, vertical_bias);

            vec3 col = mysticNeonColor(flame_noise, streaks, hot_edge);
            float glow_alpha = sat((aura * 0.72 + hot_edge * 0.42) * amount * 0.82) * edge_fade;

            if (glow_alpha <= 0.002) {
                COLOR = vec4(0.0);
            } else {
                COLOR = vec4(clamp(col, 0.0, 1.0), glow_alpha);
            }
        }
        """;

    private static Shader? sharedAuraShader;

    private readonly PackSprite sourceSprite;
    private readonly ColorRect quad;
    private readonly ShaderMaterial material;
    private TowerMasteryVisualProfile? profile;
    private MasteryFeedbackLevel feedbackLevel = MasteryFeedbackLevel.Standard;
    private double elapsedTime;

    public MasteryAuraNode(PackSprite sourceSprite)
    {
        this.sourceSprite = sourceSprite;
        sharedAuraShader ??= new Shader { Code = AuraShaderCode };
        material = new ShaderMaterial { Shader = sharedAuraShader };
        quad = new ColorRect
        {
            Material = material,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
        };
        AddChild(quad);
    }

    public static void ClearCache() => sharedAuraShader = null;

    public static ShaderMaterial CreateCheckMaterial()
    {
        sharedAuraShader ??= new Shader { Code = AuraShaderCode };
        var mat = new ShaderMaterial { Shader = sharedAuraShader };
        mat.SetShaderParameter("use_sprite_tex", 0f);
        mat.SetShaderParameter("sprite_size", new Vector2(180f, 180f));
        mat.SetShaderParameter("pad_size", new Vector2(AuraPadding, AuraPadding));
        mat.SetShaderParameter("intensity", 1.2f);
        mat.SetShaderParameter("rank", 10f);
        mat.SetShaderParameter("time_sec", 0.5f);
        return mat;
    }

    public void Configure(TowerMasteryVisualProfile? visualProfile, MasteryFeedbackLevel level)
    {
        profile = visualProfile;
        feedbackLevel = level;
        SyncShaderState();
    }

    public override void _Process(double delta)
    {
        if (!ShouldRender())
        {
            if (quad.Visible)
            {
                quad.Visible = false;
            }

            return;
        }

        if (TowerMasteryFeedbackTuning.AllowsMotion(feedbackLevel))
        {
            elapsedTime += delta;
        }

        SyncShaderState();
    }

    private bool ShouldRender() =>
        profile?.ShowsAura == true
        && TowerMasteryFeedbackTuning.StaticIntensityMultiplier(feedbackLevel) > 0.0;

    private void SyncShaderState()
    {
        if (!ShouldRender() || !sourceSprite.TryGetCurrentDrawFrame(out var texture, out var region, out var destSize, out var bottomClipRatio))
        {
            quad.Visible = false;
            return;
        }

        if (bottomClipRatio >= 0.99f || destSize.X <= 1f || destSize.Y <= 1f)
        {
            quad.Visible = false;
            return;
        }

        var texSize = texture.GetSize();
        if (texSize.X <= 0f || texSize.Y <= 0f)
        {
            quad.Visible = false;
            return;
        }

        var quadSize = destSize + new Vector2(AuraPadding * 2f, AuraPadding * 2f);
        quad.Position = -quadSize / 2f;
        quad.Size = quadSize;
        quad.Visible = true;

        var p = profile!;
        var staticMul = TowerMasteryFeedbackTuning.StaticIntensityMultiplier(feedbackLevel);
        var motionMul = TowerMasteryFeedbackTuning.MotionIntensityMultiplier(feedbackLevel);
        var effectiveIntensity = (float)Math.Clamp(p.VisualIntensity * staticMul * 1.38, 0.0, 2.75);
        var tint = ArenaTheme.ParsePackColor(p.AuraColor, new Color("#8DEEFF"));

        material.SetShaderParameter("use_sprite_tex", 1f);
        material.SetShaderParameter("sprite_tex", texture);
        material.SetShaderParameter("region_uv", new Vector4(
            region.Position.X / texSize.X,
            region.Position.Y / texSize.Y,
            region.Size.X / texSize.X,
            region.Size.Y / texSize.Y));
        material.SetShaderParameter("sprite_size", destSize);
        material.SetShaderParameter("pad_size", new Vector2(AuraPadding, AuraPadding));
        material.SetShaderParameter("aura_tint", new Vector3(tint.R, tint.G, tint.B));
        material.SetShaderParameter("intensity", effectiveIntensity);
        material.SetShaderParameter("rank", (float)p.VisualRank);
        material.SetShaderParameter("tuneability", (float)p.Tuneability);
        material.SetShaderParameter("motion", (float)motionMul);
        material.SetShaderParameter("time_sec", motionMul > 0.0 ? (float)elapsedTime : 0f);
        material.SetShaderParameter("bottom_clip_ratio", bottomClipRatio);
    }
}

/// <summary>
/// Procedural mastery ground ring drawn beneath an actor's feet at M5+.
/// Animates gently when feedback is Standard/Enhanced, stays subtle & static when Reduced, and hides when Off.
/// </summary>
public partial class MasteryRingNode : Node2D
{
    private TowerMasteryVisualProfile? profile;
    private MasteryFeedbackLevel feedbackLevel = MasteryFeedbackLevel.Standard;
    private Vector2 boxSize = new(160f, 160f);
    private float bottomClipPixels;
    private double elapsedTime;

    public void Configure(TowerMasteryVisualProfile? visualProfile, MasteryFeedbackLevel level, Vector2 actorBoxSize, float clipPixels)
    {
        profile = visualProfile;
        feedbackLevel = level;
        boxSize = actorBoxSize;
        bottomClipPixels = clipPixels;
        Visible = ShouldRender();
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        if (!ShouldRender())
        {
            if (Visible)
            {
                Visible = false;
            }

            return;
        }

        Visible = true;
        if (TowerMasteryFeedbackTuning.AllowsMotion(feedbackLevel))
        {
            elapsedTime += delta;
            QueueRedraw();
        }
    }

    public override void _Draw()
    {
        if (!ShouldRender() || profile is not { } p)
        {
            return;
        }

        var staticMul = (float)TowerMasteryFeedbackTuning.StaticIntensityMultiplier(feedbackLevel);
        var motionMul = (float)TowerMasteryFeedbackTuning.MotionIntensityMultiplier(feedbackLevel);
        var shimmer = motionMul > 0f ? 0.88f + 0.12f * Mathf.Sin((float)elapsedTime * 2.4f + p.VisualRank * 0.4f) : 1f;
        var phaseAngle = motionMul > 0f ? (float)elapsedTime * (p.Archetype == TowerMasteryVisualArchetype.Precise ? 0.55f : 0.35f) * motionMul : 0f;

        var baseColor = ArenaTheme.ParsePackColor(p.AuraColor, new Color("#8DEEFF"));
        var rx = Math.Clamp(boxSize.X * 0.44f, 46f, 122f);
        var ry = rx * 0.23f;
        var center = new Vector2(0f, boxSize.Y * 0.5f - 6f);

        var opacity = Math.Clamp((0.24f + p.VisualRank * 0.032f) * (float)p.VisualIntensity * staticMul * shimmer, 0.10f, 0.72f);
        var completeness = ResolveRingCompleteness(p);
        var thickness = p.Archetype switch
        {
            TowerMasteryVisualArchetype.Precise => 2.2f,
            TowerMasteryVisualArchetype.Heavy => 3.0f,
            _ => 2.5f,
        };

        // Soft outer luminous halo under the crisp ring
        DrawSegmentedEllipse(center, rx, ry, completeness, phaseAngle, p, baseColor with { A = opacity * 0.28f }, thickness + 5.5f);
        DrawSegmentedEllipse(center, rx, ry, completeness, phaseAngle, p, baseColor with { A = opacity }, thickness);
        DrawSegmentedEllipse(center, rx * 0.70f, ry * 0.62f, Math.Min(1f, completeness + 0.12f), -phaseAngle * 0.7f, p, baseColor with { A = opacity * 0.55f }, 1.4f);

        var markerCount = ResolveMarkerCount(p);
        for (var i = 0; i < markerCount; i++)
        {
            var angle = phaseAngle + Mathf.Tau * i / markerCount;
            var pos = new Vector2(center.X + Mathf.Cos(angle) * rx, center.Y + Mathf.Sin(angle) * ry);
            var markerR = p.Archetype == TowerMasteryVisualArchetype.Precise ? 3.2f : 2.6f;
            DrawCircle(pos, markerR * 2.0f, baseColor with { A = opacity * 0.32f });
            DrawCircle(pos, markerR, Colors.White.Lerp(baseColor, 0.45f) with { A = Math.Min(1f, opacity * 1.25f) });
        }
    }

    private bool ShouldRender() =>
        profile?.ShowsRing == true
        && TowerMasteryFeedbackTuning.StaticIntensityMultiplier(feedbackLevel) > 0.0
        && bottomClipPixels < boxSize.Y * 0.55f;

    private static float ResolveRingCompleteness(TowerMasteryVisualProfile p)
    {
        var tuneFactor = Math.Clamp((float)p.Tuneability / 1.18f, 0.45f, 1.0f);
        var rankFactor = Math.Clamp(p.VisualRank / 10f, 0f, 1f);
        var heavyPenalty = p.Archetype == TowerMasteryVisualArchetype.Heavy ? -0.08f : 0f;
        return Math.Clamp(0.36f + rankFactor * 0.66f * tuneFactor + heavyPenalty, 0.36f, 1.0f);
    }

    private static int ResolveMarkerCount(TowerMasteryVisualProfile p)
    {
        var count = p.Archetype switch
        {
            TowerMasteryVisualArchetype.Precise => 4,
            TowerMasteryVisualArchetype.Heavy => 2,
            _ => 3,
        };
        return p.VisualRank >= 10 && p.Archetype != TowerMasteryVisualArchetype.Heavy ? 4 : count;
    }

    private void DrawSegmentedEllipse(
        Vector2 center,
        float rx,
        float ry,
        float completeness,
        float angleOffset,
        TowerMasteryVisualProfile p,
        Color color,
        float width)
    {
        if (completeness >= 0.96f)
        {
            var full = SampleArc(center, rx, ry, 0f, Mathf.Tau, 40);
            DrawPolyline(full, color, width, antialiased: true);
            return;
        }

        var segments = p.Archetype == TowerMasteryVisualArchetype.Heavy ? 3 : 4;
        var totalSweep = Mathf.Tau * completeness;
        var segSweep = totalSweep / segments;
        var spacing = Mathf.Tau / segments;
        var baseOffset = angleOffset + (p.Archetype == TowerMasteryVisualArchetype.Precise ? -Mathf.Pi / 10f : Mathf.Pi / 14f);

        for (var i = 0; i < segments; i++)
        {
            var start = baseOffset + spacing * i - segSweep / 2f;
            var arc = SampleArc(center, rx, ry, start, segSweep, 14);
            DrawPolyline(arc, color, width, antialiased: true);
        }
    }

    private static Vector2[] SampleArc(Vector2 center, float rx, float ry, float startAngle, float sweepAngle, int steps)
    {
        var pts = new Vector2[steps + 1];
        for (var i = 0; i <= steps; i++)
        {
            var angle = startAngle + sweepAngle * i / steps;
            pts[i] = new Vector2(center.X + Mathf.Cos(angle) * rx, center.Y + Mathf.Sin(angle) * ry);
        }

        return pts;
    }
}
