using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace PrintHTML
{
    /// <summary>Talks to whoever started the program. Windows gives a program with windows no console of its own.</summary>
    internal static class ConsoleOutput
    {
        private const int ParentProcess = -1;

        /// <summary>Writes to standard output or standard error, or to the console the program was started from.</summary>
        /// <returns>False when there is nothing of that, so that nobody can read the text.</returns>
        public static bool Write(string text, bool isError)
        {
            if (text.Length == 0) return true;
            try
            {
                Stream stream = isError ? Console.OpenStandardError() : Console.OpenStandardOutput();
                bool exists = stream != Stream.Null;
                if (exists && (isError ? Console.IsErrorRedirected : Console.IsOutputRedirected))
                {
                    byte[] bytes = new UTF8Encoding(false).GetBytes(text + Environment.NewLine);
                    stream.Write(bytes, 0, bytes.Length);
                    return true;
                }

                if (!AttachConsole(ParentProcess) && !exists) return false;
                Console.OutputEncoding = Encoding.Unicode; // the code page of the console may not have all letters
                TextWriter console = isError ? Console.Error : Console.Out;
                // The command prompt does not wait for programs with windows and has already printed its next prompt.
                if (Console.CursorLeft > 0) console.WriteLine();
                console.WriteLine(text);
                return true;
            }
            catch (Exception)
            {
                return false; // the exit code still tells the result
            }
        }

        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int processId);
    }
}
