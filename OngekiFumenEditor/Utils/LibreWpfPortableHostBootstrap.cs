using System;
using System.Runtime.CompilerServices;
using System.Windows.Media.ProGPU;

namespace OngekiFumenEditor.Utils
{
    /// <summary>
    /// LibreWPF's SDK bootstrap takes the native Windows WPF path for
    /// <c>ManagedPortable</c> builds. Explicitly register the ProGPU/Silk.NET
    /// portable window host so Windows also runs on the ProGPU composition host.
    /// </summary>
    internal static class LibreWpfPortableHostBootstrap
    {
        [ModuleInitializer]
        internal static void Initialize()
        {
            if (!LibreWpfRuntime.IsActive || !OperatingSystem.IsWindows())
                return;

            ProGpuWpfNativeMediaServices.Initialize();
            RuntimeHelpers.RunModuleConstructor(typeof(System.Windows.Application).Module.ModuleHandle);
            RuntimeHelpers.RunModuleConstructor(typeof(System.Windows.Clipboard).Module.ModuleHandle);
            WpfPortableWindowActivation.TryRegisterPresentationFrameworkActivation();
            WpfPortableWindowActivation.TryRegisterPresentationCoreClipboardService();
        }
    }
}
