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
                let innerAlpha = inputColor.a * source.a;
                var straightRgb = vec3<f32>(0.0);
                if (source.a > 0.00001) { straightRgb = source.rgb / source.a; }
                let r = clamp(0.5 * straightRgb.r + 0.5 * straightRgb.g + 0.2, 0.0, 1.0);
                let a = clamp(0.75 * innerAlpha, 0.0, 1.0);
                return vec4<f32>(r * a, r * a, 0.0, a);
            }
            """;

        private sealed class HighlightEntry
        {
            public GpuTexture HighlightOut;
        }

        private sealed class DeviceTextures
        {
            public GpuTexture BaseTexture;
            public bool HighlightShaderFailed;
            public readonly Dictionary<int, HighlightEntry> Highlights = new();
            public readonly List<int> HighlightOrder = new(MaxHighlightEntriesPerContext);
        }

        private byte[] pixels;
        private GpuTexture ownedTexture;
        private readonly int width;
        private readonly int height;
        private readonly object gate = new();
        private readonly Dictionary<WgpuDeviceIdentity, DeviceTextures> texturesByDevice = new();
        private List<WgpuDeviceIdentity> deadDeviceSweepBuffer;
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
            GpuTexture textureToRead;
            WgpuContext ownerContext;
            lock (gate)
            {
                if (disposed)
                    throw new ObjectDisposedException(nameof(ProGPUImage));

                if (pixels is not null)
                    return (byte[])pixels.Clone();

                textureToRead = ownedTexture;
                ownerContext = textureToRead?.Context;
            }

            if (ownerContext is null || textureToRead is null)
                throw new InvalidOperationException("The GPU-backed ProGPUImage device is no longer available for pixel readback.");

            // Acquire RenderLock BEFORE gate to preserve the global lock ordering (RenderLock -> gate).
            lock (ownerContext.RenderLock)
            {
                lock (gate)
                {
                    if (disposed)
                        throw new ObjectDisposedException(nameof(ProGPUImage));

                    var backing = EnsureCpuPixelsUnderRenderLock(throwIfUnavailable: true);
                    return (byte[])backing.Clone();
                }
            }
        }

        internal GpuTexture GetOrCreateTexture(WgpuContext context)
        {
            ArgumentNullException.ThrowIfNull(context);

            // Global lock order: context.RenderLock -> ProGPUImage.gate.
            lock (context.RenderLock)
            {
                if (context.IsDisposed || context.IsDeviceLost)
                    throw new InvalidOperationException("The target WgpuContext is disposed or lost.");

                // Fast path: check existing texture without touching any other device's RenderLock.
                GpuTexture crossDeviceOwned = null;
                lock (gate)
                {
                    if (disposed)
                        throw new ObjectDisposedException(nameof(ProGPUImage));

                    if (IsTextureUsableForContext(ownedTexture, context))
                        return ownedTexture;

                    var deviceKey = context.DeviceIdentity;
                    if (texturesByDevice.TryGetValue(deviceKey, out var existing) && IsBaseTextureUsable(context, existing))
                        return existing.BaseTexture;

                    if (pixels is null && ownedTexture is { IsDisposed: false, Context: { IsDisposed: false, IsDeviceLost: false } owner } && !owner.SharesDeviceWith(context))
                        crossDeviceOwned = ownedTexture;
                }

                // If pixels must be read back from a DIFFERENT device's ownedTexture, do it outside gate and without nesting two RenderLocks?
                // Note: crossDeviceOwned has its own distinct RenderLock; read outside context.RenderLock is avoided by reading first below if needed.
                byte[] crossDevicePixels = null;
                if (crossDeviceOwned is not null)
                {
                    var ownerCtx = crossDeviceOwned.Context;
                    if (ownerCtx is not null)
                    {
                        // Avoid holding two RenderLocks concurrently if locks differ: we already hold context.RenderLock here,
                        // so only read directly when RenderLock is shared; otherwise fall through to the safe helper below.
                        if (ReferenceEquals(ownerCtx.RenderLock, context.RenderLock))
                        {
                            if (!ownerCtx.IsDisposed && !ownerCtx.IsDeviceLost && !crossDeviceOwned.IsDisposed)
                                crossDevicePixels = crossDeviceOwned.ReadPixels();
                        }
                    }
                }

                if (crossDeviceOwned is not null && crossDevicePixels is null)
                {
                    // Release context.RenderLock via separate pre-read on owner device before re-entering context.RenderLock.
                    crossDevicePixels = TryReadOwnedPixelsFromOwnerDevice(crossDeviceOwned);
                }

                lock (gate)
                {
                    if (disposed)
                        throw new ObjectDisposedException(nameof(ProGPUImage));

                    if (crossDevicePixels is not null && pixels is null)
                        pixels = crossDevicePixels;

                    if (IsTextureUsableForContext(ownedTexture, context))
                        return ownedTexture;

                    var deviceKey = context.DeviceIdentity;
                    if (texturesByDevice.TryGetValue(deviceKey, out var entry) && IsBaseTextureUsable(context, entry))
                        return entry.BaseTexture;

                    SweepDeadDevicesLocked(deviceKey);

                    if (entry is not null)
                    {
                        DisposeDeviceEntry(entry, deferredDisposals: null);
                        texturesByDevice.Remove(deviceKey);
                    }

                    var cpuPixels = EnsureCpuPixelsUnderRenderLock(throwIfUnavailable: false);
                    entry = new DeviceTextures();
                    texturesByDevice[deviceKey] = entry;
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
        }

        private byte[] TryReadOwnedPixelsFromOwnerDevice(GpuTexture sourceTexture)
        {
            var ownerCtx = sourceTexture?.Context;
            if (ownerCtx is null)
                return null;

            // Only called when we need cross-device readback; acquire ownerCtx.RenderLock in isolation if not already held.
            if (System.Threading.Monitor.IsEntered(ownerCtx.RenderLock))
            {
                return !ownerCtx.IsDisposed && !ownerCtx.IsDeviceLost && !sourceTexture.IsDisposed
                    ? sourceTexture.ReadPixels()
                    : null;
            }

            if (System.Threading.Monitor.TryEnter(ownerCtx.RenderLock, 50))
            {
                try
                {
                    return !ownerCtx.IsDisposed && !ownerCtx.IsDeviceLost && !sourceTexture.IsDisposed
                        ? sourceTexture.ReadPixels()
                        : null;
                }
                finally
                {
                    System.Threading.Monitor.Exit(ownerCtx.RenderLock);
                }
            }

            return null;
        }

        internal GpuTexture GetOrCreateHighlightTexture(
            WgpuContext context,
            Compositor compositor,
            float sigma,
            List<GpuTexture> deferredDisposals = null)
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

            // Global lock order: context.RenderLock -> ProGPUImage.gate.
            lock (context.RenderLock)
            {
                if (context.IsDisposed || context.IsDeviceLost)
                    throw new InvalidOperationException("The target WgpuContext is disposed or lost.");

                var source = GetOrCreateTexture(context);
                lock (gate)
                {
                    if (disposed)
                        throw new ObjectDisposedException(nameof(ProGPUImage));

                    var deviceKey = context.DeviceIdentity;
                    if (!texturesByDevice.TryGetValue(deviceKey, out var entry))
                    {
                        entry = new DeviceTextures();
                        texturesByDevice[deviceKey] = entry;
                    }

                    if (entry.HighlightShaderFailed)
                        return source;

                    if (entry.Highlights.TryGetValue(key, out var cached) && IsHighlightUsable(context, cached))
                    {
                        TouchHighlightLru(entry.HighlightOrder, key);
                        return cached.HighlightOut;
                    }

                    if (cached is not null)
                    {
                        ReleaseOrDeferHighlight(cached, deferredDisposals);
                        entry.Highlights.Remove(key);
                        entry.HighlightOrder.Remove(key);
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
                            entry.HighlightShaderFailed = true;
                            Log.LogError($"ProGPU highlight shader failed: {parameters.LastError}");
                            DisposeTexture(ref highlightOut);
                            entry.Highlights.Remove(key);
                            entry.HighlightOrder.Remove(key);
                            return source;
                        }

                        while (entry.Highlights.Count >= MaxHighlightEntriesPerContext && entry.HighlightOrder.Count > 0)
                        {
                            var oldestKey = entry.HighlightOrder[0];
                            entry.HighlightOrder.RemoveAt(0);
                            if (entry.Highlights.Remove(oldestKey, out var evicted))
                                ReleaseOrDeferHighlight(evicted, deferredDisposals);
                        }

                        var highlight = new HighlightEntry
                        {
                            HighlightOut = highlightOut
                        };
                        entry.Highlights[key] = highlight;
                        entry.HighlightOrder.Remove(key);
                        entry.HighlightOrder.Add(key);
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
        }

        private byte[] EnsureCpuPixelsUnderRenderLock(bool throwIfUnavailable)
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

        private void SweepDeadDevicesLocked(WgpuDeviceIdentity activeDevice)
        {
            if (texturesByDevice.Count == 0)
                return;

            deadDeviceSweepBuffer?.Clear();
            foreach (var pair in texturesByDevice)
            {
                if (ReferenceEquals(pair.Key, activeDevice))
                    continue;

                if (IsDeviceEntryDead(pair.Value))
                {
                    deadDeviceSweepBuffer ??= new List<WgpuDeviceIdentity>(2);
                    deadDeviceSweepBuffer.Add(pair.Key);
                }
            }

            if (deadDeviceSweepBuffer is { Count: > 0 })
            {
                foreach (var dead in deadDeviceSweepBuffer)
                {
                    if (texturesByDevice.Remove(dead, out var deadEntry))
                        DisposeDeviceEntry(deadEntry, deferredDisposals: null);
                }
                deadDeviceSweepBuffer.Clear();
            }
        }

        private static bool IsDeviceEntryDead(DeviceTextures entry)
        {
            if (entry.BaseTexture is { IsDisposed: false, Context: { IsDisposed: false, IsDeviceLost: false } })
                return false;

            foreach (var highlight in entry.Highlights.Values)
            {
                if (highlight.HighlightOut is { IsDisposed: false, Context: { IsDisposed: false, IsDeviceLost: false } })
                    return false;
            }

            return true;
        }

        private static void TouchHighlightLru(List<int> order, int key)
        {
            var lastIndex = order.Count - 1;
            if (lastIndex >= 0 && order[lastIndex] == key)
                return;

            order.Remove(key);
            order.Add(key);
        }

        private static bool IsTextureUsableForContext(GpuTexture texture, WgpuContext context)
        {
            return !context.IsDisposed &&
                   !context.IsDeviceLost &&
                   texture is { IsDisposed: false, Context: { IsDisposed: false, IsDeviceLost: false } owner } &&
                   owner.SharesDeviceWith(context);
        }

        private static bool IsBaseTextureUsable(WgpuContext context, DeviceTextures entry)
        {
            return IsTextureUsableForContext(entry.BaseTexture, context);
        }

        private static bool IsHighlightUsable(WgpuContext context, HighlightEntry entry)
        {
            return IsTextureUsableForContext(entry.HighlightOut, context);
        }

        private static void DisposeDeviceEntry(DeviceTextures entry, List<GpuTexture> deferredDisposals)
        {
            foreach (var highlight in entry.Highlights.Values)
                ReleaseOrDeferHighlight(highlight, deferredDisposals);
            entry.Highlights.Clear();
            entry.HighlightOrder.Clear();
            DisposeTextureSafe(ref entry.BaseTexture);
        }

        private static void ReleaseOrDeferHighlight(HighlightEntry highlight, List<GpuTexture> deferredDisposals)
        {
            var current = highlight.HighlightOut;
            highlight.HighlightOut = null;
            if (current is null || current.IsDisposed)
                return;

            if (deferredDisposals is not null)
                deferredDisposals.Add(current);
            else
                DisposeTextureSafe(ref current);
        }

        private static void DisposeTexture(ref GpuTexture texture)
        {
            var current = texture;
            texture = null;
            if (current is not null && !current.IsDisposed)
                current.Dispose();
        }

        private static void DisposeTextureSafe(ref GpuTexture texture)
        {
            var current = texture;
            texture = null;
            if (current is null || current.IsDisposed)
                return;

            var ctx = current.Context;
            if (ctx is not null && !System.Threading.Monitor.IsEntered(ctx.RenderLock))
            {
                lock (ctx.RenderLock)
                {
                    if (!current.IsDisposed)
                        current.Dispose();
                }
            }
            else
            {
                current.Dispose();
            }
        }

        public void Dispose()
        {
            GpuTexture detachedOwned;
            List<DeviceTextures> detachedEntries = null;
            lock (gate)
            {
                if (disposed)
                    return;
                disposed = true;

                detachedOwned = ownedTexture;
                ownedTexture = null;
                if (texturesByDevice.Count > 0)
                {
                    detachedEntries = new List<DeviceTextures>(texturesByDevice.Values);
                    texturesByDevice.Clear();
                }
            }

            // Dispose GPU textures outside gate so RenderLock -> gate lock order is never inverted.
            DisposeTextureSafe(ref detachedOwned);
            if (detachedEntries is not null)
            {
                foreach (var entry in detachedEntries)
                    DisposeDeviceEntry(entry, deferredDisposals: null);
            }
        }
    }
}
