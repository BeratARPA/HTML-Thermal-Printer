using System.Collections.Generic;
using PrintHTML.Core.Markup;

namespace PrintHTML.Core.Rendering
{
    /// <summary>Turns receipt markup (HTML and the line tags) into documents that are ready to print.</summary>
    internal static class ReceiptRenderer
    {
        /// <summary>
        /// Renders the markup. Always returns at least one segment. Must be called on an STA thread; the documents belong to that thread.
        /// Page size and page padding are left for the caller to set.
        /// </summary>
        public static IReadOnlyList<ReceiptSegment> Render(string markup, RenderContext context)
        {
            HtmlDocument document = HtmlParser.Parse(markup);
            StyleResolver.Apply(document, context.FontFamily, context.FontSize, context.ContentWidth);
            return new DocumentBuilder(context).Build(document.Root);
        }

        /// <summary>Loads the pictures of a receipt, so that <see cref="Render"/> with the same loader does not have to wait for them. Works on any thread.</summary>
        public static void LoadImages(string markup, ImageLoader loader) => LoadImages(HtmlParser.Parse(markup).Root, loader);

        private static void LoadImages(HtmlNode node, ImageLoader loader)
        {
            if (node.Name == "img") loader.Load(node["src"], out _);
            foreach (HtmlNode child in node.Children) LoadImages(child, loader);
        }
    }
}
