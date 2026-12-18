using System;
using OngekiFumenEditor.Kernel.Graphics.DrawCommands;
using OngekiFumenEditor.Kernel.Graphics.Performence;

namespace OngekiFumenEditor.Kernel.Graphics.ProGPU
{
    /// <summary>
    /// <see cref="IRenderContext"/> adapter used internally by offscreen rendering.
    /// It only supplies identity and performance accounting for replay and takes no part in the
    /// control drawing cycle.
    /// </summary>
    internal sealed class ProGPUOffscreenReplayContextAdapter : IRenderContext
    {
        public ProGPUOffscreenReplayContextAdapter(ProGPUOffscreenRenderContext owner)
        {
            ArgumentNullException.ThrowIfNull(owner);
            Name = $"Offscreen:{owner.Options.Width}x{owner.Options.Height}";
        }

        /// <inheritdoc />
        public event Action<IRenderContext, TimeSpan> OnRender
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public string Name { get; set; }

        /// <inheritdoc />
        public IPerfomenceMonitor PerfomenceMonitor { get; set; } = DummyPerformenceMonitor.Instance;

        /// <inheritdoc />
        public int LimitFPS { get; set; } = -1;

        /// <inheritdoc />
        public void PostDrawCommandList(DrawCommandList drawCommandList, bool autoDispose = true)
        {
            throw new NotSupportedException("The offscreen render context does not accept deferred submissions, use IOffscreenRenderContext.RenderToImageAsync() instead.");
        }

        /// <inheritdoc />
        public void StartRendering()
        {
        }

        /// <inheritdoc />
        public void StopRendering()
        {
        }
    }
}
