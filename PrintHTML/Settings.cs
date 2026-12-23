using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using PrintHTML.Core.Services;
using PrintHTML.Core.Templates;

namespace PrintHTML
{
    /// <summary>What the program remembers for the next start.</summary>
    internal sealed class Settings
    {
        public const int MinPaper = 20, MaxPaper = 400, MinCharacters = 10, MaxCharacters = 500;

        private readonly string _path;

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

        /// <summary>Reads the settings of this user. Missing or broken ones do not matter.</summary>
        public static Settings Load()
            => Load(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PrintHTML", "settings.json"));

        public static Settings Load(string path)
        {
            var settings = new Settings(path);
            Dictionary<string, object?> values;
            try
            {
                if (!(JsonParser.Parse(File.ReadAllText(path)) is Dictionary<string, object?> read)) return settings;
                values = read;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is TemplateException)
            {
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

        /// <summary>
        /// Adds what the command line does not say about the service. Paper and so on belong to the printer of the window,
        /// so they do not count for a printer that the command line names.
        /// </summary>
        public void Complete(CommandLine line)
        {
            PrintServerOptions service = line.Server;
            if (!line.NamesPort) service.Port = ServicePort;
            if (service.Token == null && ServiceToken.Length > 0) service.Token = ServiceToken;
            if (service.AllowedOrigins.Count == 0) service.AllowedOrigins.AddRange(ServiceOrigins);

            PrintOptions options = line.Options;
            if (options.PrinterName != null) return;
            if (Printer.Length > 0) options.PrinterName = Printer;
            if (options.PaperWidth == 0 && TryRead(Paper, MinPaper, MaxPaper, out double paper)) options.PaperWidth = paper;
            if (options.CharactersPerLine == 0 && TryRead(Characters, MinCharacters, MaxCharacters, out double characters)) options.CharactersPerLine = (int)characters;
            if (EscPos) options.Mode = PrintMode.EscPos;
            if (Cut) options.CutPaper = true;
        }

        /// <summary>Reads a number as people type it, with a point or a comma. An empty text is 0 = automatic.</summary>
        public static bool TryRead(string text, double min, double max, out double value)
        {
            value = 0;
            return string.IsNullOrWhiteSpace(text)
                || (double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) && value >= min && value <= max);
        }

        /// <summary>Writes the settings. A full disk is no reason to disturb anyone.</summary>
        public void Save()
        {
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
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // The next start uses the old settings.
            }
        }
    }
}
