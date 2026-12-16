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
        public static bool IsAvailable(RenderBackendType backendType)
        {
#if WINDOWS
            // 原生 WPF 下 DirectX/D3DImage 可用；LibreWPF 宿主下只剩不依赖 D3DImage/HWND 的 CPU 与 OpenGL 离屏路径。
            return backendType == RenderBackendType.CPU ||
                   backendType == RenderBackendType.OpenGL ||
                   !LibreWpfRuntime.IsActive;
#else
            // 非 Windows 没有 D3DImage/HWND 后端；Skia 的 OpenGL 后端通过 GLX/CGL 离屏上下文运行。
            return backendType == RenderBackendType.CPU ||
                   backendType == RenderBackendType.OpenGL;
#endif
        }

        public static IEnumerable<string> GetAvailableNames()
            => Enum.GetValues<RenderBackendType>().Where(IsAvailable).Select(x => x.ToString());
    }
}
