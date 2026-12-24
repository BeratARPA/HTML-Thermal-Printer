using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using PrintHTML.Core.Services;
using Xunit;

namespace PrintHTML.Tests
{
    public class CommandTextTests
    {
        [Fact]
        public void Windows_reads_quoted_arguments_back_unchanged()
        {
            string[] arguments = { "plain", "", "two words", "\"quoted\"", @"C:\Folder\", @"C:\My Folder\", @"a\\", @"a\""b", @"a\\""b\\", "\"", "ğüşıöç ₺", "a\tb", "%PATH%" };
            Assert.Equal(arguments, Split("program.exe " + string.Join(" ", arguments.Select(CommandText.Quote))).Skip(1));
        }

        [Fact]
        public void The_program_is_found_again()
        {
            string program = Assert.Single(Split(CommandText.Program));
            Assert.True(System.IO.File.Exists(program), program);
        }

        [Theory]
        [InlineData("--serve", "9200", "--token", "two words")]
        [InlineData("--serve=9200", "--token", "two words")]
        [InlineData("--SERVE", "--printer", "Kitchen")]
        public void A_service_starts_with_Windows_the_way_it_was_started(params string[] arguments)
            => Assert.Equal(arguments, Split(Autostart.Command(arguments)).Skip(1));

        [Theory]
        [InlineData]
        [InlineData("--preview", "receipt.html")]
        public void Other_services_start_with_the_saved_settings(params string[] arguments)
            => Assert.Equal(new[] { "--serve" }, Split(Autostart.Command(arguments)).Skip(1));

        [Fact]
        public void The_command_for_the_saved_settings_names_only_what_belongs_to_printing()
        {
            PrintOptions given = CommandLine.Parse(new[] { "--serve", "9200", "--token", "old", "--allow", "*", "--printer", "Kitchen 2", "--dpi", "180" }).Options;
            Assert.Equal(new[] { "--serve", "--printer", "Kitchen 2", "--dpi", "180" }, Split(CommandText.Serve(given)).Skip(1));
            Assert.Equal(new[] { "--serve" }, Split(CommandText.Serve(new PrintOptions())).Skip(1));
        }

        [Fact]
        public void Only_a_command_that_starts_this_program_counts_as_started_with_Windows()
        {
            string command = Autostart.Command(new string[0]);
            Assert.True(Autostart.StartsThisProgram(command));
            Assert.True(Autostart.StartsThisProgram(command.ToUpperInvariant())); // Windows does not care about it either
            Assert.True(Autostart.StartsThisProgram(Autostart.Command(new[] { "--serve", "9200" })));

            Assert.False(Autostart.StartsThisProgram(null));
            Assert.False(Autostart.StartsThisProgram(@"""C:\Old\PrintHTML.exe"" --serve"));
            Assert.False(Autostart.StartsThisProgram(@"""C:\Old\Other.exe"" " + command));
        }

        [Fact]
        public void The_command_that_prints_a_file_says_everything()
        {
            var options = new PrintOptions
            {
                PrinterName = @"\\server\Kitchen ""2""",
                PaperWidth = 57.5,
                CharactersPerLine = 32,
                Copies = 2,
                Mode = PrintMode.EscPos,
                Dpi = 180,
                CutPaper = true,
                OpenCashDrawer = true,
                Culture = CultureInfo.GetCultureInfo("tr-TR")
            };
            CommandLine line = CommandLine.Parse(Split(CommandText.Print(@"C:\My Receipts\fiş.html", @"C:\My Receipts\data.json", options)).Skip(1).ToArray());
            Assert.Null(line.Error);
            Assert.Equal((CommandKind.Print, @"C:\My Receipts\fiş.html", @"C:\My Receipts\data.json"), (line.Kind, line.File, line.DataFile));
            foreach (PropertyInfo option in typeof(PrintOptions).GetProperties()) Assert.Equal(option.GetValue(options), option.GetValue(line.Options));
        }

        [Fact]
        public void The_command_that_prints_a_file_is_short_when_nothing_was_chosen()
            => Assert.Equal(CommandText.Program + @" ""C:\receipt.html""", CommandText.Print(@"C:\receipt.html", null, new PrintOptions()));

        private static string[] Split(string commandLine)
        {
            IntPtr list = CommandLineToArgvW(commandLine, out int count);
            if (list == IntPtr.Zero) throw new Win32Exception();
            try
            {
                return Enumerable.Range(0, count).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(list, i * IntPtr.Size))!).ToArray();
            }
            finally
            {
                LocalFree(list);
            }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CommandLineToArgvW(string commandLine, out int count);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr memory);
    }
}
