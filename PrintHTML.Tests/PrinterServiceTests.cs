using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PrintHTML.Core.Printing;
using PrintHTML.Core.Services;
using PrintHTML.Core.Templates;
using Xunit;

namespace PrintHTML.Tests
{
    public class PrinterServiceTests
    {
        private const double Mm = 96 / 25.4;
        private readonly PrinterService _service = new PrinterService();

        [Fact]
        public async Task Null_content_is_a_mistake_of_the_caller()
        {
            Assert.Throws<ArgumentNullException>(() => _service.Print(null!));
            Assert.Throws<ArgumentNullException>(() => _service.DoPrint(null!, "printer"));
            Assert.Throws<ArgumentNullException>(() => _service.CreatePreview(null!));
            Assert.Throws<ArgumentNullException>(() => _service.GeneratePreview(null!));
            Assert.Throws<ArgumentNullException>(() => _service.RenderPng(null!));
            Assert.Throws<ArgumentNullException>(() => _service.RenderEscPos(null!));
            await Assert.ThrowsAsync<ArgumentNullException>(() => _service.PrintAsync(null!));
        }

        [Theory]
        [InlineData(PrintMode.Driver)]
        [InlineData(PrintMode.EscPos)]
        public void An_unknown_printer_is_named_in_the_error(PrintMode mode)
        {
            PrinterInfoTests.NeedsSpooler();
            const string name = "PrintHTML test, no such printer";
            Assert.Contains(name, Assert.Throws<PrintException>(() => _service.Print("x", new PrintOptions { PrinterName = name, Mode = mode })).Message);
        }

        [Theory]
        [InlineData(null)]
        [InlineData(" ")]
        public void The_old_method_never_prints_on_a_printer_that_was_not_named(string? printer)
            => Assert.Equal("No printer is named.", Assert.Throws<PrintException>(() => _service.DoPrint("x", printer!)).Message);

        [Fact]
        public void Options_that_cannot_work_are_refused()
        {
            foreach (PrintOptions options in new[]
            {
                new PrintOptions { PaperWidth = 5000 }, new PrintOptions { PaperWidth = -80 }, new PrintOptions { PaperWidth = double.NaN },
                new PrintOptions { Dpi = 100000 }, new PrintOptions { Copies = 1000000 }
            })
            {
                Assert.Throws<PrintException>(() => _service.RenderEscPos("x", options));
            }
        }

        [Theory]
        [InlineData(0, 0, 576)]
        [InlineData(80, 0, 576)]
        [InlineData(58, 0, 384)]
        [InlineData(80, 180, 512)]
        public void The_picture_is_as_wide_as_the_print_head(double paperWidth, int dpi, int dots)
        {
            var options = new PrintOptions { PaperWidth = paperWidth, Dpi = dpi };
            Assert.Equal(dots, Assert.Single(Read("Total 5,00", options).Pictures).Width);
        }

        [Fact]
        public void The_characters_per_line_fill_the_line_exactly()
        {
            foreach (int characters in new[] { 32, 42, 48, 64 })
            {
                var options = new PrintOptions { CharactersPerLine = characters };
                int oneLine = Read("x", options).Pictures[0].Height;
                Assert.InRange(Read(new string('x', characters), options).Pictures[0].Height, oneLine - 2, oneLine + 2);
                Assert.True(Read(new string('x', characters + 1), options).Pictures[0].Height > oneLine * 1.5);
            }
        }

        [Fact]
        public void Without_a_cut_the_last_line_is_fed_past_the_tear_bar()
        {
            Assert.Equal(new[] { "init", "picture", "feed" }, Read("text").Commands);
            Assert.Equal(new[] { "init", "picture", "cut" }, Read("text", new PrintOptions { CutPaper = true }).Commands);
        }

        [Fact]
        public void A_cut_in_the_content_starts_a_new_receipt_and_the_last_one_is_cut_once()
        {
            Assert.Equal(new[] { "init", "picture", "cut", "picture", "feed" }, Read("one\n<CUT>\ntwo").Commands);
            Assert.Equal(new[] { "init", "picture", "cut" }, Read("one\n<CUT>", new PrintOptions { CutPaper = true }).Commands);
        }

        [Fact]
        public void The_drawer_opens_before_anything_is_printed()
        {
            Assert.Equal(new[] { "init", "drawer 2", "picture", "feed" }, Read("text\n<CASHDRAWER:2>").Commands);
            Assert.Equal(new[] { "init", "drawer 1", "picture", "feed" }, Read("text", new PrintOptions { OpenCashDrawer = true }).Commands);
            Assert.Equal(new[] { "init", "drawer 1", "drawer 2", "picture", "feed" }, Read("text\n<CASHDRAWER:2>", new PrintOptions { OpenCashDrawer = true }).Commands);
        }

        [Fact]
        public void Commands_alone_use_no_paper()
        {
            Assert.Equal(new[] { "init", "drawer 1", "beep 3" }, Read("<CASHDRAWER>\n<BEEP:3>", new PrintOptions { CutPaper = true }).Commands);
        }

        [Fact]
        public void Raw_bytes_are_passed_on_unchanged()
        {
            Assert.Equal(new byte[] { 0x1B, 0x40, 0x1F, 0x11, 0x04 }, _service.RenderEscPos("<RAW:1F 11 04>"));
            Assert.Equal(new[] { "init", "picture", "beep 2", "feed" }, Read("text\n<RAW:1B 42 02 02>").Commands);
        }

        [Fact]
        public void Data_fills_the_placeholders_in_the_culture_of_the_options_or_the_caller()
        {
            var data = new { total = 1234.5m };
            byte[] turkish = _service.RenderEscPos("Total 1.234,50"), english = _service.RenderEscPos("Total 1,234.50");

            Assert.Equal(turkish, Sta.Run(() => _service.RenderEscPos("Total {{total:N2}}", new PrintOptions { Data = data }), "tr-TR"));
            var culture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
            Assert.Equal(english, Sta.Run(() => _service.RenderEscPos("Total {{total:N2}}", new PrintOptions { Data = data, Culture = culture }), "tr-TR"));
        }

        [Fact]
        public void Braces_are_only_text_without_data()
        {
            Assert.NotEqual(_service.RenderEscPos(" "), _service.RenderEscPos("{{#each}}"));
        }

        [Fact]
        public void An_error_in_the_template_is_reported_as_the_inner_exception()
        {
            var error = Assert.Throws<PrintException>(() => _service.RenderPng("{{#each items}}", new PrintOptions { Data = "{}" }));
            Assert.IsType<TemplateException>(error.InnerException);
            Assert.Contains("line 1", error.Message);
        }

        [Fact]
        public void The_preview_shows_the_paper_with_its_margins()
        {
            Sta.Run(() =>
            {
                FlowDocument wide = _service.CreatePreview("text", Roll()), narrow = _service.CreatePreview("text", Roll(58));
                Assert.InRange(wide.PageWidth, 79.5 * Mm, 80.5 * Mm);
                Assert.InRange(wide.PageWidth - wide.PagePadding.Left - wide.PagePadding.Right, 71.9 * Mm, 72.2 * Mm);
                Assert.InRange(narrow.PageWidth, 57.5 * Mm, 58.5 * Mm);
                Assert.InRange(narrow.PageWidth - narrow.PagePadding.Left - narrow.PagePadding.Right, 47.9 * Mm, 48.2 * Mm);
                Assert.True(double.IsPositiveInfinity(wide.ColumnWidth));
                Assert.Equal((Colors.White, Colors.Black), (((SolidColorBrush)wide.Background).Color, ((SolidColorBrush)wide.Foreground).Color)); // also in a dark window
                Assert.True(wide.CheckAccess());
            });
        }

        [Theory]
        [InlineData(58, 32)]
        [InlineData(80, 42)]
        [InlineData(112, 60)]
        public void Text_is_about_as_large_on_every_paper(double paperWidth, int characters)
        {
            Sta.Run(() =>
            {
                PrintOptions automatic = Roll(paperWidth), chosen = Roll(paperWidth);
                chosen.CharactersPerLine = characters;
                Assert.Equal(_service.CreatePreview("text", chosen).FontSize, _service.CreatePreview("text", automatic).FontSize);
            });
        }

        [Fact]
        public void A_window_stays_alive_while_the_preview_waits_for_a_picture()
        {
            var server = new TcpListener(IPAddress.Loopback, 0);
            server.Start();
            int requests = 0;
            Task.Run(async () =>
            {
                while (true)
                {
                    using (TcpClient client = await server.AcceptTcpClientAsync())
                    {
                        requests++;
                        await new StreamReader(client.GetStream()).ReadLineAsync();
                        await Task.Delay(400);
                        byte[] answer = Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                        await client.GetStream().WriteAsync(answer, 0, answer.Length);
                    }
                }
            });
            string content = $"<img src=\"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}/logo.png\">text";

            Sta.Run(() =>
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                int ticks = 0;
                var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(10), DispatcherPriority.Normal, (sender, e) => ticks++, Dispatcher.CurrentDispatcher);
                timer.Start();
                var frame = new DispatcherFrame();
                Task<FlowDocument> preview = _service.CreatePreviewAsync(content);
                preview.ContinueWith(task => frame.Continue = false, TaskScheduler.FromCurrentSynchronizationContext());
                Dispatcher.PushFrame(frame);

                Assert.True(ticks >= 5, ticks + " ticks");
                Assert.True(preview.Result.CheckAccess());
                Assert.Contains("[Image not loaded (HTTP 404): logo.png]", new TextRange(preview.Result.ContentStart, preview.Result.ContentEnd).Text);
                Assert.Equal(1, requests);
            });
            server.Stop();
        }

        [Fact]
        public async Task A_preview_in_the_background_reports_errors_like_any_other()
        {
            var error = await Assert.ThrowsAsync<PrintException>(() => _service.CreatePreviewAsync("{{#each items}}", new PrintOptions { Data = "{}" }));
            Assert.IsType<TemplateException>(error.InnerException);
        }

        [Fact]
        public void The_old_preview_guesses_the_paper_from_the_characters()
        {
            Sta.Run(() =>
            {
                Assert.InRange(_service.GeneratePreview("text", null, 32).PageWidth, 57 * Mm, 59 * Mm);
                Assert.InRange(_service.GeneratePreview("text", null, 42).PageWidth, 79 * Mm, 81 * Mm);
                Assert.InRange(_service.GeneratePreview("text").PageWidth, 79 * Mm, 81 * Mm);
            });
        }

        [Fact]
        public void The_default_for_the_characters_counts_until_a_call_names_them()
        {
            Sta.Run(() =>
            {
                int standard = Height(_service.GeneratePreview("text"));
                _service.SetCharactersPerLine(64);
                int small = Height(_service.GeneratePreview("text"));
                Assert.True(small < standard);
                Assert.Equal(small, Height(_service.CreatePreview("text", Roll())));
                Assert.Equal(standard, Height(_service.GeneratePreview("text", null, 42)));
                Assert.Equal(small, Height(_service.GeneratePreview("text")));
            });
        }

        [Fact]
        public void The_png_shows_the_whole_paper_on_white()
        {
            Sta.Run(() =>
            {
                BitmapSource one = Decode(_service.RenderPng("one", Roll())), both = Decode(_service.RenderPng("one\n<CUT>\ntwo", Roll()));
                Assert.Equal(640, one.PixelWidth); // 80 mm at 203 dpi
                Assert.True(both.PixelHeight > one.PixelHeight);
                Assert.Equal(255, Gray(one)[0]);
                Assert.Contains(Gray(one), gray => gray < 60);
                PrintOptions fine = Roll(58);
                fine.Dpi = 300;
                Assert.InRange(Decode(_service.RenderPng("one", fine)).PixelWidth, 680, 690);
            });
        }

        [Theory]
        [InlineData("<qr w:100>mirror</qr>")]
        [InlineData("<barcode w:200 h:40>MIRROR</barcode>")]
        [InlineData("<img src=\"data:image/bmp;base64,Qk0+AAAAAAAAADYAAAAoAAAAAgAAAAEAAAABABgAAAAAAAgAAAAAAAAAAAAAAAAAAAAAAAAAAAAA////AAA=\" width=100 height=50>")] // left black, right white
        public void Codes_and_pictures_are_never_mirrored(string content)
        {
            Sta.Run(() =>
            {
                byte[] leftToRight = Gray(Decode(_service.RenderPng("<center>" + content + "</center>", Roll())));
                byte[] rightToLeft = Gray(Decode(_service.RenderPng("<center dir=\"rtl\">" + content + "</center>", Roll())));
                Assert.Contains((byte)0, leftToRight);
                Assert.Equal(leftToRight, rightToLeft);
            });
        }

        [Fact]
        public void Every_thread_can_print_and_draw()
        {
            byte[] expected = Sta.Run(() => _service.RenderEscPos("text"));
            Exception? error = null;
            var threads = Enumerable.Range(0, 4).Select(i => new Thread(() =>
            {
                try
                {
                    Assert.Equal(expected, _service.RenderEscPos("text"));
                    Assert.NotEmpty(_service.RenderPng("text"));
                }
                catch (Exception ex)
                {
                    error = ex;
                }
            })).ToList();
            for (int i = 0; i < threads.Count; i++) threads[i].SetApartmentState(i % 2 == 0 ? ApartmentState.STA : ApartmentState.MTA);
            threads.ForEach(thread => thread.Start());
            threads.ForEach(thread => thread.Join());
            Assert.Null(error);
        }

        /// <summary>A printer without a driver. Without a name, the default printer of this computer would decide about the paper.</summary>
        private static PrintOptions Roll(double paperWidth = 0) => new PrintOptions { PrinterName = "tcp://127.0.0.1", PaperWidth = paperWidth };

        private EscPosReader Read(string content, PrintOptions? options = null) => new EscPosReader(_service.RenderEscPos(content, options));

        private static int Height(FlowDocument preview) => DocumentRasterizer.Render(preview, preview.PageWidth, 203).PixelHeight;

        private static BitmapSource Decode(byte[] png)
            => new PngBitmapDecoder(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];

        private static byte[] Gray(BitmapSource picture)
        {
            var gray = new FormatConvertedBitmap(picture, PixelFormats.Gray8, null, 0);
            var pixels = new byte[gray.PixelWidth * gray.PixelHeight];
            gray.CopyPixels(pixels, gray.PixelWidth, 0);
            return pixels;
        }
    }
}
