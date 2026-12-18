using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using System.Windows.Media.ProGPU;
using System.Windows.Media.ProGPU.Platform;
using OngekiFumenEditor.Kernel.Graphics.ProGPU;
using ProGPU.Scene;
using SilkWindow = Silk.NET.Windowing.IWindow;
using SilkWindowState = Silk.NET.Windowing.WindowState;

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
            if (!LibreWpfRuntime.IsActive)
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
            if (OperatingSystem.IsWindows() &&
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PROGPU_DX12_SHADER_COMPILER")))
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
                ProGPURenderControl.HasActiveRenderControls(host);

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
            // few frames per second. Keep dispatcher pumping but drive ProGPU invalidation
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
            private static readonly PropertyInfo SilkWindowProperty =
                typeof(ProGpuWpfWindowHost).GetProperty("SilkWindow", BindingFlags.Instance | BindingFlags.Public);
            private static readonly PropertyInfo IsEventDrivenProperty = ResolveIsEventDrivenProperty();
            private static int s_pumpingSecondaryHosts;

            private static PropertyInfo ResolveIsEventDrivenProperty()
            {
                var type = SilkWindowProperty?.PropertyType;
                if (type is null)
                    return null;

                var property = type.GetProperty("IsEventDriven", BindingFlags.Instance | BindingFlags.Public);
                if (property is not null)
                    return property;

                foreach (var candidate in type.GetInterfaces())
                {
                    property = candidate.GetProperty("IsEventDriven", BindingFlags.Instance | BindingFlags.Public);
                    if (property is not null)
                        return property;
                }

                return null;
            }

            private static void PumpOtherVisibleHosts(ProGpuWpfWindowHost currentHost)
            {
                if (Interlocked.Exchange(ref s_pumpingSecondaryHosts, 1) != 0)
                    return;

                try
                {
                    foreach (var activeHost in WpfPortableWindowActivation.GetActiveHosts())
                    {
                        if (ReferenceEquals(activeHost, currentHost) ||
                            !activeHost.IsVisible ||
                            activeHost.WindowState == ProGpuWpfWindowState.Minimized)
                            continue;

                        try
                        {
                            // Secondary windows have no native loop of their own and are event-driven;
                            // calling DoEvents() while event-driven blocks in the native wait. Pump
                            // them non-blockingly each frame so WPF layout/invalidation updates land
                            // deterministically without stalling the main render loop.
                            var window = SilkWindowProperty?.GetValue(activeHost);
                            if (window is null)
                                continue;
                            var wasEventDriven = IsEventDrivenProperty?.GetValue(window) is true;
                            if (wasEventDriven)
                                IsEventDrivenProperty.SetValue(window, false);
                            try
                            {
                                activeHost.DoEvents();
                            }
                            finally
                            {
                                if (wasEventDriven)
                                    IsEventDrivenProperty.SetValue(window, true);
                            }
                        }
                        catch (ObjectDisposedException)
                        {
                        }
                        catch (InvalidOperationException)
                        {
                        }
                    }
                }
                finally
                {
                    Interlocked.Exchange(ref s_pumpingSecondaryHosts, 0);
                }
            }

            private readonly object activation;
            private readonly object window;
            private readonly ProGpuWpfWindowHost host;
            private readonly MethodInfo scheduleDeferredHostInput;
            private readonly MethodInfo tryCloseHostWhenWindowDisposed;
            private readonly MethodInfo tryPromoteDispatcherTimers;
            private readonly MethodInfo tryFlushDispatcherOperations;
            private readonly FieldInfo isDisposedField;
            private SilkWindow boundSilkWindow;
            private double lastOuterWidth = double.NaN;
            private double lastOuterHeight = double.NaN;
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
                if (IsDisposed)
                {
                    DetachNativeWindowStateSubscription();
                    return;
                }
                if (Interlocked.Exchange(ref isFlushing, 1) != 0)
                    return;
                try
                {
                    EnsureNativeWindowStateSubscription();
                    scheduleDeferredHostInput?.Invoke(activation, null);
                    if (IsDisposed)
                        return;

                    tryPromoteDispatcherTimers.Invoke(null, new object[] { window });
                    if (TryCloseHostWhenWindowDisposed())
                        return;

                    SynchronizeWpfOuterSizeFromNative();

                    var updateTick = ++updateTicks;
                    if (host.IsVisible && host.WindowState != ProGpuWpfWindowState.Minimized)
                    {
                        ProGPURenderControl.NotifyHostRenderTick(host);
                        PumpOtherVisibleHosts(host);
                    }
                    else
                    {
                        PumpOtherVisibleHosts(host);
                        if ((updateTick & 31) == 0)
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

            private void EnsureNativeWindowStateSubscription()
            {
                if (SilkWindowProperty?.GetValue(host) is not SilkWindow silkWindow ||
                    ReferenceEquals(silkWindow, boundSilkWindow))
                    return;

                if (boundSilkWindow is not null)
                    boundSilkWindow.StateChanged -= OnNativeWindowStateChanged;

                boundSilkWindow = silkWindow;
                boundSilkWindow.StateChanged += OnNativeWindowStateChanged;
            }

            private void DetachNativeWindowStateSubscription()
            {
                if (boundSilkWindow is not null)
                    boundSilkWindow.StateChanged -= OnNativeWindowStateChanged;
                boundSilkWindow = null;
            }

            private void SynchronizeWpfOuterSizeFromNative()
            {
                if (IsDisposed ||
                    window is not Window wpfWindow ||
                    boundSilkWindow is null ||
                    host.WindowState != ProGpuWpfWindowState.Normal ||
                    wpfWindow.WindowState != WindowState.Normal ||
                    !host.IsVisible ||
                    !wpfWindow.IsVisible ||
                    boundSilkWindow.WindowState != SilkWindowState.Normal)
                {
                    lastOuterWidth = double.NaN;
                    lastOuterHeight = double.NaN;
                    return;
                }

                var outerWidth = wpfWindow.ActualWidth;
                var outerHeight = wpfWindow.ActualHeight;
                if (!(outerWidth > 0) || !(outerHeight > 0) ||
                    !double.IsFinite(outerWidth) || !double.IsFinite(outerHeight))
                {
                    lastOuterWidth = double.NaN;
                    lastOuterHeight = double.NaN;
                    return;
                }

                // Wait for one unchanged tick so live drag-resize does not round-trip
                // SetClientSize for every intermediate size.
                if (outerWidth != lastOuterWidth || outerHeight != lastOuterHeight)
                {
                    lastOuterWidth = outerWidth;
                    lastOuterHeight = outerHeight;
                    return;
                }

                var width = wpfWindow.Width;
                var height = wpfWindow.Height;
                var widthStale = double.IsFinite(width) && Math.Abs(width - outerWidth) > 0.5;
                var heightStale = double.IsFinite(height) && Math.Abs(height - outerHeight) > 0.5;
                if (!widthStale && !heightStale)
                    return;

                // Portable native resizes only update the presentation source and
                // ActualWidth/Height; the TwoWay-bound Width/Height DPs (backed by the
                // main-window view model's defaults, e.g. 1000x800) stay stale.
                // Restoring WindowState later re-applies those stale values and snaps
                // the restored window to the wrong size, so keep the DPs in sync.
                var hostWidth = host.Width;
                var hostHeight = host.Height;
                try
                {
                    if (widthStale)
                        wpfWindow.Width = outerWidth;
                    if (heightStale)
                        wpfWindow.Height = outerHeight;
                }
                catch (Exception ex)
                {
                    Trace.TraceWarning($"LibreWPF window size sync failed: {ex.GetBaseException().Message}");
                    return;
                }

                if (host.Width != hostWidth || host.Height != hostHeight)
                    host.SetClientSize(hostWidth, hostHeight);
            }

            private void OnNativeWindowStateChanged(SilkWindowState nativeState)
            {
                // GLFW raises StateChanged when the OS restores/maximizes the native
                // window (taskbar click, Win32 ShowWindow). WPF's portable WindowState is
                // only updated when WPF itself changes it (title-bar minimize button or
                // a WindowState setter), so without this sync the host stays at
                // WindowState=Minimized and ShouldPumpNativeRender() never resumes — the
                // restored window stays black and stops rendering.
                if (IsDisposed)
                {
                    DetachNativeWindowStateSubscription();
                    return;
                }

                if (nativeState == SilkWindowState.Minimized)
                    return;

                var wpfWindow = window as Window;
                if (host.WindowState != ProGpuWpfWindowState.Minimized &&
                    wpfWindow?.WindowState != WindowState.Minimized)
                    return;

                var targetHostState = nativeState switch
                {
                    SilkWindowState.Maximized => ProGpuWpfWindowState.Maximized,
                    _ => ProGpuWpfWindowState.Normal
                };

                void Apply()
                {
                    if (IsDisposed)
                        return;

                    var targetWpfState = targetHostState == ProGpuWpfWindowState.Maximized
                        ? WindowState.Maximized
                        : WindowState.Normal;
                    if (window is Window wpf && wpf.WindowState == WindowState.Minimized)
                    {
                        // Propagates through Window._OnWindowStateChanged →
                        // PortableWindowActivationService.SetWindowState → Host.SetWindowState
                        // and RequestRenderAndWakeNativeLoop().
                        wpf.WindowState = targetWpfState;
                    }

                    if (host.WindowState == ProGpuWpfWindowState.Minimized)
                        host.SetWindowState(targetHostState);
                }

                if (window is DependencyObject dispatcherObject && !dispatcherObject.Dispatcher.CheckAccess())
                    dispatcherObject.Dispatcher.BeginInvoke(new Action(Apply));
                else
                    Apply();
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
