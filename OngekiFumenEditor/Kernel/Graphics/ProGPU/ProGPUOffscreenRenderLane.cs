using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using OngekiFumenEditor.Kernel.Graphics.DrawCommands;
using OngekiFumenEditor.Utils;
using ProGPU.Backend;
using ProGPU.Scene;
using Silk.NET.WebGPU;

namespace OngekiFumenEditor.Kernel.Graphics.ProGPU
{
    internal sealed class ProGPUDeviceLostException : InvalidOperationException
    {
        public ProGPUDeviceLostException(string message) : base(message)
        {
        }
    }

    internal sealed class ProGPUOffscreenLaneResources : IDisposable
    {
        private const int MaxPooledTargets = 4;

        private readonly Dictionary<ProGPUOffscreenRenderContext, GpuTexture> activeTargets = new();
        private readonly List<GpuTexture> pooledTargets = new(MaxPooledTargets);

        public ProGPUOffscreenLaneResources(
            WgpuContext context,
            Compositor compositor,
            ProGPUStringDrawing stringDrawing,
            bool isSharedDevice)
        {
            Context = context ?? throw new ArgumentNullException(nameof(context));
            Compositor = compositor ?? throw new ArgumentNullException(nameof(compositor));
            StringDrawing = stringDrawing ?? throw new ArgumentNullException(nameof(stringDrawing));
            IsSharedDevice = isSharedDevice;
        }

        public WgpuContext Context { get; }
        public Compositor Compositor { get; }
        public ProGPUStringDrawing StringDrawing { get; }
        public bool IsSharedDevice { get; }
        public DrawingVisual Visual { get; } = new();
        public ProGPUDrawCommandListReplay Replay { get; } = new();

        public GpuTexture CreateOwnedOutputTexture(int width, int height)
        {
            return new GpuTexture(
                Context,
                (uint)width,
                (uint)height,
                TextureFormat.Rgba8Unorm,
                TextureUsage.RenderAttachment | TextureUsage.TextureBinding | TextureUsage.CopySrc | TextureUsage.CopyDst,
                "ProGPU Offscreen Image",
                alphaMode: GpuTextureAlphaMode.Premultiplied);
        }

        public GpuTexture GetOrCreateReadbackTarget(ProGPUOffscreenRenderContext owner, int width, int height)
        {
            var uWidth = (uint)width;
            var uHeight = (uint)height;

            if (activeTargets.TryGetValue(owner, out var existing))
            {
                if (!existing.IsDisposed && existing.Width == uWidth && existing.Height == uHeight)
                    return existing;

                activeTargets.Remove(owner);
                RecycleOrDisposeTarget(existing);
            }

            for (var i = pooledTargets.Count - 1; i >= 0; i--)
            {
                var candidate = pooledTargets[i];
                if (candidate.IsDisposed)
                {
                    pooledTargets.RemoveAt(i);
                    continue;
                }

                if (candidate.Width == uWidth && candidate.Height == uHeight)
                {
                    pooledTargets.RemoveAt(i);
                    activeTargets[owner] = candidate;
                    return candidate;
                }
            }

            var target = new GpuTexture(
                Context,
                uWidth,
                uHeight,
                TextureFormat.Rgba8Unorm,
                TextureUsage.RenderAttachment | TextureUsage.TextureBinding | TextureUsage.CopySrc | TextureUsage.CopyDst,
                "ProGPU Offscreen Target",
                alphaMode: GpuTextureAlphaMode.Premultiplied);
            activeTargets[owner] = target;
            return target;
        }

        public void ReleaseTarget(ProGPUOffscreenRenderContext owner)
        {
            if (!activeTargets.Remove(owner, out var target))
                return;

            RecycleOrDisposeTarget(target);
        }

        private void RecycleOrDisposeTarget(GpuTexture target)
        {
            if (target is null || target.IsDisposed)
                return;

            if (pooledTargets.Count >= MaxPooledTargets)
            {
                var evicted = pooledTargets[0];
                pooledTargets.RemoveAt(0);
                if (evicted is not null && !evicted.IsDisposed)
                    evicted.Dispose();
            }

            pooledTargets.Add(target);
        }

        public void Dispose()
        {
            foreach (var target in activeTargets.Values)
            {
                if (target is not null && !target.IsDisposed)
                    target.Dispose();
            }
            activeTargets.Clear();

            foreach (var target in pooledTargets)
            {
                if (target is not null && !target.IsDisposed)
                    target.Dispose();
            }
            pooledTargets.Clear();

            Visual.Context.Clear();
            Replay.ResetState();
        }
    }

    internal abstract class ProGPUOffscreenLaneJob
    {
        public abstract void Execute(ProGPUOffscreenLaneResources resources);

        public virtual void CancelForShutdown(Exception exception)
        {
        }
    }

    /// <summary>
    /// ProGPU offscreen render lane: one background thread plus an unbounded FIFO queue.
    /// When a live window host device is available, borrows its <see cref="WgpuContext"/> so offscreen
    /// textures share pipeline caches and avoid CPU readback/re-upload; otherwise uses a headless device
    /// with pooled readback targets.
    /// </summary>
    internal sealed class ProGPUOffscreenRenderLane
    {
        private readonly BlockingCollection<ProGPUOffscreenLaneJob> queue = new(new ConcurrentQueue<ProGPUOffscreenLaneJob>());
        private readonly ProGPUStringDrawing stringDrawing;
        private readonly Func<WgpuContext> sharedContextProvider;
        private readonly Thread thread;
        private int terminating;

        public ProGPUOffscreenRenderLane(
            string threadName,
            ProGPUStringDrawing stringDrawing = null,
            Func<WgpuContext> sharedContextProvider = null)
        {
            this.stringDrawing = stringDrawing ?? new ProGPUStringDrawing();
            this.sharedContextProvider = sharedContextProvider;
            thread = new Thread(Loop)
            {
                IsBackground = true,
                Name = threadName,
            };
            thread.Start();
        }

        /// <summary>Whether the lane has entered termination (no further submissions are accepted afterwards).</summary>
        public bool IsTerminated => Volatile.Read(ref terminating) != 0;

        /// <summary>Submits a render request. Throws <see cref="ObjectDisposedException"/> when the lane has been terminated.</summary>
        public void Submit(ProGPUOffscreenRenderRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            SubmitJob(request);
        }

        private void SubmitJob(ProGPUOffscreenLaneJob job)
        {
            ArgumentNullException.ThrowIfNull(job);
            try
            {
                queue.Add(job);
            }
            catch (InvalidOperationException)
            {
                throw new ObjectDisposedException(nameof(ProGPUOffscreenRenderLane), "The offscreen render lane has been closed, no new render requests can be submitted.");
            }
        }

        /// <summary>
        /// Asynchronously returns the context's readback target (if any) to the lane pool without blocking the caller thread.
        /// Callers must already have waited for their own in-flight renders to settle before calling this method.
        /// </summary>
        internal void ReleaseTarget(ProGPUOffscreenRenderContext owner)
        {
            ArgumentNullException.ThrowIfNull(owner);
            if (IsTerminated)
                return;

            try
            {
                SubmitJob(new ProGPUOffscreenReleaseJob(owner));
            }
            catch (ObjectDisposedException)
            {
                // Lane closed concurrently; its own Dispose cleans up all active and pooled targets.
            }
        }

        /// <summary>
        /// Closes the lane and waits: queued requests that have not started end immediately (cancelled), and this method only
        /// returns once in-flight requests have finished.
        /// </summary>
        public void Terminate()
        {
            if (Interlocked.Exchange(ref terminating, 1) != 0)
            {
                thread.Join();
                return;
            }

            queue.CompleteAdding();
            thread.Join();
        }

        private void Loop()
        {
            WgpuContext ownedContext = null;
            WgpuContext activeContext = null;
            Compositor compositor = null;
            ProGPUOffscreenLaneResources resources = null;
            var activeIsShared = false;

            void DisposeActiveResources()
            {
                var ctx = activeContext;
                if (ctx is not null)
                {
                    lock (ctx.RenderLock)
                    {
                        resources?.Dispose();
                        resources = null;
                        compositor?.Dispose();
                        compositor = null;
                    }
                }
                else
                {
                    resources?.Dispose();
                    resources = null;
                    compositor?.Dispose();
                    compositor = null;
                }
                activeContext = null;
                activeIsShared = false;
            }

            bool TryEnsureHeadlessResources(out Exception error)
            {
                error = null;
                if (resources is not null && !activeIsShared && ownedContext is { IsDisposed: false, IsDeviceLost: false })
                    return true;

                DisposeActiveResources();
                try
                {
                    if (ownedContext is null || ownedContext.IsDisposed || ownedContext.IsDeviceLost)
                    {
                        ownedContext?.Dispose();
                        ownedContext = new WgpuContext();
                        ownedContext.Initialize(null);
                    }

                    lock (ownedContext.RenderLock)
                    {
                        compositor = new Compositor(
                            ownedContext,
                            TextureFormat.Rgba8Unorm,
                            CompositorOptions.Default with { EnableGpuHitTesting = false });
                        activeContext = ownedContext;
                        activeIsShared = false;
                        resources = new ProGPUOffscreenLaneResources(ownedContext, compositor, stringDrawing, isSharedDevice: false);
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    DisposeActiveResources();
                    ownedContext?.Dispose();
                    ownedContext = null;
                    error = ex;
                    Log.LogError($"Failed to initialize the ProGPU offscreen render lane: {ex}");
                    return false;
                }
            }

            bool TryEnsureResources(out Exception error)
            {
                error = null;
                var candidateShared = sharedContextProvider?.Invoke();
                if (candidateShared is { IsDisposed: false, IsDeviceLost: false })
                {
                    if (resources is not null && activeIsShared && ReferenceEquals(activeContext, candidateShared))
                        return true;

                    DisposeActiveResources();
                    try
                    {
                        lock (candidateShared.RenderLock)
                        {
                            if (!candidateShared.IsDisposed && !candidateShared.IsDeviceLost)
                            {
                                compositor = new Compositor(
                                    candidateShared,
                                    TextureFormat.Rgba8Unorm,
                                    CompositorOptions.Default with { EnableGpuHitTesting = false });
                                activeContext = candidateShared;
                                activeIsShared = true;
                                resources = new ProGPUOffscreenLaneResources(candidateShared, compositor, stringDrawing, isSharedDevice: true);
                                return true;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.LogWarn($"Failed to bind ProGPU offscreen lane to shared device, falling back to headless device: {ex.Message}");
                        DisposeActiveResources();
                    }
                }

                return TryEnsureHeadlessResources(out error);
            }

            try
            {
                foreach (var job in queue.GetConsumingEnumerable())
                {
                    try
                    {
                        if (job is ProGPUOffscreenRenderRequest request)
                        {
                            if (Volatile.Read(ref terminating) != 0)
                            {
                                request.CancelForShutdown(new OperationCanceledException("The offscreen render lane has been closed; queued render requests were cancelled."));
                            }
                            else if (request.CancellationToken.IsCancellationRequested)
                            {
                                request.Cancel();
                            }
                            else if (!TryEnsureResources(out var initError) || resources is null)
                            {
                                request.Fail(initError ?? new InvalidOperationException("The ProGPU offscreen render lane failed to initialize."));
                            }
                            else
                            {
                                request.ExecuteWithFallback(resources, activeIsShared ? () => TryEnsureHeadlessResources(out _) ? resources : null : null);
                            }
                        }
                        else
                        {
                            job.Execute(resources);
                        }

                        // Release a closed/lost shared window context promptly when the queue goes idle.
                        if (queue.Count == 0 && activeIsShared && (activeContext is null || activeContext.IsDisposed || activeContext.IsDeviceLost))
                        {
                            DisposeActiveResources();
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.LogError($"ProGPU offscreen lane job failed: {ex}");
                    }
                }
            }
            finally
            {
                DisposeActiveResources();
                ownedContext?.Dispose();
            }
        }
    }

    internal sealed class ProGPUOffscreenReleaseJob : ProGPUOffscreenLaneJob
    {
        private readonly ProGPUOffscreenRenderContext owner;

        public ProGPUOffscreenReleaseJob(ProGPUOffscreenRenderContext owner)
        {
            this.owner = owner ?? throw new ArgumentNullException(nameof(owner));
        }

        public override void Execute(ProGPUOffscreenLaneResources resources)
        {
            resources?.ReleaseTarget(owner);
        }
    }

    /// <summary>
    /// One offscreen render request. Its lifetime is strictly paired with the present state of <see cref="DrawCommandList"/>:
    /// the submitting thread calls <c>TryBeginPresent()</c>, the render lane thread calls <c>EndPresent()</c> exactly once when
    /// it finishes, and the command list is then released according to <c>autoDispose</c>.
    /// </summary>
    internal sealed class ProGPUOffscreenRenderRequest : ProGPUOffscreenLaneJob
    {
        private readonly ProGPUOffscreenRenderContext context;
        private readonly DrawCommandList drawCommandList;
        private readonly bool autoDispose;
        private readonly TaskCompletionSource<IImage> taskSource;
        private int completed;

        public ProGPUOffscreenRenderRequest(ProGPUOffscreenRenderContext context, DrawCommandList drawCommandList, bool autoDispose, CancellationToken cancellationToken)
        {
            this.context = context ?? throw new ArgumentNullException(nameof(context));
            this.drawCommandList = drawCommandList ?? throw new ArgumentNullException(nameof(drawCommandList));
            this.autoDispose = autoDispose;
            CancellationToken = cancellationToken;

            taskSource = new TaskCompletionSource<IImage>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public CancellationToken CancellationToken { get; }

        public Task<IImage> Task => taskSource.Task;

        public override void Execute(ProGPUOffscreenLaneResources resources)
        {
            ExecuteWithFallback(resources, fallbackProvider: null);
        }

        public void ExecuteWithFallback(ProGPUOffscreenLaneResources resources, Func<ProGPUOffscreenLaneResources> fallbackProvider)
        {
            if (Interlocked.Exchange(ref completed, 1) != 0)
                return;

            IImage image = null;
            Exception error = null;

            try
            {
                try
                {
                    image = context.RenderCore(drawCommandList, resources);
                }
                catch (ProGPUDeviceLostException) when (fallbackProvider is not null)
                {
                    var fallbackResources = fallbackProvider();
                    if (fallbackResources is null)
                        throw;

                    image = context.RenderCore(drawCommandList, fallbackResources);
                }
            }
            catch (Exception ex)
            {
                error = ex;
            }
            finally
            {
                Finish();
            }

            // Finish the cleanup before waking the caller: when the caller observes the completed task, an autoDispose list must
            // already be fully released.
            if (error is null)
                taskSource.TrySetResult(image);
            else
                taskSource.TrySetException(error);
        }

        /// <summary>Skips the render and ends with the given exception (lane closed, initialization failed, etc.).</summary>
        public void Fail(Exception exception)
        {
            if (Interlocked.Exchange(ref completed, 1) != 0)
                return;

            Finish();
            taskSource.TrySetException(exception);
        }

        /// <summary>Skips the render and ends as cancelled (the cancellation token supplied at submission time has been triggered).</summary>
        public void Cancel()
        {
            if (Interlocked.Exchange(ref completed, 1) != 0)
                return;

            Finish();
            taskSource.TrySetCanceled(CancellationToken);
        }

        public override void CancelForShutdown(Exception exception)
        {
            Fail(exception);
        }

        private void Finish()
        {
            try
            {
                // Dispose() must come before EndPresent(): the list is presenting here, so Dispose only sets DisposeRequested and
                // the single following EndPresent() performs the real release.
                if (autoDispose)
                    drawCommandList.Dispose();

                drawCommandList.EndPresent();
            }
            catch (Exception ex)
            {
                // A cleanup failure must not kill the render lane thread.
                Log.LogError($"Failed to clean up the command list for an offscreen render request: {ex.Message}");
            }

            try
            {
                context.OnRequestFinished();
            }
            catch (Exception ex)
            {
                Log.LogError($"Failed to notify offscreen render completion: {ex.Message}");
            }
        }
    }
}
