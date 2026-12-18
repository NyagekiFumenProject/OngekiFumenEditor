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
        internal const string HighlightShaderKey = "ongeki_progpu_highlight_inner_v1";

        private sealed class ContextSlot
        {
            public DrawCommandListSlot? Front;
            public DrawCommandListSlot? Back;
        }

        private readonly Dictionary<FrameworkElement, ProGPURenderContext> cachedRenderControlMap = new();
        private readonly Dictionary<IRenderContext, ContextSlot> contextSlots = new();
        private readonly TaskCompletionSource initTaskSource = new();
        private readonly object offscreenGate = new();
        private readonly ProGPUStringDrawing stringDrawing = new();
        private bool initialized;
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
            return initTaskSource.Task;
        }

        /// <inheritdoc />
        public Task InitializeRenderControl(FrameworkElement rc, CancellationToken cancellation = default)
        {
            CheckRenderControl(rc);

            if (!initialized)
            {
                initialized = true;
                Log.LogInfo("ProGPU render manager initialized successfully.");
                initTaskSource.TrySetResult();
            }

            return WaitForInitializationIsDone(cancellation);
        }

        /// <inheritdoc />
        public IImage LoadImageFromStream(Stream stream)
        {
            if (stream is null)
                throw new ArgumentNullException(nameof(stream));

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
            var renderControl = CheckRenderControl(rc);
            if (!cachedRenderControlMap.TryGetValue(renderControl, out var renderContext))
                renderContext = cachedRenderControlMap[renderControl] = new ProGPURenderContext(this, renderControl);

            return Task.FromResult<IRenderContext>(renderContext);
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
            var renderControl = pair.Value.Control;
            renderControl.ReleaseRenderer();
            if (ReferenceEquals(renderControl.CurrentRenderContext, renderContext))
                renderControl.CurrentRenderContext = null;

            return cachedRenderControlMap.Remove(pair.Key);
        }

        private ProGPURenderControl CheckRenderControl(FrameworkElement rc)
        {
            if (rc is not ProGPURenderControl renderControl)
                throw new Exception("renderControl must be ProGPURenderControl object.");
            return renderControl;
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
            if (context is null)
                throw new ArgumentNullException(nameof(context));
            if (drawCommandList is null)
                throw new ArgumentNullException(nameof(drawCommandList));

            var slot = GetOrCreateSlot(context);
            var oldBack = slot.Back;
            slot.Back = new DrawCommandListSlot(drawCommandList, autoDispose);
            ReleaseSlot(oldBack);
        }

        /// <inheritdoc />
        public bool SwapDrawCommandList(IRenderContext context)
        {
            if (context is null)
                throw new ArgumentNullException(nameof(context));

            var slot = GetOrCreateSlot(context);
            if (slot.Back is not { } back)
                return false;

            var oldFront = slot.Front;
            slot.Front = back;
            slot.Back = null;
            ReleaseSlot(oldFront);
            return true;
        }

        /// <inheritdoc />
        public void PresentDrawCommandList(IRenderContext context)
        {
            if (context is not ProGPURenderContext renderContext)
                throw new Exception("renderContext must be ProGPURenderContext object.");

            if (!contextSlots.TryGetValue(context, out var slot))
                return;

            var front = slot.Front;
            slot.Front = null;
            if (front is not { } value)
                return;

            var drawCommandList = value.DrawCommandList;
            var perfomenceMonitor = context.PerfomenceMonitor ?? DummyPerformenceMonitor.Instance;
            try
            {
                if (!drawCommandList.TryBeginPresent())
                    return;

                try
                {
                    try
                    {
                        perfomenceMonitor.OnBeforePresent();
                        renderContext.Control.PresentCommands(context, drawCommandList);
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

        /// <inheritdoc />
        public IOffscreenRenderContext CreateOffscreenToImage(OffscreenRenderOptions options)
        {
            if (options is null)
                throw new ArgumentNullException(nameof(options));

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

            foreach (var renderControl in cachedRenderControlMap.Values.Select(x => x.Control).ToArray())
                renderControl.ReleaseRenderer();
            cachedRenderControlMap.Clear();

            foreach (var slot in contextSlots.Values)
            {
                ReleaseSlot(slot.Front);
                ReleaseSlot(slot.Back);
            }
            contextSlots.Clear();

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
