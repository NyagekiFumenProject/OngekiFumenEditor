using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using OngekiFumenEditor.Kernel.Graphics.DrawCommands;
using OngekiFumenEditor.Kernel.Graphics.Performence;
using OngekiFumenEditor.Utils;
using ProGPU.Backend;
using StbImageSharp;

namespace OngekiFumenEditor.Kernel.Graphics.ProGPU
{
    [Export(typeof(IRenderManagerImpl))]
    [PartCreationPolicy(CreationPolicy.Shared)]
    public sealed class ProGPURenderManagerImpl : IRenderManagerImpl
    {
        internal const string HighlightShaderKey = "ongeki_progpu_highlight_inner_v2";

        private readonly object contextGate = new();
        private readonly Dictionary<FrameworkElement, ProGPURenderContext> cachedRenderControlMap = new();
        private readonly TaskCompletionSource initTaskSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly object offscreenGate = new();
        private readonly ProGPUStringDrawing stringDrawing = new();
        private int initialized;
        private bool terminated;
        private ProGPUOffscreenRenderLane offscreenLane;
        private Func<WgpuContext> sharedContextOverride;

        /// <inheritdoc />
        public string Name { get; } = "ProGPU";

        /// <inheritdoc />
        public bool IsAvailable => true;

        internal ProGPUStringDrawing StringDrawing => stringDrawing;

        /// <inheritdoc />
        public Task WaitForInitializationIsDone(CancellationToken cancellation = default)
        {
            return cancellation.CanBeCanceled
                ? initTaskSource.Task.WaitAsync(cancellation)
                : initTaskSource.Task;
        }

        /// <inheritdoc />
        public Task InitializeRenderControl(FrameworkElement rc, CancellationToken cancellation = default)
        {
            _ = EnsureProGPURenderControl(rc);

            if (Interlocked.Exchange(ref initialized, 1) == 0)
            {
                Log.LogInfo("ProGPU render manager initialized successfully.");
                initTaskSource.TrySetResult();
            }

            return WaitForInitializationIsDone(cancellation);
        }

        /// <inheritdoc />
        public IImage LoadImageFromStream(Stream stream)
        {
            ArgumentNullException.ThrowIfNull(stream);

            var decoded = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
            if (decoded is null || decoded.Width <= 0 || decoded.Height <= 0)
                throw new InvalidDataException("Failed to decode image stream.");

            var straight = decoded.Data;
            var width = decoded.Width;
            var height = decoded.Height;
            var length = checked(width * height * 4);
            var premultiplied = new byte[length];
            for (var i = 0; i < length; i += 4)
            {
                var a = straight[i + 3];
                premultiplied[i] = (byte)((straight[i] * a + 127) / 255);
                premultiplied[i + 1] = (byte)((straight[i + 1] * a + 127) / 255);
                premultiplied[i + 2] = (byte)((straight[i + 2] * a + 127) / 255);
                premultiplied[i + 3] = a;
            }

            return new ProGPUImage(premultiplied, width, height);
        }

        /// <inheritdoc />
        public Task<IRenderContext> GetOrCreateRenderContext(FrameworkElement rc, CancellationToken cancellation = default)
        {
            var renderControl = EnsureProGPURenderControl(rc);
            lock (contextGate)
            {
                if (!cachedRenderControlMap.TryGetValue(renderControl, out var renderContext))
                    renderContext = cachedRenderControlMap[renderControl] = new ProGPURenderContext(this, renderControl);

                return Task.FromResult<IRenderContext>(renderContext);
            }
        }

        /// <inheritdoc />
        public IReadOnlyList<IRenderContext> GetRenderContexts()
        {
            lock (contextGate)
            {
                return cachedRenderControlMap.Values.Cast<IRenderContext>().ToArray();
            }
        }

        /// <inheritdoc />
        public bool RemoveRenderContext(IRenderContext renderContext)
        {
            ArgumentNullException.ThrowIfNull(renderContext);

            ProGPURenderControl renderControl;
            lock (contextGate)
            {
                var pair = cachedRenderControlMap.FirstOrDefault(x => ReferenceEquals(x.Value, renderContext));
                if (pair.Key is null)
                    return false;

                cachedRenderControlMap.Remove(pair.Key);
                renderControl = pair.Value.Control;
            }

            renderContext.StopRendering();
            if (renderContext is ProGPURenderContext typed)
                typed.ClearCommandListSlots();
            renderContext.Name = default;
            renderContext.PerfomenceMonitor = DummyPerformenceMonitor.Instance;
            renderControl.ReleaseRenderer();
            if (ReferenceEquals(renderControl.CurrentRenderContext, renderContext))
                renderControl.CurrentRenderContext = null;

            return true;
        }

        private static ProGPURenderControl EnsureProGPURenderControl(FrameworkElement rc)
        {
            ArgumentNullException.ThrowIfNull(rc);
            if (rc is not ProGPURenderControl renderControl)
                throw new ArgumentException($"Render control must be {nameof(ProGPURenderControl)}, actual={rc.GetType().FullName}.", nameof(rc));
            return renderControl;
        }

        private static ProGPURenderContext EnsureProGPURenderContext(IRenderContext context)
        {
            ArgumentNullException.ThrowIfNull(context);
            if (context is not ProGPURenderContext renderContext)
                throw new ArgumentException($"Render context must be {nameof(ProGPURenderContext)}, actual={context.GetType().FullName}.", nameof(context));
            return renderContext;
        }

        /// <inheritdoc />
        public FrameworkElement CreateRenderControl()
        {
            return new ProGPURenderControl();
        }

        /// <inheritdoc />
        public IDrawCommandListBuilder CreateDrawCommandListBuilder()
        {
            return new DrawCommandListBuilder(stringDrawing);
        }

        /// <inheritdoc />
        public void PostDrawCommandList(IRenderContext context, DrawCommandList drawCommandList, bool autoDispose = true)
        {
            var renderContext = EnsureProGPURenderContext(context);
            ArgumentNullException.ThrowIfNull(drawCommandList);
            renderContext.PostCommandListSlot(drawCommandList, autoDispose);
        }

        /// <inheritdoc />
        public bool SwapDrawCommandList(IRenderContext context)
        {
            var renderContext = EnsureProGPURenderContext(context);
            return renderContext.TrySwapCommandListSlot();
        }

        /// <inheritdoc />
        public void PresentDrawCommandList(IRenderContext context)
        {
            var renderContext = EnsureProGPURenderContext(context);
            if (renderContext.TakeFrontCommandListSlot() is not { } value)
                return;

            var drawCommandList = value.DrawCommandList;
            var perfomenceMonitor = renderContext.PerfomenceMonitor ?? DummyPerformenceMonitor.Instance;
            try
            {
                if (!drawCommandList.TryBeginPresent())
                    return;

                try
                {
                    try
                    {
                        perfomenceMonitor.OnBeforePresent();
                        renderContext.Control.PresentCommands(perfomenceMonitor, drawCommandList);
                    }
                    finally
                    {
                        perfomenceMonitor.OnAfterPresent();
                    }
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

        /// <inheritdoc />
        public IOffscreenRenderContext CreateOffscreenToImage(OffscreenRenderOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            options.Validate();
            return new ProGPUOffscreenRenderContext(GetOrCreateOffscreenLane(), options);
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
            ProGPUOffscreenRenderLane lane;
            lock (offscreenGate)
            {
                terminated = true;
                lane = offscreenLane;
            }

            ProGPURenderContext[] contexts;
            lock (contextGate)
            {
                contexts = cachedRenderControlMap.Values.ToArray();
                cachedRenderControlMap.Clear();
            }

            foreach (var renderContext in contexts)
            {
                renderContext.StopRendering();
                renderContext.ClearCommandListSlots();
                renderContext.Control.ReleaseRenderer();
                if (ReferenceEquals(renderContext.Control.CurrentRenderContext, renderContext))
                    renderContext.Control.CurrentRenderContext = null;
            }

            // Waits synchronously: queued requests are cancelled and in-flight requests finish before this returns.
            lane?.Terminate();

            if (lane is not null)
                Log.LogInfo("[Offscreen] ProGPU offscreen render lane terminated.");

            return Task.CompletedTask;
        }

        internal void SetSharedContextOverrideForTesting(Func<WgpuContext> provider)
        {
            Volatile.Write(ref sharedContextOverride, provider);
        }

        private WgpuContext TryGetSharedOffscreenContext()
        {
            var custom = Volatile.Read(ref sharedContextOverride);
            if (custom is not null)
            {
                var overridden = custom();
                if (overridden is { IsDisposed: false, IsDeviceLost: false })
                    return overridden;
            }

            return ProGPURenderControl.TryGetAnyLiveContext();
        }

        private ProGPUOffscreenRenderLane GetOrCreateOffscreenLane()
        {
            lock (offscreenGate)
            {
                if (terminated || offscreenLane is { IsTerminated: true })
                    throw new ObjectDisposedException(nameof(ProGPURenderManagerImpl), "The offscreen render lane has been closed.");

                return offscreenLane ??= new ProGPUOffscreenRenderLane("ProGPU-Offscreen", stringDrawing, TryGetSharedOffscreenContext);
            }
        }
    }
}
