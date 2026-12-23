using System.Diagnostics;
using System.Text.RegularExpressions;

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

        /// <summary>Puts an argument in quotes so that Windows programs read it back unchanged.</summary>
        public static string Quote(string text)
            => "\"" + Regex.Replace(Regex.Replace(text, @"(\\*)""", @"$1$1\"""), @"(\\+)$", "$1$1") + "\"";
    }
}
