using System;
using System.Collections.Generic;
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
        private readonly record struct BoundsKey(string Text, TtfFont Font, int FontSize);

        private readonly record struct FontResolution(TtfFont Font, bool SyntheticBold, bool SyntheticItalic);

        private readonly record struct LayoutBounds(float Left, float Top, float Right, float Bottom);

        private const int MaxBoundsCacheEntries = 4096;

        private static readonly Lazy<ProGPUFontHandle[]> defaultSupportFonts = new(
            static () => SystemFontFamilyProvider.GetFamilyNames()
                .Select(x => new ProGPUFontHandle(x))
                .ToArray(),
            LazyThreadSafetyMode.ExecutionAndPublication);

        private readonly object boundsCacheGate = new();
        private readonly Dictionary<BoundsKey, LayoutBounds> boundsCache = new();
        private readonly Queue<BoundsKey> boundsCacheOrder = new();

        private readonly object fontCacheGate = new();
        private readonly Dictionary<(string Family, bool Bold, bool Italic), FontResolution> fontCache = new();

        internal static IReadOnlyList<ProGPUFontHandle> DefaultSupportFonts => defaultSupportFonts.Value;

        public IEnumerable<IFontHandle> SupportFonts => DefaultSupportFonts;

        private static IFontHandle GetDefaultHandle()
        {
            var configured = ProgramSetting.Default.EditorFontFamilyName;
            var fonts = defaultSupportFonts.Value;
            if (!string.IsNullOrWhiteSpace(configured))
            {
                var match = fonts.FirstOrDefault(x => string.Equals(x.FamilyName, configured, StringComparison.OrdinalIgnoreCase));
                return match ?? new ProGPUFontHandle(configured);
            }

            return fonts.FirstOrDefault(x => x.FamilyName.ToLower() == "consola");
        }

        private TtfFont ResolveFont(IFontHandle handle, FontStyle style, out bool syntheticBold, out bool syntheticItalic)
        {
            var family = (handle ?? GetDefaultHandle())?.FamilyName;
            var bold = style.HasFlag(FontStyle.Bold);
            var italic = style.HasFlag(FontStyle.Italic);
            var cacheKey = (family ?? string.Empty, bold, italic);

            lock (fontCacheGate)
            {
                if (fontCache.TryGetValue(cacheKey, out var cached))
                {
                    syntheticBold = cached.SyntheticBold;
                    syntheticItalic = cached.SyntheticItalic;
                    return cached.Font;
                }
            }

            var request = new FontStyleRequest(bold ? 700 : 400, 5, italic ? FontSlant.Italic : FontSlant.Upright);
            TtfFont font = null;
            if (!string.IsNullOrWhiteSpace(family))
                font = FontManager.Default.MatchFamily(family, request);

            if (font is null)
            {
                foreach (var candidate in new[] { "Consolas", "Segoe UI", "Arial", "DejaVu Sans", "Noto Sans" })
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
                throw new InvalidOperationException($"Unable to resolve a font for family '{family}'.");

            syntheticBold = bold && font.WeightClass < 600;
            syntheticItalic = italic && !font.IsItalic;

            var resolution = new FontResolution(font, syntheticBold, syntheticItalic);
            lock (fontCacheGate)
                fontCache[cacheKey] = resolution;

            return font;
        }

        private LayoutBounds ComputeLayoutBounds(string text, TtfFont font, int fontSize)
        {
            if (string.IsNullOrEmpty(text) || fontSize <= 0)
                return default;

            var key = new BoundsKey(text, font, fontSize);
            lock (boundsCacheGate)
            {
                if (boundsCache.TryGetValue(key, out var cached))
                    return cached;
            }

            var bounds = CalculateLayoutBounds(text, font, fontSize);

            lock (boundsCacheGate)
            {
                if (!boundsCache.ContainsKey(key))
                {
                    boundsCache[key] = bounds;
                    boundsCacheOrder.Enqueue(key);
                    while (boundsCacheOrder.Count > MaxBoundsCacheEntries)
                    {
                        var oldest = boundsCacheOrder.Dequeue();
                        boundsCache.Remove(oldest);
                    }
                }
            }

            return bounds;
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
            var penX = 0f;
            var index = 0;

            while (index < glyphs.Count)
            {
                var runFont = glyphs[index].Font;
                var runStart = penX;
                var advance = 0f;
                var runCount = 0;

                while (index < glyphs.Count && ReferenceEquals(glyphs[index].Font, runFont))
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
                var runTop = -runFont.Ascender * runScale;
                var runBottom = -runFont.Descender * runScale;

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
            IRenderContext renderContext,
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

            if (scale.X == 0 || scale.Y == 0)
            {
                measureTextSize = Vector2.Zero;
                return;
            }

            if (text.Length == 0)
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

            var textTransform =
                Matrix4x4.CreateScale(scale.X, scale.Y, 1f) *
                Matrix4x4.CreateRotationZ(rotate) *
                Matrix4x4.CreateTranslation(pos.X, -pos.Y, 0f) *
                Matrix4x4.CreateScale(1f, -1f, 1f) *
                baseTransform;

            var textRenderingMode = ProgramSetting.Default.DisableStringRendererAntialiasing
                ? TextRenderingMode.Aliased
                : TextRenderingMode.Grayscale;

            context.DrawText(
                text,
                font,
                fontSize,
                new SolidColorBrush(color),
                baseline,
                textTransform,
                isBold: syntheticBold,
                isItalic: syntheticItalic,
                rotation: 0f,
                textRenderingMode: textRenderingMode,
                textHintingMode: TextHintingMode.Auto,
                useVectorGlyphRendering: false,
                textShapingOptions: null,
                textAlignment: TextAlignment.Left);

            var isUnderline = style.HasFlag(FontStyle.Underline);
            var isStrike = style.HasFlag(FontStyle.Strike);
            if (isUnderline || isStrike)
            {
                var metricsScale = fontSize / (float)font.UnitsPerEm;
                var thickness = (font.UnderlineThickness ?? 0) * metricsScale;
                if (thickness <= 0f)
                    thickness = 2f;

                var pen = new Pen(new SolidColorBrush(color), thickness);
                if (isUnderline)
                {
                    var underlineY = baseline.Y + (font.UnderlinePosition ?? 0) * metricsScale;
                    context.DrawLine(
                        pen,
                        new Vector2(baseline.X + bounds.Left, underlineY),
                        new Vector2(baseline.X + bounds.Right, underlineY),
                        textTransform);
                }
                else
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

            (renderContext.PerfomenceMonitor ?? DummyPerformenceMonitor.Instance).CountDrawCall();
        }
    }
}
