namespace OngekiFumenEditor.Utils
{
    public static class Vector2ExtensionMethod
    {
        public static System.Numerics.Vector2 ToSystemNumericsVector2(this System.Windows.Point p)
            => new((float)p.X, (float)p.Y);
    }
}
