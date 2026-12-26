using System.Text.RegularExpressions;
using Godot;
using SuppaBattle.Presentation;

namespace Spritefury.Arena.Godot.Rendering;

/// <summary>
/// Turns the SkSL fragment shaders shipped in packs into Godot canvas_item shaders at load time,
/// so the pack contract (one .sksl per shader asset) does not have to change.
/// </summary>
public static partial class SkslTranslator
{
    private static readonly Dictionary<string, Shader?> Cache = new(StringComparer.Ordinal);

    private static readonly (string From, string To)[] TypeMap =
    [
        ("float2x2", "mat2"), ("float3x3", "mat3"), ("float4x4", "mat4"),
        ("half2x2", "mat2"), ("half3x3", "mat3"), ("half4x4", "mat4"),
        ("float2", "vec2"), ("float3", "vec3"), ("float4", "vec4"),
        ("half2", "vec2"), ("half3", "vec3"), ("half4", "vec4"),
        ("int2", "ivec2"), ("int3", "ivec3"), ("int4", "ivec4"),
        ("half", "float"),
    ];

    public static Shader? Load(string path)
    {
        if (Cache.TryGetValue(path, out var cached))
        {
            return cached;
        }

        Shader? shader = null;
        if (File.Exists(path))
        {
            shader = new Shader { Code = Translate(File.ReadAllText(path)) };
        }

        Cache[path] = shader;
        return shader;
    }

    public static void ClearCache() => Cache.Clear();

    public static string Translate(string sksl)
    {
        var code = sksl;
        foreach (var (from, to) in TypeMap)
        {
            code = Regex.Replace(code, $@"\b{from}\b", to);
        }

        code = MainSignature().Replace(code, "vec4 sksl_main(vec2 $1)", 1);
        // sksl_main returns premultiplied RGBA; multiplying by COLOR.a preserves CanvasItem Modulate opacity.
        return "shader_type canvas_item;\nrender_mode blend_premul_alpha, unshaded;\n\n"
               + code
               + "\n\nvoid fragment()\n{\n    COLOR = sksl_main(UV * vec2(width, height)) * COLOR.a;\n}\n";
    }

    public static ShaderMaterial? CreateMaterial(
        string shaderPath,
        float width,
        float height,
        Vector2 normalizedOrigin,
        Vector2 normalizedDestination,
        IReadOnlyDictionary<string, ShaderUniformValue>? uniforms,
        Func<string?, Color> parseColor)
    {
        if (Load(shaderPath) is not { } shader)
        {
            return null;
        }

        var material = new ShaderMaterial { Shader = shader };
        material.SetShaderParameter("width", width);
        material.SetShaderParameter("height", height);
        material.SetShaderParameter("originX", Math.Clamp(normalizedOrigin.X, 0f, 1f));
        material.SetShaderParameter("originY", Math.Clamp(normalizedOrigin.Y, 0f, 1f));
        material.SetShaderParameter("destX", Math.Clamp(normalizedDestination.X, 0f, 1f));
        material.SetShaderParameter("destY", Math.Clamp(normalizedDestination.Y, 0f, 1f));
        material.SetShaderParameter("progress", 0f);
        if (uniforms is not null)
        {
            foreach (var (name, value) in uniforms)
            {
                switch (value)
                {
                    case ShaderUniformValue.Number number:
                        material.SetShaderParameter(name, (float)number.Value);
                        break;
                    case ShaderUniformValue.Color color:
                        material.SetShaderParameter(name, parseColor(color.Value));
                        break;
                    case ShaderUniformValue.Vector { Values.Count: 2 } v:
                        material.SetShaderParameter(name, new Vector2((float)v.Values[0], (float)v.Values[1]));
                        break;
                    case ShaderUniformValue.Vector { Values.Count: 3 } v:
                        material.SetShaderParameter(name, new Vector3((float)v.Values[0], (float)v.Values[1], (float)v.Values[2]));
                        break;
                    case ShaderUniformValue.Vector { Values.Count: 4 } v:
                        material.SetShaderParameter(name, new Vector4((float)v.Values[0], (float)v.Values[1], (float)v.Values[2], (float)v.Values[3]));
                        break;
                }
            }
        }

        return material;
    }

    [GeneratedRegex(@"vec4\s+main\s*\(\s*vec2\s+(\w+)\s*\)")]
    private static partial Regex MainSignature();
}
