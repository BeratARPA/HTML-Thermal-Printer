using System;
using System.Linq;
using Microsoft.Win32;

namespace PrintHTML
{
    /// <summary>Starts the print service when this user signs in to Windows.</summary>
    internal static class Autostart
    {
        private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "PrintHTML";

        public static bool IsOn
        {
            get
            {
                using (RegistryKey? key = Registry.CurrentUser.OpenSubKey(Key)) return key?.GetValue(Name) != null;
            }
            set
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(Key)!)
                {
                    if (value) key.SetValue(Name, Command(Environment.GetCommandLineArgs().Skip(1).ToArray()));
                    else key.DeleteValue(Name, throwOnMissingValue: false);
                }
            }
        }

        /// <summary>A service that was started from a command line starts the same way again, any other one with the saved settings.</summary>
        /// <param name="arguments">What this program was started with.</param>
        internal static string Command(string[] arguments)
        {
            bool isService = CommandLine.Parse(arguments).Kind == CommandKind.Serve;
            return CommandText.Program + " " + (isService ? string.Join(" ", arguments.Select(CommandText.Quote)) : "--serve");
        }
    }
}
