using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PrintHTML.Core.Services;

namespace PrintHTML
{
    /// <summary>What the program is asked to do.</summary>
    [Flags]
    internal enum CommandKind
    {
        OpenWindow = 1,
        Print = 2,
        Preview = 4,
        Serve = 8,
        ListPrinters = 16,
        Help = 32,
        Version = 64
    }

    /// <summary>The arguments of the program, taken apart and checked. No file is touched here.</summary>
    internal sealed class CommandLine
    {
        /// <summary>The file name that stands for standard input.</summary>
        public const string StandardInput = "-";

        private const CommandKind Always = CommandKind.Print | CommandKind.Preview | CommandKind.Serve;

        private static readonly string[] Commands =
        {
            "PrintHTML <file | -> [options]        prints without a window (\"-\" reads standard input)",
            "PrintHTML <file> --preview [options]  opens the window with the file and these settings",
            "PrintHTML --serve [port] [options]    runs the local print service",
            "PrintHTML --list-printers | --help | --version",
            ""
        };

        /// <summary>
        /// Everything the parser understands. The help text stands next to the action, so that they cannot drift apart.
        /// The first ones choose the command; the help shows them in <see cref="Commands"/>.
        /// </summary>
        private static readonly Option[] Known =
        {
            new Option(null, "--preview", null, CommandKind.Preview, null, (line, value) => line.Kind = CommandKind.Preview),
            new Option(null, "--serve", "[port]", CommandKind.Serve, null, (line, value) => line.Serve(value)),
            new Option(null, "--list-printers", null, CommandKind.ListPrinters, null, (line, value) => line.Kind = CommandKind.ListPrinters),
            new Option("/?", "--help", null, CommandKind.Help, null, (line, value) => line.Kind = CommandKind.Help),
            new Option(null, "--version", null, CommandKind.Version, null, (line, value) => line.Kind = CommandKind.Version),

            new Option("-p", "--printer", "<name>", Always, @"Windows printer, \\server\share or tcp://192.168.1.50:9100 (default: the default printer)",
                (line, value) => line.Options.PrinterName = value),
            new Option("-d", "--data", "<file | json>", CommandKind.Print | CommandKind.Preview, "values for the {{placeholders}}",
                (line, value) => line.SetData(value)),
            new Option("-w", "--width", "<mm>", Always, "paper width, for example 58 or 80",
                (line, value) => line.Options.PaperWidth = line.Width(value)),
            new Option("-c", "--chars", "<n>", Always, "characters per line",
                (line, value) => line.Options.CharactersPerLine = line.Number("--chars", value, 10, 500)),
            new Option("-n", "--copies", "<n>", Always, "",
                (line, value) => line.Options.Copies = line.Number("--copies", value, 1, 1000)),
            new Option(null, "--escpos", null, Always, "send ESC/POS commands directly instead of using the driver",
                (line, value) => line.Options.Mode = PrintMode.EscPos),
            new Option(null, "--dpi", "<n>", Always, "",
                (line, value) => line.Options.Dpi = line.Number("--dpi", value, 72, 1200)),
            new Option(null, "--cut", null, Always, "cut the paper at the end",
                (line, value) => line.Options.CutPaper = true),
            new Option(null, "--drawer", null, Always, "open the cash drawer",
                (line, value) => line.Options.OpenCashDrawer = true),
            new Option(null, "--culture", "<name>", Always, "language for dates, numbers and upper case, for example tr-TR",
                (line, value) => line.Options.Culture = line.Culture(value)),
            new Option("-o", "--output", "<file>", CommandKind.Print, "write a .png picture, or ESC/POS commands for any other extension, instead of printing",
                (line, value) => line.OutputFile = value),
            new Option(null, "--allow", "<origin>", CommandKind.Serve, "(service) web page that may print, for example https://pos.example.com; repeatable; * = every page",
                (line, value) => line.Allow(value)),
            new Option(null, "--token", "<text>", CommandKind.Serve, "(service) every request has to send this text",
                (line, value) => line.Server.Token = value)
        };

        private CommandLine()
        {
            Server = new PrintServerOptions { Defaults = Options };
        }

        public CommandKind Kind { get; private set; } = CommandKind.Print;

        /// <summary>The file with the content, <see cref="StandardInput"/> or null.</summary>
        public string? File { get; private set; }

        /// <summary>The file with the data, or null. JSON text of the command line is in the <see cref="Options"/> already.</summary>
        public string? DataFile { get; private set; }

        /// <summary>The file that is written instead of printing, or null.</summary>
        public string? OutputFile { get; private set; }

        /// <summary>Printer, paper and so on, for printing, the window and the service.</summary>
        public PrintOptions Options { get; } = new PrintOptions();

        /// <summary>How the service works; its defaults are the <see cref="Options"/>.</summary>
        public PrintServerOptions Server { get; }

        /// <summary>False when the port of the service is only the usual one.</summary>
        public bool NamesPort { get; private set; }

        /// <summary>The first mistake in the arguments, or null.</summary>
        public string? Error { get; private set; }

        /// <summary>The text for --help.</summary>
        public static string Usage
            => string.Join(Environment.NewLine, Commands.Concat(Known.Where(option => option.Help != null).Select(option => option.ToString())));

        public static CommandLine Parse(string[] args)
        {
            var line = new CommandLine();
            if (args.Length == 0) line.Kind = CommandKind.OpenWindow;
            else if (args.Any(arg => Find(arg)?.Fits == CommandKind.Help)) line.Kind = CommandKind.Help;
            else line.Read(args);
            return line;
        }

        /// <summary>Goes on after a mistake, because the kind of the command decides where the message is shown.</summary>
        private void Read(string[] args)
        {
            var used = new List<Option>();
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (arg == StandardInput || !arg.StartsWith("-", StringComparison.Ordinal))
                {
                    if (File != null) Fail($"Name one file only, not '{File}' and '{arg}'. A name with blanks needs quotes, and an option starts with a dash.");
                    File = arg;
                    continue;
                }

                string[] parts = arg.Split(new[] { '=' }, 2);
                Option? option = Find(parts[0]);
                if (option == null)
                {
                    Fail($"There is no option {parts[0]}. PrintHTML --help shows all options.");
                    continue;
                }

                string? value = parts.Length > 1 ? parts[1] : null;
                if (option.Value == null && value != null) Fail($"{option.Name} takes no value.");
                if (option.Value != null && value == null && i + 1 < args.Length && !IsOption(args[i + 1])) value = args[++i];
                if (option.NeedsValue && string.IsNullOrWhiteSpace(value)) Fail($"{option.Name} needs a value: {option.Name} {option.Value}");
                else option.Apply(this, value ?? "");
                used.Add(option);
            }

            foreach (Option option in used.Where(option => (option.Fits & Kind) == 0)) Fail(Misfit(option.Name));
            if (Kind == CommandKind.Print || Kind == CommandKind.Preview)
            {
                if (string.IsNullOrWhiteSpace(File)) Fail("The name of the file is missing. PrintHTML --help shows how to call the program.");
                if (Kind == CommandKind.Preview && File == StandardInput) Fail("The window cannot open standard input. Name a file.");
                if (OutputFile != null && Options.Copies > 1) Fail("--output writes one copy, so --copies cannot be used with it.");
            }
            else if (File != null)
            {
                Fail(Misfit($"'{File}'"));
            }
        }

        private void Fail(string message) => Error ??= message;

        private string Misfit(string what)
            => Kind == CommandKind.Print ? $"{what} only works together with --serve."
                : $"{what} cannot be used together with {Known.First(option => option.Fits == Kind).Name}.";

        private void Serve(string port)
        {
            Kind = CommandKind.Serve;
            if (port.Length == 0) return;
            Server.Port = Number("--serve", port, 0, 65535);
            NamesPort = true;
        }

        private void SetData(string value)
        {
            bool isJson = value.TrimStart().IndexOfAny(new[] { '{', '[' }) == 0;
            Options.Data = isJson ? value : null;
            DataFile = isJson ? null : value;
        }

        private double Width(string text)
        {
            // Where the comma is the decimal separator, people type it here too.
            if (double.TryParse(text.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double width) && width >= 20 && width <= 400)
                return width;
            Fail($"--width needs a number from 20 to 400 (millimetres), not '{text}'.");
            return 0;
        }

        private int Number(string name, string text, int min, int max)
        {
            if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number >= min && number <= max) return number;
            Fail($"{name} needs a whole number from {min} to {max}, not '{text}'.");
            return 0;
        }

        private CultureInfo? Culture(string name)
        {
            CultureInfo? culture = FindCulture(name);
            if (culture == null) Fail($"--culture needs a name such as tr-TR or en-US, not '{name}'.");
            return culture;
        }

        /// <summary>
        /// Null when there is no such language. GetCultureInfo(name) alone would not notice a typing error, because Windows 10 makes a culture
        /// out of every name.
        /// </summary>
        internal static CultureInfo? FindCulture(string name)
        {
#if NET
            // The list of all cultures does not help here: modern .NET knows zh-CN too, but lists only zh-Hans-CN.
            if (name.IndexOf('_') >= 0) return null; // en_GB would be English in the sort order GB, with American dates
            try
            {
                return CultureInfo.GetCultureInfo(name, predefinedOnly: true);
            }
            catch (CultureNotFoundException)
            {
                return null;
            }
#else
            bool exists = CultureInfo.GetCultures(CultureTypes.AllCultures).Any(culture => Same(culture.Name, name));
            return exists ? CultureInfo.GetCultureInfo(name) : null;
#endif
        }

        private void Allow(string page)
        {
            string? origin = page == "*" ? page : AccessRules.ToOrigin(page);
            if (origin != null) Server.AllowedOrigins.Add(origin);
            else Fail($"--allow needs the address of a web page such as https://pos.example.com, or *, not '{page}'.");
        }

        /// <summary>Such an argument is not taken for a value, so that a forgotten value is noticed.</summary>
        private static bool IsOption(string arg) => arg.StartsWith("--", StringComparison.Ordinal) || Find(arg.Split('=')[0]) != null;

        private static Option? Find(string name) => Known.FirstOrDefault(option => Same(option.Name, name) || Same(option.Letter, name));

        private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private sealed class Option
        {
            /// <param name="value">Shown in the help as it is: &lt;needed&gt;, [optional] or null.</param>
            /// <param name="fits">The commands that know this option.</param>
            public Option(string? letter, string name, string? value, CommandKind fits, string? help, Action<CommandLine, string> apply)
            {
                Letter = letter;
                Name = name;
                Value = value;
                Fits = fits;
                Help = help;
                Apply = apply;
            }

            public string? Letter { get; }

            public string Name { get; }

            public string? Value { get; }

            public bool NeedsValue => Value != null && Value[0] == '<';

            public CommandKind Fits { get; }

            public string? Help { get; }

            public Action<CommandLine, string> Apply { get; }

            public override string ToString()
                => (((Letter == null ? "    " : Letter + ", ") + Name + " " + Value).PadRight(26) + Help).TrimEnd();
        }
    }
}
