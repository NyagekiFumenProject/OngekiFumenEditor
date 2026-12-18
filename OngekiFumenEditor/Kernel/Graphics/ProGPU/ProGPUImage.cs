using System;
using System.Collections.Generic;
using System.Numerics;
using OngekiFumenEditor.Utils;
using ProGPU.Backend;
using ProGPU.Scene;
using ProGPU.Vector;
using Silk.NET.WebGPU;
using SceneRect = ProGPU.Scene.Rect;

namespace OngekiFumenEditor.Kernel.Graphics.ProGPU
{
    public sealed class ProGPUImage : IImage
    {
        private const string HighlightShader = """
            fn wpf_effect_main(uv: vec2<f32>, inputColor: vec4<f32>) -> vec4<f32> {
                let source = wpf_sample_register(1u, uv);
                let inner = inputColor * source;
                var straight = vec4<f32>(0.0);
                if (inner.a > 0.00001) { straight = vec4<f32>(inner.rgb / inner.a, inner.a); }
                let r = clamp(0.5 * straight.r + 0.5 * straight.g + 0.2, 0.0, 1.0);
                let a = clamp(0.75 * straight.a, 0.0, 1.0);
                return vec4<f32>(r * a, r * a, a * 0.0, a);
            }
            """;

        private sealed class HighlightEntry
        {
            public GpuTexture BlurTemp;
            public GpuTexture BlurOut;
            public GpuTexture HighlightOut;
        }

        private sealed class ContextTextures
        {
            public GpuTexture BaseTexture;
            public readonly Dictionary<int, HighlightEntry> Highlights = new();
        }

        private readonly byte[] pixels;
        private readonly int width;
        private readonly int height;
        private readonly object gate = new();
        private readonly Dictionary<WgpuContext, ContextTextures> texturesByContext = new();
        private bool disposed;

        public ProGPUImage(byte[] premultipliedRgba32, int width, int height)
        {
            if (width <= 0)
                throw new ArgumentOutOfRangeException(nameof(width), width, "Image width must be greater than 0.");
            if (height <= 0)
                throw new ArgumentOutOfRangeException(nameof(height), height, "Image height must be greater than 0.");
            if (premultipliedRgba32 is null)
                throw new ArgumentNullException(nameof(premultipliedRgba32));

            var expectedLength = checked(width * height * 4);
            if (premultipliedRgba32.Length != expectedLength)
                throw new ArgumentException($"Pixel buffer length {premultipliedRgba32.Length} does not match {width}x{height}x4 ({expectedLength}).", nameof(premultipliedRgba32));

            pixels = premultipliedRgba32;
            this.width = width;
            this.height = height;
        }

        public int Width => width;
        public int Height => height;
        public TextureWrapMode TextureWrapT { get; set; } = TextureWrapMode.Clamp;
        public TextureWrapMode TextureWrapS { get; set; } = TextureWrapMode.Clamp;

        public byte[] CopyPixelsRgba32Premultiplied()
        {
            return (byte[])pixels.Clone();
        }

        internal GpuTexture GetOrCreateTexture(WgpuContext context)
        {
            ArgumentNullException.ThrowIfNull(context);

            lock (gate)
            {
                if (disposed)
                    throw new ObjectDisposedException(nameof(ProGPUImage));

                if (texturesByContext.TryGetValue(context, out var entry) && IsBaseTextureUsable(context, entry))
                    return entry.BaseTexture;

                if (entry is not null)
                {
                    DisposeContextEntry(entry);
                    texturesByContext.Remove(context);
                }

                entry = new ContextTextures();
                texturesByContext[context] = entry;
                entry.BaseTexture = new GpuTexture(
                    context,
                    (uint)width,
                    (uint)height,
                    TextureFormat.Rgba8Unorm,
                    TextureUsage.TextureBinding | TextureUsage.CopyDst,
                    "ProGPU Image",
                    alphaMode: GpuTextureAlphaMode.Premultiplied);
                entry.BaseTexture.WritePixels<byte>(pixels);
                return entry.BaseTexture;
            }
        }

        internal GpuTexture GetOrCreateHighlightTexture(WgpuContext context, Compositor compositor, float sigma)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(compositor);

            if (!float.IsFinite(sigma) || sigma <= 0f)
                return GetOrCreateTexture(context);

            var key = BitConverter.SingleToInt32Bits(sigma);

            lock (gate)
            {
                if (disposed)
                    throw new ObjectDisposedException(nameof(ProGPUImage));

                var source = GetOrCreateTexture(context);
                if (!texturesByContext.TryGetValue(context, out var entry))
                {
                    // GetOrCreateTexture must have created the entry unless disposed was set concurrently.
                    throw new InvalidOperationException("ProGPU image texture cache entry was not created.");
                }

                if (entry.Highlights.TryGetValue(key, out var cached) && IsHighlightUsable(context, cached))
                    return cached.HighlightOut;

                if (cached is not null)
                    DisposeHighlight(cached);

                GpuTexture blurTemp = null;
                GpuTexture blurOut = null;
                GpuTexture highlightOut = null;
                try
                {
                    blurTemp = new GpuTexture(
                        context,
                        (uint)width,
                        (uint)height,
                        TextureFormat.Rgba8Unorm,
                        TextureUsage.TextureBinding | TextureUsage.StorageBinding,
                        "ProGPU Highlight Temp",
                        alphaMode: GpuTextureAlphaMode.Premultiplied);
                    blurOut = new GpuTexture(
                        context,
                        (uint)width,
                        (uint)height,
                        TextureFormat.Rgba8Unorm,
                        TextureUsage.TextureBinding | TextureUsage.StorageBinding,
                        "ProGPU Highlight Blur",
                        alphaMode: GpuTextureAlphaMode.Premultiplied);
                    highlightOut = new GpuTexture(
                        context,
                        (uint)width,
                        (uint)height,
                        TextureFormat.Rgba8Unorm,
                        TextureUsage.RenderAttachment | TextureUsage.TextureBinding,
                        "ProGPU Highlight",
                        alphaMode: GpuTextureAlphaMode.Premultiplied);

                    compositor.ApplyGaussianBlur(source, blurTemp, blurOut, sigma, sigma);

                    var parameters = new WpfShaderEffectParams
                    {
                        Texture = blurOut,
                        Rect = new SceneRect(0, 0, width, height),
                        TextureUvBounds = new Vector4(0, 0, 1, 1),
                        ShaderSource = HighlightShader,
                        ShaderKey = ProGPURenderManagerImpl.HighlightShaderKey,
                        Samplers = new[] { new WpfShaderEffectSampler(1, source, TextureSamplingMode.Linear) },
                        SamplingMode = TextureSamplingMode.Linear
                    };

                    var visual = new DrawingVisual
                    {
                        Size = new Vector2(width, height)
                    };
                    visual.Context.DrawWpfShaderEffect(parameters);
                    compositor.RenderOffscreen(
                        visual,
                        (uint)width,
                        (uint)height,
                        highlightOut,
                        0f,
                        1f,
                        clearColor: null,
                        loadExistingContents: false);

                    if (parameters.IsFailed)
                    {
                        Log.LogError($"ProGPU highlight shader failed: {parameters.LastError}");
                        DisposeTexture(ref blurTemp);
                        DisposeTexture(ref blurOut);
                        DisposeTexture(ref highlightOut);
                        entry.Highlights.Remove(key);
                        return source;
                    }

                    var highlight = new HighlightEntry
                    {
                        BlurTemp = blurTemp,
                        BlurOut = blurOut,
                        HighlightOut = highlightOut
                    };
                    entry.Highlights[key] = highlight;
                    return highlightOut;
                }
                catch
                {
                    DisposeTexture(ref blurTemp);
                    DisposeTexture(ref blurOut);
                    DisposeTexture(ref highlightOut);
                    throw;
                }
            }
        }

        private static bool IsBaseTextureUsable(WgpuContext context, ContextTextures entry)
        {
            return !context.IsDisposed &&
                   entry.BaseTexture is { IsDisposed: false, Context: not null } &&
                   entry.BaseTexture.Context.SharesDeviceWith(context);
        }

        private static bool IsHighlightUsable(WgpuContext context, HighlightEntry entry)
        {
            return !context.IsDisposed &&
                   entry.BlurTemp is { IsDisposed: false } &&
                   entry.BlurOut is { IsDisposed: false } &&
                   entry.HighlightOut is { IsDisposed: false, Context: not null } &&
                   entry.HighlightOut.Context.SharesDeviceWith(context);
        }

        private void DisposeContextEntry(ContextTextures entry)
        {
            foreach (var highlight in entry.Highlights.Values)
                DisposeHighlight(highlight);
            entry.Highlights.Clear();
            DisposeTexture(ref entry.BaseTexture);
            entry.BaseTexture = null;
        }

        private static void DisposeHighlight(HighlightEntry highlight)
        {
            DisposeTexture(ref highlight.BlurTemp);
            DisposeTexture(ref highlight.BlurOut);
            DisposeTexture(ref highlight.HighlightOut);
            highlight.HighlightOut = null;
        }

        private static void DisposeTexture(ref GpuTexture texture)
        {
            var current = texture;
            texture = null;
            if (current is not null && !current.IsDisposed)
                current.Dispose();
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed)
                    return;
                disposed = true;

                foreach (var pair in texturesByContext)
                    DisposeContextEntry(pair.Value);
                texturesByContext.Clear();
            }
        }
    }
}
