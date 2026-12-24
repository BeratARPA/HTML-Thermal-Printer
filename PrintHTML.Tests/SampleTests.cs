using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using PrintHTML.Core.Templates;
using Xunit;

namespace PrintHTML.Tests
{
    /// <summary>The samples are the first thing a user sees, and only one of the two languages appears on the computer of a developer.</summary>
    public class SampleTests
    {
        private static readonly Assembly Program = typeof(Sample).Assembly;

        public static IEnumerable<object[]> Receipts() => Program.GetManifestResourceNames().Where(name => name.EndsWith(".html")).Select(name => new object[] { name });

        [Fact]
        public void Every_sample_exists_in_both_languages()
        {
            string[] names = Program.GetManifestResourceNames();
            Assert.Equal(names.Where(name => name.Contains("-en.")).Select(name => name.Replace("-en.", "-tr.")).OrderBy(name => name),
                names.Where(name => name.Contains("-tr.")).OrderBy(name => name));
            Assert.Equal(Receipts().Count() / 2, Sample.All.Count);
            Assert.All(Sample.All, sample => Assert.NotEmpty(sample.Receipt));
        }

        [Theory, MemberData(nameof(Receipts))]
        public void Every_sample_fits_on_narrow_and_wide_paper(string name)
        {
            string culture = name.Contains("-tr.") ? "tr-TR" : "en-US", receipt = Read(name)!;
            string? data = Read(name.Replace(".html", ".json"));
            Assert.Equal(data != null, receipt.Contains("{{"));
            if (data != null) receipt = TemplateEngine.Render(receipt, data, CultureInfo.GetCultureInfo(culture));

            foreach (var (width, characters) in new[] { (181.4, 32), (272.0, 42) })
            {
                foreach (Layout layout in Layout.All(receipt, width, culture, characters: characters))
                {
                    Assert.NotEmpty(layout.Lines);
                    Assert.DoesNotContain("[", layout.Text); // notices such as [Image not found]
                    Assert.DoesNotContain("{{", layout.Text);
                    Assert.All(layout.Shapes, shape => Assert.True(shape.Left > -1 && shape.Right < width + 1, $"{shape} on {width}"));
                }
            }
        }

        private static string? Read(string name)
        {
            using (Stream? stream = Program.GetManifestResourceStream(name)) return stream == null ? null : new StreamReader(stream).ReadToEnd();
        }
    }
}
