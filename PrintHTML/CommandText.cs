using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PrintHTML.Core.Services;

namespace PrintHTML
{
    /// <summary>Writes command lines of this program.</summary>
    internal static class CommandText
    {
        /// <summary>Full path of this program, ready for a command line.</summary>
        public static string Program
        {
            get
            {
                using (Process process = Process.GetCurrentProcess()) return Quote(process.MainModule!.FileName!);
            }
        }

        /// <summary>The command that prints a file with these settings and without a window.</summary>
        /// <param name="options">Its data is not written; the command line needs a file for it.</param>
        public static string Print(string file, string? dataFile, PrintOptions options)
            => Program + " " + Quote(file) + (dataFile == null ? "" : " --data " + Quote(dataFile)) + Write(options);

        /// <summary>The command that starts the service with these settings for printing. Port, password and web pages are the saved ones.</summary>
        public static string Serve(PrintOptions options) => Program + " --serve" + Write(options);

        private static string Write(PrintOptions options)
        {
            var command = new StringBuilder();
            if (options.PrinterName != null) command.Append(" --printer ").Append(Quote(options.PrinterName));
            if (options.PaperWidth > 0) command.Append(" --width ").Append(options.PaperWidth.ToString(CultureInfo.InvariantCulture));
            if (options.CharactersPerLine > 0) command.Append(" --chars ").Append(options.CharactersPerLine);
            if (options.Copies > 1) command.Append(" --copies ").Append(options.Copies);
            if (options.Mode == PrintMode.EscPos) command.Append(" --escpos");
            if (options.Dpi > 0) command.Append(" --dpi ").Append(options.Dpi);
            if (options.CutPaper) command.Append(" --cut");
            if (options.OpenCashDrawer) command.Append(" --drawer");
            if (options.Culture != null) command.Append(" --culture ").Append(options.Culture.Name);
            return command.ToString();
        }

        /// <summary>Puts an argument in quotes so that Windows programs read it back unchanged.</summary>
        public static string Quote(string text)
            => "\"" + Regex.Replace(Regex.Replace(text, @"(\\*)""", @"$1$1\"""), @"(\\+)$", "$1$1") + "\"";
    }
}
