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
        private const int MaxHighlightEntriesPerContext = 8;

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
            public GpuTexture HighlightOut;
        }

        private sealed class ContextTextures
        {
            public GpuTexture BaseTexture;
            public readonly Dictionary<int, HighlightEntry> Highlights = new();
            public readonly Queue<int> HighlightOrder = new();
        }

        private byte[] pixels;
        private GpuTexture ownedTexture;
        private readonly int width;
        private readonly int height;
        private readonly object gate = new();
        private readonly Dictionary<WgpuContext, ContextTextures> texturesByContext = new();
        private List<WgpuContext> deadContextSweepBuffer;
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

        internal ProGPUImage(GpuTexture ownedGpuTexture)
        {
            ArgumentNullException.ThrowIfNull(ownedGpuTexture);
            if (ownedGpuTexture.Width == 0 || ownedGpuTexture.Height == 0)
                throw new ArgumentOutOfRangeException(nameof(ownedGpuTexture), "GPU texture dimensions must be positive.");

            ownedTexture = ownedGpuTexture;
            width = checked((int)ownedGpuTexture.Width);
            height = checked((int)ownedGpuTexture.Height);
        }

        public int Width => width;
        public int Height => height;
        public TextureWrapMode TextureWrapT { get; set; } = TextureWrapMode.Clamp;
        public TextureWrapMode TextureWrapS { get; set; } = TextureWrapMode.Clamp;

        public byte[] CopyPixelsRgba32Premultiplied()
        {
            lock (gate)
            {
                if (disposed)
                    throw new ObjectDisposedException(nameof(ProGPUImage));

                var backing = EnsureCpuPixelsLocked(throwIfUnavailable: true);
                return (byte[])backing.Clone();
            }
        }

        internal GpuTexture GetOrCreateTexture(WgpuContext context)
        {
            ArgumentNullException.ThrowIfNull(context);

            lock (gate)
            {
                if (disposed)
                    throw new ObjectDisposedException(nameof(ProGPUImage));

                if (IsTextureUsableForContext(ownedTexture, context))
                    return ownedTexture;

                if (texturesByContext.TryGetValue(context, out var entry) && IsBaseTextureUsable(context, entry))
                    return entry.BaseTexture;

                SweepDeadContextsLocked(context);

                if (entry is not null)
                {
                    DisposeContextEntry(entry);
                    texturesByContext.Remove(context);
                }

                var cpuPixels = EnsureCpuPixelsLocked(throwIfUnavailable: false);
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
                entry.BaseTexture.WritePixels<byte>(cpuPixels);
                return entry.BaseTexture;
            }
        }

        internal GpuTexture GetOrCreateHighlightTexture(WgpuContext context, Compositor compositor, float sigma)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(compositor);

            if (!float.IsFinite(sigma) || sigma <= 0f)
                return GetOrCreateTexture(context);

            // Quantize sigma to 1/64 px increments so minor float jitter reuses the cached highlight texture.
            var quantizedSigma = MathF.Round(sigma * 64f) / 64f;
            if (quantizedSigma <= 0f)
                return GetOrCreateTexture(context);
            var key = BitConverter.SingleToInt32Bits(quantizedSigma);

            lock (gate)
            {
                if (disposed)
                    throw new ObjectDisposedException(nameof(ProGPUImage));

                var source = GetOrCreateTexture(context);
                if (!texturesByContext.TryGetValue(context, out var entry))
                {
                    entry = new ContextTextures();
                    texturesByContext[context] = entry;
                }

                if (entry.Highlights.TryGetValue(key, out var cached) && IsHighlightUsable(context, cached))
                    return cached.HighlightOut;

                if (cached is not null)
                {
                    DisposeHighlight(cached);
                    entry.Highlights.Remove(key);
                }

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

                    compositor.ApplyGaussianBlur(source, blurTemp, blurOut, quantizedSigma, quantizedSigma);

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

                    // Temporary blur intermediates are never sampled again after highlightOut is produced.
                    DisposeTexture(ref blurTemp);
                    DisposeTexture(ref blurOut);

                    if (parameters.IsFailed)
                    {
                        Log.LogError($"ProGPU highlight shader failed: {parameters.LastError}");
                        DisposeTexture(ref highlightOut);
                        entry.Highlights.Remove(key);
                        return source;
                    }

                    while (entry.Highlights.Count >= MaxHighlightEntriesPerContext && entry.HighlightOrder.Count > 0)
                    {
                        var oldestKey = entry.HighlightOrder.Dequeue();
                        if (entry.Highlights.Remove(oldestKey, out var evicted))
                            DisposeHighlight(evicted);
                    }

                    var highlight = new HighlightEntry
                    {
                        HighlightOut = highlightOut
                    };
                    entry.Highlights[key] = highlight;
                    entry.HighlightOrder.Enqueue(key);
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

        private byte[] EnsureCpuPixelsLocked(bool throwIfUnavailable)
        {
            if (pixels is not null)
                return pixels;

            if (ownedTexture is { IsDisposed: false, Context: { IsDisposed: false, IsDeviceLost: false } })
            {
                pixels = ownedTexture.ReadPixels();
                return pixels;
            }

            if (throwIfUnavailable)
                throw new InvalidOperationException("The GPU-backed ProGPUImage device is no longer available for pixel readback.");

            Log.LogWarn("GPU-backed ProGPUImage lost its source device before readback; substituting transparent pixels.");
            pixels = new byte[checked(width * height * 4)];
            return pixels;
        }

        private void SweepDeadContextsLocked(WgpuContext activeContext)
        {
            if (texturesByContext.Count == 0)
                return;

            deadContextSweepBuffer?.Clear();
            foreach (var pair in texturesByContext)
            {
                if (ReferenceEquals(pair.Key, activeContext))
                    continue;
                if (pair.Key.IsDisposed || pair.Key.IsDeviceLost)
                {
                    deadContextSweepBuffer ??= new List<WgpuContext>(2);
                    deadContextSweepBuffer.Add(pair.Key);
                }
            }

            if (deadContextSweepBuffer is { Count: > 0 })
            {
                foreach (var dead in deadContextSweepBuffer)
                {
                    if (texturesByContext.Remove(dead, out var deadEntry))
                        DisposeContextEntry(deadEntry);
                }
                deadContextSweepBuffer.Clear();
            }
        }

        private static bool IsTextureUsableForContext(GpuTexture texture, WgpuContext context)
        {
            return !context.IsDisposed &&
                   !context.IsDeviceLost &&
                   texture is { IsDisposed: false, Context: { IsDisposed: false, IsDeviceLost: false } owner } &&
                   owner.SharesDeviceWith(context);
        }

        private static bool IsBaseTextureUsable(WgpuContext context, ContextTextures entry)
        {
            return IsTextureUsableForContext(entry.BaseTexture, context);
        }

        private static bool IsHighlightUsable(WgpuContext context, HighlightEntry entry)
        {
            return IsTextureUsableForContext(entry.HighlightOut, context);
        }

        private static void DisposeContextEntry(ContextTextures entry)
        {
            foreach (var highlight in entry.Highlights.Values)
                DisposeHighlight(highlight);
            entry.Highlights.Clear();
            entry.HighlightOrder.Clear();
            DisposeTexture(ref entry.BaseTexture);
        }

        private static void DisposeHighlight(HighlightEntry highlight)
        {
            DisposeTexture(ref highlight.HighlightOut);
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

                DisposeTexture(ref ownedTexture);
                foreach (var pair in texturesByContext)
                    DisposeContextEntry(pair.Value);
                texturesByContext.Clear();
            }
        }
    }
}
