using OngekiFumenEditor.Kernel.Graphics.OpenGL.Base;
using OngekiFumenEditor.Utils;
using OpenTK;
using OpenTK.Graphics.OpenGL;
using GLPixelFormat = OpenTK.Graphics.OpenGL.PixelFormat;
using OpenTK.Windowing.Common;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
#if WINDOWS
using OngekiFumenEditor.Kernel.Graphics.Skia.Utils.Win32;
#else
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;
#endif

namespace OngekiFumenEditor.Kernel.Graphics.OpenGL
{
    /// <summary>
    /// Portable OpenGL render control used when the Windows-only OpenTK.GLWpfControl/D3DImage interop path
    /// is unavailable (LibreWPF and non-Windows targets). It renders into an offscreen FBO with the same
    /// OpenGL command stream as the original control and presents through a WriteableBitmap.
    /// </summary>
    internal sealed class PortableOpenGLRenderControl : FrameworkElement
    {
        private static readonly object SharedContextGate = new();
        private static PortableOpenGLContext sharedContext;

        private readonly Stopwatch renderStopwatch = Stopwatch.StartNew();
        private readonly bool designMode;
        private PortableOpenGLContext context;
        private bool isStarted;
        private int requestedSamples;

        private TimeSpan lastRenderTimestamp;
        private WriteableBitmap bitmap;
        private int allocatedWidth;
        private int allocatedHeight;
        private double allocatedScaleX;
        private double allocatedScaleY;
        private int allocatedSamples;
        private int framebuffer;
        private int multisampleFramebuffer;
        private int colorTexture;
        private int multisampleColorRenderbuffer;
        private int depthRenderbuffer;

        public PortableOpenGLRenderControl()
        {
            designMode = DesignerProperties.GetIsInDesignMode(this);
            Focusable = true;

            if (LibreWpfRuntime.IsActive)
                PortableRenderControlRegistry.Register(this);

            Unloaded += OnUnloaded;
        }

        public event Action<TimeSpan> Render;

        internal static bool HasSharedContext
        {
            get
            {
                lock (SharedContextGate)
                    return sharedContext is { IsDisposed: false };
            }
        }

        internal static bool IsCurrentContext
        {
            get
            {
                PortableOpenGLContext ctx;
                lock (SharedContextGate)
                    ctx = sharedContext;
                return ctx is { IsDisposed: false, IsCurrent: true };
            }
        }

        internal static void MakeSharedContextCurrent()
        {
            PortableOpenGLContext ctx;
            lock (SharedContextGate)
                ctx = sharedContext;

            if (ctx is { IsDisposed: false })
                ctx.MakeCurrent();
        }

        internal void Start(int majorVersion, int minorVersion, ContextProfile profile, ContextFlags flags, int samples)
        {
            if (isStarted)
                return;

            context = GetOrCreateSharedContext(majorVersion, minorVersion, profile, flags);
            context.MakeCurrent();
            requestedSamples = Math.Max(0, samples);
            isStarted = true;
            InvalidateVisual();
        }

        private static PortableOpenGLContext GetOrCreateSharedContext(int majorVersion, int minorVersion, ContextProfile profile, ContextFlags flags)
        {
            lock (SharedContextGate)
            {
                if (sharedContext is { IsDisposed: false })
                    return sharedContext;

                sharedContext = PortableOpenGLContext.Create(majorVersion, minorVersion, profile, flags);
                return sharedContext;
            }
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            base.OnRender(drawingContext);

            try
            {
                RenderFrame(drawingContext);
            }
            catch (Exception ex)
            {
                Log.LogError($"Portable OpenGL render frame failed: {ex}", ex);
                throw;
            }
        }

        private void RenderFrame(DrawingContext drawingContext)
        {
            if (designMode || !isStarted || context is null || context.IsDisposed)
                return;

            if (Visibility != Visibility.Visible || PresentationSource.FromVisual(this) is null)
                return;

            var width = ActualWidth;
            var height = ActualHeight;
            if (!(width > 0) || !(height > 0))
                return;

            var dpi = VisualTreeHelper.GetDpi(this);
            var scaleX = dpi.DpiScaleX;
            var scaleY = dpi.DpiScaleY;
            var pixelWidth = Math.Max(1, (int)Math.Ceiling(width * scaleX));
            var pixelHeight = Math.Max(1, (int)Math.Ceiling(height * scaleY));

            context.MakeCurrent();
            EnsureRenderTargets(pixelWidth, pixelHeight, scaleX, scaleY);

            var targetFramebuffer = allocatedSamples > 0 ? multisampleFramebuffer : framebuffer;
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, targetFramebuffer);
            GL.Viewport(0, 0, pixelWidth, pixelHeight);

            var now = renderStopwatch.Elapsed;
            var delta = lastRenderTimestamp == default ? TimeSpan.Zero : now - lastRenderTimestamp;
            lastRenderTimestamp = now;

            Render?.Invoke(delta);

            if (allocatedSamples > 0)
            {
                GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, multisampleFramebuffer);
                GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, framebuffer);
                GL.BlitFramebuffer(0, 0, pixelWidth, pixelHeight, 0, 0, pixelWidth, pixelHeight,
                    ClearBufferMask.ColorBufferBit, BlitFramebufferFilter.Nearest);
            }

            GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, framebuffer);
            bitmap.Lock();
            try
            {
                GL.ReadPixels(0, 0, pixelWidth, pixelHeight, GLPixelFormat.Bgra, PixelType.UnsignedByte, bitmap.BackBuffer);
                bitmap.AddDirtyRect(new Int32Rect(0, 0, pixelWidth, pixelHeight));
            }
            finally
            {
                bitmap.Unlock();
                GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
                OpenGLTextureBindingCache.Reset();
            }

            // glReadPixels stores the bottom row first while WPF draws bitmap row 0 at the top.
            drawingContext.PushTransform(new TranslateTransform(0, height));
            drawingContext.PushTransform(new ScaleTransform(1, -1));
            drawingContext.DrawImage(bitmap, new Rect(0, 0, width, height));
            drawingContext.Pop();
            drawingContext.Pop();
        }

        private void EnsureRenderTargets(int pixelWidth, int pixelHeight, double scaleX, double scaleY)
        {
            var maxSamples = GL.GetInteger(GetPName.MaxSamples);
            var effectiveSamples = requestedSamples > 1 ? Math.Min(requestedSamples, Math.Max(0, maxSamples)) : 0;

            if (bitmap is not null &&
                allocatedWidth == pixelWidth &&
                allocatedHeight == pixelHeight &&
                allocatedSamples == effectiveSamples &&
                Math.Abs(allocatedScaleX - scaleX) < 0.0001 &&
                Math.Abs(allocatedScaleY - scaleY) < 0.0001)
                return;

            ReleaseRenderTargetsCore();

            try
            {
                GL.GenTextures(1, out colorTexture);
                GL.BindTexture(TextureTarget.Texture2D, colorTexture);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
                GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, pixelWidth, pixelHeight, 0,
                    GLPixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);

                GL.GenFramebuffers(1, out framebuffer);
                GL.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
                GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
                    TextureTarget.Texture2D, colorTexture, 0);

                var renderFramebuffer = framebuffer;
                if (effectiveSamples > 0)
                {
                    GL.GenRenderbuffers(1, out multisampleColorRenderbuffer);
                    GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, multisampleColorRenderbuffer);
                    GL.RenderbufferStorageMultisample(RenderbufferTarget.Renderbuffer, effectiveSamples,
                        RenderbufferStorage.Rgba8, pixelWidth, pixelHeight);

                    GL.GenFramebuffers(1, out multisampleFramebuffer);
                    GL.BindFramebuffer(FramebufferTarget.Framebuffer, multisampleFramebuffer);
                    GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
                        RenderbufferTarget.Renderbuffer, multisampleColorRenderbuffer);
                    renderFramebuffer = multisampleFramebuffer;
                }

                GL.GenRenderbuffers(1, out depthRenderbuffer);
                GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, depthRenderbuffer);
                if (effectiveSamples > 0)
                {
                    GL.RenderbufferStorageMultisample(RenderbufferTarget.Renderbuffer, effectiveSamples,
                        RenderbufferStorage.Depth24Stencil8, pixelWidth, pixelHeight);
                }
                else
                {
                    GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer,
                        RenderbufferStorage.Depth24Stencil8, pixelWidth, pixelHeight);
                }

                GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthStencilAttachment,
                    RenderbufferTarget.Renderbuffer, depthRenderbuffer);

                var status = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
                if (status != FramebufferErrorCode.FramebufferComplete)
                    throw new NotSupportedException($"Portable OpenGL render framebuffer is incomplete: {status}.");

                if (effectiveSamples > 0)
                {
                    GL.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
                    status = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
                    if (status != FramebufferErrorCode.FramebufferComplete)
                        throw new NotSupportedException($"Portable OpenGL resolve framebuffer is incomplete: {status}.");
                }
            }
            catch
            {
                ReleaseRenderTargetsCore();
                throw;
            }

            GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, 0);
            GL.BindTexture(TextureTarget.Texture2D, 0);
            OpenGLTextureBindingCache.Reset();

            bitmap = new WriteableBitmap(pixelWidth, pixelHeight, 96.0 * scaleX, 96.0 * scaleY, PixelFormats.Bgr32, null);
            allocatedWidth = pixelWidth;
            allocatedHeight = pixelHeight;
            allocatedScaleX = scaleX;
            allocatedScaleY = scaleY;
            allocatedSamples = effectiveSamples;
        }

        private void ReleaseRenderTargetsCore()
        {
            if (framebuffer != 0)
            {
                GL.DeleteFramebuffers(1, new[] { framebuffer });
                framebuffer = 0;
            }

            if (multisampleFramebuffer != 0)
            {
                GL.DeleteFramebuffers(1, new[] { multisampleFramebuffer });
                multisampleFramebuffer = 0;
            }

            if (colorTexture != 0)
            {
                GL.DeleteTextures(1, new[] { colorTexture });
                colorTexture = 0;
            }

            if (multisampleColorRenderbuffer != 0)
            {
                GL.DeleteRenderbuffers(1, new[] { multisampleColorRenderbuffer });
                multisampleColorRenderbuffer = 0;
            }

            if (depthRenderbuffer != 0)
            {
                GL.DeleteRenderbuffers(1, new[] { depthRenderbuffer });
                depthRenderbuffer = 0;
            }

            bitmap = null;
            allocatedWidth = 0;
            allocatedHeight = 0;
            allocatedScaleX = 0;
            allocatedScaleY = 0;
            allocatedSamples = 0;
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            ReleaseRenderTargets();
        }

        private void ReleaseRenderTargets()
        {
            if (context is null || context.IsDisposed)
            {
                bitmap = null;
                framebuffer = 0;
                multisampleFramebuffer = 0;
                colorTexture = 0;
                multisampleColorRenderbuffer = 0;
                depthRenderbuffer = 0;
                return;
            }

            try
            {
                context.MakeCurrent();
                ReleaseRenderTargetsCore();
                OpenGLTextureBindingCache.Reset();
            }
            catch (Exception ex)
            {
                Log.LogDebug($"Failed to release portable OpenGL render targets: {ex.Message}");
                bitmap = null;
            }
        }
    }

    internal abstract class PortableOpenGLContext : IDisposable
    {
        public abstract bool IsDisposed { get; }

        public abstract bool IsCurrent { get; }

        public abstract void MakeCurrent();

        public abstract void Dispose();

        public static PortableOpenGLContext Create(int majorVersion, int minorVersion, ContextProfile profile, ContextFlags flags)
        {
#if WINDOWS
            return new WglPortableOpenGLContext(majorVersion, minorVersion, profile, flags);
#else
            return new NativeWindowPortableOpenGLContext(majorVersion, minorVersion, profile, flags);
#endif
        }
    }

#if WINDOWS
    internal sealed class WglPortableOpenGLContext : PortableOpenGLContext
    {
        private readonly Win32Window window;
        private readonly IntPtr deviceContext;
        private IntPtr context;
        private bool disposed;

        public WglPortableOpenGLContext(int majorVersion, int minorVersion, ContextProfile profile, ContextFlags flags)
        {
            window = new Win32Window("OngekiPortableOpenGL_" + Guid.NewGuid().ToString("N"));
            deviceContext = window.DeviceContextHandle;

            try
            {
                var pixelFormat = CreatePixelFormat(deviceContext);
                var legacyContext = NativeWgl.wglCreateContext(deviceContext);
                if (legacyContext == IntPtr.Zero)
                    throw new InvalidOperationException($"wglCreateContext failed (Win32 error {Marshal.GetLastWin32Error()}).");

                if (!NativeWgl.wglMakeCurrent(deviceContext, legacyContext))
                {
                    NativeWgl.wglDeleteContext(legacyContext);
                    throw new InvalidOperationException($"wglMakeCurrent failed (Win32 error {Marshal.GetLastWin32Error()}).");
                }

                var finalContext = TryCreateContextAttribs(deviceContext, legacyContext, majorVersion, minorVersion, profile, flags, includeDebugFlag: true);
                if (finalContext == IntPtr.Zero)
                    finalContext = TryCreateContextAttribs(deviceContext, legacyContext, majorVersion, minorVersion, profile, flags, includeDebugFlag: false);

                if (finalContext != IntPtr.Zero && NativeWgl.wglMakeCurrent(deviceContext, finalContext))
                {
                    NativeWgl.wglDeleteContext(legacyContext);
                    context = finalContext;
                }
                else
                {
                    if (finalContext != IntPtr.Zero)
                        NativeWgl.wglDeleteContext(finalContext);

                    NativeWgl.wglMakeCurrent(deviceContext, legacyContext);
                    context = legacyContext;
                }

                var bindings = new Win32BindingsContext();
                GL.LoadBindings(bindings);
                OpenTK.Graphics.OpenGL4.GL.LoadBindings(bindings);
                OpenTK.Graphics.Wgl.Wgl.LoadBindings(bindings);
                return;
            }
            catch
            {
                if (context != IntPtr.Zero)
                {
                    NativeWgl.wglMakeCurrent(IntPtr.Zero, IntPtr.Zero);
                    NativeWgl.wglDeleteContext(context);
                    context = IntPtr.Zero;
                }

                window.Dispose();
                throw;
            }
        }

        private static int CreatePixelFormat(IntPtr dc)
        {
            var pfd = new PIXELFORMATDESCRIPTOR
            {
                nSize = (ushort)Marshal.SizeOf<PIXELFORMATDESCRIPTOR>(),
                nVersion = 1,
                dwFlags = Gdi32.PFD_DRAW_TO_WINDOW | Gdi32.PFD_SUPPORT_OPENGL | 0x00000001,
                iPixelType = Gdi32.PFD_TYPE_RGBA,
                cColorBits = 32,
                cDepthBits = 24,
                cStencilBits = 8,
                iLayerType = Gdi32.PFD_MAIN_PLANE,
            };

            var format = Gdi32.ChoosePixelFormat(dc, ref pfd);
            if (format == 0)
                throw new InvalidOperationException($"ChoosePixelFormat failed (Win32 error {Marshal.GetLastWin32Error()}).");

            if (!Gdi32.SetPixelFormat(dc, format, ref pfd))
                throw new InvalidOperationException($"SetPixelFormat failed (Win32 error {Marshal.GetLastWin32Error()}).");

            return format;
        }

        private static IntPtr TryCreateContextAttribs(IntPtr dc, IntPtr shareContext, int majorVersion, int minorVersion,
            ContextProfile profile, ContextFlags flags, bool includeDebugFlag)
        {
            var proc = NativeWgl.wglGetProcAddress("wglCreateContextAttribsARB");
            if (!NativeWgl.IsValidProc(proc))
                return IntPtr.Zero;

            var createContextAttribs = Marshal.GetDelegateForFunctionPointer<NativeWgl.WglCreateContextAttribsArbProc>(proc);
            var attribs = new List<int>
            {
                NativeWgl.WGL_CONTEXT_MAJOR_VERSION_ARB, majorVersion,
                NativeWgl.WGL_CONTEXT_MINOR_VERSION_ARB, minorVersion,
            };

            if (majorVersion > 3 || (majorVersion == 3 && minorVersion >= 2))
            {
                var profileMask = profile switch
                {
                    ContextProfile.Core => NativeWgl.WGL_CONTEXT_CORE_PROFILE_BIT_ARB,
                    ContextProfile.Compatability => NativeWgl.WGL_CONTEXT_COMPATIBILITY_PROFILE_BIT_ARB,
                    _ => 0,
                };
                if (profileMask != 0)
                {
                    attribs.Add(NativeWgl.WGL_CONTEXT_PROFILE_MASK_ARB);
                    attribs.Add(profileMask);
                }
            }

            var contextFlags = 0;
            if (includeDebugFlag && (flags & ContextFlags.Debug) == ContextFlags.Debug)
                contextFlags |= NativeWgl.WGL_CONTEXT_DEBUG_BIT_ARB;

            // Forward-compatible contexts are only valid for the core profile; a compatibility request explicitly opts out.
            if (profile == ContextProfile.Core && (flags & ContextFlags.ForwardCompatible) == ContextFlags.ForwardCompatible)
                contextFlags |= NativeWgl.WGL_CONTEXT_FORWARD_COMPATIBLE_BIT_ARB;

            if (contextFlags != 0)
            {
                attribs.Add(NativeWgl.WGL_CONTEXT_FLAGS_ARB);
                attribs.Add(contextFlags);
            }

            attribs.Add(0);
            attribs.Add(0);

            return createContextAttribs(dc, shareContext, attribs.ToArray());
        }

        public override bool IsDisposed => disposed;

        public override bool IsCurrent => !disposed && context != IntPtr.Zero &&
            NativeWgl.wglGetCurrentContext() == context;

        public override void MakeCurrent()
        {
            if (disposed)
                throw new ObjectDisposedException(nameof(WglPortableOpenGLContext));

            if (!NativeWgl.wglMakeCurrent(deviceContext, context))
                throw new InvalidOperationException($"wglMakeCurrent failed (Win32 error {Marshal.GetLastWin32Error()}).");
        }

        public override void Dispose()
        {
            if (disposed)
                return;
            disposed = true;

            if (context != IntPtr.Zero)
            {
                if (NativeWgl.wglGetCurrentContext() == context)
                    NativeWgl.wglMakeCurrent(IntPtr.Zero, IntPtr.Zero);
                NativeWgl.wglDeleteContext(context);
                context = IntPtr.Zero;
            }

            window.Dispose();
        }
    }

    internal sealed class Win32BindingsContext : IBindingsContext
    {
        public IntPtr GetProcAddress(string procName)
        {
            var address = NativeWgl.wglGetProcAddress(procName);
            if (NativeWgl.IsValidProc(address))
                return address;

            var module = NativeWgl.GetModuleHandle("opengl32.dll");
            return module == IntPtr.Zero ? IntPtr.Zero : NativeWgl.GetProcAddress(module, procName);
        }
    }

    internal static class NativeWgl
    {
        public const int WGL_CONTEXT_MAJOR_VERSION_ARB = 0x2091;
        public const int WGL_CONTEXT_MINOR_VERSION_ARB = 0x2092;
        public const int WGL_CONTEXT_FLAGS_ARB = 0x2094;
        public const int WGL_CONTEXT_PROFILE_MASK_ARB = 0x9126;
        public const int WGL_CONTEXT_DEBUG_BIT_ARB = 0x0001;
        public const int WGL_CONTEXT_FORWARD_COMPATIBLE_BIT_ARB = 0x0002;
        public const int WGL_CONTEXT_CORE_PROFILE_BIT_ARB = 0x0001;
        public const int WGL_CONTEXT_COMPATIBILITY_PROFILE_BIT_ARB = 0x0002;

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate IntPtr WglCreateContextAttribsArbProc(IntPtr hdc, IntPtr shareContext, int[] attribList);

        [DllImport("opengl32.dll", SetLastError = true)]
        public static extern IntPtr wglCreateContext(IntPtr hdc);

        [DllImport("opengl32.dll", SetLastError = true)]
        public static extern bool wglDeleteContext(IntPtr hglrc);

        [DllImport("opengl32.dll", SetLastError = true)]
        public static extern bool wglMakeCurrent(IntPtr hdc, IntPtr hglrc);

        [DllImport("opengl32.dll")]
        public static extern IntPtr wglGetCurrentContext();

        [DllImport("opengl32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        public static extern IntPtr wglGetProcAddress(string lpszProc);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        public static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr GetModuleHandle(string lpModuleName);

        public static bool IsValidProc(IntPtr proc)
        {
            return proc != IntPtr.Zero && proc != new IntPtr(1) && proc != new IntPtr(2) && proc != new IntPtr(3);
        }
    }
#else
    internal sealed class NativeWindowPortableOpenGLContext : PortableOpenGLContext
    {
        private readonly NativeWindow window;
        private bool disposed;

        public NativeWindowPortableOpenGLContext(int majorVersion, int minorVersion, ContextProfile profile, ContextFlags flags)
        {
            var settings = NativeWindowSettings.Default;
            settings.StartVisible = false;
            settings.StartFocused = false;
            settings.WindowBorder = WindowBorder.Hidden;
            settings.WindowState = WindowState.Minimized;
            settings.NumberOfSamples = 0;
            settings.APIVersion = new Version(majorVersion, minorVersion);
            settings.Profile = profile;
            settings.Flags = ContextFlags.Offscreen | flags;
            window = new NativeWindow(settings);
            window.Context.MakeCurrent();
            var bindings = new GLFWBindingsContext();
            OpenTK.Graphics.OpenGL.GL.LoadBindings(bindings);
            OpenTK.Graphics.OpenGL4.GL.LoadBindings(bindings);
        }

        public override bool IsDisposed => disposed;

        public override bool IsCurrent => !disposed && window.Context.IsCurrent;

        public override void MakeCurrent()
        {
            if (disposed)
                throw new ObjectDisposedException(nameof(NativeWindowPortableOpenGLContext));
            window.Context.MakeCurrent();
        }

        public override void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            window.Dispose();
        }
    }
#endif
}
