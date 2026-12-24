using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using PrintHTML.Core.Helpers;
using PrintHTML.Core.Services;
using Xunit;

namespace PrintHTML.Tests
{
    /// <summary>The first tests start PrintHTML.exe like another program does, the others run the same code without a process.</summary>
    public sealed class CliTests : IDisposable
    {
        private const string Template = "<picture w:200>logo.png\n<C>{{shop}}\n<L>Ürün<R>Tutar\n{{#each items}}\n<L>{{name}}<R>{{price:N2}}\n{{/each}}";
        private const string Data = "{\"shop\":\"IĞDIR \\\"ŞEKERCİSİ\\\"\",\"items\":[{\"name\":\"Çay\",\"price\":5},{\"name\":\"Su\",\"price\":1.5}]}";
        private const string Receipt = "<picture w:200>logo.png\n<C>IĞDIR &quot;ŞEKERCİSİ&quot;\n<L>Ürün<R>Tutar\n<L>Çay<R>5,00\n<L>Su<R>1,50";

        private static readonly string Program = Path.Combine(AppContext.BaseDirectory, "PrintHTML.exe");

        private readonly PrinterService _service = new PrinterService();
        private readonly string _folder;
        private readonly string _file;

        public CliTests()
        {
            string folder = Path.Combine(Path.GetTempPath(), "PrintHTML " + Guid.NewGuid().ToString("N"));
            try
            {
                _folder = Directory.CreateDirectory(folder + " Şube ğıİ").FullName;
            }
            catch (IOException)
            {
                _folder = Directory.CreateDirectory(folder).FullName; // Wine stores these letters only in a UTF-8 environment
            }
            File.WriteAllBytes(Path.Combine(_folder, "logo.png"), _service.RenderPng("LOGO"));
            _file = Save("receipt 1.html", Template);
        }

        public void Dispose() => Directory.Delete(_folder, true);

        // The program

        [Fact]
        public void A_file_is_printed_without_a_word()
        {
            using (var printer = new FakePrinter())
            {
                // The program runs in another folder, so the picture can only be found next to the file.
                Assert.Equal((0, "", ""), Start(_file, "--printer", printer.Address, "-d", Save("order 5.json", Data), "--copies", "2", "--cut", "--culture", "tr-TR"));

                var received = new EscPosReader(printer.NextJob());
                Assert.Equal(new[] { "init", "picture", "cut", "picture", "cut" }, received.Commands);
                Assert.Equal(new EscPosReader(_service.RenderEscPos(Receipt, Options())).Pictures[0].Data, received.Pictures[0].Data);
            }
        }

        [Fact]
        public void Standard_input_is_printed_into_a_file_with_the_pictures_of_the_current_folder()
        {
            Assert.Equal((0, "", ""), Start(Program, _folder, Encoding.UTF8.GetBytes(Template), "-", "--output", "out 1.bin", "--data", Data, "--culture=tr-TR", "--width", "57,5"));

            PrintOptions options = Options();
            options.PaperWidth = 57.5;
            Assert.Equal(_service.RenderEscPos(Receipt, options), File.ReadAllBytes(Path.Combine(_folder, "out 1.bin")));
        }

        [Fact]
        public void The_extension_of_the_output_file_chooses_the_format_and_an_existing_file_is_replaced()
        {
            string picture = Save("a.PNG", "old"), commands = Path.Combine(_folder, "a.prn"), data = Save("data.json", Data);
            // Batch files easily add a blank at the end, which Windows ignores in the names of files.
            Assert.Equal((0, "", ""), Start(_file, "--data", data, "--culture", "tr-TR", "--output", picture + " "));
            Assert.Equal((0, ""), Run(_file, "--data", data, "--culture", "tr-TR", "--output", commands));

            Assert.Equal(_service.RenderPng(Receipt, Options()), File.ReadAllBytes(picture));
            Assert.Equal(_service.RenderEscPos(Receipt, Options()), File.ReadAllBytes(commands));
            Assert.Equal(5, Directory.GetFileSystemEntries(_folder).Length); // no temporary files
        }

        [Fact]
        public void Answers_go_to_standard_output()
        {
            Assert.Equal((0, CommandLine.Usage + Environment.NewLine, ""), Start("--help"));

            (int exitCode, string version, string error) = Start("--version");
            Assert.Equal((0, ""), (exitCode, error));
            Assert.Matches(@"^\d+\.\d+\.\d+\r\n$", version);
            Assert.StartsWith(version.Trim(), FileVersionInfo.GetVersionInfo(Program).FileVersion);
        }

        [Fact]
        public void Mistakes_and_failures_go_to_standard_error_and_have_their_own_exit_code()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            (int ExitCode, string Output, string Error) noFile, noOption, noService, noPrinter;
            try
            {
                noFile = Start("Şube ğıİ 漢字.html");
                noOption = Start(_file, "--prnter", "Kitchen");
                noService = Start("--serve", port.ToString(CultureInfo.InvariantCulture));
            }
            finally
            {
                listener.Stop();
            }
            noPrinter = Start(_file, "--printer", "tcp://127.0.0.1:" + port);

            Assert.Equal((2, ""), (noFile.ExitCode, noFile.Output));
            Assert.StartsWith("The file 'Şube ğıİ 漢字.html' was not found.", noFile.Error);
            Assert.Equal((2, "", "There is no option --prnter. PrintHTML --help shows all options." + Environment.NewLine), noOption);
            Assert.Equal((1, ""), (noService.ExitCode, noService.Output)); // the port is in use
            Assert.NotEqual("", noService.Error);
            Assert.Equal((1, "", $"Printer 127.0.0.1:{port} cannot be reached." + Environment.NewLine), noPrinter);
        }

        [Fact]
        public void An_unexpected_error_ends_a_command_with_one_line_and_without_a_dialog()
        {
            // Somebody copies only the program. Without its library it fails before it has read the command line.
            foreach (string file in Directory.GetFiles(AppContext.BaseDirectory).Where(file => Regex.IsMatch(file, @"\\PrintHTML\.(exe|exe\.config|dll|runtimeconfig\.json)$")))
                File.Copy(file, Path.Combine(_folder, Path.GetFileName(file)));

            (int exitCode, string output, string error) = Start(Path.Combine(_folder, "PrintHTML.exe"), _folder, new byte[0], "--version");
            Assert.Equal((1, ""), (exitCode, output));
            Assert.Single(Lines(error));
        }

        // The same without a process

        [Fact]
        public void The_window_gets_the_data_and_the_folder_of_the_file()
        {
            string name = Guid.NewGuid().ToString("N") + ".html";
            File.WriteAllText(name, "x");
            try
            {
                CommandLine? started = null;
                CommandLine line = CommandLine.Parse(new[] { name, "--preview", "--data", Save("data.json", Data) });
                Assert.Equal(0, Cli.Run(line, desktop => started = desktop, out _));
                Assert.Same(line, started);
                Assert.Equal(Data, line.Options.Data);
                Assert.Equal(Environment.CurrentDirectory, line.Options.BaseDirectory); // not "", because the current folder may change
            }
            finally
            {
                File.Delete(name);
            }
        }

        [Fact]
        public void Placeholders_work_without_data()
        {
            string picture = Path.Combine(_folder, "a.png");
            Assert.Equal((0, ""), Run(Save("now.html", "{{now:yyyy}}|{{name}}|"), "--output", picture));
            Assert.Equal(_service.RenderPng(DateTime.Now.ToString("yyyy", CultureInfo.CurrentCulture) + "||"), File.ReadAllBytes(picture));
        }

        [Theory]
        [InlineData("no such file.html")]
        [InlineData("no such file.html", "--preview")]
        [InlineData("receipt 1.html", "--data", "no such file.json")]
        [InlineData("receipt 1.html", "--data", "no such file.json", "--preview")]
        public void A_missing_file_is_a_mistake_and_nothing_is_started(params string[] args)
        {
            (int exitCode, string message) = Run(args.Select(arg => Regex.IsMatch(arg, "html$|json$") ? Path.Combine(_folder, arg) : arg).ToArray());
            Assert.Equal(2, exitCode);
            Assert.Contains("no such file", message);
        }

        [Fact]
        public void Every_other_failure_gives_exit_code_1_and_the_reason()
        {
            Assert.Equal((1, "no desktop"), Run("--serve"));
            Assert.Equal((1, "no desktop"), Run(_file, "--preview"));
            Assert.Equal((1, "no desktop"), Run());

            (int exitCode, string message) = Run(_file, "--data", "{\"items\": [}", "--output", Path.Combine(_folder, "a.png"));
            Assert.Equal(1, exitCode);
            Assert.Contains("line 1, column 12", message);

            string empty = Save("empty.json", "\r\n");
            Assert.Equal((1, $"The file '{empty}' is empty."), Run(_file, "--data", empty, "--output", Path.Combine(_folder, "a.png")));
            Assert.Equal((1, "no desktop"), Run(_file, "--data", empty, "--preview")); // the values can be written in the window

            (exitCode, message) = Run(_file, "--output", Path.Combine(_folder, "no such folder", "a.png"));
            Assert.Equal(1, exitCode);
            Assert.Contains("a.png' cannot be written", message);
        }

        [Fact]
        public void The_printers_are_listed_with_the_default_printer_first()
        {
            Assert.Equal(new[] { "Şube", "Bar", "Kitchen" }, Cli.DefaultFirst(new[] { "Bar", "Kitchen", "Şube" }, "ŞUBE"));
            Assert.Equal(new[] { "Bar", "Kitchen" }, Cli.DefaultFirst(new[] { "Bar", "Kitchen" }, null));

            (int exitCode, string message) = Run("--list-printers");
            if (exitCode == 0) Assert.Equal(PrinterInfo.GetPrinterNames().OrderBy(name => name), Lines(message).OrderBy(name => name));
            else Assert.Contains("spooler", message); // it is stopped on this computer
        }

        private static IEnumerable<string> Lines(string text) => text.Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries);

        /// <summary>The options that turn <see cref="Receipt"/> into what the program makes of <see cref="Template"/> and <see cref="Data"/>.</summary>
        private PrintOptions Options() => new PrintOptions { BaseDirectory = _folder, Culture = CultureInfo.GetCultureInfo("tr-TR") };

        private string Save(string name, string text)
        {
            string path = Path.Combine(_folder, name);
            File.WriteAllText(path, text);
            return path;
        }

        /// <summary>Runs the command here. The window and the service cannot be started.</summary>
        private static (int ExitCode, string Message) Run(params string[] args)
        {
            int exitCode = Cli.Run(CommandLine.Parse(args), line => throw new InvalidOperationException("no desktop"), out string message);
            return (exitCode, message);
        }

        private static (int ExitCode, string Output, string Error) Start(params string[] args) => Start(Program, AppContext.BaseDirectory, new byte[0], args);

        private static (int ExitCode, string Output, string Error) Start(string program, string currentFolder, byte[] input, params string[] args)
        {
            var start = new ProcessStartInfo(program, string.Join(" ", args.Select(Quote)))
            {
                WorkingDirectory = currentFolder, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            using (Process process = Process.Start(start)!)
            {
                Task<string> output = ReadAsync(process.StandardOutput), error = ReadAsync(process.StandardError);
                using (Stream stream = process.StandardInput.BaseStream) stream.Write(input, 0, input.Length);
                if (!process.WaitForExit(60000))
                {
                    process.Kill();
                    throw new TimeoutException("The program does not end: " + start.Arguments);
                }
                return (process.ExitCode, output.Result, error.Result);
            }
        }

        /// <summary>The text has to be UTF-8 without a byte order mark, which would still be there in the result.</summary>
        private static async Task<string> ReadAsync(StreamReader reader)
        {
            var bytes = new MemoryStream();
            await reader.BaseStream.CopyToAsync(bytes);
            return Encoding.UTF8.GetString(bytes.ToArray());
        }

        /// <summary>Backslashes in front of a quote have to be doubled, all others not.</summary>
        private static string Quote(string arg) => "\"" + Regex.Replace(Regex.Replace(arg, "(\\\\*)\"", "$1$1\\\""), @"(\\+)$", "$1$1") + "\"";
    }
}
