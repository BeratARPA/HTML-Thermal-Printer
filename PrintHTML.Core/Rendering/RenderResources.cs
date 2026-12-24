using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrintHTML.Core.Rendering
{
    /// <summary>Brushes, fonts and pictures of one receipt, each created only once.</summary>
    internal sealed class RenderResources
    {
        private readonly Dictionary<Color, Brush> _brushes = new Dictionary<Color, Brush>();
        private readonly Dictionary<string, FontFamily> _fonts = new Dictionary<string, FontFamily>();
        private readonly ImageLoader _loader;

        public RenderResources(ImageLoader loader) { _loader = loader; }

        public Brush GetBrush(Color color)
        {
            if (!_brushes.TryGetValue(color, out Brush? brush))
            {
                brush = new SolidColorBrush(color);
                brush.Freeze();
                _brushes[color] = brush;
            }
            return brush;
        }

        public FontFamily GetFont(string names)
        {
            if (!_fonts.TryGetValue(names, out FontFamily? font)) _fonts[names] = font = new FontFamily(names);
            return font;
        }

        public BitmapSource? GetImage(string? source, out string? error) => _loader.Load(source, out error);
    }
}
