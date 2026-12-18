using System;
using System.Diagnostics;
using OngekiFumenEditor.Kernel.Graphics.DrawCommands;
using OngekiFumenEditor.Kernel.Graphics.Performence;

namespace OngekiFumenEditor.Kernel.Graphics.ProGPU
{
    internal sealed class ProGPURenderContext : IRenderContext
    {
        private readonly ProGPURenderManagerImpl manager;
        private bool isStart;
        private long prevRenderTimestamp;

        public ProGPURenderContext(ProGPURenderManagerImpl manager, ProGPURenderControl renderControl)
        {
            this.manager = manager ?? throw new ArgumentNullException(nameof(manager));
            Control = renderControl ?? throw new ArgumentNullException(nameof(renderControl));
            Manager = manager;
            Control.CurrentRenderContext = this;
        }

        public event Action<IRenderContext, TimeSpan> OnRender;

        public int LimitFPS { get; set; } = -1;

        public IPerfomenceMonitor PerfomenceMonitor { get; set; } = DummyPerformenceMonitor.Instance;

        public string Name { get; set; }

        internal ProGPURenderControl Control { get; }

        internal ProGPURenderManagerImpl Manager { get; }

        public void PostDrawCommandList(DrawCommandList drawCommandList, bool autoDispose = true)
        {
            manager.PostDrawCommandList(this, drawCommandList, autoDispose);
        }

        public void StartRendering()
        {
            if (isStart)
                return;

            isStart = true;
            prevRenderTimestamp = 0;
            Control.RequestStandaloneRender();
        }

        public void StopRendering()
        {
            if (!isStart)
                return;

            isStart = false;
        }

        internal void RenderFrame()
        {
            if (!isStart)
                return;

            if (!TryUpdateRenderTime(out var ts))
                return;

            OnRender?.Invoke(this, ts);

            if (manager.SwapDrawCommandList(this))
                manager.PresentDrawCommandList(this);
        }

        private bool TryUpdateRenderTime(out TimeSpan ts)
        {
            var curRenderTimestamp = Stopwatch.GetTimestamp();

            if (prevRenderTimestamp == 0)
            {
                prevRenderTimestamp = curRenderTimestamp;
                ts = TimeSpan.Zero;
                return true;
            }

            ts = Stopwatch.GetElapsedTime(prevRenderTimestamp, curRenderTimestamp);
            var limitFPS = LimitFPS;
            if (limitFPS > 0 && ts.TotalSeconds < 1.0 / limitFPS)
                return false;

            prevRenderTimestamp = curRenderTimestamp;
            return true;
        }
    }
}
