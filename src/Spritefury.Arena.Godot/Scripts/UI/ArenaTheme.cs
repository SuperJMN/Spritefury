using Godot;
using Spritefury.Arena.Godot.Battle;
using Spritefury.Arena.Godot.Rendering;

namespace Spritefury.Arena.Godot.UI;

/// <summary>Shared visual tokens and Control builders aligned with the Arena palette.</summary>
public static class ArenaTheme
{
    public static readonly Color Background = new("#101419");
    public static readonly Color Surface = new("#171D24");
    public static readonly Color SurfaceRaised = new("#1F2730");
    public static readonly Color SurfaceInset = new("#10151B");
    public static readonly Color SurfaceOverlay = new(0.06f, 0.08f, 0.11f, 0.86f);
    public static readonly Color Border = new("#35424E");
    public static readonly Color BorderMuted = new("#2A333D");
    public static readonly Color FocusRing = new("#6FD9B6");

    public static readonly Color TextPrimary = new("#E8EEF2");
    public static readonly Color TextSecondary = new("#A8B3BC");
    public static readonly Color TextMuted = new("#7F8A94");

    public static readonly Color Primary = new("#2E7D66");
    public static readonly Color Action = new("#315D75");
    public static readonly Color Secondary = new("#26323E");
    public static readonly Color Destructive = new("#8B323C");

    public static readonly Color HpHigh = new("#47C98C");
    public static readonly Color HpMedium = new("#E8B84B");
    public static readonly Color HpLow = new("#E05252");
    public static readonly Color HpTrack = new("#23312D");

    private static readonly Dictionary<string, Texture2D?> TrimmedIconCache = new(StringComparer.Ordinal);

    /// <summary>
    /// Makes the default font draw emoji and symbols with the fonts bundled in the app. Godot's built-in font has none
    /// of them, and the system font it would otherwise borrow depends on the device and may lack the glyph.
    /// </summary>
    public static void InstallSymbolFonts()
    {
        ThemeDB.FallbackFont.Fallbacks =
        [
            GD.Load<FontFile>("res://Assets/Fonts/NotoColorEmoji.ttf"),
            GD.Load<FontFile>("res://Assets/Fonts/DejaVuSans.ttf"),
        ];
    }

    public static void ClearIconCache() => TrimmedIconCache.Clear();

    public static Color HealthColorForPercent(double percent) => percent switch
    {
        <= 20d => HpLow,
        <= 50d => HpMedium,
        _ => HpHigh,
    };

    public static StyleBoxFlat PanelBox(
        Color? background = null,
        Color? border = null,
        int borderWidth = 1,
        int radius = 12,
        int padH = 16,
        int padV = 12) => new()
    {
        BgColor = background ?? Surface,
        BorderColor = border ?? Border,
        BorderWidthLeft = borderWidth,
        BorderWidthTop = borderWidth,
        BorderWidthRight = borderWidth,
        BorderWidthBottom = borderWidth,
        CornerRadiusTopLeft = radius,
        CornerRadiusTopRight = radius,
        CornerRadiusBottomLeft = radius,
        CornerRadiusBottomRight = radius,
        ContentMarginLeft = padH,
        ContentMarginRight = padH,
        ContentMarginTop = padV,
        ContentMarginBottom = padV,
    };

    public static StyleBoxFlat ButtonBox(Color fill, Color? border = null, int borderWidth = 1, int radius = 10, int padH = 14, int padV = 10) =>
        PanelBox(fill, border ?? fill.Lightened(0.18f), borderWidth, radius, padH, padV);

    public static void StyleButton(Button button, Color baseColor, Color? foreground = null, int fontSize = 18, int radius = 10, int padH = 16, int padV = 10)
    {
        var textColor = foreground ?? TextPrimary;
        button.AddThemeFontSizeOverride("font_size", fontSize);
        button.AddThemeColorOverride("font_color", textColor);
        button.AddThemeColorOverride("font_hover_color", textColor);
        button.AddThemeColorOverride("font_focus_color", textColor);
        button.AddThemeColorOverride("font_pressed_color", textColor);
        button.AddThemeColorOverride("font_disabled_color", textColor with { A = 0.45f });

        button.AddThemeStyleboxOverride("normal", ButtonBox(baseColor, baseColor.Lightened(0.14f), 1, radius, padH, padV));
        button.AddThemeStyleboxOverride("hover", ButtonBox(baseColor.Lightened(0.12f), baseColor.Lightened(0.28f), 1, radius, padH, padV));
        button.AddThemeStyleboxOverride("pressed", ButtonBox(baseColor.Darkened(0.16f), baseColor.Lightened(0.1f), 1, radius, padH, padV));
        button.AddThemeStyleboxOverride("focus", ButtonBox(baseColor.Lightened(0.08f), FocusRing, 2, radius, padH, padV));
        button.AddThemeStyleboxOverride("disabled", ButtonBox(baseColor.Darkened(0.45f) with { A = 0.65f }, BorderMuted, 1, radius, padH, padV));
    }

    public static Button CreatePrimaryButton(string text, int fontSize = 18, Vector2? minSize = null)
    {
        var button = new Button { Text = text, CustomMinimumSize = minSize ?? new Vector2(160, 46) };
        StyleButton(button, Primary, TextPrimary, fontSize);
        return button;
    }

    public static Button CreateSecondaryButton(string text, int fontSize = 16, Vector2? minSize = null)
    {
        var button = new Button { Text = text, CustomMinimumSize = minSize ?? new Vector2(120, 42) };
        StyleButton(button, Secondary, TextPrimary, fontSize);
        return button;
    }

    public static Button CreateAccentButton(string text, int fontSize = 16, Vector2? minSize = null)
    {
        var button = new Button { Text = text, CustomMinimumSize = minSize ?? new Vector2(140, 42) };
        StyleButton(button, Action, TextPrimary, fontSize);
        return button;
    }

    public static Button CreateDestructiveButton(string text, int fontSize = 16, Vector2? minSize = null)
    {
        var button = new Button { Text = text, CustomMinimumSize = minSize ?? new Vector2(120, 42) };
        StyleButton(button, Destructive, TextPrimary, fontSize);
        return button;
    }

    public static Label CreateLabel(
        string text,
        int fontSize = 16,
        Color? color = null,
        HorizontalAlignment alignment = HorizontalAlignment.Left,
        bool wrap = false,
        bool outline = false)
    {
        var label = new Label
        {
            Text = text,
            HorizontalAlignment = alignment,
            AutowrapMode = wrap ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off,
        };
        label.AddThemeFontSizeOverride("font_size", fontSize);
        label.AddThemeColorOverride("font_color", color ?? TextPrimary);
        if (outline)
        {
            label.AddThemeColorOverride("font_outline_color", new Color(0.03f, 0.05f, 0.07f, 0.92f));
            label.AddThemeConstantOverride("outline_size", 4);
        }

        return label;
    }

    public static PanelContainer CreateBadge(string text, Color? accent = null, Color? foreground = null, int fontSize = 12)
    {
        var fill = accent is { } a ? new Color(a.R, a.G, a.B, 0.42f) : SurfaceRaised;
        var border = accent is { } b ? new Color(b.R, b.G, b.B, 0.8f) : Border;
        var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        panel.AddThemeStyleboxOverride("panel", PanelBox(fill, border, 1, 999, 8, 2));
        var label = CreateLabel(text, fontSize, foreground ?? TextPrimary, HorizontalAlignment.Center);
        label.MouseFilter = Control.MouseFilterEnum.Ignore;
        panel.AddChild(label);
        return panel;
    }

    public static Color ParsePackColor(string? value, Color? fallback = null) =>
        string.IsNullOrWhiteSpace(value) ? fallback ?? TextPrimary : GodotBattleAnimationPlayer.ParseColor(value);

    /// <summary>Loads a combatant/asset sprite trimmed to its opaque pixels so UI thumbnails stay crisp and large.</summary>
    public static Texture2D? LoadTrimmedIcon(string? sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
        {
            return null;
        }

        if (TrimmedIconCache.TryGetValue(sourcePath, out var cached))
        {
            return cached;
        }

        Texture2D? texture = null;
        try
        {
            var clip = SpriteAssets.Load(sourcePath, animated: true);
            if (clip is not null)
            {
                var sourceTex = clip.TextureAt(0);
                var image = sourceTex.GetImage();
                if (image is not null && !image.IsEmpty())
                {
                    var region = clip.Regions[0];
                    if (region.Position != Vector2.Zero || region.Size != new Vector2(image.GetWidth(), image.GetHeight()))
                    {
                        image = image.GetRegion(new Rect2I((int)region.Position.X, (int)region.Position.Y, (int)region.Size.X, (int)region.Size.Y));
                    }

                    var used = image.GetUsedRect();
                    if (used.Size.X > 0 && used.Size.Y > 0 && (used.Size.X < image.GetWidth() || used.Size.Y < image.GetHeight()))
                    {
                        image = image.GetRegion(used);
                    }

                    texture = ImageTexture.CreateFromImage(image);
                }
            }
        }
        catch (Exception exception)
        {
            GD.PushWarning($"Could not load icon '{sourcePath}': {exception.Message}");
        }

        TrimmedIconCache[sourcePath] = texture;
        return texture;
    }
}
