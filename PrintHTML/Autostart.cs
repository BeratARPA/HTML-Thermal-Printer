using System;
using System.Linq;
using Microsoft.Win32;
using PrintHTML.Core.Services;

namespace PrintHTML
{
    /// <summary>Starts the print service when this user signs in to Windows.</summary>
    internal static class Autostart
    {
        private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "PrintHTML";
        private static string _command = Command(Environment.GetCommandLineArgs().Skip(1).ToArray());

        /// <summary>True when Windows starts this program. A copy in another folder, or one that was deleted, does not count.</summary>
        public static bool IsOn
        {
            get
            {
                using (RegistryKey? key = Registry.CurrentUser.OpenSubKey(Key)) return StartsThisProgram(key?.GetValue(Name) as string);
            }
            set
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(Key)!)
                {
                    if (value) key.SetValue(Name, _command);
                    else key.DeleteValue(Name, throwOnMissingValue: false);
                }
            }
        }

        /// <summary>Port, password and web pages were changed and saved. The command line of this program must not bring the old ones back.</summary>
        /// <param name="given">What the command line says about printing. That stays in force.</param>
        public static void UseSavedSettings(PrintOptions given)
        {
            _command = CommandText.Serve(given);
            if (IsOn) IsOn = true;
        }

        internal static bool StartsThisProgram(string? command)
            => command?.StartsWith(CommandText.Program + " ", StringComparison.OrdinalIgnoreCase) == true;

        /// <summary>A service that was started from a command line starts the same way again, any other one with the saved settings.</summary>
        /// <param name="arguments">What this program was started with.</param>
        internal static string Command(string[] arguments)
        {
            bool isService = CommandLine.Parse(arguments).Kind == CommandKind.Serve;
            return CommandText.Program + " " + (isService ? string.Join(" ", arguments.Select(CommandText.Quote)) : "--serve");
        }
    }
}
