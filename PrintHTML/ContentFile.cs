using System;
using System.IO;
using System.Linq;
using System.Text;

namespace PrintHTML
{
    /// <summary>Reads receipts and data in every usual text encoding, and writes finished files.</summary>
    internal static class ContentFile
    {
        /// <summary>Reads a text file, also while another program has it open.</summary>
        /// <exception cref="FileNotFoundException">There is no such file.</exception>
        public static string Read(string path)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException($"The file '{path}' was not found. The current folder is '{Environment.CurrentDirectory}'.");
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) return Read(file);
        }

        /// <summary>Reads what another program or a redirected file sends.</summary>
        /// <exception cref="FileNotFoundException">Nobody sends anything.</exception>
        public static string ReadStandardInput()
        {
            try
            {
                using (Stream input = Console.OpenStandardInput())
                {
                    if (input != Stream.Null) return Read(input);
                }
            }
            catch (IOException)
            {
                // The keyboard of a console, which a Windows program cannot read.
            }
            throw new FileNotFoundException("There is nothing to read from standard input. Example: type receipt.html | PrintHTML -");
        }

        /// <summary>Writes a text as UTF-8, otherwise like <see cref="Write(string, byte[])"/>.</summary>
        /// <exception cref="IOException">The file cannot be written.</exception>
        public static void Write(string path, string text) => Write(path, new UTF8Encoding(false).GetBytes(text));

        /// <summary>Writes the whole file or nothing: nobody ever sees half a file, and an existing one is replaced.</summary>
        /// <exception cref="IOException">The file cannot be written.</exception>
        public static void Write(string path, byte[] data)
        {
            string ending = "." + Path.GetRandomFileName(); // of the temporary file, which stands next to the real one
            bool isReplaced = false;
            try
            {
                path = Path.GetFullPath(path);
                File.WriteAllBytes(path + ending, data);
                // Not every system calls it an error when only the beginning of a file fits on the disk.
                if (new FileInfo(path + ending).Length != data.Length) throw new IOException("The disk is full.");
                isReplaced = File.Exists(path);
                if (isReplaced) File.Replace(path + ending, path, null, ignoreMetadataErrors: true); // not every network folder can copy access rights
                else File.Move(path + ending, path);
            }
            catch (Exception ex)
            {
                string message = $"The file '{path}' cannot be written. {ex.Message.Replace(ending, "")}";
                // Windows can fail after it has removed the old file. Then the temporary one is all that is left.
                if (isReplaced && !File.Exists(path)) message += $" Its new content is in '{path + ending}'.";
                else TryDelete(path + ending);
                throw new IOException(message, ex);
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception)
            {
                // The reason why the file cannot be written says more.
            }
        }

        private static string Read(Stream stream)
        {
            using (var memory = new MemoryStream())
            {
                stream.CopyTo(memory);
                return Decode(memory.ToArray());
            }
        }

        /// <summary>A byte order mark decides. Without one it is UTF-8 when that is possible, otherwise the ANSI code page of Windows.</summary>
        private static string Decode(byte[] text)
        {
            foreach (Encoding encoding in new[] { Encoding.UTF8, Encoding.Unicode, Encoding.BigEndianUnicode })
            {
                byte[] mark = encoding.GetPreamble();
                if (text.Take(mark.Length).SequenceEqual(mark)) return encoding.GetString(text, mark.Length, text.Length - mark.Length);
            }
            try
            {
                return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(text);
            }
            catch (DecoderFallbackException)
            {
                return AnsiEncoding().GetString(text);
            }
        }

        private static Encoding AnsiEncoding()
        {
#if NET
            // Modern .NET knows the old code pages only through this provider. It has no answer when Windows uses UTF-8 as its ANSI code page.
            return CodePagesEncodingProvider.Instance.GetEncoding(0) ?? Encoding.UTF8;
#else
            return Encoding.Default;
#endif
        }
    }
}
