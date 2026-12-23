using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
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
