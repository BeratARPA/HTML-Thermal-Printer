using System.Collections.Generic;
using System.Globalization;
using System.Windows.Documents;

namespace PrintHTML.Core.Rendering
{
    /// <summary>What the renderer has to know about paper, font and environment. Sizes are in CSS pixels (1/96 inch).</summary>
    internal sealed class RenderContext
    {
        /// <summary>Printable width; the receipt is laid out to fill exactly this width.</summary>
        public double ContentWidth { get; set; } = 272;

        /// <summary>Base font size.</summary>
        public double FontSize { get; set; } = 12;

        public string FontFamily { get; set; } = "Consolas";

        /// <summary>Printer resolution; barcode modules are aligned to whole printer dots.</summary>
        public double Dpi { get; set; } = 203;

        public CultureInfo Culture { get; set; } = CultureInfo.CurrentCulture;

        public ImageLoader Images { get; set; } = new ImageLoader();

        /// <summary>Keep everything in one document and draw cuts as a dashed line instead of splitting.</summary>
        public bool Preview { get; set; }
    }

    /// <summary>A piece of the receipt between two cuts, together with the printer commands around it.</summary>
    internal sealed class ReceiptSegment
    {
        public ReceiptSegment(FlowDocument document) { Document = document; }

        public FlowDocument Document { get; }

        /// <summary>False when the segment holds commands only and nothing has to be printed.</summary>
        public bool HasContent { get; set; }

        /// <summary>Raw ESC/POS commands to send before the document.</summary>
        public List<byte[]> Before { get; } = new List<byte[]>();

        /// <summary>Raw ESC/POS commands to send after the document and before the cut.</summary>
        public List<byte[]> After { get; } = new List<byte[]>();

        /// <summary>True when the paper has to be cut after this segment.</summary>
        public bool Cut { get; set; }
    }
}
