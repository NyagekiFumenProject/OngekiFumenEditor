namespace OngekiFumenEditor.Kernel.Graphics
{
    /// <summary>
    /// Color space of the offscreen target.
    /// The ProGPU backend only supports <see cref="Srgb"/>; other values throw <see cref="System.NotSupportedException"/> at creation time.
    /// </summary>
    public enum OffscreenColorSpace
    {
        /// <summary>sRGB (the default).</summary>
        Srgb,

        /// <summary>Linear sRGB transfer function. Not supported by the ProGPU backend.</summary>
        SrgbLinear,

        /// <summary>Display P3 gamut. Not supported by the ProGPU backend.</summary>
        DisplayP3,

        /// <summary>No color space information. Not supported by the ProGPU backend.</summary>
        Null,
    }
}
