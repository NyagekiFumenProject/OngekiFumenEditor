using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using OngekiFumenEditor.Kernel.Graphics.DrawCommands;
using OngekiFumenEditor.Utils;
using ProGPU.Backend;
using ProGPU.Scene;
using Silk.NET.WebGPU;

namespace OngekiFumenEditor.Kernel.Graphics.ProGPU
{
    internal sealed class ProGPUOffscreenLaneResources : IDisposable
    {
        private readonly Dictionary<ProGPUOffscreenRenderContext, GpuTexture> targets = new();

        public ProGPUOffscreenLaneResources(
            WgpuContext context,
            Compositor compositor,
            ProGPUStringDrawing stringDrawing)
        {
            Context = context ?? throw new ArgumentNullException(nameof(context));
            Compositor = compositor ?? throw new ArgumentNullException(nameof(compositor));
            StringDrawing = stringDrawing ?? throw new ArgumentNullException(nameof(stringDrawing));
        }

        public WgpuContext Context { get; }
        public Compositor Compositor { get; }
        public ProGPUStringDrawing StringDrawing { get; }
        public DrawingVisual Visual { get; } = new();

        public GpuTexture GetOrCreateTarget(ProGPUOffscreenRenderContext owner, int width, int height)
        {
            if (targets.TryGetValue(owner, out var existing) && !existing.IsDisposed)
                return existing;

            if (existing is not null && !existing.IsDisposed)
                existing.Dispose();

            var target = new GpuTexture(
                Context,
                (uint)width,
                (uint)height,
                TextureFormat.Rgba8Unorm,
                TextureUsage.RenderAttachment | TextureUsage.TextureBinding | TextureUsage.CopySrc | TextureUsage.CopyDst,
                "ProGPU Offscreen Target",
                alphaMode: GpuTextureAlphaMode.Premultiplied);
            targets[owner] = target;
            return target;
        }

        public void ReleaseTarget(ProGPUOffscreenRenderContext owner)
        {
            if (!targets.Remove(owner, out var target))
                return;

            if (target is not null && !target.IsDisposed)
                target.Dispose();
        }

        public void Dispose()
        {
            foreach (var target in targets.Values)
            {
                if (target is not null && !target.IsDisposed)
                    target.Dispose();
            }

            targets.Clear();
            Visual.Context.Clear();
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
    /// All offscreen contexts share the thread and its headless WebGPU context/compositor.
    /// </summary>
    internal sealed class ProGPUOffscreenRenderLane
    {
        private readonly BlockingCollection<ProGPUOffscreenLaneJob> queue = new(new ConcurrentQueue<ProGPUOffscreenLaneJob>());
        private readonly ProGPUStringDrawing stringDrawing;
        private readonly Thread thread;
        private int terminating;
        private Exception initializationError;

        public ProGPUOffscreenRenderLane(string threadName, ProGPUStringDrawing stringDrawing = null)
        {
            this.stringDrawing = stringDrawing ?? new ProGPUStringDrawing();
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

        internal void ReleaseTarget(ProGPUOffscreenRenderContext owner)
        {
            ArgumentNullException.ThrowIfNull(owner);
            if (IsTerminated)
                return;

            var job = new ProGPUOffscreenReleaseJob(owner);
            try
            {
                SubmitJob(job);
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            job.Wait();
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
            WgpuContext context = null;
            Compositor compositor = null;
            ProGPUOffscreenLaneResources resources = null;
            try
            {
                try
                {
                    context = new WgpuContext();
                    context.Initialize(null);
                    compositor = new Compositor(
                        context,
                        TextureFormat.Rgba8Unorm,
                        CompositorOptions.Default with { EnableGpuHitTesting = false });
                    resources = new ProGPUOffscreenLaneResources(context, compositor, stringDrawing);
                }
                catch (Exception ex)
                {
                    initializationError = ex;
                    resources?.Dispose();
                    resources = null;
                    compositor?.Dispose();
                    compositor = null;
                    context?.Dispose();
                    context = null;
                    Log.LogError($"Failed to initialize the ProGPU offscreen render lane: {ex}");
                }

                foreach (var job in queue.GetConsumingEnumerable())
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
                        else if (initializationError is not null || resources is null)
                        {
                            request.Fail(initializationError ?? new InvalidOperationException("The ProGPU offscreen render lane failed to initialize."));
                        }
                        else
                        {
                            request.Execute(resources);
                        }
                    }
                    else
                    {
                        try
                        {
                            job.Execute(resources);
                        }
                        catch (Exception ex)
                        {
                            Log.LogError($"ProGPU offscreen lane job failed: {ex.Message}");
                        }
                    }
                }
            }
            finally
            {
                resources?.Dispose();
                compositor?.Dispose();
                context?.Dispose();
            }
        }
    }

    internal sealed class ProGPUOffscreenReleaseJob : ProGPUOffscreenLaneJob
    {
        private readonly ProGPUOffscreenRenderContext owner;
        private readonly ManualResetEventSlim completed = new(false);

        public ProGPUOffscreenReleaseJob(ProGPUOffscreenRenderContext owner)
        {
            this.owner = owner ?? throw new ArgumentNullException(nameof(owner));
        }

        public override void Execute(ProGPUOffscreenLaneResources resources)
        {
            try
            {
                resources?.ReleaseTarget(owner);
            }
            finally
            {
                completed.Set();
            }
        }

        public override void CancelForShutdown(Exception exception)
        {
            completed.Set();
        }

        public void Wait()
        {
            completed.Wait();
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
            if (Interlocked.Exchange(ref completed, 1) != 0)
                return;

            IImage image = null;
            Exception error = null;

            try
            {
                image = context.RenderCore(drawCommandList, resources);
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

            context.OnRequestFinished();
        }
    }
}
