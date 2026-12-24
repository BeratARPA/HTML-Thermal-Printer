using System.Windows.Media;

namespace PrintHTML
{
    /// <summary>Colors of the small lights that show a state.</summary>
    internal static class Lights
    {
        public static readonly Brush Good = Create(0x22, 0xA0, 0x6B), Warning = Create(0xE2, 0xA0, 0x3F), Bad = Create(0xD9, 0x2D, 0x20), Unknown = Create(0xB4, 0xBA, 0xC4);

        private static Brush Create(byte red, byte green, byte blue)
        {
            var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
            brush.Freeze();
            return brush;
        }
    }
}
