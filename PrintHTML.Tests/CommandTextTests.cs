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
