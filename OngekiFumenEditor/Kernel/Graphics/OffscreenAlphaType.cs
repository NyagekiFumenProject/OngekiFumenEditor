namespace OngekiFumenEditor.Kernel.Graphics
{
    /// <summary>
    /// Alpha type of the offscreen target.
    /// The ProGPU backend only supports <see cref="Premul"/>; other values throw <see cref="System.NotSupportedException"/> at creation time.
    /// </summary>
    public enum OffscreenAlphaType
    {
        /// <summary>Color components are premultiplied by alpha (the natural format for a render target, the default).</summary>
        Premul,

        /// <summary>Color components are not premultiplied. Not supported by the ProGPU backend.</summary>
        Unpremul,

        /// <summary>All pixels are opaque. Not supported by the ProGPU backend.</summary>
        Opaque,
    }
}
