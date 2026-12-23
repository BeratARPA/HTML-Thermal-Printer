using System;
using System.Linq;
using System.Text.RegularExpressions;
using PrintHTML.Core.Services;
using Xunit;

namespace PrintHTML.Tests
{
    public class CommandLineTests
    {
        [Fact]
        public void Without_arguments_the_window_opens() => Assert.Equal(CommandKind.OpenWindow, Read().Kind);

        [Theory]
        [InlineData("receipt.html")]
        [InlineData(@"C:\My receipts\fiş (1).html")]
        [InlineData("/receipts/today")]
        [InlineData("-")]
        public void A_file_alone_is_printed(string file)
        {
            CommandLine line = Read(file);
            Assert.Equal(CommandKind.Print, line.Kind);
            Assert.Equal(file, line.File);
            Assert.Null(line.OutputFile);
            Assert.Equal(1, line.Options.Copies);
        }

        [Theory]
        [InlineData("receipt.html", "--printer", "Kasa Yazıcısı", "--data", "{}", "--width", "58", "--chars", "32", "--copies", "2", "--escpos", "--dpi", "180",
            "--cut", "--drawer", "--culture", "tr-TR")]
        [InlineData("--culture=tr-TR", "--drawer", "--cut", "--dpi=180", "--escpos", "--copies=2", "--chars=32", "--width=58", "--data={}",
            "--printer=Kasa Yazıcısı", "receipt.html")]
        [InlineData("-p", "Kasa Yazıcısı", "-d", "{}", "-w", "58", "receipt.html", "-c", "32", "-n", "2", "--escpos", "--dpi", "180", "--cut", "--drawer",
            "--culture", "tr-TR")]
        [InlineData("-P=Kasa Yazıcısı", "-D={}", "--WIDTH", "58", "--Chars", "32", "-N", "2", "--EscPos", "--DPI", "180", "--CUT", "--Drawer",
            "--CULTURE", "TR-tr", "receipt.html")]
        public void Every_way_to_write_the_options_works(params string[] args)
        {
            CommandLine line = Read(args);
            Assert.Equal(CommandKind.Print, line.Kind);
            Assert.Equal("receipt.html", line.File);

            PrintOptions options = line.Options;
            Assert.Equal("Kasa Yazıcısı", options.PrinterName);
            Assert.Equal("{}", options.Data);
            Assert.Equal(58, options.PaperWidth);
            Assert.Equal(32, options.CharactersPerLine);
            Assert.Equal(2, options.Copies);
            Assert.Equal(PrintMode.EscPos, options.Mode);
            Assert.Equal(180, options.Dpi);
            Assert.True(options.CutPaper);
            Assert.True(options.OpenCashDrawer);
            Assert.Equal("tr-TR", options.Culture?.Name);
        }

        [Fact]
        public void The_output_file_may_contain_an_equals_sign_and_blanks()
        {
            Assert.Equal(@"C:\out\a = b.png", Read("receipt.html", "-o", @"C:\out\a = b.png").OutputFile);
            Assert.Equal(@"C:\out\a = b.png", Read(@"--output=C:\out\a = b.png", "receipt.html").OutputFile);
        }

        [Theory]
        [InlineData(@"{""total"": 5}", true)]
        [InlineData("\r\n\t [1, 2]", true)]
        [InlineData("order.json", false)]
        [InlineData(@"C:\orders\{1}.json", false)]
        [InlineData("5", false)]
        public void Data_is_JSON_or_the_name_of_a_file(string data, bool isJson)
        {
            CommandLine line = Read("receipt.html", "--data", data);
            Assert.Equal(isJson ? data : null, line.Options.Data);
            Assert.Equal(isJson ? null : data, line.DataFile);

            CommandLine corrected = Read("receipt.html", "--data", isJson ? "other.json" : "{}", "--data", data);
            Assert.Equal(line.Options.Data, corrected.Options.Data);
            Assert.Equal(line.DataFile, corrected.DataFile);
        }

        [Fact]
        public void The_preview_and_the_service_use_the_print_options()
        {
            CommandLine preview = Read("receipt.html", "--preview", "--printer", "Kitchen", "--data", "{}");
            Assert.Equal(CommandKind.Preview, preview.Kind);
            Assert.Equal("receipt.html", preview.File);
            Assert.Equal("Kitchen", preview.Options.PrinterName);

            CommandLine service = Read("--serve", "--printer", "Kitchen", "--token", "-secret=1", "--allow", "*");
            Assert.Equal(CommandKind.Serve, service.Kind);
            Assert.Equal("Kitchen", service.Server.Defaults.PrinterName);
            Assert.Equal("-secret=1", service.Server.Token);
            Assert.Equal(new[] { "*" }, service.Server.AllowedOrigins);
        }

        [Theory]
        [InlineData(9123, "--serve")]
        [InlineData(9123, "--serve", "--cut")]
        [InlineData(9200, "--serve", "9200", "--cut")]
        [InlineData(9200, "--cut", "--serve=9200")]
        [InlineData(0, "--serve", "0")]
        public void The_port_of_the_service_is_optional(int port, params string[] args) => Assert.Equal(port, Read(args).Server.Port);

        [Theory]
        [InlineData("https://pos.example.com", "https://pos.example.com")]
        [InlineData("https://POS.example.com:443/sales/index.html?table=5", "https://pos.example.com")]
        [InlineData("http://192.168.1.20:8080/", "http://192.168.1.20:8080")]
        [InlineData("http://[fe80::1]:3000", "http://[fe80::1]:3000")]
        [InlineData("https://şube.example.com", "https://xn--ube-rza.example.com")]
        [InlineData("chrome-extension://abcdefghijklmnop/print.html", "chrome-extension://abcdefghijklmnop")]
        public void Allowed_pages_are_kept_the_way_a_browser_names_them(string page, string origin)
            => Assert.Equal(new[] { "*", origin }, Read("--serve", "--allow", "*", "--allow", page).Server.AllowedOrigins);

        [Theory]
        [InlineData(nameof(CommandKind.ListPrinters), "--list-printers")]
        [InlineData(nameof(CommandKind.Version), "--Version")]
        [InlineData(nameof(CommandKind.Help), "/?")]
        [InlineData(nameof(CommandKind.Help), "--HELP")]
        [InlineData(nameof(CommandKind.Help), "receipt.html", "--copies", "many", "--unknown", "--help")]
        public void The_other_commands_need_nothing_else_and_help_is_always_given(string kind, params string[] args)
            => Assert.Equal(kind, Read(args).Kind.ToString());

        [Theory]
        [InlineData("tr")]
        [InlineData("TR-tr")]
        [InlineData("az-Latn-AZ")]
        [InlineData("zh-CN")] // modern Windows has it on its list of languages only as zh-Hans-CN
        public void Every_language_of_Windows_is_known(string name) => Assert.Equal(name, Read("receipt.html", "--culture", name).Options.Culture?.Name, ignoreCase: true);

        [Theory]
        [InlineData("en-US")]
        [InlineData("tr-TR")]
        public void The_paper_width_takes_a_point_or_a_comma_in_every_language(string culture)
        {
            Assert.Equal(57.5, Sta.Run(() => Read("receipt.html", "--width", "57.5"), culture).Options.PaperWidth);
            Assert.Equal(57.5, Sta.Run(() => Read("receipt.html", "--width", "57,5"), culture).Options.PaperWidth);
        }

        [Theory]
        [InlineData("--width", "wide")]
        [InlineData("--width", "19")]
        [InlineData("--width", "401")]
        [InlineData("--width", "NaN")]
        [InlineData("--width", "1.000,5")]
        [InlineData("--width", "-80")]
        [InlineData("--chars", "0")]
        [InlineData("--chars", "32,5")]
        [InlineData("--copies", "0")]
        [InlineData("--copies", "-1")]
        [InlineData("--copies", "1001")]
        [InlineData("--copies", "1.000")] // a thousand for some, one for others
        [InlineData("--copies", "99999999999")]
        [InlineData("--copies", "\u0663")] // an Arabic 3
        [InlineData("--dpi", "50")]
        [InlineData("--serve", "65536")]
        [InlineData("--serve", "receipt.html")]
        [InlineData("--culture", "turkish")]
        [InlineData("--culture", "tr-TRR")]
        [InlineData("--culture", "en_GB")] // modern .NET would take it for English with American dates
        [InlineData("--allow", "pos.example.com")]
        [InlineData("--allow", "file:///C:/page.html")]
        [InlineData("--allow", "null")]
        [InlineData("--allow", "https://\u200Bş\u0378.example.com")] // invisible and unknown characters come along with copied addresses
        public void A_value_that_cannot_be_right_is_named_with_its_option(string option, string value)
        {
            string command = option == "--allow" ? "--serve" : "receipt.html";
            foreach (string[] args in new[] { new[] { option, value }, new[] { option + "=" + value } })
            {
                string? error = CommandLine.Parse(option == "--serve" ? args : args.Prepend(command).ToArray()).Error;
                Assert.StartsWith(option + " needs ", error);
                Assert.EndsWith($", not '{value}'.", error);
            }
        }

        [Theory]
        [InlineData("--printer needs a value: --printer <name>", "receipt.html", "--printer")]
        [InlineData("--printer needs a value: --printer <name>", "receipt.html", "-p", "--cut")]
        [InlineData("--printer needs a value: --printer <name>", "receipt.html", "--printer", "-n", "2")]
        [InlineData("--printer needs a value: --printer <name>", "receipt.html", "--printer", "-n=2")]
        [InlineData("--printer needs a value: --printer <name>", "receipt.html", "--printer=")]
        [InlineData("--printer needs a value: --printer <name>", "receipt.html", "--printer", "")] // an empty variable in a batch file
        [InlineData("--data needs a value: --data <file | json>", "receipt.html", "--data", "--data", "{}")]
        [InlineData("--cut takes no value.", "receipt.html", "--cut=no")]
        [InlineData("--preview takes no value.", "receipt.html", "--preview=1")]
        [InlineData("--help takes no value.", "--help=copies")]
        [InlineData("There is no option --prnter. PrintHTML --help shows all options.", "receipt.html", "--prnter=Kitchen")]
        [InlineData("There is no option -x. PrintHTML --help shows all options.", "receipt.html", "-x")]
        [InlineData("Name one file only, not 'My' and 'receipt.html'. A name with blanks needs quotes, and an option starts with a dash.", "My", "receipt.html")]
        [InlineData("The name of the file is missing. PrintHTML --help shows how to call the program.", "--printer", "Kitchen")]
        [InlineData("The name of the file is missing. PrintHTML --help shows how to call the program.", "")]
        [InlineData("The name of the file is missing. PrintHTML --help shows how to call the program.", "--preview")]
        [InlineData("The window cannot open standard input. Name a file.", "-", "--preview")]
        public void A_mistake_is_explained(string error, params string[] args) => Assert.Equal(error, CommandLine.Parse(args).Error);

        [Theory]
        [InlineData("--allow only works together with --serve.", "receipt.html", "--allow", "https://pos.example.com")]
        [InlineData("--token only works together with --serve.", "--token", "secret")]
        [InlineData("--token cannot be used together with --preview.", "receipt.html", "--preview", "--token", "secret")]
        [InlineData("--output cannot be used together with --preview.", "receipt.html", "--output", "a.png", "--preview")]
        [InlineData("--output cannot be used together with --serve.", "--serve", "--output", "a.png")]
        [InlineData("--data cannot be used together with --serve.", "--data", "{}", "--serve")]
        [InlineData("'receipt.html' cannot be used together with --serve.", "receipt.html", "--serve")]
        [InlineData("'receipt.html' cannot be used together with --list-printers.", "--list-printers", "receipt.html")]
        [InlineData("--copies cannot be used together with --version.", "--copies", "2", "--version")]
        [InlineData("--serve cannot be used together with --preview.", "--serve", "--preview")]
        [InlineData("--output writes one copy, so --copies cannot be used with it.", "receipt.html", "--copies", "2", "--output", "a.bin")]
        public void What_does_not_fit_together_is_refused_in_any_order(string error, params string[] args) => Assert.Equal(error, CommandLine.Parse(args).Error);

        [Fact]
        public void One_copy_fits_together_with_an_output_file() => Assert.Equal("a.png", Read("receipt.html", "--copies", "1", "--output", "a.png").OutputFile);

        [Fact]
        public void The_first_mistake_is_reported_and_the_command_is_known_nevertheless()
        {
            CommandLine line = CommandLine.Parse(new[] { "--prot", "9200", "--width", "wide", "--serve" });
            Assert.Equal("There is no option --prot. PrintHTML --help shows all options.", line.Error);
            Assert.Equal(CommandKind.Serve, line.Kind);
        }

        [Fact]
        public void The_help_names_only_options_that_exist()
        {
            string[] names = Regex.Matches(CommandLine.Usage, @"(?<![\w-])--?[a-z][a-z-]*").Cast<Match>().Select(match => match.Value).Distinct().ToArray();
            Assert.Contains("--list-printers", names);
            Assert.Contains("-o", names);
            Assert.Contains("--token", names);
            foreach (string name in names) Assert.DoesNotContain("There is no option", CommandLine.Parse(new[] { name, "1" }).Error ?? "");
        }

        private static CommandLine Read(params string[] args)
        {
            CommandLine line = CommandLine.Parse(args);
            Assert.Null(line.Error);
            return line;
        }
    }
}
