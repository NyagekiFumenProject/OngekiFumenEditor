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
        private GpuTexture currentTexture;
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

        public GpuTexture CurrentTexture
        {
            get => Volatile.Read(ref currentTexture);
            set => Volatile.Write(ref currentTexture, value);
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
            var current = Volatile.Read(ref currentTexture);
            if (IsUsable(current))
            {
                texture = current;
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

            var current = Volatile.Read(ref currentTexture);
            if (IsUsable(current) && current.Context.SharesDeviceWith(requiredContext))
            {
                texture = current;
                return true;
            }

            texture = null;
            return false;
        }

        public bool TryAcquireGpuTextureLease(out IProGpuTextureLease lease)
        {
            if (TryGetGpuTexture(out var texture))
            {
                lease = new ProGPUCanvasTextureLease(texture);
                return true;
            }

            lease = null;
            return false;
        }

        public bool TryAcquireGpuTextureLease(ProGpuWgpuContext requiredContext, out IProGpuTextureLease lease)
        {
            if (TryGetGpuTexture(requiredContext, out var texture))
            {
                lease = new ProGPUCanvasTextureLease(texture);
                return true;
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
            Volatile.Write(ref currentTexture, null);
            lock (gate)
                textureChanged = null;
        }

        private static bool IsUsable(GpuTexture texture)
        {
            return texture is { IsDisposed: false } &&
                   texture.Context is { IsDisposed: false };
        }
    }

    internal sealed class ProGPUCanvasTextureLease : IProGpuTextureLease
    {
        public ProGPUCanvasTextureLease(GpuTexture texture)
        {
            Texture = texture;
        }

        public GpuTexture Texture { get; }

        public void Dispose()
        {
        }
    }

    public sealed class ProGPURenderControl : FrameworkElement
    {
        private static readonly object PortableRenderControlsGate = new();
        private static readonly List<WeakReference<ProGPURenderControl>> PortableRenderControls = new();

        private readonly bool designMode;
        private readonly ProGPUCanvasImageProvider imageProvider = new();
        private readonly List<GpuTexture> deferredDisposeTextures = new();
        private readonly ProGPUDrawCommandListReplay replay = new();

        private ProGpuWpfWindowHost boundHost;
        private ProGpuWgpuContext boundContext;
        private ProGpuCompositor compositor;
        private GpuTexture canvasTexture;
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
                lock (PortableRenderControlsGate)
                {
                    PortableRenderControls.Add(new WeakReference<ProGPURenderControl>(this));
                }
            }
        }

        internal ProGPURenderContext CurrentRenderContext { get; set; }

        private static ProGPURenderControl[] GetPortableRenderControlsSnapshot()
        {
            lock (PortableRenderControlsGate)
            {
                if (PortableRenderControls.Count == 0)
                    return Array.Empty<ProGPURenderControl>();

                var controls = new List<ProGPURenderControl>(PortableRenderControls.Count);
                for (var i = PortableRenderControls.Count - 1; i >= 0; i--)
                {
                    if (PortableRenderControls[i].TryGetTarget(out var control))
                        controls.Add(control);
                    else
                        PortableRenderControls.RemoveAt(i);
                }

                return controls.ToArray();
            }
        }

        private static bool IsHostForWindow(ProGpuWpfWindowHost host, ProGPURenderControl control)
        {
            if (!control.IsVisible)
                return false;

            return Window.GetWindow(control) is { } window &&
                ProGpuWpfDiagnostics.TryGetWindowHost(window, out var controlHost) &&
                ReferenceEquals(controlHost, host);
        }

        internal static ProGpuWgpuContext TryGetAnyLiveContext()
        {
            var controls = GetPortableRenderControlsSnapshot();
            foreach (var control in controls)
            {
                var ctx = Volatile.Read(ref control.boundContext);
                if (ctx is { IsDisposed: false, IsDeviceLost: false })
                    return ctx;
            }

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
            var controls = GetPortableRenderControlsSnapshot();
            foreach (var control in controls)
            {
                if (IsHostForWindow(host, control))
                    return true;
            }

            return false;
        }

        internal static void NotifyHostRenderTick(ProGpuWpfWindowHost host)
        {
            var controls = GetPortableRenderControlsSnapshot();
            foreach (var control in controls)
            {
                if (IsHostForWindow(host, control))
                    control.RenderFromHostTick();
            }
        }

        private void RenderFromHostTick()
        {
            if (designMode)
                return;

            var previousImageSource = canvasImageSource;
            var prepared = TryEnsureRendererResources(out _);
            if (prepared && !ReferenceEquals(previousImageSource, canvasImageSource))
                InvalidateVisual();

            CurrentRenderContext?.RenderFrame();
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
                var prepared = TryEnsureRendererResources(out _);
                CurrentRenderContext?.RenderFrame();
                if (prepared)
                    InvalidateVisual();
            }));
        }

        protected override void OnRender(WpfDrawingContext drawingContext)
        {
            base.OnRender(drawingContext);

            if (designMode)
                return;

            if (!TryEnsureRendererResources(out var logicalSize))
                return;

            CurrentRenderContext?.RenderFrame();

            if (canvasImageSource is not null)
                drawingContext.DrawImage(canvasImageSource, new Rect(0, 0, logicalSize.X, logicalSize.Y));
        }

        private bool TryEnsureRendererResources(out Vector2 logicalSize)
        {
            logicalSize = default;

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

            logicalSize = new Vector2((int)w, (int)h);
            var pixelWidth = (int)(w * scaleX);
            var pixelHeight = (int)(h * scaleY);
            if (pixelWidth <= 0 || pixelHeight <= 0)
                return false;

            if (Window.GetWindow(this) is not { } window)
                return false;

            if (!ProGpuWpfDiagnostics.TryGetWindowHost(window, out var host) ||
                host?.CompositionTarget is not { } target)
                return false;

            var context = target.Context;
            if (context is null || context.IsDisposed || context.IsDeviceLost)
                return false;

            if (!ReferenceEquals(host, boundHost) || !ReferenceEquals(context, boundContext))
            {
                ReleaseRenderer();
                boundHost = host;
                Volatile.Write(ref boundContext, context);
                boundHost.RenderDeviceRecreated += OnRenderDeviceRecreated;
            }

            DrainDeferredDisposeTextures();

            if (compositor is null)
            {
                compositor = new ProGpuCompositor(
                    context,
                    TextureFormat.Rgba8Unorm,
                    ProGpuCompositorOptions.Default with { EnableGpuHitTesting = false });
            }

            if (canvasTexture is null || pixelWidth != canvasPixelWidth || pixelHeight != canvasPixelHeight)
            {
                var newTexture = new GpuTexture(
                    context,
                    (uint)pixelWidth,
                    (uint)pixelHeight,
                    TextureFormat.Rgba8Unorm,
                    TextureUsage.RenderAttachment | TextureUsage.CopySrc | TextureUsage.CopyDst | TextureUsage.TextureBinding,
                    "Ongeki Editor Canvas",
                    alphaMode: GpuTextureAlphaMode.Premultiplied);

                if (canvasTexture is not null)
                    deferredDisposeTextures.Add(canvasTexture);

                canvasTexture = newTexture;
                canvasPixelWidth = pixelWidth;
                canvasPixelHeight = pixelHeight;
                imageProvider.PixelWidth = pixelWidth;
                imageProvider.PixelHeight = pixelHeight;
                imageProvider.CurrentTexture = canvasTexture;
                canvasImageSource = PortableNativeImageSourceFactory.Create(imageProvider);
                imageProvider.RaiseTextureChanged();
            }

            return true;
        }

        internal void PresentCommands(IRenderContext renderContext, DrawCommandList drawCommandList)
        {
            if (compositor is null || canvasTexture is null || boundContext is null)
                return;

            if (CurrentRenderContext is not { } context)
                return;

            var manager = context.Manager;
            var visual = replayVisual ??= new ProGpuDrawingVisual();
            visual.Context.Clear();
            visual.Size = new Vector2(canvasPixelWidth, canvasPixelHeight);

            replay.Present(
                visual.Context,
                renderContext,
                drawCommandList.FrameState,
                boundContext,
                compositor,
                manager.StringDrawing,
                drawCommandList.Commands);

            compositor.RenderOffscreen(
                visual,
                (uint)canvasPixelWidth,
                (uint)canvasPixelHeight,
                canvasTexture,
                0f,
                1f,
                clearColor: drawCommandList.FrameState.CleanColor,
                loadExistingContents: drawCommandList.FrameState.CleanColor is null);
        }

        internal void ReleaseRenderer()
        {
            if (boundHost is not null)
                boundHost.RenderDeviceRecreated -= OnRenderDeviceRecreated;

            compositor?.Dispose();
            compositor = null;

            canvasTexture?.Dispose();
            canvasTexture = null;

            foreach (var texture in deferredDisposeTextures)
            {
                if (texture is not null && !texture.IsDisposed)
                    texture.Dispose();
            }
            deferredDisposeTextures.Clear();

            replayVisual?.Context.Clear();
            replayVisual = null;
            replay.ResetState();

            imageProvider.Reset();
            canvasImageSource = null;
            canvasPixelWidth = 0;
            canvasPixelHeight = 0;
            boundHost = null;
            Volatile.Write(ref boundContext, null);
        }

        private void DrainDeferredDisposeTextures()
        {
            foreach (var texture in deferredDisposeTextures)
            {
                if (texture is not null && !texture.IsDisposed)
                    texture.Dispose();
            }
            deferredDisposeTextures.Clear();
        }

        private void OnRenderDeviceRecreated(object sender, EventArgs e)
        {
            ReleaseRenderer();
        }

        private static bool IsPositive(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value) && value > 0;
        }
    }
}
