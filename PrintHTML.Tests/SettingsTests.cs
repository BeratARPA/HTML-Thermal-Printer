using System;
using System.IO;
using PrintHTML.Core.Services;
using Xunit;

namespace PrintHTML.Tests
{
    public sealed class SettingsTests : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "PrintHTML " + Guid.NewGuid());

        private string FilePath => Path.Combine(_folder, "settings.json");

        public void Dispose()
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        [Fact]
        public void Everything_is_still_there_after_a_restart()
        {
            Settings settings = Settings.Load(FilePath); // neither the file nor the folder exists
            Assert.Equal("", settings.Printer);
            Assert.Null(settings.Receipt);
            Assert.Equal(1, settings.Zoom);

            settings.Printer = @"\\SUNUCU\Mutfak ""1"" ğüşıöç";
            settings.Paper = "57,5";
            settings.Characters = "33";
            settings.EscPos = settings.Cut = settings.Maximized = true;
            settings.Receipt = "<L>Çay<R>10,00\r\n\t\"₺\" 😀";
            settings.Data = "{ \"a\": 1 }";
            settings.ReceiptFile = @"C:\Fişler\a.html";
            settings.DataFile = @"C:\Fişler\a.json";
            settings.Width = 1000.5;
            settings.Height = 700;
            settings.Zoom = 1.25;
            settings.ServicePort = 8080;
            settings.ServiceOrigins.Add("https://pos.example.com");
            settings.ServiceToken = "s3cret";
            settings.Save();
            settings.Save(); // the second time the file exists already

            Settings read = Settings.Load(FilePath);
            Assert.Equal(settings.Printer, read.Printer);
            Assert.Equal(settings.Paper, read.Paper);
            Assert.Equal(settings.Characters, read.Characters);
            Assert.True(read.EscPos && read.Cut && read.Maximized);
            Assert.Equal(settings.Receipt, read.Receipt);
            Assert.Equal(settings.Data, read.Data);
            Assert.Equal(settings.ReceiptFile, read.ReceiptFile);
            Assert.Equal(settings.DataFile, read.DataFile);
            Assert.Equal((1000.5, 700, 1.25), (read.Width, read.Height, read.Zoom));
            Assert.Equal(8080, read.ServicePort);
            Assert.Equal(new[] { "https://pos.example.com" }, read.ServiceOrigins);
            Assert.Equal("s3cret", read.ServiceToken);
            Assert.Equal(new[] { FilePath }, Directory.GetFiles(_folder));
        }

        [Fact]
        public void The_service_takes_from_the_window_what_the_command_line_does_not_say()
        {
            Settings settings = Settings.Load(FilePath);
            settings.Printer = "Bar";
            settings.Paper = "57,5";
            settings.Characters = "33";
            settings.EscPos = settings.Cut = true;
            settings.ServicePort = 8080;
            settings.ServiceToken = "s3cret";
            settings.ServiceOrigins.Add("https://pos.example.com");

            PrintServerOptions service = Complete("--serve");
            Assert.Equal((8080, "s3cret"), (service.Port, service.Token));
            Assert.Equal(new[] { "https://pos.example.com" }, service.AllowedOrigins);
            Assert.Equal(("Bar", 57.5, 33, PrintMode.EscPos, true), Describe(service.Defaults));

            // Paper and so on belong to the printer of the window, not to another one.
            service = Complete("--serve", "9123", "--printer", "Kitchen", "--token", "other", "--allow", "*");
            Assert.Equal((9123, "other"), (service.Port, service.Token));
            Assert.Equal(new[] { "*" }, service.AllowedOrigins);
            Assert.Equal(("Kitchen", 0, 0, PrintMode.Driver, false), Describe(service.Defaults));

            Assert.Equal(("Bar", 80, 33, PrintMode.EscPos, true), Describe(Complete("--serve", "--width", "80").Defaults));

            PrintServerOptions Complete(params string[] args)
            {
                CommandLine line = CommandLine.Parse(args);
                Assert.Null(line.Error);
                settings.Complete(line);
                return line.Server;
            }

            (string?, double, int, PrintMode, bool) Describe(PrintOptions options)
                => (options.PrinterName, options.PaperWidth, options.CharactersPerLine, options.Mode, options.CutPaper);
        }

        [Fact]
        public void Without_saved_settings_the_service_starts_with_the_usual_ones()
        {
            CommandLine line = CommandLine.Parse(new[] { "--serve" });
            Settings.Load(FilePath).Complete(line);
            Assert.Equal((PrintServerOptions.DefaultPort, null), (line.Server.Port, line.Server.Token));
            Assert.Empty(line.Server.AllowedOrigins);
            Assert.Equal((null, 0, 0), (line.Options.PrinterName, line.Options.PaperWidth, line.Options.CharactersPerLine));
        }

        [Theory]
        [InlineData("")]
        [InlineData("{ \"printer\": \"half wri")]
        [InlineData("[1, 2]")]
        [InlineData("{ \"printer\": 5, \"escpos\": \"yes\", \"zoom\": -3, \"servicePort\": 1e9, \"serviceOrigins\": [1, null], \"receipt\": {} }")]
        public void A_damaged_file_does_not_stop_the_program(string content)
        {
            Directory.CreateDirectory(_folder);
            File.WriteAllText(FilePath, content);
            Settings settings = Settings.Load(FilePath);
            Assert.Equal("", settings.Printer);
            Assert.False(settings.EscPos);
            Assert.InRange(settings.Zoom, 0.5, 3);
            Assert.InRange(settings.ServicePort, 1, 65535);
            Assert.Empty(settings.ServiceOrigins);
            Assert.Null(settings.Receipt);
        }

        [Fact]
        public void A_place_that_cannot_be_written_does_not_stop_the_program()
        {
            Directory.CreateDirectory(FilePath); // a folder where the file belongs
            Settings settings = Settings.Load(FilePath);
            settings.Save();
            Assert.True(Directory.Exists(FilePath));
        }
    }
}
