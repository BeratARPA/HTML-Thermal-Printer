using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using PrintHTML.Core.Services;
using PrintHTML.Core.Templates;

namespace PrintHTML
{
    /// <summary>
    /// What a client wants to have printed. The settings come from a JSON body, or from the query string when the body is the content itself.
    /// Mistakes are errors, because otherwise nobody would notice a misspelled name.
    /// </summary>
    internal sealed class PrintRequest
    {
        private static readonly string[] Names =
        {
            "content", "data", "printer", "paperWidth", "charactersPerLine", "copies", "mode", "dpi", "cutPaper", "openCashDrawer", "culture", "jobName"
        };

        /// <param name="defaults">For everything the client does not say. They are not changed.</param>
        /// <exception cref="HttpException">The body or a setting cannot be used.</exception>
        public PrintRequest(HttpRequest request, PrintOptions defaults)
        {
            foreach (PropertyInfo option in typeof(PrintOptions).GetProperties()) option.SetValue(Options, option.GetValue(defaults));
            // A web page must not read or search the files and network shares of this computer.
            Options.AllowedImages &= ImageSources.DataUri | ImageSources.Web;

            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, object?> setting in ReadSettings(request))
            {
                if (!Names.Contains(setting.Key, StringComparer.OrdinalIgnoreCase))
                    throw Wrong($"There is no setting '{Shorten(setting.Key)}'. The settings are {string.Join(", ", Names)}.");
                if (!used.Add(setting.Key)) throw Wrong($"The setting {setting.Key} was sent more than once. Send it once.");
                if (setting.Value != null) Set(setting.Key, setting.Value);
            }
            if (Content.Length == 0 && !Options.OpenCashDrawer)
                throw Wrong("There is nothing to print. Send the receipt in the body, or as \"content\" in a JSON object.");
        }

        /// <summary>Can be empty when only the cash drawer has to open.</summary>
        public string Content { get; private set; } = "";

        public PrintOptions Options { get; } = new PrintOptions();

        private static IEnumerable<KeyValuePair<string, object?>> ReadSettings(HttpRequest request)
        {
            List<KeyValuePair<string, object?>> settings = request.GetQuery().Select(setting => new KeyValuePair<string, object?>(setting.Key, setting.Value)).ToList();
            if (request.MediaType.StartsWith("multipart/", StringComparison.Ordinal))
                throw new HttpException(415, "Forms cannot be printed. Send the receipt itself as text/html, or a JSON object as application/json.");

            string text = request.GetText();
            if (request.MediaType != "application/json")
            {
                if (text.Length > 0) settings.Add(new KeyValuePair<string, object?>("content", text));
                return settings;
            }
            try
            {
                if (!(JsonParser.Parse(text) is Dictionary<string, object?> body)) throw Wrong("The JSON body has to be an object, for example {\"content\":\"Hello\"}.");
                // The library takes a string for JSON text, but this one has been read already.
                settings.AddRange(body.Select(setting => setting.Key.Equals("data", StringComparison.OrdinalIgnoreCase) && setting.Value is string data
                    ? new KeyValuePair<string, object?>(setting.Key, Json.Quote(data))
                    : setting));
                return settings;
            }
            catch (TemplateException ex)
            {
                throw Wrong(ex.Message);
            }
        }

        private void Set(string name, object value)
        {
            switch (name.ToLowerInvariant())
            {
                case "content": Content = Text(name, value); break;
                case "data": Options.Data = value; break;
                case "paperwidth": Options.PaperWidth = (double)Number(name, value, 20, 400); break;
                case "charactersperline": Options.CharactersPerLine = WholeNumber(name, value, 10, 500); break;
                case "copies": Options.Copies = WholeNumber(name, value, 1, 100); break;
                case "dpi": Options.Dpi = WholeNumber(name, value, 72, 1200); break;
                case "cutpaper": Options.CutPaper = Flag(name, value); break;
                case "opencashdrawer": Options.OpenCashDrawer = Flag(name, value); break;
                case "jobname": Options.JobName = Text(name, value); break;
                case "printer":
                    string printer = Text(name, value).Trim();
                    if (printer.Length > 0) Options.PrinterName = printer; // An empty field of a form means the printer of the service.
                    break;
                case "mode":
                    string mode = Text(name, value);
                    if (mode.Equals("driver", StringComparison.OrdinalIgnoreCase)) Options.Mode = PrintMode.Driver;
                    else if (mode.Equals("escpos", StringComparison.OrdinalIgnoreCase)) Options.Mode = PrintMode.EscPos;
                    else throw Wrong($"{name} has to be driver or escpos.");
                    break;
                case "culture":
                    string culture = Text(name, value);
                    // GetCultureInfo alone is not enough: Windows 10 and later make up a culture for every unknown name.
                    if (!CultureInfo.GetCultures(CultureTypes.AllCultures).Any(known => known.Name.Equals(culture, StringComparison.OrdinalIgnoreCase)))
                        throw Wrong($"{name} has to be the name of a language and a country, for example tr-TR.");
                    Options.Culture = CultureInfo.GetCultureInfo(culture);
                    break;
            }
        }

        private static string Text(string name, object value) => value as string ?? throw Wrong($"{name} has to be a text in quotes.");

        private static decimal Number(string name, object value, int min, int max, string kind = "a number")
        {
            decimal number = value is decimal given ? given
                : value is string text && decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal parsed) ? parsed
                : -1;
            // 0 means "automatic" for everything that cannot be 1.
            return (number >= min && number <= max) || (number == 0 && min > 1) ? number : throw Wrong($"{name} has to be {kind} from {min} to {max}.");
        }

        private static int WholeNumber(string name, object value, int min, int max)
        {
            decimal number = Number(name, value, min, max, "a whole number");
            return number % 1 == 0 ? (int)number : throw Wrong($"{name} has to be a whole number from {min} to {max}.");
        }

        private static bool Flag(string name, object value)
        {
            switch (Convert.ToString(value, CultureInfo.InvariantCulture)!.ToLowerInvariant())
            {
                case "true": case "1": return true; // PHP writes 1 and 0 into query strings
                case "false": case "0": return false;
                default: throw Wrong($"{name} has to be true or false.");
            }
        }

        private static HttpException Wrong(string message) => new HttpException(400, message);

        private static string Shorten(string text) => text.Length <= 40 ? text : text.Substring(0, 37) + "...";
    }
}
