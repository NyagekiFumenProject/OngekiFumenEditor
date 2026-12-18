using System;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using OngekiFumenEditor.Kernel.Graphics.DrawCommands;
using ProGPU.Backend;

namespace OngekiFumenEditor.Kernel.Graphics.ProGPU
{
    /// <summary>
    /// ProGPU offscreen render context: renders run sequentially on the manager's offscreen render lane thread.
    /// When sharing a live window device, renders produce GPU-backed <see cref="ProGPUImage"/>s without readback;
    /// otherwise they use pooled readback targets and produce CPU-backed <see cref="ProGPUImage"/>s.
    /// </summary>
    internal sealed class ProGPUOffscreenRenderContext : IOffscreenRenderContext
    {
        private readonly ProGPUOffscreenRenderLane lane;
        private readonly ProGPUOffscreenReplayContextAdapter replayContext;
        private readonly object stateGate = new();
        private readonly ManualResetEventSlim idle = new(true);
        private bool disposed;
        private int pending;

        public ProGPUOffscreenRenderContext(ProGPUOffscreenRenderLane lane, OffscreenRenderOptions options)
        {
            this.lane = lane ?? throw new ArgumentNullException(nameof(lane));
            Options = options ?? throw new ArgumentNullException(nameof(options));
            ValidateOptions(options);
            replayContext = new ProGPUOffscreenReplayContextAdapter(this);
        }

        /// <inheritdoc />
        public OffscreenRenderOptions Options { get; }

        /// <inheritdoc />
        public bool IsDisposed
        {
            get
            {
                lock (stateGate)
                    return disposed;
            }
        }

        internal static void ValidateOptions(OffscreenRenderOptions options)
        {
            switch (options.PixelFormat)
            {
                case OffscreenPixelFormat.PlatformDefault:
                case OffscreenPixelFormat.Rgba8888:
                    break;
                default:
                    throw new NotSupportedException($"Unsupported offscreen pixel format for the ProGPU backend: {options.PixelFormat}.");
            }

            if (options.AlphaType != OffscreenAlphaType.Premul)
                throw new NotSupportedException($"Unsupported offscreen alpha type for the ProGPU backend: {options.AlphaType}.");

            if (options.ColorSpace != OffscreenColorSpace.Srgb)
                throw new NotSupportedException($"Unsupported offscreen color space for the ProGPU backend: {options.ColorSpace}.");
        }

        /// <inheritdoc />
        public Task<IImage> RenderToImageAsync(DrawCommandList drawCommandList, bool autoDispose = true, CancellationToken cancellationToken = default)
        {
            if (drawCommandList is null)
                throw new ArgumentNullException(nameof(drawCommandList));

            if (cancellationToken.IsCancellationRequested)
            {
                if (autoDispose)
                    drawCommandList.Dispose();

                return Task.FromCanceled<IImage>(cancellationToken);
            }

            lock (stateGate)
            {
                if (disposed)
                    throw new ObjectDisposedException(nameof(ProGPUOffscreenRenderContext));

                if (drawCommandList.IsDisposed)
                    throw new ObjectDisposedException(nameof(drawCommandList));

                if (!drawCommandList.TryBeginPresent())
                    throw new InvalidOperationException("The command list is being used by another render flow, or is already being released.");

                pending++;
                idle.Reset();

                var request = new ProGPUOffscreenRenderRequest(this, drawCommandList, autoDispose, cancellationToken);
                try
                {
                    lane.Submit(request);
                }
                catch
                {
                    pending--;
                    if (pending == 0)
                        idle.Set();

                    // Keep the same order as the render completion path: set DisposeRequested first, then let EndPresent() do the release.
                    if (autoDispose)
                        drawCommandList.Dispose();

                    drawCommandList.EndPresent();

                    throw;
                }

                return request.Task;
            }
        }

        /// <inheritdoc />
        public void Dispose()
        {
            lock (stateGate)
            {
                if (disposed)
                    return;

                disposed = true;
            }

            // Already submitted renders still complete (they are not cancelled), so wait here for all requests of this context to settle.
            idle.Wait();

            try
            {
                lane.ReleaseTarget(this);
            }
            catch (ObjectDisposedException)
            {
                // The lane was terminated; its device cleanup owns any remaining textures.
            }
        }

        /// <summary>Request settlement bookkeeping; called by the render lane thread.</summary>
        internal void OnRequestFinished()
        {
            if (Interlocked.Decrement(ref pending) == 0)
                idle.Set();
        }

        /// <summary>Runs one render on the render lane thread.</summary>
        internal IImage RenderCore(DrawCommandList drawCommandList, ProGPUOffscreenLaneResources resources)
        {
            ArgumentNullException.ThrowIfNull(resources);
            Options.EnsureViewportMatches(drawCommandList.FrameState);

            var visual = resources.Visual;
            visual.Context.Clear();
            visual.Size = new Vector2(Options.Width, Options.Height);

            resources.Replay.Present(
                visual.Context,
                replayContext,
                drawCommandList.FrameState,
                resources.Context,
                resources.Compositor,
                resources.StringDrawing,
                drawCommandList.Commands);

            if (resources.IsSharedDevice)
            {
                GpuTexture outputTexture = null;
                try
                {
                    outputTexture = resources.CreateOwnedOutputTexture(Options.Width, Options.Height);
                    resources.Compositor.RenderOffscreen(
                        visual,
                        (uint)Options.Width,
                        (uint)Options.Height,
                        outputTexture,
                        0f,
                        1f,
                        clearColor: drawCommandList.FrameState.CleanColor,
                        loadExistingContents: drawCommandList.FrameState.CleanColor is null);
                    return new ProGPUImage(outputTexture);
                }
                catch
                {
                    if (outputTexture is not null && !outputTexture.IsDisposed)
                        outputTexture.Dispose();
                    throw;
                }
            }

            var target = resources.GetOrCreateReadbackTarget(this, Options.Width, Options.Height);
            resources.Compositor.RenderOffscreen(
                visual,
                (uint)Options.Width,
                (uint)Options.Height,
                target,
                0f,
                1f,
                clearColor: drawCommandList.FrameState.CleanColor,
                loadExistingContents: drawCommandList.FrameState.CleanColor is null);

            var pixels = target.ReadPixels();
            return new ProGPUImage(pixels, Options.Width, Options.Height);
        }
    }
}
