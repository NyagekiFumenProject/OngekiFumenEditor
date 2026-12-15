using System;
using System.IO;
using System.Linq;

namespace OngekiFumenEditor.Utils
{
    /// <summary>
    /// Identifies the presentation runtime hosting the editor.
    /// LibreWPF runs the managed WPF surface on the ProGPU/Silk.NET portable host,
    /// where Windows-only MIL/D3D/WGL interop paths cannot be used.
    /// </summary>
    public static class LibreWpfRuntime
    {
        private static readonly Lazy<bool> active = new(Detect);

        public static bool IsActive => active.Value;

        private static bool Detect()
        {
            try
            {
                if (AppDomain.CurrentDomain.GetAssemblies()
                    .Any(x => string.Equals(x.GetName().Name, "ProGPU.Wpf", StringComparison.OrdinalIgnoreCase)))
                    return true;

                return File.Exists(Path.Combine(AppContext.BaseDirectory, "ProGPU.Wpf.dll"));
            }
            catch
            {
                return false;
            }
        }
    }
}
