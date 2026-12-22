using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using LinqExpression = System.Linq.Expressions.Expression;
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
        private static readonly Action<ProGpuWpfWindowOptions, CompositorOptions> SetCompositorOptions =
            CreatePropertySetter<ProGpuWpfWindowOptions, CompositorOptions>("CompositorOptions");

        private static readonly Action<ProGpuWpfWindowOptions, ProGpuWpfWindowHost> SetSharedRenderDeviceOwner =
            CreatePropertySetter<ProGpuWpfWindowOptions, ProGpuWpfWindowHost>("SharedRenderDeviceOwner");

        private static readonly FieldInfo UpdateTickEventField =
            typeof(ProGpuWpfWindowHost).GetField("UpdateTick", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly FieldInfo RenderWakeupEventField =
            typeof(ProGpuWpfWindowHost).GetField("RenderWakeupRequested", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly object ActivationMetadataGate = new();
        private static bool s_activationMetadataInitialized;
        private static Type s_activationType;
        private static object s_activeActivationsTable;
        private static MethodInfo s_tryGetActivationMethod;
        private static MethodInfo s_originalUpdateTickMethod;
        private static MethodInfo s_originalRenderWakeupMethod;

        private static Action<TTarget, TValue> CreatePropertySetter<TTarget, TValue>(string propertyName)
        {
            var setter = typeof(TTarget)
                .GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                ?.SetMethod;
            if (setter is null)
                return null;

            return (Action<TTarget, TValue>)Delegate.CreateDelegate(typeof(Action<TTarget, TValue>), setter, throwOnBindFailure: false);
        }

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

        private static bool IsVSyncDisabledByEnvironment()
        {
            var value = Environment.GetEnvironmentVariable("ONGEKI_PROGPU_DISABLE_VSYNC");
            return string.Equals(value, "1", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
        }

        private static ProGpuWpfWindowHost CreatePortableWindowHost(object window)
        {
            var options = WpfPortableWindowActivation.CreateHostOptions(window);
            if (SetCompositorOptions is not null)
            {
                // Native WPF hit-testing is the reference behavior for this application.
                // Disabling the optional GPU hit-test index avoids its per-frame pipeline
                // rebuilds and lets WPF walk the visual tree directly.
                SetCompositorOptions(options, CompositorOptions.Default with { EnableGpuHitTesting = false });
            }

            var mainWindow = Application.Current?.MainWindow;
            ProGpuWpfWindowHost ownerHost = null;
            var hasLiveMainWindowHost =
                mainWindow is not null &&
                !ReferenceEquals(window, mainWindow) &&
                ProGpuWpfDiagnostics.TryGetWindowHost(mainWindow, out ownerHost) &&
                ownerHost is not null;

            // Lock the primary window to the monitor's VBlank cadence (PresentMode.Fifo) so
            // playback motion is uniform per display refresh without DX12/DWM queue backpressure
            // stalls or asynchronous scanout judder. Secondary windows are pumped inside the
            // primary window's VSync-paced loop, so they must stay non-blocking (VSync=false)
            // to avoid double-waiting VBlank and halving frame rate when floating panes are open.
            options.VSync = !hasLiveMainWindowHost && !IsVSyncDisabledByEnvironment();

            if (SetSharedRenderDeviceOwner is not null && hasLiveMainWindowHost)
            {
                // Windows defaults to one render device per top-level host, so every
                // modal/tool window recompiles the same WebGPU text, vector and bitmap
                // pipelines on its first frame (seconds of UI freeze). Borrow the main
                // window's live device, matching the supported popup-owner path, so
                // secondary windows reuse the shared device pipeline caches.
                SetSharedRenderDeviceOwner(options, ownerHost);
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

        private static bool EnsureActivationMetadata()
        {
            if (Volatile.Read(ref s_activationMetadataInitialized))
                return s_tryGetActivationMethod is not null;

            lock (ActivationMetadataGate)
            {
                if (s_activationMetadataInitialized)
                    return s_tryGetActivationMethod is not null;

                var activationType = typeof(ProGpuWpfWindowHost).Assembly.GetType(
                    "System.Windows.Media.ProGPU.WpfPortableWindowActivation",
                    throwOnError: false);
                var table = activationType
                    ?.GetField("s_activeActivations", BindingFlags.Static | BindingFlags.NonPublic)
                    ?.GetValue(null);
                var tryGetValue = table?.GetType().GetMethod("TryGetValue");
                var updateTickMethod = activationType?.GetMethod("OnHostUpdateTick", BindingFlags.Instance | BindingFlags.NonPublic);
                var renderWakeupMethod = activationType?.GetMethod("OnHostRenderWakeupRequested", BindingFlags.Instance | BindingFlags.NonPublic);

                if (activationType is not null &&
                    table is not null &&
                    tryGetValue is not null &&
                    updateTickMethod is not null &&
                    renderWakeupMethod is not null)
                {
                    s_activationType = activationType;
                    s_activeActivationsTable = table;
                    s_tryGetActivationMethod = tryGetValue;
                    s_originalUpdateTickMethod = updateTickMethod;
                    s_originalRenderWakeupMethod = renderWakeupMethod;
                }

                Volatile.Write(ref s_activationMetadataInitialized, true);
                return s_tryGetActivationMethod is not null;
            }
        }

        private static void InstallBoundedDispatcherFlush(ProGpuWpfWindowHost host, object window)
        {
            if (!EnsureActivationMetadata())
                return;

            var tableArgs = new object[] { window, null };
            if (!(s_tryGetActivationMethod.Invoke(s_activeActivationsTable, tableArgs) is bool found) || !found || tableArgs[1] is null)
                return;
            var activation = tableArgs[1];

            var originalUpdateTick = (EventHandler)Delegate.CreateDelegate(typeof(EventHandler), activation, s_originalUpdateTickMethod);
            var originalRenderWakeup = (EventHandler)Delegate.CreateDelegate(typeof(EventHandler), activation, s_originalRenderWakeupMethod);

            var bridge = new BoundedDispatcherFlushBridge(activation, window, s_activationType, host);
            if (!bridge.IsValid)
                return;

            // ProGPU preview.69's default flush helper waits up to 250 ms for the
            // ApplicationIdle marker on every render wakeup, limiting the whole UI to a
            // few frames per second. Keep dispatcher pumping but drive ProGPU invalidation
            // from the host update tick and bound each flush to a short time slice.
            RemoveEventHandler(host, UpdateTickEventField, originalUpdateTick);
            RemoveEventHandler(host, RenderWakeupEventField, originalRenderWakeup);
            bridge.AttachToHost();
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
            private static readonly Func<ProGpuWpfWindowHost, SilkWindow> GetSilkWindow = CreateSilkWindowGetter();
            private static readonly object StaticDelegatesGate = new();
            private static Type s_cachedActivationType;
            private static Func<object, bool> s_tryPromoteDispatcherTimers;
            private static Func<object, string, TimeSpan?, bool> s_tryFlushDispatcherOperations;
            private static Func<object, bool> s_isDisposedGetter;
            private static int s_pumpingSecondaryHosts;
            private static long s_lastIdleSecondaryPumpTimestamp;
            private static readonly long IdleSecondaryPumpIntervalTicks =
                (long)(Stopwatch.Frequency * 0.016);

            private static Func<ProGpuWpfWindowHost, SilkWindow> CreateSilkWindowGetter()
            {
                var getter = typeof(ProGpuWpfWindowHost)
                    .GetProperty("SilkWindow", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    ?.GetMethod;
                if (getter is null)
                    return null;

                return (Func<ProGpuWpfWindowHost, SilkWindow>)Delegate.CreateDelegate(
                    typeof(Func<ProGpuWpfWindowHost, SilkWindow>),
                    getter,
                    throwOnBindFailure: false);
            }

            private static void EnsureStaticActivationDelegates(Type activationType)
            {
                if (ReferenceEquals(Volatile.Read(ref s_cachedActivationType), activationType))
                    return;

                lock (StaticDelegatesGate)
                {
                    if (ReferenceEquals(s_cachedActivationType, activationType))
                        return;

                    var promoteMethod = activationType.GetMethod("TryPromoteDispatcherTimers", BindingFlags.Static | BindingFlags.NonPublic);
                    if (promoteMethod is not null)
                    {
                        s_tryPromoteDispatcherTimers = (Func<object, bool>)Delegate.CreateDelegate(
                            typeof(Func<object, bool>),
                            promoteMethod,
                            throwOnBindFailure: false);
                    }

                    var flushMethod = activationType.GetMethod("TryFlushDispatcherOperations", BindingFlags.Static | BindingFlags.NonPublic);
                    if (flushMethod is not null)
                    {
                        s_tryFlushDispatcherOperations = (Func<object, string, TimeSpan?, bool>)Delegate.CreateDelegate(
                            typeof(Func<object, string, TimeSpan?, bool>),
                            flushMethod,
                            throwOnBindFailure: false);
                    }

                    var disposedField = activationType.GetField("_isDisposed", BindingFlags.Instance | BindingFlags.NonPublic);
                    if (disposedField is not null && disposedField.FieldType == typeof(bool))
                    {
                        var objParam = LinqExpression.Parameter(typeof(object), "activation");
                        var fieldAccess = LinqExpression.Field(LinqExpression.Convert(objParam, activationType), disposedField);
                        s_isDisposedGetter = LinqExpression.Lambda<Func<object, bool>>(fieldAccess, objParam).Compile();
                    }

                    Volatile.Write(ref s_cachedActivationType, activationType);
                }
            }

            private static void PumpOtherVisibleHosts(ProGpuWpfWindowHost currentHost)
            {
                if (Interlocked.Exchange(ref s_pumpingSecondaryHosts, 1) != 0)
                    return;

                try
                {
                    var nowTicks = Stopwatch.GetTimestamp();
                    var idlePumpDue = (nowTicks - Volatile.Read(ref s_lastIdleSecondaryPumpTimestamp)) >= IdleSecondaryPumpIntervalTicks;
                    var pumpedAnyIdle = false;
                    foreach (var activeHost in WpfPortableWindowActivation.GetActiveHosts())
                    {
                        if (ReferenceEquals(activeHost, currentHost) ||
                            !activeHost.IsVisible ||
                            activeHost.WindowState == ProGpuWpfWindowState.Minimized)
                            continue;

                        var hasUrgentWork =
                            activeHost.WpfRenderScheduler.HasPendingRenderRequest ||
                            (activeHost.CompositionTarget?.WpfInvalidationTracker.IsDirty ?? false) ||
                            ProGPURenderControl.HasActiveRenderControls(activeHost);
                        if (!hasUrgentWork && !idlePumpDue)
                            continue;
                        if (!hasUrgentWork)
                            pumpedAnyIdle = true;

                        try
                        {
                            // Secondary windows have no native loop of their own and are event-driven;
                            // calling DoEvents() while event-driven blocks in the native wait. Pump
                            // them non-blockingly when dirty/active or at ~60 Hz when idle so WPF
                            // updates land without duplicating GLFW gamepad polling on every main frame.
                            var silkWindow = GetSilkWindow?.Invoke(activeHost);
                            if (silkWindow is null)
                                continue;
                            var wasEventDriven = silkWindow.IsEventDriven;
                            if (wasEventDriven)
                                silkWindow.IsEventDriven = false;
                            try
                            {
                                activeHost.DoEvents();
                            }
                            finally
                            {
                                if (wasEventDriven)
                                    silkWindow.IsEventDriven = true;
                            }
                        }
                        catch (ObjectDisposedException)
                        {
                        }
                        catch (InvalidOperationException)
                        {
                        }
                    }
                    if (pumpedAnyIdle)
                        Volatile.Write(ref s_lastIdleSecondaryPumpTimestamp, nowTicks);
                }
                finally
                {
                    Interlocked.Exchange(ref s_pumpingSecondaryHosts, 0);
                }
            }

            private readonly object activation;
            private readonly object window;
            private readonly ProGpuWpfWindowHost host;
            private readonly Action scheduleDeferredHostInput;
            private readonly Func<bool> tryCloseHostWhenWindowDisposed;
            private readonly EventHandler updateTickHandler;
            private readonly EventHandler renderWakeupHandler;
            private SilkWindow boundSilkWindow;
            private double lastOuterWidth = double.NaN;
            private double lastOuterHeight = double.NaN;
            private int outerSizeSyncPending = 3;
            private int isFlushing;
            private int syncingNativeState;
            private int detached;
            private int updateTicks;

            public BoundedDispatcherFlushBridge(object activation, object window, Type activationType, ProGpuWpfWindowHost host)
            {
                this.activation = activation;
                this.window = window;
                this.host = host;
                updateTickHandler = OnHostUpdateTick;
                renderWakeupHandler = OnHostRenderWakeupRequested;

                EnsureStaticActivationDelegates(activationType);

                var scheduleMethod = activationType.GetMethod(
                    "ScheduleDeferredHostInput", BindingFlags.Instance | BindingFlags.NonPublic);
                if (scheduleMethod is not null)
                {
                    scheduleDeferredHostInput = (Action)Delegate.CreateDelegate(
                        typeof(Action), activation, scheduleMethod, throwOnBindFailure: false);
                }

                var closeMethod = activationType.GetMethod(
                    "TryCloseHostWhenWindowDisposed", BindingFlags.Instance | BindingFlags.NonPublic);
                if (closeMethod is not null)
                {
                    tryCloseHostWhenWindowDisposed = (Func<bool>)Delegate.CreateDelegate(
                        typeof(Func<bool>), activation, closeMethod, throwOnBindFailure: false);
                }
            }

            public bool IsValid =>
                tryCloseHostWhenWindowDisposed is not null &&
                s_tryPromoteDispatcherTimers is not null &&
                s_tryFlushDispatcherOperations is not null;

            public void AttachToHost()
            {
                AddEventHandler(host, UpdateTickEventField, updateTickHandler);
                AddEventHandler(host, RenderWakeupEventField, renderWakeupHandler);
                if (window is Window wpfWindow)
                {
                    wpfWindow.Closed += OnWpfWindowClosed;
                    wpfWindow.SizeChanged += OnWpfWindowSizeChanged;
                }
                EnsureNativeWindowStateSubscription();
            }

            private void OnWpfWindowSizeChanged(object sender, SizeChangedEventArgs e)
            {
                Volatile.Write(ref outerSizeSyncPending, 3);
            }

            private void OnNativeWindowResize(Silk.NET.Maths.Vector2D<int> _)
            {
                Volatile.Write(ref outerSizeSyncPending, 3);
            }

            private void OnWpfWindowClosed(object sender, EventArgs e)
            {
                DetachAll();
            }

            private void OnNativeWindowClosing()
            {
                DetachAll();
            }

            public void OnHostUpdateTick(object sender, EventArgs e)
            {
                if (Volatile.Read(ref detached) != 0 || IsDisposed)
                {
                    DetachAll();
                    return;
                }
                if (Interlocked.Exchange(ref isFlushing, 1) != 0)
                    return;
                try
                {
                    EnsureNativeWindowStateSubscription();
                    scheduleDeferredHostInput?.Invoke();
                    if (IsDisposed)
                    {
                        DetachAll();
                        return;
                    }

                    s_tryPromoteDispatcherTimers(window);
                    if (TryCloseAndDetachIfDisposed())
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
                    TryCloseAndDetachIfDisposed();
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
                if (Volatile.Read(ref detached) != 0 || IsDisposed)
                {
                    DetachAll();
                    return;
                }
                if (Interlocked.Exchange(ref isFlushing, 1) != 0)
                    return;
                try
                {
                    s_tryPromoteDispatcherTimers(window);
                    TryCloseAndDetachIfDisposed();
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
                if (Volatile.Read(ref detached) != 0)
                    return;

                var silkWindow = GetSilkWindow?.Invoke(host);
                if (silkWindow is null || ReferenceEquals(silkWindow, boundSilkWindow))
                    return;

                if (boundSilkWindow is not null)
                {
                    boundSilkWindow.StateChanged -= OnNativeWindowStateChanged;
                    boundSilkWindow.Resize -= OnNativeWindowResize;
                    boundSilkWindow.Closing -= OnNativeWindowClosing;
                }

                boundSilkWindow = silkWindow;
                boundSilkWindow.StateChanged += OnNativeWindowStateChanged;
                boundSilkWindow.Resize += OnNativeWindowResize;
                boundSilkWindow.Closing += OnNativeWindowClosing;
                Volatile.Write(ref outerSizeSyncPending, 3);
            }

            private void DetachAll()
            {
                if (Interlocked.Exchange(ref detached, 1) != 0)
                    return;

                try
                {
                    RemoveEventHandler(host, UpdateTickEventField, updateTickHandler);
                    RemoveEventHandler(host, RenderWakeupEventField, renderWakeupHandler);
                }
                catch
                {
                }

                if (boundSilkWindow is not null)
                {
                    boundSilkWindow.StateChanged -= OnNativeWindowStateChanged;
                    boundSilkWindow.Resize -= OnNativeWindowResize;
                    boundSilkWindow.Closing -= OnNativeWindowClosing;
                    boundSilkWindow = null;
                }

                if (window is Window wpfWindow)
                {
                    wpfWindow.Closed -= OnWpfWindowClosed;
                    wpfWindow.SizeChanged -= OnWpfWindowSizeChanged;
                }
            }

            private void SynchronizeWpfOuterSizeFromNative()
            {
                if (Volatile.Read(ref outerSizeSyncPending) <= 0)
                    return;

                if (Volatile.Read(ref detached) != 0 ||
                    IsDisposed ||
                    window is not Window wpfWindow ||
                    !wpfWindow.IsLoaded ||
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
                    Volatile.Write(ref outerSizeSyncPending, 2);
                    return;
                }

                Interlocked.Decrement(ref outerSizeSyncPending);

                var sizeToContent = wpfWindow.SizeToContent;
                var width = wpfWindow.Width;
                var height = wpfWindow.Height;
                var widthStale = sizeToContent != SizeToContent.Width && sizeToContent != SizeToContent.WidthAndHeight &&
                                 double.IsFinite(width) && Math.Abs(width - outerWidth) > 0.5;
                var heightStale = sizeToContent != SizeToContent.Height && sizeToContent != SizeToContent.WidthAndHeight &&
                                  double.IsFinite(height) && Math.Abs(height - outerHeight) > 0.5;
                if (!widthStale && !heightStale)
                    return;

                // Portable native resizes only update the presentation source and ActualWidth/Height;
                // use SetCurrentValue so TwoWay bindings (e.g. MainWindowViewModel) stay in sync without
                // clobbering OneWay bindings.
                var hostWidth = host.Width;
                var hostHeight = host.Height;
                try
                {
                    if (widthStale)
                        wpfWindow.SetCurrentValue(FrameworkElement.WidthProperty, outerWidth);
                    if (heightStale)
                        wpfWindow.SetCurrentValue(FrameworkElement.HeightProperty, outerHeight);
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
                // GLFW raises StateChanged for all OS-initiated transitions (taskbar minimize/restore,
                // Win+Up/Down, Aero Snap, Win32 ShowWindow). Keep WPF and host WindowState synchronized
                // bidirectionally across Normal, Minimized, and Maximized.
                if (Volatile.Read(ref detached) != 0 || IsDisposed)
                {
                    DetachAll();
                    return;
                }

                Volatile.Write(ref outerSizeSyncPending, 3);
                var (targetWpfState, targetHostState) = nativeState switch
                {
                    SilkWindowState.Minimized => (WindowState.Minimized, ProGpuWpfWindowState.Minimized),
                    SilkWindowState.Maximized => (WindowState.Maximized, ProGpuWpfWindowState.Maximized),
                    _ => (WindowState.Normal, ProGpuWpfWindowState.Normal)
                };

                var wpfWindow = window as Window;
                if (host.WindowState == targetHostState &&
                    (wpfWindow is null || wpfWindow.WindowState == targetWpfState))
                {
                    return;
                }

                void Apply()
                {
                    if (Volatile.Read(ref detached) != 0 || IsDisposed)
                        return;

                    if (Interlocked.Exchange(ref syncingNativeState, 1) != 0)
                        return;

                    try
                    {
                        if (window is Window wpf && wpf.WindowState != targetWpfState)
                        {
                            // Propagates through Window._OnWindowStateChanged →
                            // PortableWindowActivationService.SetWindowState → Host.SetWindowState.
                            wpf.WindowState = targetWpfState;
                        }

                        if (host.WindowState != targetHostState)
                            host.SetWindowState(targetHostState);
                    }
                    catch (ObjectDisposedException)
                    {
                        DetachAll();
                    }
                    catch (InvalidOperationException)
                    {
                    }
                    finally
                    {
                        Interlocked.Exchange(ref syncingNativeState, 0);
                    }
                }

                if (window is DependencyObject dispatcherObject && !dispatcherObject.Dispatcher.CheckAccess())
                    dispatcherObject.Dispatcher.BeginInvoke(new Action(Apply));
                else
                    Apply();
            }

            private bool IsDisposed =>
                s_isDisposedGetter is not null && s_isDisposedGetter(activation);

            private void Flush(string priority)
            {
                s_tryFlushDispatcherOperations(window, priority, FlushBudget);
            }

            private bool TryCloseAndDetachIfDisposed()
            {
                var closed = tryCloseHostWhenWindowDisposed();
                if (closed || IsDisposed)
                    DetachAll();
                return closed;
            }
        }
    }
}
