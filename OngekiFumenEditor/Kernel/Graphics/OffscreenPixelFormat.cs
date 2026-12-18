namespace OngekiFumenEditor.Kernel.Graphics
{
    /// <summary>
    /// Pixel format of the offscreen render target.
    /// When a backend does not support the requested format, <c>CreateOffscreenToImage</c> throws <see cref="System.NotSupportedException"/>.
    /// </summary>
    public enum OffscreenPixelFormat
    {
        /// <summary>Backend platform default format (ProGPU: RGBA8).</summary>
        PlatformDefault,

        /// <summary>RGBA 8-8-8-8.</summary>
        Rgba8888,

        /// <summary>BGRA 8-8-8-8. Not supported by the ProGPU backend.</summary>
        Bgra8888,

        /// <summary>RGBA 10-10-10-2. Not supported by the ProGPU backend.</summary>
        Rgba1010102,

        /// <summary>RGBA 16-bit half float. Not supported by the ProGPU backend.</summary>
        RgbaF16,

        /// <summary>RGBA 32-bit float. Not supported by the ProGPU backend.</summary>
        RgbaF32,

        /// <summary>Single-channel 8-bit grayscale. Not supported by the ProGPU backend.</summary>
        Gray8,

        /// <summary>Alpha channel only. Not supported by the ProGPU backend.</summary>
        Alpha8,
    }
}
