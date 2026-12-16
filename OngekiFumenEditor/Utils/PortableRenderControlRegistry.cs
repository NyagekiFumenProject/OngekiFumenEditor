using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media.ProGPU;

namespace OngekiFumenEditor.Utils
{
    /// <summary>
    /// Tracks WPF render controls whose presentation is driven by the LibreWPF portable host render loop.
    /// Both Skia controls and the portable OpenGL control register here so the host requests fresh frames
    /// and knows when a window still has an active control.
    /// </summary>
    internal static class PortableRenderControlRegistry
    {
        private static readonly object Gate = new();
        private static readonly List<WeakReference<FrameworkElement>> Controls = new();

        public static void Register(FrameworkElement control)
        {
            if (control is null)
                throw new ArgumentNullException(nameof(control));

            lock (Gate)
            {
                for (var i = Controls.Count - 1; i >= 0; i--)
                {
                    if (!Controls[i].TryGetTarget(out var existing))
                        Controls.RemoveAt(i);
                    else if (ReferenceEquals(existing, control))
                        return;
                }

                Controls.Add(new WeakReference<FrameworkElement>(control));
            }
        }

        public static bool HasActiveControl(ProGpuWpfWindowHost host)
        {
            foreach (var control in GetSnapshot())
            {
                if (IsHostForWindow(host, control))
                    return true;
            }

            return false;
        }

        public static void NotifyHostRenderTick(ProGpuWpfWindowHost host)
        {
            foreach (var control in GetSnapshot())
            {
                if (IsHostForWindow(host, control))
                    control.InvalidateVisual();
            }
        }

        private static FrameworkElement[] GetSnapshot()
        {
            lock (Gate)
            {
                if (Controls.Count == 0)
                    return Array.Empty<FrameworkElement>();

                var controls = new List<FrameworkElement>(Controls.Count);
                for (var i = Controls.Count - 1; i >= 0; i--)
                {
                    if (Controls[i].TryGetTarget(out var control))
                        controls.Add(control);
                    else
                        Controls.RemoveAt(i);
                }

                return controls.ToArray();
            }
        }

        private static bool IsHostForWindow(ProGpuWpfWindowHost host, FrameworkElement control)
        {
            if (!control.IsVisible)
                return false;

            return Window.GetWindow(control) is { } window &&
                ProGpuWpfDiagnostics.TryGetWindowHost(window, out var controlHost) &&
                ReferenceEquals(controlHost, host);
        }
    }
}
