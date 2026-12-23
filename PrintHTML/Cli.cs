using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PrintHTML.Core.Helpers;
using PrintHTML.Core.Services;

namespace PrintHTML
{
    /// <summary>Does what the command line says.</summary>
    internal static class Cli
    {
        /// <summary>Runs the command to its end. The window and the service are only started.</summary>
        /// <param name="startDesktop">Opens the window or starts the service.</param>
        /// <param name="message">For standard output when the exit code is 0, otherwise for standard error.</param>
        /// <returns>The exit code: 0 = done, 1 = failed, 2 = the command line is wrong or names a file that does not exist.</returns>
        public static int Run(CommandLine line, Action<CommandLine> startDesktop, out string message)
        {
            message = line.Error ?? "";
            if (line.Error != null) return 2;
            try
            {
                switch (line.Kind)
                {
                    case CommandKind.Print:
                        Print(ReadFiles(line), line);
                        break;
                    case CommandKind.Preview:
                        ReadFiles(line);
                        startDesktop(line);
                        break;
                    case CommandKind.ListPrinters:
                        message = string.Join(Environment.NewLine, DefaultFirst(PrinterInfo.GetPrinterNames(), PrinterInfo.GetDefaultPrinterName()));
                        break;
                    case CommandKind.Help:
                        message = CommandLine.Usage;
                        break;
                    case CommandKind.Version:
                        message = typeof(Cli).Assembly.GetName().Version!.ToString(3);
                        break;
                    default:
                        startDesktop(line);
                        break;
                }
                return 0;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return ex is FileNotFoundException ? 2 : 1;
            }
        }

        internal static IEnumerable<string> DefaultFirst(IEnumerable<string> printers, string? defaultPrinter)
            => printers.OrderByDescending(name => string.Equals(name, defaultPrinter, StringComparison.OrdinalIgnoreCase));

        /// <summary>Returns the content and completes the options: with the data, and with the folder that relative image paths start from.</summary>
        private static string ReadFiles(CommandLine line)
        {
            bool isFile = line.File != CommandLine.StandardInput;
            string content = isFile ? ContentFile.Read(line.File!) : ContentFile.ReadStandardInput();
            // An absolute path, because the current folder changes, for example with the file dialogs of the window.
            line.Options.BaseDirectory = isFile ? Path.GetDirectoryName(Path.GetFullPath(line.File!)) : Environment.CurrentDirectory;
            if (line.DataFile != null)
            {
                string data = ContentFile.Read(line.DataFile);
                // Without this the receipt would be printed with nothing in the place of the values.
                if (string.IsNullOrWhiteSpace(data)) throw new PrintException($"The file '{line.DataFile}' is empty.");
                line.Options.Data = data;
            }
            line.Options.Data ??= new Dictionary<string, object?>(); // {{now}} works without data
            return content;
        }

        private static void Print(string content, CommandLine line)
        {
            var service = new PrinterService();
            if (line.OutputFile == null)
            {
                service.Print(content, line.Options);
                return;
            }
            // Windows ignores blanks and dots at the end of a name.
            bool isPicture = line.OutputFile.TrimEnd(' ', '.').EndsWith(".png", StringComparison.OrdinalIgnoreCase);
            ContentFile.Write(line.OutputFile, isPicture ? service.RenderPng(content, line.Options) : service.RenderEscPos(content, line.Options));
        }
    }
}
