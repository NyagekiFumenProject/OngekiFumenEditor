using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using System.Windows.Media.ProGPU;
using System.Windows.Media.ProGPU.Platform;
using OngekiFumenEditor.Kernel.Graphics.Skia.RenderControls;
using ProGPU.Scene;

namespace OngekiFumenEditor.Utils
{
    /// <summary>
    /// LibreWPF's SDK bootstrap takes the native Windows WPF path for
    /// <c>ManagedPortable</c> builds. Explicitly register the ProGPU/Silk.NET
    /// portable window host so Windows also runs on the ProGPU composition host.
    /// </summary>
    internal static class LibreWpfPortableHostBootstrap
    {
        private static readonly PropertyInfo CompositorOptionsProperty =
            typeof(ProGpuWpfWindowOptions).GetProperty("CompositorOptions", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly PropertyInfo SharedRenderDeviceOwnerProperty =
            typeof(ProGpuWpfWindowOptions).GetProperty("SharedRenderDeviceOwner", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly FieldInfo UpdateTickEventField =
            typeof(ProGpuWpfWindowHost).GetField("UpdateTick", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly FieldInfo RenderWakeupEventField =
            typeof(ProGpuWpfWindowHost).GetField("RenderWakeupRequested", BindingFlags.Instance | BindingFlags.NonPublic);

        [ModuleInitializer]
        internal static void Initialize()
        {
            if (!LibreWpfRuntime.IsActive || !OperatingSystem.IsWindows())
                return;

            // ProGPU preview.69 recreates GpuHitTestDeviceIndex whenever the composed
            // scene changes, and OrderedStages compiles a fresh ordered-hit-test pipeline
            // set per index. Editor rendering invalidates the WPF scene every frame, so
            // every hit test would block the UI for ~1.3s. Single-pass reuses the host's
            // persistent pipeline cache for any internal/GPU hit-testing surface.
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PROGPU_HIT_TEST_EXECUTION")))
                Environment.SetEnvironmentVariable("PROGPU_HIT_TEST_EXECUTION", "single-pass");

            // ProGPU preview.69 gives each native popup host its own Compositor with
            // EnableGpuHitTesting=true, so the first pointer hit on every popup compiles
            // hit-test pipelines again. Its transparent framebuffer also turns WPF popup
            // shadow alpha into opaque black edges. Use the supported owner-composited
            // popup path instead: it renders inside the main host (managed WPF hit test)
            // and preserves normal WPF shadow blending.
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PROGPU_WPF_DISABLE_NATIVE_POPUPS")))
                Environment.SetEnvironmentVariable("PROGPU_WPF_DISABLE_NATIVE_POPUPS", "1");

            // Automatic Windows D3D12 selects FXC, whose first effect/vector
            // pipeline compilation can block the UI thread for seconds (the first
            // menu popup uses a DropShadowEffect). The ProGPU.Backend.Dx12 payload
            // ships a DXC-capable WebGPU library and compiler beside it; preview.69's
            // window options do not expose Dx12CompilerOptions yet, so select DXC
            // through the environment before any device is created.
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PROGPU_DX12_SHADER_COMPILER")))
                Environment.SetEnvironmentVariable("PROGPU_DX12_SHADER_COMPILER", "dxc");

            ProGpuWpfNativeMediaServices.Initialize();
            RuntimeHelpers.RunModuleConstructor(typeof(System.Windows.Application).Module.ModuleHandle);
            RuntimeHelpers.RunModuleConstructor(typeof(System.Windows.Clipboard).Module.ModuleHandle);
            WpfPortableWindowActivation.TryRegisterPresentationFrameworkActivation(CreatePortableWindowHost);
            WpfPortableWindowActivation.TryRegisterPresentationCoreClipboardService();
        }

        private static ProGpuWpfWindowHost CreatePortableWindowHost(object window)
        {
            var options = WpfPortableWindowActivation.CreateHostOptions(window);
            if (CompositorOptionsProperty?.SetMethod is { } setter)
            {
                // Native WPF hit-testing is the reference behavior for this application.
                // Disabling the optional GPU hit-test index avoids its per-frame pipeline
                // rebuilds and lets WPF walk the visual tree directly.
                setter.Invoke(options, new object[]
                {
                    CompositorOptions.Default with { EnableGpuHitTesting = false }
                });
            }
            if (SharedRenderDeviceOwnerProperty?.SetMethod is { } ownerSetter &&
                Application.Current?.MainWindow is { } mainWindow &&
                !ReferenceEquals(window, mainWindow) &&
                ProGpuWpfDiagnostics.TryGetWindowHost(mainWindow, out var ownerHost) &&
                ownerHost is not null)
            {
                // Windows defaults to one render device per top-level host, so every
                // modal/tool window recompiles the same WebGPU text, vector and bitmap
                // pipelines on its first frame (seconds of UI freeze). Borrow the main
                // window's live device, matching the supported popup-owner path, so
                // secondary windows reuse the shared device pipeline caches.
                ownerSetter.Invoke(options, new object[] { ownerHost });
            }

            var host = new ProGpuWpfWindowHost(options);
            host.WpfRenderScheduler = new ContinuousRenderScheduler(host);
            ArmBoundedDispatcherFlush(host, window);
            return host;
        }

        private sealed class ContinuousRenderScheduler : IWpfDelayedRenderScheduler
        {
            private readonly ProGpuWpfWindowHost host;
            private int hasPendingRenderRequest;

            public ContinuousRenderScheduler(ProGpuWpfWindowHost host)
            {
                this.host = host;
            }

            private bool IsContinuousRenderActive =>
                host.IsVisible &&
                host.WindowState != ProGpuWpfWindowState.Minimized &&
                SkiaRenderControlBase.HasActivePortableRenderControls(host);

            public bool HasPendingRenderRequest =>
                IsContinuousRenderActive ||
                Volatile.Read(ref hasPendingRenderRequest) != 0;

            public event EventHandler RenderRequested
            {
                add { }
                remove { }
            }

            public void RequestRender()
            {
                Volatile.Write(ref hasPendingRenderRequest, 1);
            }

            public void RequestRender(TimeSpan delay)
            {
                RequestRender();
            }

            public bool ConsumeRenderRequest()
            {
                var wasPending = Interlocked.Exchange(ref hasPendingRenderRequest, 0) != 0;
                return wasPending || IsContinuousRenderActive;
            }

            public void Reset()
            {
                Volatile.Write(ref hasPendingRenderRequest, 0);
            }
        }

        private static void ArmBoundedDispatcherFlush(ProGpuWpfWindowHost host, object window)
        {
            if (UpdateTickEventField is null || RenderWakeupEventField is null)
                return;

            EventHandler probe = null;
            probe = (_, _) =>
            {
                try
                {
                    InstallBoundedDispatcherFlush(host, window);
                }
                catch (Exception ex)
                {
                    Trace.TraceWarning($"Installing LibreWPF bounded dispatcher flush failed: {ex.Message}");
                }
                finally
                {
                    RemoveEventHandler(host, UpdateTickEventField, probe);
                }
            };
            AddEventHandler(host, UpdateTickEventField, probe);
        }

        private static void InstallBoundedDispatcherFlush(ProGpuWpfWindowHost host, object window)
        {
            var activationType = typeof(ProGpuWpfWindowHost).Assembly.GetType(
                "System.Windows.Media.ProGPU.WpfPortableWindowActivation",
                throwOnError: false);
            if (activationType is null)
                return;

            var tableField = activationType.GetField("s_activeActivations", BindingFlags.Static | BindingFlags.NonPublic);
            var table = tableField?.GetValue(null);
            var tryGetValue = table?.GetType().GetMethod("TryGetValue");
            if (tryGetValue is null)
                return;

            var tableArgs = new object[] { window, null };
            if (!(tryGetValue.Invoke(table, tableArgs) is bool found) || !found || tableArgs[1] is null)
                return;
            var activation = tableArgs[1];

            var updateTickMethod = activationType.GetMethod("OnHostUpdateTick", BindingFlags.Instance | BindingFlags.NonPublic);
            var renderWakeupMethod = activationType.GetMethod("OnHostRenderWakeupRequested", BindingFlags.Instance | BindingFlags.NonPublic);
            if (updateTickMethod is null || renderWakeupMethod is null)
                return;

            var originalUpdateTick = (EventHandler)Delegate.CreateDelegate(typeof(EventHandler), activation, updateTickMethod);
            var originalRenderWakeup = (EventHandler)Delegate.CreateDelegate(typeof(EventHandler), activation, renderWakeupMethod);

            var bridge = new BoundedDispatcherFlushBridge(activation, window, activationType, host);
            if (!bridge.IsValid)
                return;

            // ProGPU preview.69's default flush helper waits up to 250 ms for the
            // ApplicationIdle marker on every render wakeup, limiting the whole UI to a
            // few frames per second. Keep dispatcher pumping but drive Skia invalidation
            // from the host update tick and bound each flush to a short time slice.
            RemoveEventHandler(host, UpdateTickEventField, originalUpdateTick);
            RemoveEventHandler(host, RenderWakeupEventField, originalRenderWakeup);
            AddEventHandler(host, UpdateTickEventField, new EventHandler(bridge.OnHostUpdateTick));
            AddEventHandler(host, RenderWakeupEventField, new EventHandler(bridge.OnHostRenderWakeupRequested));
        }

        private static void AddEventHandler(object target, FieldInfo field, Delegate handler)
        {
            var existing = (Delegate)field.GetValue(target);
            field.SetValue(target, Delegate.Combine(existing, handler));
        }

        private static void RemoveEventHandler(object target, FieldInfo field, Delegate handler)
        {
            var existing = (Delegate)field.GetValue(target);
            field.SetValue(target, Delegate.Remove(existing, handler));
        }

        private sealed class BoundedDispatcherFlushBridge
        {
            private static readonly TimeSpan FlushBudget = TimeSpan.FromMilliseconds(8);

            private readonly object activation;
            private readonly object window;
            private readonly ProGpuWpfWindowHost host;
            private readonly MethodInfo scheduleDeferredHostInput;
            private readonly MethodInfo tryCloseHostWhenWindowDisposed;
            private readonly MethodInfo tryPromoteDispatcherTimers;
            private readonly MethodInfo tryFlushDispatcherOperations;
            private readonly FieldInfo isDisposedField;
            private int isFlushing;
            private int updateTicks;

            public BoundedDispatcherFlushBridge(object activation, object window, Type activationType, ProGpuWpfWindowHost host)
            {
                this.activation = activation;
                this.window = window;
                this.host = host;
                scheduleDeferredHostInput = activationType.GetMethod(
                    "ScheduleDeferredHostInput", BindingFlags.Instance | BindingFlags.NonPublic);
                tryCloseHostWhenWindowDisposed = activationType.GetMethod(
                    "TryCloseHostWhenWindowDisposed", BindingFlags.Instance | BindingFlags.NonPublic);
                tryPromoteDispatcherTimers = activationType.GetMethod(
                    "TryPromoteDispatcherTimers", BindingFlags.Static | BindingFlags.NonPublic);
                tryFlushDispatcherOperations = activationType.GetMethod(
                    "TryFlushDispatcherOperations", BindingFlags.Static | BindingFlags.NonPublic);
                isDisposedField = activationType.GetField(
                    "_isDisposed", BindingFlags.Instance | BindingFlags.NonPublic);
            }

            public bool IsValid =>
                tryCloseHostWhenWindowDisposed is not null &&
                tryPromoteDispatcherTimers is not null &&
                tryFlushDispatcherOperations is not null;

            public void OnHostUpdateTick(object sender, EventArgs e)
            {
                if (IsDisposed || Interlocked.Exchange(ref isFlushing, 1) != 0)
                    return;
                try
                {
                    scheduleDeferredHostInput?.Invoke(activation, null);
                    if (IsDisposed)
                        return;

                    tryPromoteDispatcherTimers.Invoke(null, new object[] { window });
                    if (TryCloseHostWhenWindowDisposed())
                        return;

                    var updateTick = ++updateTicks;
                    if (host.IsVisible && host.WindowState != ProGpuWpfWindowState.Minimized)
                    {
                        SkiaRenderControlBase.NotifyPortableHostRenderTick(host);
                        Flush("Background");
                    }
                    else if ((updateTick & 31) == 0)
                    {
                        Flush("Background");
                    }
                    TryCloseHostWhenWindowDisposed();
                }
                catch (Exception ex)
                {
                    Trace.TraceWarning($"LibreWPF bounded update tick failed: {ex.GetBaseException().Message}");
                }
                finally
                {
                    Interlocked.Exchange(ref isFlushing, 0);
                }
            }

            public void OnHostRenderWakeupRequested(object sender, EventArgs e)
            {
                if (IsDisposed || Interlocked.Exchange(ref isFlushing, 1) != 0)
                    return;
                try
                {
                    tryPromoteDispatcherTimers.Invoke(null, new object[] { window });
                    TryCloseHostWhenWindowDisposed();
                }
                catch (Exception ex)
                {
                    Trace.TraceWarning($"LibreWPF bounded render wakeup failed: {ex.GetBaseException().Message}");
                }
                finally
                {
                    Interlocked.Exchange(ref isFlushing, 0);
                }
            }

            private bool IsDisposed =>
                isDisposedField?.GetValue(activation) is bool disposed && disposed;

            private void Flush(string priority)
            {
                tryFlushDispatcherOperations.Invoke(null, new object[] { window, priority, (TimeSpan?)FlushBudget });
            }

            private bool TryCloseHostWhenWindowDisposed()
            {
                return tryCloseHostWhenWindowDisposed.Invoke(activation, null) is bool closed && closed;
            }
        }
    }
}
