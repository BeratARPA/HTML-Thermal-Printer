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
                    if (value) key.SetValue(Name, Command);
                    else key.DeleteValue(Name, throwOnMissingValue: false);
                }
            }
        }

        /// <summary>A service that was started from a command line starts the same way again, any other one with the saved settings.</summary>
        private static string Command
        {
            get
            {
                string[] arguments = Environment.GetCommandLineArgs().Skip(1).ToArray();
                bool isService = arguments.Contains("--serve", StringComparer.OrdinalIgnoreCase);
                return CommandText.Program + " " + (isService ? string.Join(" ", arguments.Select(CommandText.Quote)) : "--serve");
            }
        }
    }
}
