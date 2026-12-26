using System.Text.RegularExpressions;
using Spritefury.Arena.Godot.Rendering;

namespace Spritefury.Arena.Tests.Godot;

public sealed class SkslTranslatorTests
{
    private const string RippleShader = """
        uniform float width;
        uniform float height;
        uniform float progress;

        float2 swirl(float2 p, float angle)
        {
            return float2x2(cos(angle), -sin(angle), sin(angle), cos(angle)) * p;
        }

        half4 main(float2 coord)
        {
            float2 uv = swirl(coord / float2(width, height) - 0.5, progress);
            half3 color = half3(uv.x, uv.y, 1.0);
            half alpha = half(1.0 - progress);
            return half4(color * alpha, alpha);
        }
        """;

    [Fact]
    public void Translate_SkslShader_ProducesValidGodotCanvasItemShader()
    {
        var translated = SkslTranslator.Translate(RippleShader);

        Assert.StartsWith("shader_type canvas_item;\nrender_mode blend_premul_alpha, unshaded;", translated);
        Assert.Contains("vec4 sksl_main(vec2 ", translated);
        Assert.Contains("COLOR = sksl_main(UV * vec2(width, height)) * COLOR.a;", translated);
        Assert.DoesNotMatch(new Regex(@"\b(float[234]|half[234]?|float[234]x[234]|half[234]x[234])\b"), translated);
    }
}
