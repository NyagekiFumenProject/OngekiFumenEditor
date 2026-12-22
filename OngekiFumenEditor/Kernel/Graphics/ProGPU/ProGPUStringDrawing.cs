using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Configuration;
using System.Linq;
using System.Numerics;
using System.Threading;
using OngekiFumenEditor.Kernel.Graphics.Performence;
using OngekiFumenEditor.Kernel.Graphics.Text;
using OngekiFumenEditor.Properties;
using ProGPU.Scene;
using ProGPU.Text;
using ProGPU.Vector;
using SceneDrawingContext = ProGPU.Scene.DrawingContext;

namespace OngekiFumenEditor.Kernel.Graphics.ProGPU
{
    internal sealed class ProGPUFontHandle : IFontHandle
    {
        public ProGPUFontHandle(string familyName)
        {
            FamilyName = familyName;
        }

        public string FamilyName { get; }
    }

    internal sealed class ProGPUStringDrawing : IStringMeasure
    {
        private const string DefaultFallbackFamily = "Consolas";
        private const int MaxBoundsCacheEntries = 4096;
        private const int MaxBrushCacheEntries = 128;

        private static readonly string[] FallbackCandidates =
        [
            "Consolas",
            "Segoe UI",
            "Arial",
            "DejaVu Sans",
            "Noto Sans"
        ];

        private readonly record struct BoundsKey(string Text, TtfFont Font, int FontSize);

        private readonly record struct FontCacheKey(string Family, bool Bold, bool Italic);

        private sealed class FontCacheKeyComparer : IEqualityComparer<FontCacheKey>
        {
            public static readonly FontCacheKeyComparer Instance = new();

            public bool Equals(FontCacheKey x, FontCacheKey y)
            {
                return x.Bold == y.Bold &&
                       x.Italic == y.Italic &&
                       string.Equals(x.Family, y.Family, StringComparison.OrdinalIgnoreCase);
            }

            public int GetHashCode(FontCacheKey obj)
            {
                return HashCode.Combine(
                    StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Family ?? string.Empty),
                    obj.Bold,
                    obj.Italic);
            }
        }

        private readonly record struct FontResolution(TtfFont Font, bool SyntheticBold, bool SyntheticItalic);

        private readonly record struct LayoutBounds(float Left, float Top, float Right, float Bottom);

        private static readonly Lazy<ProGPUFontHandle[]> defaultSupportFonts = new(
            static () => SystemFontFamilyProvider.GetFamilyNames()
                .Select(x => new ProGPUFontHandle(x))
                .ToArray(),
            LazyThreadSafetyMode.ExecutionAndPublication);

        private static volatile string cachedConfiguredFontFamily;
        private static volatile bool cachedDisableAntialiasing;

        static ProGPUStringDrawing()
        {
            RefreshCachedSettings();
            ProgramSetting.Default.PropertyChanged += OnProgramSettingPropertyChanged;
            ProgramSetting.Default.SettingsLoaded += OnProgramSettingsLoaded;
        }

        private static void OnProgramSettingPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is null or "" or
                nameof(ProgramSetting.EditorFontFamilyName) or
                nameof(ProgramSetting.DisableStringRendererAntialiasing))
            {
                RefreshCachedSettings();
            }
        }

        private static void OnProgramSettingsLoaded(object sender, SettingsLoadedEventArgs e)
        {
            RefreshCachedSettings();
        }

        private static void RefreshCachedSettings()
        {
            cachedConfiguredFontFamily = ProgramSetting.Default.EditorFontFamilyName;
            cachedDisableAntialiasing = ProgramSetting.Default.DisableStringRendererAntialiasing;
        }

        private readonly record struct DecorationPenKey(Vector4 Color, float Thickness);

        private readonly ConcurrentDictionary<FontCacheKey, FontResolution> fontCache = new(FontCacheKeyComparer.Instance);
        private readonly ConcurrentDictionary<BoundsKey, LayoutBounds> boundsCache = new();
        private readonly ConcurrentQueue<BoundsKey> boundsCacheOrder = new();
        private readonly ConcurrentDictionary<Vector4, SolidColorBrush> textBrushCache = new();
        private readonly ConcurrentDictionary<DecorationPenKey, Pen> decorationPenCache = new();

        internal static IReadOnlyList<ProGPUFontHandle> DefaultSupportFonts => defaultSupportFonts.Value;

        public IEnumerable<IFontHandle> SupportFonts => DefaultSupportFonts;

        private TtfFont ResolveFont(IFontHandle handle, FontStyle style, out bool syntheticBold, out bool syntheticItalic)
        {
            var family = handle?.FamilyName;
            if (string.IsNullOrWhiteSpace(family))
            {
                var configured = cachedConfiguredFontFamily;
                family = string.IsNullOrWhiteSpace(configured) ? DefaultFallbackFamily : configured;
            }

            var bold = (style & FontStyle.Bold) != 0;
            var italic = (style & FontStyle.Italic) != 0;
            var cacheKey = new FontCacheKey(family, bold, italic);

            if (fontCache.TryGetValue(cacheKey, out var cached))
            {
                syntheticBold = cached.SyntheticBold;
                syntheticItalic = cached.SyntheticItalic;
                return cached.Font;
            }

            return ResolveFontSlow(cacheKey, out syntheticBold, out syntheticItalic);
        }

        private TtfFont ResolveFontSlow(FontCacheKey cacheKey, out bool syntheticBold, out bool syntheticItalic)
        {
            var request = new FontStyleRequest(
                cacheKey.Bold ? 700 : 400,
                5,
                cacheKey.Italic ? FontSlant.Italic : FontSlant.Upright);

            TtfFont font = null;
            if (!string.IsNullOrWhiteSpace(cacheKey.Family))
                font = FontManager.Default.MatchFamily(cacheKey.Family, request);

            if (font is null)
            {
                foreach (var candidate in FallbackCandidates)
                {
                    font = FontManager.Default.MatchFamily(candidate, request);
                    if (font is not null)
                        break;
                }
            }

            if (font is null)
            {
                var families = FontManager.Default.FontFamilies;
                if (families.Count > 0)
                    font = FontManager.Default.MatchFamily(families[0], request);
            }

            font ??= FontApi.PlatformFallbackFont;
            if (font is null)
                throw new InvalidOperationException($"Unable to resolve a font for family '{cacheKey.Family}'.");

            syntheticBold = cacheKey.Bold && font.WeightClass < 600;
            syntheticItalic = cacheKey.Italic && !font.IsItalic;

            var resolution = new FontResolution(font, syntheticBold, syntheticItalic);
            fontCache.TryAdd(cacheKey, resolution);
            return font;
        }

        private LayoutBounds ComputeLayoutBounds(string text, TtfFont font, int fontSize)
        {
            if (string.IsNullOrEmpty(text) || fontSize <= 0)
                return default;

            var key = new BoundsKey(text, font, fontSize);
            if (boundsCache.TryGetValue(key, out var cached))
                return cached;

            var bounds = CalculateLayoutBounds(text, font, fontSize);
            if (boundsCache.TryAdd(key, bounds))
            {
                boundsCacheOrder.Enqueue(key);
                while (boundsCache.Count > MaxBoundsCacheEntries && boundsCacheOrder.TryDequeue(out var oldest))
                    boundsCache.TryRemove(oldest, out _);
            }

            return bounds;
        }

        private SolidColorBrush GetOrCreateBrush(Vector4 color)
        {
            if (textBrushCache.TryGetValue(color, out var brush))
                return brush;

            if (textBrushCache.Count >= MaxBrushCacheEntries)
                textBrushCache.Clear();

            brush = new SolidColorBrush(color);
            textBrushCache.TryAdd(color, brush);
            return brush;
        }

        private Pen GetOrCreateDecorationPen(Vector4 color, SolidColorBrush brush, float thickness)
        {
            var key = new DecorationPenKey(color, thickness);
            if (decorationPenCache.TryGetValue(key, out var pen))
                return pen;

            if (decorationPenCache.Count >= MaxBrushCacheEntries)
                decorationPenCache.Clear();

            pen = new Pen(brush, thickness);
            decorationPenCache.TryAdd(key, pen);
            return pen;
        }

        private static LayoutBounds CalculateLayoutBounds(string text, TtfFont font, int fontSize)
        {
            var layout = new TextLayout(
                text,
                font,
                fontSize,
                float.PositiveInfinity,
                TextAlignment.Left,
                atlas: null,
                shapingOptions: null,
                formattingOptions: TextLayoutFormattingOptions.Default);

            var glyphs = layout.Glyphs;
            if (glyphs.Count == 0)
                return default;

            var left = float.PositiveInfinity;
            var top = float.PositiveInfinity;
            var right = float.NegativeInfinity;
            var bottom = float.NegativeInfinity;
            var firstLineAscent = font.UnitsPerEm > 0 ? font.Ascender * (fontSize / (float)font.UnitsPerEm) : 0f;
            var currentLineY = glyphs[0].Position.Y;
            var penX = 0f;
            var index = 0;

            while (index < glyphs.Count)
            {
                if (MathF.Abs(glyphs[index].Position.Y - currentLineY) > 0.01f)
                {
                    currentLineY = glyphs[index].Position.Y;
                    penX = 0f;
                }

                var runFont = glyphs[index].Font;
                var runStart = penX;
                var advance = 0f;
                var runCount = 0;

                while (index < glyphs.Count &&
                       ReferenceEquals(glyphs[index].Font, runFont) &&
                       MathF.Abs(glyphs[index].Position.Y - currentLineY) <= 0.01f)
                {
                    var glyph = glyphs[index];
                    var glyphAdvance = glyph.Glyph.Advance;
                    if (!(glyphAdvance > 0f))
                        glyphAdvance = runFont.GetAdvanceWidth(glyph.GlyphIndex, fontSize);
                    advance += glyphAdvance;
                    runCount++;
                    index++;
                }

                if (runCount == 0 || !(runFont.UnitsPerEm > 0))
                    continue;

                var runScale = fontSize / (float)runFont.UnitsPerEm;
                var lineBaseline = currentLineY - firstLineAscent;
                var runTop = lineBaseline - runFont.Ascender * runScale;
                var runBottom = lineBaseline - runFont.Descender * runScale;

                left = Math.Min(left, runStart);
                right = Math.Max(right, runStart + advance);
                top = Math.Min(top, runTop);
                bottom = Math.Max(bottom, runBottom);
                penX += advance;
            }

            if (float.IsPositiveInfinity(left) || float.IsNegativeInfinity(right))
                return default;

            return new LayoutBounds(left, top, right, bottom);
        }

        public Vector2 MeasureString(string text, Vector2 scale, int fontSize, FontStyle style, IFontHandle handle)
        {
            text ??= string.Empty;
            if (scale.X == 0 || scale.Y == 0 || text.Length == 0)
                return Vector2.Zero;

            var font = ResolveFont(handle, style, out _, out _);
            var bounds = ComputeLayoutBounds(text, font, fontSize);
            return new Vector2(
                (bounds.Right - bounds.Left) * Math.Abs(scale.X),
                (bounds.Bottom - bounds.Top) * Math.Abs(scale.Y));
        }

        internal void Draw(
            SceneDrawingContext context,
            IPerfomenceMonitor performanceMonitor,
            string text,
            Vector2 pos,
            Vector2 scale,
            int fontSize,
            float rotate,
            Vector4 color,
            Vector2 origin,
            FontStyle style,
            IFontHandle handle,
            Matrix4x4 baseTransform,
            out Vector2? measureTextSize)
        {
            text ??= string.Empty;

            if (scale.X == 0 || scale.Y == 0 || text.Length == 0)
            {
                measureTextSize = Vector2.Zero;
                return;
            }

            var font = ResolveFont(handle, style, out var syntheticBold, out var syntheticItalic);
            var bounds = ComputeLayoutBounds(text, font, fontSize);
            measureTextSize = new Vector2(
                (bounds.Right - bounds.Left) * Math.Abs(scale.X),
                (bounds.Bottom - bounds.Top) * Math.Abs(scale.Y));

            var offsetPos = new Vector2(
                bounds.Left + origin.X * (bounds.Right - bounds.Left),
                -bounds.Top - origin.Y * (bounds.Bottom - bounds.Top));
            var baseline = new Vector2(-offsetPos.X, offsetPos.Y);
            var metricsScale = font.UnitsPerEm > 0 ? fontSize / (float)font.UnitsPerEm : 0f;
            // ProGPU TextLayout already offsets glyph Y by Font.Ascender * metricsScale, so DrawText expects the text-box top-left.
            var textOrigin = new Vector2(baseline.X, baseline.Y - font.Ascender * metricsScale);

            var textTransform =
                Matrix4x4.CreateScale(scale.X, scale.Y, 1f) *
                Matrix4x4.CreateRotationZ(rotate) *
                Matrix4x4.CreateTranslation(pos.X, -pos.Y, 0f) *
                Matrix4x4.CreateScale(1f, -1f, 1f) *
                baseTransform;

            var textRenderingMode = cachedDisableAntialiasing
                ? TextRenderingMode.Aliased
                : TextRenderingMode.Grayscale;

            var brush = GetOrCreateBrush(color);
            context.DrawText(
                text,
                font,
                fontSize,
                brush,
                textOrigin,
                textTransform,
                isBold: syntheticBold,
                isItalic: syntheticItalic,
                rotation: 0f,
                textRenderingMode: textRenderingMode,
                textHintingMode: TextHintingMode.Auto,
                useVectorGlyphRendering: false,
                textShapingOptions: null,
                textAlignment: TextAlignment.Left);

            var isUnderline = (style & FontStyle.Underline) != 0;
            var isStrike = (style & FontStyle.Strike) != 0;
            if ((isUnderline || isStrike) && metricsScale > 0f)
            {
                var thickness = (font.UnderlineThickness ?? 0) * metricsScale;
                if (thickness <= 0f)
                    thickness = 2f;

                var pen = GetOrCreateDecorationPen(color, brush, thickness);
                if (isUnderline)
                {
                    // OpenType post.underlinePosition is Y-up (negative below baseline); subtract in Y-down space.
                    var underlinePosFUnits = font.UnderlinePosition ?? (short)(-font.UnitsPerEm / 10);
                    var underlineY = baseline.Y - underlinePosFUnits * metricsScale;
                    context.DrawLine(
                        pen,
                        new Vector2(baseline.X + bounds.Left, underlineY),
                        new Vector2(baseline.X + bounds.Right, underlineY),
                        textTransform);
                }
                if (isStrike)
                {
                    var xHeight = font.XHeight ?? (short)(font.UnitsPerEm / 2);
                    var strikeY = baseline.Y - (xHeight * metricsScale) * 0.5f;
                    context.DrawLine(
                        pen,
                        new Vector2(baseline.X + bounds.Left, strikeY),
                        new Vector2(baseline.X + bounds.Right, strikeY),
                        textTransform);
                }
            }

            (performanceMonitor ?? DummyPerformenceMonitor.Instance).CountDrawCall();
        }
    }
}
