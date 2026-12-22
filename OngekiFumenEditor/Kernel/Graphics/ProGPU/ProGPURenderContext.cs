using System;
using System.Diagnostics;
using OngekiFumenEditor.Kernel.Graphics.DrawCommands;
using OngekiFumenEditor.Kernel.Graphics.Performence;

namespace OngekiFumenEditor.Kernel.Graphics.ProGPU
{
    internal sealed class ProGPURenderContext : IRenderContext
    {
        private readonly object slotGate = new();
        private DrawCommandListSlot? frontSlot;
        private DrawCommandListSlot? backSlot;
        private volatile bool isStart;
        private long prevRenderTimestamp;

        public ProGPURenderContext(ProGPURenderManagerImpl manager, ProGPURenderControl renderControl)
        {
            Manager = manager ?? throw new ArgumentNullException(nameof(manager));
            Control = renderControl ?? throw new ArgumentNullException(nameof(renderControl));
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
            Manager.PostDrawCommandList(this, drawCommandList, autoDispose);
        }

        internal void PostCommandListSlot(DrawCommandList drawCommandList, bool autoDispose)
        {
            DrawCommandListSlot? evicted;
            lock (slotGate)
            {
                evicted = backSlot;
                backSlot = new DrawCommandListSlot(drawCommandList, autoDispose);
            }

            ReleaseSlot(evicted);
        }

        internal bool TrySwapCommandListSlot()
        {
            DrawCommandListSlot? evicted;
            lock (slotGate)
            {
                if (backSlot is not { } back)
                    return false;

                evicted = frontSlot;
                frontSlot = back;
                backSlot = null;
            }

            ReleaseSlot(evicted);
            return true;
        }

        internal DrawCommandListSlot? TakeFrontCommandListSlot()
        {
            lock (slotGate)
            {
                var front = frontSlot;
                frontSlot = null;
                return front;
            }
        }

        internal void ClearCommandListSlots()
        {
            DrawCommandListSlot? front;
            DrawCommandListSlot? back;
            lock (slotGate)
            {
                front = frontSlot;
                back = backSlot;
                frontSlot = null;
                backSlot = null;
            }

            ReleaseSlot(front);
            ReleaseSlot(back);
        }

        private static void ReleaseSlot(DrawCommandListSlot? slot)
        {
            if (slot is { AutoDispose: true } value)
                value.DrawCommandList.Dispose();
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

        internal void RenderFrame(bool forceRender = false)
        {
            if (!isStart)
                return;

            if (!TryUpdateRenderTime(forceRender, out var ts))
                return;

            OnRender?.Invoke(this, ts);

            if (TrySwapCommandListSlot())
                Manager.PresentDrawCommandList(this);
        }

        private bool TryUpdateRenderTime(bool forceRender, out TimeSpan ts)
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
            if (!forceRender && limitFPS > 0 && ts.TotalSeconds < 1.0 / limitFPS)
                return false;

            prevRenderTimestamp = curRenderTimestamp;
            return true;
        }
    }
}
