using OngekiFumenEditor.Utils;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace OngekiFumenEditor.Kernel.Graphics.Skia
{
    public enum RenderBackendType
    {
        OpenGL,
        DirectX,
        DirectX12,
        CPU,
    }

    public static class RenderBackendTypeSupport
    {
        /// <summary>
        /// OpenGL/DirectX backends need WGL or D3DImage/HWND interop, which is unavailable on LibreWPF.
        /// </summary>
        public static bool IsAvailable(RenderBackendType backendType)
            => backendType == RenderBackendType.CPU || !LibreWpfRuntime.IsActive;

        public static IEnumerable<string> GetAvailableNames()
            => Enum.GetValues<RenderBackendType>().Where(IsAvailable).Select(x => x.ToString());
    }
}
