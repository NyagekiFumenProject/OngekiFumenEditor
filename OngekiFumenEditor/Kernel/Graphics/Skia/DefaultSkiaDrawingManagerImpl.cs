using OngekiFumenEditor.Kernel.Graphics.DrawCommands;
using OngekiFumenEditor.Kernel.Graphics.Performence;
using OngekiFumenEditor.Kernel.Graphics.Skia.Base;
using OngekiFumenEditor.Kernel.Graphics.Skia.Drawing.StringDrawing;
using OngekiFumenEditor.Kernel.Graphics.Skia.RenderControls;
using OngekiFumenEditor.Kernel.Graphics.Skia.RenderControls.Backends.CPU;
using OngekiFumenEditor.Kernel.Graphics.Skia.RenderControls.Backends.DirectX;
using OngekiFumenEditor.Kernel.Graphics.Skia.RenderControls.Backends.OpenGL;
using OngekiFumenEditor.Utils;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace OngekiFumenEditor.Kernel.Graphics.Skia
{
    /// <summary>
    /// Skia implementation of the render manager.
    /// </summary>
    [Export(typeof(IRenderManagerImpl))]
    [PartCreationPolicy(CreationPolicy.Shared)]
    public class DefaultSkiaDrawingManagerImpl : IRenderManagerImpl
    {
        private readonly Dictionary<IRenderContext, ContextSlot> contextSlots = new();
        private TaskCompletionSource initTaskSource = new TaskCompletionSource();
        private bool initialized = false;
        private DpiScale currentDPI;
        private RenderBackendType backendType;

        private readonly object offscreenGate = new();
        private SkiaOffscreenRenderLane offscreenLane;

        /// <inheritdoc />
        public string Name { get; } = "Skia";

        /// <inheritdoc />
        public bool IsAvailable => true;

        private void Initialize()
        {
            #region DPI watcher

            var mainWindow = Application.Current.MainWindow;
            var source = PresentationSource.FromVisual(mainWindow);
            if (source != null)
            {
                currentDPI = VisualTreeHelper.GetDpi(mainWindow);
                mainWindow.DpiChanged += MainWindow_DpiChanged;
                Log.LogInfo($"currentDPI: {currentDPI.DpiScaleX},{currentDPI.DpiScaleY}");
            }
            else
            {
                Log.LogError("Listening DPI Changing failed, PresentationSource.FromVisual(mainWindow) return null.");
            }

            #endregion

            Log.LogInfo($"Skia Drawing Manager initialized successfully, backendType:{backendType}.");
            initTaskSource.SetResult();
        }

        private void MainWindow_DpiChanged(object sender, DpiChangedEventArgs e)
        {
            if (currentDPI.DpiScaleX != e.NewDpi.DpiScaleX || currentDPI.DpiScaleY != e.NewDpi.DpiScaleY)
                Log.LogInfo($"currentDPI changed: {currentDPI.DpiScaleX},{currentDPI.DpiScaleY} -> {e.NewDpi.DpiScaleX},{e.NewDpi.DpiScaleY}");
            currentDPI = e.NewDpi;
        }

        /// <inheritdoc />
        public Task WaitForInitializationIsDone(CancellationToken cancellation)
        {
            return initTaskSource.Task;
        }

        /// <inheritdoc />
        public Task InitializeRenderControl(FrameworkElement rc, CancellationToken cancellation = default)
        {
            var renderControl = CheckRenderControl(rc);

            if (!initialized)
            {
                initialized = true;

                Log.LogDebug($"Start to invoke {nameof(DefaultSkiaDrawingManagerImpl)}::Initialize()");
                Dispatcher.CurrentDispatcher.InvokeAsync(Initialize);
            }

            return WaitForInitializationIsDone(cancellation);
        }

        [Conditional("DEBUG")]
        private void CheckInitialization()
        {
            if (!initialized)
                throw new Exception("Only able to call after InitializeRenderControl() called.");
        }

        Dictionary<FrameworkElement, DefaultSkiaRenderContext> cachedRenderControlMap = new();

        private void RefreshBackendType()
        {
            backendType = Enum.TryParse<RenderBackendType>(Properties.ProgramSetting.Default.SkiaRenderBackend, out var bt) ? bt : RenderBackendType.CPU;

            if (LibreWpfRuntime.IsActive && backendType != RenderBackendType.CPU)
            {
                Log.LogWarn($"Skia render backend '{backendType}' needs Windows-only GPU interop and is unavailable on LibreWPF; falling back to CPU.");
                backendType = RenderBackendType.CPU;
            }
        }

        /// <inheritdoc />
        public IImage LoadImageFromStream(Stream stream)
        {
            CheckInitialization();

            return new SkiaImage(SKImage.FromEncodedData(stream));
        }

        /// <inheritdoc />
        public async Task<IRenderContext> GetOrCreateRenderContext(FrameworkElement rc, CancellationToken cancellation = default)
        {
            return await GetOrCreateSkiaRenderContext(rc, cancellation);
        }

        /// <summary>
        /// Gets the concrete Skia render context for the specified render control.
        /// </summary>
        public Task<DefaultSkiaRenderContext> GetOrCreateSkiaRenderContext(FrameworkElement rc, CancellationToken cancellation = default)
        {
            var renderControl = CheckRenderControl(rc);

            if (!cachedRenderControlMap.TryGetValue(renderControl, out var renderContext))
                renderContext = cachedRenderControlMap[renderControl] = new DefaultSkiaRenderContext(this, renderControl);

            return Task.FromResult(renderContext);
        }

        /// <inheritdoc />
        public IReadOnlyList<IRenderContext> GetRenderContexts()
        {
            return cachedRenderControlMap.Values.Cast<IRenderContext>().ToArray();
        }

        /// <inheritdoc />
        public bool RemoveRenderContext(IRenderContext renderContext)
        {
            if (renderContext is null)
                throw new ArgumentNullException(nameof(renderContext));

            if (contextSlots.Remove(renderContext, out var slot))
            {
                ReleaseSlot(slot.Front);
                ReleaseSlot(slot.Back);
            }

            var pair = cachedRenderControlMap.FirstOrDefault(x => ReferenceEquals(x.Value, renderContext));
            if (pair.Key is null)
                return false;

            renderContext.StopRendering();
            renderContext.Name = default;
            renderContext.PerfomenceMonitor = DummyPerformenceMonitor.Instance;

            return cachedRenderControlMap.Remove(pair.Key);
        }

        private SkiaRenderControlBase CheckRenderControl(FrameworkElement rc)
        {
            if (rc is not SkiaRenderControlBase renderControl)
                throw new Exception("renderControl must be SkiaRenderControl object.");
            return renderControl;
        }

        /// <inheritdoc />
        public FrameworkElement CreateRenderControl()
        {
            RefreshBackendType();

            switch (backendType)
            {
                case RenderBackendType.OpenGL:
                    return new SkiaRenderControl_OpenGL();
                case RenderBackendType.DirectX:
                    return new SkiaRenderControl_DirectX();
                case RenderBackendType.DirectX12:
                    return new SkiaRenderControl_D3D9On12();
                case RenderBackendType.CPU:
                default:
                    return new SkiaRenderControl_CPU();
            }
        }

        /// <inheritdoc />
        public IDrawCommandListBuilder CreateDrawCommandListBuilder()
        {
            return new DrawCommandListBuilder(new DefaultSkiaStringDrawing(this));
        }

        /// <inheritdoc />
        public void PostDrawCommandList(IRenderContext context, DrawCommandList drawCommandList, bool autoDispose = true)
        {
            if (context is null)
                throw new ArgumentNullException(nameof(context));
            if (drawCommandList is null)
                throw new ArgumentNullException(nameof(drawCommandList));

            DrawCommandListSlot? oldBack = null;

            var slot = GetOrCreateSlot(context);
            oldBack = slot.Back;
            slot.Back = new DrawCommandListSlot(drawCommandList, autoDispose);

            ReleaseSlot(oldBack);
        }

        /// <inheritdoc />
        public bool SwapDrawCommandList(IRenderContext context)
        {
            if (context is null)
                throw new ArgumentNullException(nameof(context));

            DrawCommandListSlot? oldFront = null;
            var swapped = false;

            var slot = GetOrCreateSlot(context);
            if (slot.Back is not { } back)
                return false;

            oldFront = slot.Front;
            slot.Front = back;
            slot.Back = null;
            swapped = true;

            ReleaseSlot(oldFront);
            return swapped;
        }

        /// <inheritdoc />
        public void PresentDrawCommandList(IRenderContext context)
        {
            if (context is not ISkiaRenderContext skiaRenderContext)
                throw new Exception("renderContext must be ISkiaRenderContext object.");

            DrawCommandListSlot? front = null;

            if (!contextSlots.TryGetValue(context, out var slot))
                return;

            front = slot.Front;
            slot.Front = null;

            if (front is not { } value)
                return;

            var drawCommandList = value.DrawCommandList;
            try
            {
                if (!drawCommandList.TryBeginPresent())
                    return;

                try
                {
                    PresentCommands(context, drawCommandList, skiaRenderContext.Canvas);
                }
                finally
                {
                    drawCommandList.EndPresent();
                }
            }
            finally
            {
                if (value.AutoDispose)
                    drawCommandList.Dispose();
            }
        }

        private ContextSlot GetOrCreateSlot(IRenderContext context)
        {
            if (!contextSlots.TryGetValue(context, out var slot))
                slot = contextSlots[context] = new ContextSlot();

            return slot;
        }

        private static void ReleaseSlot(DrawCommandListSlot? slot)
        {
            if (slot is { AutoDispose: true } value)
                value.DrawCommandList.Dispose();
        }

        internal void PresentCommands(IRenderContext context, DrawCommandList drawCommandList, SKCanvas canvas)
        {
            var perfomenceMonitor = context.PerfomenceMonitor ?? DummyPerformenceMonitor.Instance;
            perfomenceMonitor.OnBeforePresent();
            try
            {
                using var replay = new SkiaDrawCommandListReplay(this, context, drawCommandList.FrameState, canvas);
                replay.Present(drawCommandList.Commands);
            }
            finally
            {
                perfomenceMonitor.OnAfterPresent();
            }
        }

        /// <inheritdoc />
        public IOffscreenRenderContext CreateOffscreenToImage(OffscreenRenderOptions options)
        {
            if (options is null)
                throw new ArgumentNullException(nameof(options));

            options.Validate();

            return new SkiaOffscreenRenderContext(this, GetOrCreateOffscreenLane(), options);
        }

        /// <inheritdoc />
        public IOffscreenRenderContext CreateOffscreenToImage(int width, int height)
        {
            return CreateOffscreenToImage(new OffscreenRenderOptions
            {
                Width = width,
                Height = height,
            });
        }

        /// <inheritdoc />
        public Task Term()
        {
            SkiaOffscreenRenderLane lane;
            lock (offscreenGate)
                lane = offscreenLane;

            // Waits synchronously: queued requests are cancelled and in-flight requests finish before this returns (no message pump involved).
            lane?.Terminate();

            if (lane is not null)
                Log.LogInfo("[Offscreen] Skia offscreen render lane terminated.");

            return Task.CompletedTask;
        }

        private SkiaOffscreenRenderLane GetOrCreateOffscreenLane()
        {
            lock (offscreenGate)
            {
                if (offscreenLane is { IsTerminated: true })
                    throw new ObjectDisposedException(nameof(DefaultSkiaDrawingManagerImpl), "The offscreen render lane has been closed.");

                return offscreenLane ??= new SkiaOffscreenRenderLane("Skia-Offscreen");
            }
        }
    }
}
