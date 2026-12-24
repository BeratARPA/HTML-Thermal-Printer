using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace PrintHTML
{
    /// <summary>Finished receipts to start with. They are embedded files from the Samples folder, one version per language.</summary>
    internal sealed class Sample
    {
        private readonly string _file;

        private Sample(string name, string file)
        {
            Name = name;
            _file = file;
        }

        public static IReadOnlyList<Sample> All { get; } = Texts.IsTurkish
            ? new[] { new Sample("Etiket rehberi", "guide"), new Sample("Restoran adisyonu", "bill"), new Sample("Mutfak siparişi", "kitchen"), new Sample("HTML ve CSS ile fiş", "html"), new Sample("Ürün etiketi", "label") }
            : new[] { new Sample("Guide to all tags", "guide"), new Sample("Restaurant bill", "bill"), new Sample("Kitchen order", "kitchen"), new Sample("Receipt in HTML and CSS", "html"), new Sample("Product label", "label") };

        public string Name { get; }

        public string Receipt => Read(".html") ?? "";

        /// <summary>JSON for the placeholders; empty when the sample has none.</summary>
        public string Data => Read(".json") ?? "";

        private string? Read(string extension)
        {
            string resource = _file + (Texts.IsTurkish ? "-tr" : "-en") + extension;
            using (Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
            {
                if (stream == null) return null;
                using (var reader = new StreamReader(stream)) return reader.ReadToEnd().Replace("\r\n", "\n");
            }
        }
    }
}
