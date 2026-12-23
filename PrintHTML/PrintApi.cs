using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using PrintHTML.Core.Helpers;
using PrintHTML.Core.Services;
using PrintHTML.Core.Templates;

namespace PrintHTML
{
    /// <summary>What the print service offers: reads one request, checks who sends it and answers it.</summary>
    internal sealed class PrintApi
    {
        private readonly PrintServerOptions _options;
        private readonly Action<PrintServerJob> _finished;
        private readonly AccessRules _rules;
        private readonly PrinterService _printers = new PrinterService();

        /// <param name="finished">Called after every POST /print whose content arrived.</param>
        /// <exception cref="PrintException">One of the options is wrong.</exception>
        public PrintApi(PrintServerOptions options, Action<PrintServerJob> finished)
        {
            _options = options;
            _finished = finished;
            _rules = new AccessRules(options);
        }

        /// <summary>The printer the service was started with; null = the default printer of Windows.</summary>
        private static string? OwnPrinter(PrintOptions defaults) => string.IsNullOrWhiteSpace(defaults.PrinterName) ? null : defaults.PrinterName!.Trim();

        /// <summary>Returns the bytes of the answer, or null when the client sent nothing.</summary>
        /// <param name="stop">Ends waiting for the client. A receipt that is not being printed yet is not printed any more.</param>
        public async Task<byte[]?> AnswerAsync(Stream stream, CancellationToken stop)
        {
            HttpRequest? request = null;
            string? origin = null;
            HttpResponse answer;
            try
            {
                request = await HttpRequest.ReadAsync(stream, Task.Delay(_options.HeaderTimeout, stop));
                if (request == null) return null;
                AccessRules.CheckHost(request);
                origin = _rules.CheckOrigin(request);
                if (request.Method == "OPTIONS")
                {
                    answer = AnswerPreflight(request);
                }
                else
                {
                    _rules.CheckToken(request);
                    CheckAddress(request);
                    await request.ReadBodyAsync(Task.Delay(_options.BodyTimeout, stop));
                    answer = await AnswerAsync(request, stop);
                }
            }
            catch (HttpException ex)
            {
                answer = HttpResponse.Error(ex.Status, ex.Message);
                answer.Headers.AddRange(ex.Headers);
            }
            catch (PrintException ex)
            {
                // Messages of Windows can contain the path of a file, which is none of the business of a web page.
                string message = Regex.Replace(ex.Message, @"\b[A-Za-z]:\\[^'""<>|\r\n]*", "...");
                answer = HttpResponse.Error(ex.InnerException is TemplateException ? 400 : 500, message);
            }
            catch (Exception)
            {
                answer = HttpResponse.Error(500, "The print service failed unexpectedly. Try again, and start the service again if that does not help.");
            }
            if (origin != null)
            {
                // Only now may the page read the answer, also when it is an error.
                answer.Headers.Add("Access-Control-Allow-Origin: " + origin);
                answer.Headers.Add("Vary: Origin");
            }
            return answer.ToBytes(withoutBody: request?.Method == "HEAD");
        }

        /// <summary>Browsers ask this before a page sends anything but the simplest requests.</summary>
        private static HttpResponse AnswerPreflight(HttpRequest request)
        {
            var answer = new HttpResponse(204);
            answer.Headers.Add("Access-Control-Allow-Methods: GET, HEAD, POST");
            answer.Headers.Add("Access-Control-Allow-Headers: Content-Type, Authorization, X-Token");
            answer.Headers.Add("Access-Control-Max-Age: 3600");
            // The browser wants to know whether a page from the internet may reach a program on this computer.
            if (request.Header("Access-Control-Request-Private-Network") == "true") answer.Headers.Add("Access-Control-Allow-Private-Network: true");
            return answer;
        }

        /// <summary>Only POST can print, because every web page can cause a GET, for example with a picture.</summary>
        private static void CheckAddress(HttpRequest request)
        {
            bool isPost = request.Path == "/print" || request.Path == "/preview";
            if (!isPost && request.Path != "/" && request.Path != "/printers")
                throw new HttpException(404, "There is nothing at this address. Use GET /, GET /printers, POST /print or POST /preview.");
            if (isPost && request.Method != "POST") throw new HttpException(405, $"Use POST for {request.Path}.", "Allow: POST, OPTIONS");
            if (!isPost && request.Method != "GET" && request.Method != "HEAD") throw new HttpException(405, $"Use GET for {request.Path}.", "Allow: GET, HEAD, OPTIONS");
        }

        private async Task<HttpResponse> AnswerAsync(HttpRequest request, CancellationToken stop)
        {
            switch (request.Path)
            {
                case "/print": return await PrintAsync(request, stop);
                case "/preview": return await PreviewAsync(request);
                case "/printers": return await ListPrintersAsync();
                default: return HttpResponse.FromJson($"{{\"name\":\"PrintHTML\",\"version\":\"{typeof(PrintApi).Assembly.GetName().Version!.ToString(3)}\"}}");
            }
        }

        private async Task<HttpResponse> PrintAsync(HttpRequest request, CancellationToken stop)
        {
            PrintOptions defaults = _options.Defaults; // The user can choose others at any time.
            string? printer = defaults.PrinterName, error = null;
            try
            {
                var job = new PrintRequest(request, defaults);
                printer = job.Options.PrinterName;
                CheckPrinter(printer, defaults);
                await _printers.PrintAsync(job.Content, job.Options, stop);
                return HttpResponse.FromJson("{\"ok\":true}");
            }
            catch (OperationCanceledException)
            {
                error = "The print service was stopped before the receipt was printed. Start it again, then send the receipt again.";
                throw new HttpException(503, error);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                throw;
            }
            finally
            {
                try
                {
                    _finished(new PrintServerJob(printer ?? "", error));
                }
                catch (Exception)
                {
                    // Whatever happens there, the client has to know that the receipt is printed. Otherwise it would send it again.
                }
            }
        }

        private async Task<HttpResponse> PreviewAsync(HttpRequest request)
        {
            PrintOptions defaults = _options.Defaults;
            var job = new PrintRequest(request, defaults);
            CheckPrinter(job.Options.PrinterName, defaults);
            byte[] picture = new byte[0];
            await AsyncPrintTask.RunAsync(() => { picture = _printers.RenderPng(job.Content, job.Options); });
            return new HttpResponse(200, "image/png", picture);
        }

        private async Task<HttpResponse> ListPrintersAsync()
        {
            string? standard = OwnPrinter(_options.Defaults) ?? PrinterInfo.GetDefaultPrinterName();
            var names = new List<string>();
            try
            {
                PrinterInfo.ResetCache();
                names.AddRange(PrinterInfo.GetPrinterNames());
            }
            catch (PrintException) when (standard != null)
            {
                // A network printer works without the Windows spooler.
            }
            if (standard != null && !names.Contains(standard, StringComparer.OrdinalIgnoreCase)) names.Insert(0, standard);

            // All at once, because a printer that is switched off needs some seconds for its answer.
            string[] printers = await Task.WhenAll(names.Select(name => Task.Run(() =>
            {
                PrinterStatus status = PrinterInfo.GetStatus(name);
                return "{\"name\":" + Json.Quote(name)
                    + ",\"default\":" + (name.Equals(standard, StringComparison.OrdinalIgnoreCase) ? "true" : "false")
                    + ",\"ready\":" + (status.IsReady ? "true" : "false")
                    + ",\"status\":" + Json.Quote(status.Text) + "}";
            })));
            return HttpResponse.FromJson("[" + string.Join(",", printers) + "]");
        }

        /// <summary>
        /// Allows the printer the service was started with and the installed ones. Nobody may use this computer to connect to other addresses.
        /// </summary>
        private static void CheckPrinter(string? name, PrintOptions defaults)
        {
            if (string.IsNullOrWhiteSpace(name) || name!.Trim().Equals(OwnPrinter(defaults), StringComparison.OrdinalIgnoreCase)) return;
            bool IsInstalled() => PrinterInfo.GetPrinterNames().Contains(name.Trim(), StringComparer.OrdinalIgnoreCase);
            if (IsInstalled()) return;
            PrinterInfo.ResetCache(); // It may be new.
            if (!IsInstalled())
                throw new HttpException(400, $"There is no printer {name} on this computer. GET /printers lists the names. "
                    + "A network printer has to be named when the service is started.");
        }
    }
}
