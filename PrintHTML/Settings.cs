using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using PrintHTML.Core.Services;
using PrintHTML.Core.Templates;

namespace PrintHTML
{
    /// <summary>
    /// What the program remembers for the next start. Several windows and the service share one file, so everybody reads it again
    /// just before writing and changes only what is new.
    /// </summary>
    internal sealed class Settings
    {
        public const int MinPaper = 20, MaxPaper = 400, MinCharacters = 10, MaxCharacters = 500;

        private readonly string _path;
        private bool _isUnknown; // the file is there, but it could not be read

        private Settings(string path) => _path = path;

        public string Printer { get; set; } = "";
        public string Paper { get; set; } = "";
        public string Characters { get; set; } = "";
        public bool EscPos { get; set; }
        public bool Cut { get; set; }

        /// <summary>The receipt and its data when they are not in a file.</summary>
        public string? Receipt { get; set; }

        public string Data { get; set; } = "";
        public string ReceiptFile { get; set; } = "";
        public string DataFile { get; set; } = "";

        public double Width { get; set; }
        public double Height { get; set; }
        public bool Maximized { get; set; }
        public double Zoom { get; set; } = 1;

        public int ServicePort { get; set; } = PrintServerOptions.DefaultPort;
        public List<string> ServiceOrigins { get; set; } = new List<string>();
        public string ServiceToken { get; set; } = "";

        private static string PathOfUser => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PrintHTML", "settings.json");

        /// <summary>Reads the settings of this user. Missing or broken ones do not matter.</summary>
        public static Settings Load() => Load(PathOfUser);

        /// <summary>
        /// Reads the settings of this user again, changes and writes them. One window after the other, because "Close all windows" closes them
        /// at the same moment. False when that is not possible, see <see cref="Save"/>.
        /// </summary>
        public static bool Change(Action<Settings> change) => Change(PathOfUser, change);

        internal static bool Change(string path, Action<Settings> change)
        {
            try
            {
                using (var turn = new Semaphore(1, 1, @"Local\PrintHTML settings"))
                {
                    if (!turn.WaitOne(TimeSpan.FromSeconds(5))) return false;
                    try
                    {
                        Settings settings = Load(path);
                        change(settings);
                        return settings.Save();
                    }
                    finally
                    {
                        turn.Release();
                    }
                }
            }
            catch (UnauthorizedAccessException)
            {
                return false; // It is the turn of a window that runs as administrator.
            }
        }

        public static Settings Load(string path)
        {
            var settings = new Settings(path);
            Dictionary<string, object?> values;
            try
            {
                if (!(JsonParser.Parse(ContentFile.Read(path)) is Dictionary<string, object?> read)) return settings;
                values = read;
            }
            catch (Exception ex) when (ex is FileNotFoundException || ex is TemplateException)
            {
                return settings;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                settings._isUnknown = true;
                return settings;
            }

            T Get<T>(string name, T missing) => values.TryGetValue(name, out object? value) && value is T typed ? typed : missing;
            double Number(string name, double missing) => values.TryGetValue(name, out object? value) && value is decimal number ? (double)number : missing;

            settings.Printer = Get("printer", settings.Printer);
            settings.Paper = Get("paper", settings.Paper);
            settings.Characters = Get("characters", settings.Characters);
            settings.EscPos = Get("escpos", false);
            settings.Cut = Get("cut", false);
            settings.Receipt = Get<string?>("receipt", null);
            settings.Data = Get("data", settings.Data);
            settings.ReceiptFile = Get("receiptFile", settings.ReceiptFile);
            settings.DataFile = Get("dataFile", settings.DataFile);
            settings.Width = Number("width", 0);
            settings.Height = Number("height", 0);
            settings.Maximized = Get("maximized", false);
            settings.Zoom = Math.Max(0.5, Math.Min(3, Number("zoom", 1)));
            settings.ServicePort = (int)Math.Max(1, Math.Min(65535, Number("servicePort", settings.ServicePort)));
            settings.ServiceOrigins = Get("serviceOrigins", new List<object?>()).OfType<string>().ToList();
            settings.ServiceToken = Get("serviceToken", settings.ServiceToken);
            return settings;
        }

        /// <summary>A copy that can be changed on its own.</summary>
        public Settings Copy() => (Settings)MemberwiseClone();

        /// <summary>Takes over what is different in a window now. The size of the window always counts.</summary>
        /// <param name="before">What the window showed at first.</param>
        public void TakeChanges(Settings before, Settings now)
        {
            if (now.Printer != before.Printer) Printer = now.Printer;
            if (now.Paper != before.Paper) Paper = now.Paper;
            if (now.Characters != before.Characters) Characters = now.Characters;
            if (now.EscPos != before.EscPos) EscPos = now.EscPos;
            if (now.Cut != before.Cut) Cut = now.Cut;
            Width = now.Width;
            Height = now.Height;
            Maximized = now.Maximized;
            Zoom = now.Zoom;
        }

        /// <summary>Tells whether printer, paper and so on are the same.</summary>
        public bool HasPrinterOf(Settings other)
            => (Printer, Paper, Characters, EscPos, Cut).Equals((other.Printer, other.Paper, other.Characters, other.EscPos, other.Cut));

        /// <summary>Tells whether the receipt and its data are the same, with or without files.</summary>
        public bool HasTextOf(Settings other)
            => (Receipt, ReceiptFile, Data, DataFile).Equals((other.Receipt, other.ReceiptFile, other.Data, other.DataFile));

        public void TakeText(Settings other) => (Receipt, ReceiptFile, Data, DataFile) = (other.Receipt, other.ReceiptFile, other.Data, other.DataFile);

        /// <summary>Adds what the command line does not say about the service.</summary>
        public void Complete(CommandLine line)
        {
            PrintServerOptions service = line.Server;
            if (!line.NamesPort) service.Port = ServicePort;
            if (service.Token == null && ServiceToken.Length > 0) service.Token = ServiceToken;
            if (service.AllowedOrigins.Count == 0) service.AllowedOrigins.AddRange(ServiceOrigins);
            service.Defaults = Complete(line.Options);
        }

        /// <summary>
        /// Adds printer, paper and so on. Paper and so on belong to the printer of the window, so they do not count when another printer is given.
        /// </summary>
        /// <param name="given">What was said already, for example on the command line. It is not changed.</param>
        public PrintOptions Complete(PrintOptions given)
        {
            var options = new PrintOptions();
            foreach (PropertyInfo option in typeof(PrintOptions).GetProperties()) option.SetValue(options, option.GetValue(given));
            if (options.PrinterName != null) return options;
            if (Printer.Length > 0) options.PrinterName = Printer;
            if (options.PaperWidth == 0 && TryRead(Paper, MinPaper, MaxPaper, out double paper)) options.PaperWidth = paper;
            if (options.CharactersPerLine == 0 && TryRead(Characters, MinCharacters, MaxCharacters, out int characters)) options.CharactersPerLine = characters;
            if (EscPos) options.Mode = PrintMode.EscPos;
            if (Cut) options.CutPaper = true;
            return options;
        }

        /// <summary>Reads a number as people type it, with a point or a comma. An empty text is 0 = automatic.</summary>
        public static bool TryRead(string text, double min, double max, out double value)
        {
            value = 0;
            return string.IsNullOrWhiteSpace(text)
                || (double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) && value >= min && value <= max);
        }

        /// <summary>The same for a whole number. A thousand with a point is refused, because others would read it as one.</summary>
        public static bool TryRead(string text, int min, int max, out int value)
        {
            value = 0;
            return string.IsNullOrWhiteSpace(text)
                || (int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= min && value <= max);
        }

        /// <summary>Writes the settings. False when that is not possible, for example on a full disk; then the old ones are still there.</summary>
        public bool Save()
        {
            if (_isUnknown) return false; // The text of another window may be in there.
            var values = new Dictionary<string, object?>
            {
                ["printer"] = Printer,
                ["paper"] = Paper,
                ["characters"] = Characters,
                ["escpos"] = EscPos,
                ["cut"] = Cut,
                ["receipt"] = Receipt,
                ["data"] = Data,
                ["receiptFile"] = ReceiptFile,
                ["dataFile"] = DataFile,
                ["width"] = Width,
                ["height"] = Height,
                ["maximized"] = Maximized,
                ["zoom"] = Zoom,
                ["servicePort"] = ServicePort,
                ["serviceOrigins"] = ServiceOrigins,
                ["serviceToken"] = ServiceToken
            };
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                ContentFile.Write(_path, "{\n" + string.Join(",\n", values.Select(value => "  " + Json.Quote(value.Key) + ": " + Json.Write(value.Value))) + "\n}\n");
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
