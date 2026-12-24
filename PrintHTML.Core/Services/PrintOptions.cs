using System;
using System.Globalization;

namespace PrintHTML.Core.Services
{
    /// <summary>How a receipt travels to the printer.</summary>
    public enum PrintMode
    {
        /// <summary>Through the Windows printer driver. Works with every installed printer.</summary>
        Driver,

        /// <summary>
        /// Rendered here and sent as ESC/POS commands, bypassing the driver. Usually faster, and paper cut,
        /// cash drawer and beep work even when the driver does not offer them.
        /// Always used for <c>tcp://</c> printers.
        /// </summary>
        EscPos
    }

    /// <summary>Where the images of a receipt may be loaded from.</summary>
    [Flags]
    public enum ImageSources
    {
        /// <summary>No images at all.</summary>
        None = 0,

        /// <summary>Images embedded as <c>data:</c> URIs.</summary>
        DataUri = 1,

        /// <summary>Files on this computer or on the network share the path points to.</summary>
        LocalFiles = 2,

        /// <summary><c>http://</c> and <c>https://</c> addresses.</summary>
        Web = 4,

        /// <summary>Every supported source.</summary>
        All = DataUri | LocalFiles | Web
    }

    /// <summary>Everything that can be chosen about a print or a preview. All settings are optional.</summary>
    public sealed class PrintOptions
    {
        /// <summary>
        /// Windows printer name (or <c>\\server\share</c>), or <c>tcp://192.168.1.50:9100</c> for a network ESC/POS printer.
        /// The default Windows printer is used when empty.
        /// </summary>
        public string? PrinterName { get; set; }

        /// <summary>Characters that fit on one line; decides the font size. 0 = automatic (58 mm: 32, 80 mm: 42, wider paper: more).</summary>
        public int CharactersPerLine { get; set; }

        /// <summary>
        /// Paper width in millimetres (58, 80, ...). 0 = take it from the printer, or 80 when the printer does not tell. On office paper
        /// such as A4 the receipt is then as wide as on an 80 mm roll; 210 fills the page.
        /// </summary>
        public double PaperWidth { get; set; }

        /// <summary>Number of copies, each printed (and cut) on its own.</summary>
        public int Copies { get; set; } = 1;

        /// <summary>Driver (default) or direct ESC/POS.</summary>
        public PrintMode Mode { get; set; }

        /// <summary>
        /// Data for <c>{{placeholders}}</c>: a JSON string, a dictionary or any object, also a JObject, JsonNode or JsonElement.
        /// The content is used as it is when null.
        /// </summary>
        public object? Data { get; set; }

        /// <summary>Culture for numbers, dates and upper/lower case. The current culture is used when null.</summary>
        public CultureInfo? Culture { get; set; }

        /// <summary>Font of the receipt. Column alignment needs a monospaced font.</summary>
        public string FontFamily { get; set; } = "Consolas";

        /// <summary>Base font size in CSS pixels. 0 = calculated from <see cref="CharactersPerLine"/>.</summary>
        public double FontSize { get; set; }

        /// <summary>Name shown in the Windows print queue.</summary>
        public string? JobName { get; set; }

        /// <summary>Folder that relative image paths start from. The current folder is used when empty.</summary>
        public string? BaseDirectory { get; set; }

        /// <summary>Restricts image sources; use it when the content comes from someone you do not trust.</summary>
        public ImageSources AllowedImages { get; set; } = ImageSources.All;

        /// <summary>Printer resolution. 0 = ask the driver, or 203 dpi for direct printing.</summary>
        public int Dpi { get; set; }

        /// <summary>Opens the cash drawer, like a <c>&lt;CASHDRAWER&gt;</c> tag in the content.</summary>
        public bool OpenCashDrawer { get; set; }

        /// <summary>Cuts the paper at the end, like a <c>&lt;CUT&gt;</c> tag at the end of the content.</summary>
        public bool CutPaper { get; set; }
    }
}
