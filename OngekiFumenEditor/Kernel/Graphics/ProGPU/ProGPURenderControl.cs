using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Numerics;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.ProGPU;
using System.Windows.Threading;
using OngekiFumenEditor.Kernel.Graphics.DrawCommands;
using OngekiFumenEditor.Kernel.Graphics.Performence;
using OngekiFumenEditor.Utils;
using ProGPU.Backend;
using ProGPU.Wpf.Interop;
using Silk.NET.WebGPU;
using ProGpuCompositor = ProGPU.Scene.Compositor;
using ProGpuCompositorOptions = ProGPU.Scene.CompositorOptions;
using ProGpuDrawingVisual = ProGPU.Scene.DrawingVisual;
using ProGpuWgpuContext = ProGPU.Backend.WgpuContext;
using WpfDrawingContext = System.Windows.Media.DrawingContext;

namespace OngekiFumenEditor.Kernel.Graphics.ProGPU
{
    internal sealed class ProGPUCanvasImageProvider : IProGpuContextTextureLeaseSource, IProGpuInvalidatingTextureSource, IPortableNativeImageSource
    {
        private readonly object gate = new();
        private RefCountedGpuTexture currentRefTexture;
        private EventHandler textureChanged;
        private int pixelWidth;
        private int pixelHeight;

        public int PixelWidth
        {
            get => Volatile.Read(ref pixelWidth);
            set => Volatile.Write(ref pixelWidth, value);
        }

        public int PixelHeight
        {
            get => Volatile.Read(ref pixelHeight);
            set => Volatile.Write(ref pixelHeight, value);
        }

        public double DpiX => 96d;
        public double DpiY => 96d;

        internal void SetCurrentTexture(RefCountedGpuTexture refTexture)
        {
            RefCountedGpuTexture previous;
            lock (gate)
            {
                previous = currentRefTexture;
                currentRefTexture = refTexture;
            }

            previous?.Release();
        }

        public event EventHandler TextureChanged
        {
            add
            {
                lock (gate)
                    textureChanged += value;
            }
            remove
            {
                lock (gate)
                    textureChanged -= value;
            }
        }

        public bool TryGetPortableNativeImage(out object nativeImage)
        {
            nativeImage = this;
            return true;
        }

        public bool TryGetGpuTexture(out GpuTexture texture)
        {
            RefCountedGpuTexture current;
            lock (gate)
                current = currentRefTexture;

            if (current is not null && IsUsable(current.Texture))
            {
                texture = current.Texture;
                return true;
            }

            texture = null;
            return false;
        }

        public bool TryGetGpuTexture(ProGpuWgpuContext requiredContext, out GpuTexture texture)
        {
            if (requiredContext is null)
            {
                texture = null;
                return false;
            }

            RefCountedGpuTexture current;
            lock (gate)
                current = currentRefTexture;

            if (current is not null && IsUsable(current.Texture) && current.Texture.Context.SharesDeviceWith(requiredContext))
            {
                texture = current.Texture;
                return true;
            }

            texture = null;
            return false;
        }

        public bool TryAcquireGpuTextureLease(out IProGpuTextureLease lease)
        {
            lock (gate)
            {
                if (currentRefTexture is not null &&
                    IsUsable(currentRefTexture.Texture) &&
                    currentRefTexture.TryAddRef())
                {
                    lease = new ProGPUCanvasTextureLease(currentRefTexture);
                    return true;
                }
            }

            lease = null;
            return false;
        }

        public bool TryAcquireGpuTextureLease(ProGpuWgpuContext requiredContext, out IProGpuTextureLease lease)
        {
            if (requiredContext is not null)
            {
                lock (gate)
                {
                    if (currentRefTexture is not null &&
                        IsUsable(currentRefTexture.Texture) &&
                        currentRefTexture.Texture.Context.SharesDeviceWith(requiredContext) &&
                        currentRefTexture.TryAddRef())
                    {
                        lease = new ProGPUCanvasTextureLease(currentRefTexture);
                        return true;
                    }
                }
            }

            lease = null;
            return false;
        }

        public void RaiseTextureChanged()
        {
            EventHandler handler;
            lock (gate)
                handler = textureChanged;
            handler?.Invoke(this, EventArgs.Empty);
        }

        internal void Reset()
        {
            RefCountedGpuTexture previous;
            lock (gate)
            {
                previous = currentRefTexture;
                currentRefTexture = null;
                textureChanged = null;
            }

            previous?.Release();
        }

        private static bool IsUsable(GpuTexture texture)
        {
            return texture is { IsDisposed: false } &&
                   texture.Context is { IsDisposed: false, IsDeviceLost: false };
        }
    }

    internal sealed class RefCountedGpuTexture
    {
        private readonly GpuTexture texture;
        private int refCount = 1;

        public RefCountedGpuTexture(GpuTexture texture)
        {
            this.texture = texture ?? throw new ArgumentNullException(nameof(texture));
        }

        public GpuTexture Texture => texture;

        public bool TryAddRef()
        {
            while (true)
            {
                var current = Volatile.Read(ref refCount);
                if (current <= 0)
                    return false;
                if (Interlocked.CompareExchange(ref refCount, current + 1, current) == current)
                    return true;
            }
        }

        public void Release()
        {
            if (Interlocked.Decrement(ref refCount) != 0)
                return;

            if (texture.IsDisposed)
                return;

            var ctx = texture.Context;
            if (ctx is not null)
            {
                lock (ctx.RenderLock)
                {
                    if (!texture.IsDisposed)
                        texture.Dispose();
                }
            }
            else
            {
                texture.Dispose();
            }
        }
    }

    internal sealed class ProGPUCanvasTextureLease : IProGpuTextureLease
    {
        private readonly RefCountedGpuTexture owner;
        private int disposed;

        public ProGPUCanvasTextureLease(RefCountedGpuTexture owner)
        {
            this.owner = owner ?? throw new ArgumentNullException(nameof(owner));
        }

        public GpuTexture Texture => owner.Texture;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0)
                owner.Release();
        }
    }

    public sealed class ProGPURenderControl : FrameworkElement
    {
        private static readonly object PortableRenderControlsGate = new();
        private static readonly List<WeakReference<ProGPURenderControl>> PortableRenderControls = new();
        private static volatile WeakReference<ProGPURenderControl>[] s_portableControlRefs =
            Array.Empty<WeakReference<ProGPURenderControl>>();

        private readonly bool designMode;
        private readonly ProGPUCanvasImageProvider imageProvider = new();
        private readonly ProGPUDrawCommandListReplay replay = new();

        private ProGpuWpfWindowHost cachedWindowHost;
        private ProGpuWpfWindowHost boundHost;
        private ProGpuWgpuContext boundContext;
        private ProGpuCompositor compositor;
        private RefCountedGpuTexture canvasTextureRef;
        private ImageSource canvasImageSource;
        private ProGpuDrawingVisual replayVisual;
        private int canvasPixelWidth;
        private int canvasPixelHeight;
        private bool standaloneFrameScheduled;

        public ProGPURenderControl()
        {
            designMode = DesignerProperties.GetIsInDesignMode(this);

            if (LibreWpfRuntime.IsActive)
            {
                PresentationSource.AddSourceChangedHandler(this, OnPresentationSourceChanged);
                RegisterPortableRenderControl(this);
            }
        }

        internal ProGPURenderContext CurrentRenderContext { get; set; }

        internal static bool TryGetHostFrameSyncState(
            IRenderContext renderContext,
            out bool isVSyncActive,
            out long presentedFrameCount)
        {
            if (renderContext is ProGPURenderContext { Control: { } control } &&
                control.boundHost is { } host)
            {
                isVSyncActive = host.CompositionTarget?.Context is { IsDisposed: false, VSync: true };
                presentedFrameCount = host.PresentedFrameCount;
                return true;
            }

            isVSyncActive = false;
            presentedFrameCount = 0;
            return false;
        }

        private void OnPresentationSourceChanged(object sender, SourceChangedEventArgs e)
        {
            Volatile.Write(ref cachedWindowHost, null);
        }

        private static void RegisterPortableRenderControl(ProGPURenderControl control)
        {
            lock (PortableRenderControlsGate)
            {
                PruneDeadEntriesLocked();
                PortableRenderControls.Add(new WeakReference<ProGPURenderControl>(control));
                s_portableControlRefs = PortableRenderControls.ToArray();
            }
        }

        private static void PruneDeadControlReferences()
        {
            lock (PortableRenderControlsGate)
            {
                if (PruneDeadEntriesLocked())
                    s_portableControlRefs = PortableRenderControls.ToArray();
            }
        }

        private static bool PruneDeadEntriesLocked()
        {
            var removed = false;
            for (var i = PortableRenderControls.Count - 1; i >= 0; i--)
            {
                if (!PortableRenderControls[i].TryGetTarget(out _))
                {
                    PortableRenderControls.RemoveAt(i);
                    removed = true;
                }
            }

            return removed;
        }

        private bool MatchesHost(ProGpuWpfWindowHost host)
        {
            if (!IsVisible)
                return false;

            // Never fall back to stale boundHost after PresentationSource changes (e.g. AvalonDock float/undock).
            var resolved = Volatile.Read(ref cachedWindowHost);
            if (resolved is null)
            {
                if (Window.GetWindow(this) is not { } window ||
                    !ProGpuWpfDiagnostics.TryGetWindowHost(window, out resolved) ||
                    resolved is null)
                {
                    return false;
                }

                Volatile.Write(ref cachedWindowHost, resolved);
            }

            return ReferenceEquals(resolved, host);
        }

        internal static ProGpuWgpuContext TryGetAnyLiveContext()
        {
            var refs = s_portableControlRefs;
            var sawDeadRef = false;
            for (var i = 0; i < refs.Length; i++)
            {
                if (!refs[i].TryGetTarget(out var control))
                {
                    sawDeadRef = true;
                    continue;
                }

                var ctx = Volatile.Read(ref control.boundContext);
                if (ctx is { IsDisposed: false, IsDeviceLost: false })
                {
                    if (sawDeadRef)
                        PruneDeadControlReferences();
                    return ctx;
                }
            }

            if (sawDeadRef)
                PruneDeadControlReferences();

            if (LibreWpfRuntime.IsActive)
            {
                try
                {
                    foreach (var activeHost in WpfPortableWindowActivation.GetActiveHosts())
                    {
                        var ctx = activeHost?.CompositionTarget?.Context;
                        if (ctx is { IsDisposed: false, IsDeviceLost: false })
                            return ctx;
                    }
                }
                catch
                {
                }
            }

            return null;
        }

        internal static bool HasActiveRenderControls(ProGpuWpfWindowHost host)
        {
            var refs = s_portableControlRefs;
            var sawDeadRef = false;
            var active = false;
            for (var i = 0; i < refs.Length; i++)
            {
                if (!refs[i].TryGetTarget(out var control))
                {
                    sawDeadRef = true;
                    continue;
                }

                if (control.MatchesHost(host))
                {
                    active = true;
                    break;
                }
            }

            if (sawDeadRef)
                PruneDeadControlReferences();

            return active;
        }

        internal static void NotifyHostRenderTick(ProGpuWpfWindowHost host)
        {
            var refs = s_portableControlRefs;
            var sawDeadRef = false;
            for (var i = 0; i < refs.Length; i++)
            {
                if (!refs[i].TryGetTarget(out var control))
                {
                    sawDeadRef = true;
                    continue;
                }

                if (control.MatchesHost(host))
                    control.RenderFromHostTick();
            }

            if (sawDeadRef)
                PruneDeadControlReferences();
        }

        private void RenderFromHostTick()
        {
            if (designMode)
                return;

            var previousImageSource = canvasImageSource;
            var prepared = TryEnsureRendererResources(out _, out var textureRecreated);
            if (!prepared)
                return;

            if (!ReferenceEquals(previousImageSource, canvasImageSource))
                InvalidateVisual();

            CurrentRenderContext?.RenderFrame(forceRender: textureRecreated);
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            InvalidateVisual();
        }

        internal void RequestStandaloneRender()
        {
            if (standaloneFrameScheduled)
                return;
            standaloneFrameScheduled = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                standaloneFrameScheduled = false;
                if (designMode)
                    return;
                var prepared = TryEnsureRendererResources(out _, out var textureRecreated);
                // Keep invoking RenderFrame once even when minimized so FumenVisualEditor can signal its first-frame TCS.
                CurrentRenderContext?.RenderFrame(forceRender: true);
                if (prepared || textureRecreated)
                    InvalidateVisual();
            }));
        }

        protected override void OnRender(WpfDrawingContext drawingContext)
        {
            base.OnRender(drawingContext);

            if (designMode)
                return;

            if (!TryEnsureRendererResources(out var logicalSize, out var textureRecreated))
                return;

            CurrentRenderContext?.RenderFrame(forceRender: textureRecreated);

            if (canvasImageSource is not null)
                drawingContext.DrawImage(canvasImageSource, new Rect(0, 0, logicalSize.Width, logicalSize.Height));
        }

        private bool TryEnsureRendererResources(out Size logicalSize, out bool textureRecreated)
        {
            logicalSize = default;
            textureRecreated = false;

            var presentationSource = PresentationSource.FromVisual(this);
            if (Visibility != Visibility.Visible || presentationSource is null)
                return false;

            var w = ActualWidth;
            var h = ActualHeight;
            if (!IsPositive(w) || !IsPositive(h))
                return false;

            var scaleX = 1f;
            var scaleY = 1f;
            if (presentationSource.CompositionTarget is { } compositionTarget)
            {
                var transform = compositionTarget.TransformToDevice;
                scaleX = (float)transform.M11;
                scaleY = (float)transform.M22;
            }

            if (!(scaleX > 0f) || !float.IsFinite(scaleX) || !(scaleY > 0f) || !float.IsFinite(scaleY))
            {
                var dpi = VisualTreeHelper.GetDpi(this);
                scaleX = (float)dpi.DpiScaleX;
                scaleY = (float)dpi.DpiScaleY;
                if (!(scaleX > 0f) || !float.IsFinite(scaleX) || !(scaleY > 0f) || !float.IsFinite(scaleY))
                {
                    scaleX = 1f;
                    scaleY = 1f;
                }
            }

            logicalSize = new Size(w, h);
            var pixelWidth = Math.Max(1, (int)Math.Round(w * scaleX));
            var pixelHeight = Math.Max(1, (int)Math.Round(h * scaleY));

            var host = Volatile.Read(ref cachedWindowHost);
            if (host is null)
            {
                if (Window.GetWindow(this) is not { } window ||
                    !ProGpuWpfDiagnostics.TryGetWindowHost(window, out host) ||
                    host is null)
                {
                    return false;
                }

                Volatile.Write(ref cachedWindowHost, host);
            }

            if (host.CompositionTarget is not { } target)
                return false;

            var context = target.Context;
            if (context is null || context.IsDisposed || context.IsDeviceLost)
                return false;

            if (!ReferenceEquals(host, boundHost) || !ReferenceEquals(context, boundContext))
            {
                ReleaseRenderer();
                boundHost = host;
                Volatile.Write(ref cachedWindowHost, host);
                Volatile.Write(ref boundContext, context);
                boundHost.RenderDeviceRecreated += OnRenderDeviceRecreated;
            }

            if (compositor is null)
            {
                lock (context.RenderLock)
                {
                    if (context.IsDisposed || context.IsDeviceLost)
                        return false;

                    compositor = new ProGpuCompositor(
                        context,
                        TextureFormat.Rgba8Unorm,
                        ProGpuCompositorOptions.Default with { EnableGpuHitTesting = false });
                }
            }

            if (canvasTextureRef is null || canvasTextureRef.Texture.IsDisposed || pixelWidth != canvasPixelWidth || pixelHeight != canvasPixelHeight)
            {
                GpuTexture newTexture;
                lock (context.RenderLock)
                {
                    if (context.IsDisposed || context.IsDeviceLost)
                        return false;

                    newTexture = new GpuTexture(
                        context,
                        (uint)pixelWidth,
                        (uint)pixelHeight,
                        TextureFormat.Rgba8Unorm,
                        TextureUsage.RenderAttachment | TextureUsage.CopySrc | TextureUsage.CopyDst | TextureUsage.TextureBinding,
                        "Ongeki Editor Canvas",
                        alphaMode: GpuTextureAlphaMode.Premultiplied);
                }

                var newRef = new RefCountedGpuTexture(newTexture);
                // Add a second ref for imageProvider so both control and active host leases own independent ref counts.
                newRef.TryAddRef();

                var oldRef = canvasTextureRef;
                canvasTextureRef = newRef;
                canvasPixelWidth = pixelWidth;
                canvasPixelHeight = pixelHeight;
                imageProvider.PixelWidth = pixelWidth;
                imageProvider.PixelHeight = pixelHeight;
                imageProvider.SetCurrentTexture(newRef);
                canvasImageSource = PortableNativeImageSourceFactory.Create(imageProvider);
                imageProvider.RaiseTextureChanged();
                oldRef?.Release();
                textureRecreated = true;
            }

            return true;
        }

        internal void PresentCommands(IPerfomenceMonitor performanceMonitor, DrawCommandList drawCommandList)
        {
            var textureRef = canvasTextureRef;
            var context = boundContext;
            if (compositor is null || textureRef is null || context is null)
                return;

            if (CurrentRenderContext is not { } renderContext)
                return;

            var manager = renderContext.Manager;
            var visual = replayVisual ??= new ProGpuDrawingVisual();

            lock (context.RenderLock)
            {
                if (context.IsDisposed || context.IsDeviceLost || textureRef.Texture.IsDisposed)
                    return;

                visual.Context.Clear();
                visual.Size = new Vector2(canvasPixelWidth, canvasPixelHeight);

                try
                {
                    replay.Present(
                        visual.Context,
                        performanceMonitor,
                        drawCommandList.FrameState,
                        context,
                        compositor,
                        manager.StringDrawing,
                        drawCommandList.Commands);

                    compositor.RenderOffscreen(
                        visual,
                        (uint)canvasPixelWidth,
                        (uint)canvasPixelHeight,
                        textureRef.Texture,
                        0f,
                        1f,
                        clearColor: drawCommandList.FrameState.CleanColor,
                        loadExistingContents: drawCommandList.FrameState.CleanColor is null);
                }
                finally
                {
                    replay.DrainDeferredTextureDisposals();
                }
            }
        }

        internal void ReleaseRenderer()
        {
            if (boundHost is not null)
                boundHost.RenderDeviceRecreated -= OnRenderDeviceRecreated;

            var ctx = boundContext;
            if (ctx is not null)
            {
                lock (ctx.RenderLock)
                {
                    compositor?.Dispose();
                    compositor = null;
                    replay.ResetState();
                }
            }
            else
            {
                compositor?.Dispose();
                compositor = null;
                replay.ResetState();
            }

            imageProvider.Reset();
            var oldRef = canvasTextureRef;
            canvasTextureRef = null;
            oldRef?.Release();

            replayVisual?.Context.Clear();
            replayVisual = null;

            canvasImageSource = null;
            canvasPixelWidth = 0;
            canvasPixelHeight = 0;
            boundHost = null;
            Volatile.Write(ref boundContext, null);

            if (Dispatcher.CheckAccess())
                InvalidateVisual();
            else
                Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(InvalidateVisual));
        }

        private void OnRenderDeviceRecreated(object sender, EventArgs e)
        {
            ReleaseRenderer();
        }

        private static bool IsPositive(double value)
        {
            return double.IsFinite(value) && value > 0;
        }
    }
}
