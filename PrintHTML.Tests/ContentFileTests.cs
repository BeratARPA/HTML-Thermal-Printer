using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Xunit;

namespace PrintHTML.Tests
{
    public sealed class ContentFileTests : IDisposable
    {
        private const string Text = "<C>ÇAY ışık ŞĞÜ\r\n5,00 ₺ 漢字 \U0001F600";

        private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "PrintHTML " + Guid.NewGuid().ToString("N"))).FullName;

        public void Dispose() => Directory.Delete(_folder, true);

        [Fact]
        public void Every_Unicode_file_is_read_with_and_without_a_byte_order_mark()
        {
            foreach (Encoding encoding in new Encoding[] { new UTF8Encoding(false), new UTF8Encoding(true), new UnicodeEncoding(false, true), new UnicodeEncoding(true, true) })
            {
                Assert.Equal(Text, Read(encoding.GetPreamble().Concat(encoding.GetBytes(Text)).ToArray()));
                Assert.Equal("", Read(encoding.GetPreamble()));
            }
        }

        [Theory]
        [InlineData(new byte[] { 0xC7, (byte)'a', (byte)'y' })]
        [InlineData(new byte[] { 0xFE, 0xF0, 0x80 })] // "şğ€" on a Turkish Windows
        [InlineData(new byte[] { (byte)'5', (byte)' ', 0xE7 })] // the start of a longer UTF-8 character, but the file ends here
        [InlineData(new byte[] { 0xC3, 0xA7, (byte)' ', 0xE7 })] // valid UTF-8 at the beginning only
        public void Everything_else_is_text_in_the_code_page_of_Windows(byte[] bytes)
        {
            GCHandle memory = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                Assert.Equal(Marshal.PtrToStringAnsi(memory.AddrOfPinnedObject(), bytes.Length), Read(bytes));
            }
            finally
            {
                memory.Free();
            }
        }

        [Fact]
        public void A_file_that_another_program_is_writing_can_be_read()
        {
            string path = Path.Combine(_folder, "receipt 1.html");
            using (var writer = new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read)))
            {
                writer.Write("Total");
                writer.Flush();
                Assert.Equal("Total", ContentFile.Read(path));
            }
        }

        [Fact]
        public void A_missing_file_is_named_and_so_is_the_folder_where_it_was_looked_for()
        {
            foreach (string path in new[] { "yok ş.html", Path.Combine(_folder, "missing", "a.html"), _folder, "a|b.html", "" })
            {
                string message = Assert.Throws<FileNotFoundException>(() => ContentFile.Read(path)).Message;
                Assert.Contains($"'{path}'", message);
                Assert.Contains(Environment.CurrentDirectory, message);
            }
        }

        [Fact]
        public void Writing_creates_or_replaces_the_file_and_leaves_nothing_else()
        {
            string path = Path.Combine(_folder, "out 1.bin");
            ContentFile.Write(path, new byte[] { 1, 2, 3 });
            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));
            ContentFile.Write(path, new byte[] { 4 });
            Assert.Equal(new byte[] { 4 }, File.ReadAllBytes(path));
            Assert.Equal(new[] { path }, Directory.GetFileSystemEntries(_folder));
        }

        [Fact]
        public void Whoever_reads_the_old_file_while_it_is_replaced_gets_all_of_it()
        {
            string path = Path.Combine(_folder, "out.bin");
            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
            using (var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                ContentFile.Write(path, new byte[] { 4 });
                Assert.Equal(new[] { 1, 2, 3, -1 }, new[] { reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), reader.ReadByte() });
            }
            Assert.Equal(new byte[] { 4 }, File.ReadAllBytes(path));
        }

        [Fact]
        public void When_writing_fails_the_old_file_stays_and_the_error_names_it()
        {
            string path = Path.Combine(_folder, "out.bin");
            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                Assert.Contains(path, Assert.Throws<IOException>(() => ContentFile.Write(path, new byte[] { 4 })).Message);
            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));
            Assert.Single(Directory.GetFileSystemEntries(_folder), entry => entry.Contains("out.bin")); // Wine leaves an empty file of its own there

            string lost = Path.Combine(_folder, "no such folder", "out.bin");
            string message = Assert.Throws<IOException>(() => ContentFile.Write(lost, new byte[] { 4 })).Message;
            Assert.StartsWith($"The file '{lost}' cannot be written.", message);
            Assert.DoesNotContain("out.bin.", message); // nobody has to know the name of the temporary file

            Assert.Contains("'a\0b'", Assert.Throws<IOException>(() => ContentFile.Write("a\0b", new byte[] { 4 })).Message); // no file can have this name
        }

        private string Read(byte[] bytes)
        {
            string path = Path.Combine(_folder, "content.html");
            File.WriteAllBytes(path, bytes);
            return ContentFile.Read(path);
        }
    }
}
