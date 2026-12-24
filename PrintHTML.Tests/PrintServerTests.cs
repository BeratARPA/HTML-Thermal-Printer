using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using PrintHTML.Core.Helpers;
using PrintHTML.Core.Services;
using PrintHTML.Core.Templates;
using Xunit;

namespace PrintHTML.Tests
{
    public sealed class PrintServerTests : IDisposable
    {
        private const string Turkish = "<C><b>Şişli Çay Ocağı</b>\n<J:L,R>İnce belli çay|{{price:N2}} ₺\n<L>Iğdır, ĞÜŞİÖÇ ğüşıöç";

        private readonly FakePrinter _printer = new FakePrinter(new Dictionary<byte, byte> { [1] = 0x12, [2] = 0x12, [4] = 0x12 }); // answers that it is ready
        private readonly HttpClient _client = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(60) };
        private readonly ConcurrentQueue<PrintServerJob> _finished = new ConcurrentQueue<PrintServerJob>();
        private readonly List<PrintServer> _servers = new List<PrintServer>();

        public void Dispose()
        {
            foreach (PrintServer server in _servers) server.Dispose();
            _client.Dispose();
            _printer.Dispose();
        }

        [Fact]
        public async Task A_receipt_with_data_reaches_the_printer()
        {
            Start();

            HttpResponseMessage answer = await Post("/print", "{\"content\":" + Json.Quote(Turkish) + ",\"data\":{\"price\":12.5},\"culture\":\"tr-TR\",\"cutPaper\":true}", "application/json");

            Assert.Equal("200 {\"ok\":true}", await Read(answer));
            var received = new EscPosReader(_printer.NextJob());
            Assert.Equal(new[] { "init", "picture", "cut" }, received.Commands);
            Assert.Equal(Picture(Turkish, new PrintOptions { Data = "{\"price\":12.5}", Culture = CultureInfo.GetCultureInfo("tr-TR") }), received.Pictures[0].Data);
        }

        [Fact]
        public async Task An_HTML_receipt_with_settings_in_the_address_reaches_the_printer()
        {
            const string html = "<h1>Çorba</h1><p>Teşekkürler</p>";
            Start();

            HttpResponseMessage answer = await Post("/print?paperWidth=58&copies=2&cutPaper=true&openCashDrawer=true", html, "text/html");

            Assert.Equal("200 {\"ok\":true}", await Read(answer));
            var received = new EscPosReader(_printer.NextJob());
            Assert.Equal(new[] { "init", "drawer 1", "picture", "cut", "picture", "cut" }, received.Commands);
            Assert.All(received.Pictures, picture => Assert.Equal(Picture(html, new PrintOptions { PaperWidth = 58 }), picture.Data));
        }

        [Fact]
        public async Task A_body_in_chunks_that_waits_for_permission_is_printed()
        {
            Start();
            var request = new HttpRequestMessage(HttpMethod.Post, "/print") { Content = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes("Hello"))) };
            request.Headers.TransferEncodingChunked = true;
            request.Headers.ExpectContinue = true;

            Assert.Equal("200 {\"ok\":true}", await Read(await _client.SendAsync(request)));
            Assert.Equal(Picture("Hello"), new EscPosReader(_printer.NextJob()).Pictures[0].Data);
        }

        [Theory]
        [InlineData("/preview", 640)]
        [InlineData("/preview?paperWidth=58", 464)]
        public async Task The_preview_is_a_picture_as_wide_as_the_paper(string address, int width)
        {
            Start();

            HttpResponseMessage answer = await Post(address, "Hello", "text/plain");

            byte[] png = await answer.Content.ReadAsByteArrayAsync();
            Assert.Equal("image/png", answer.Content.Headers.ContentType!.ToString());
            Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, png.Take(4));
            Assert.Equal(width, png[18] * 256 + png[19]);
            Assert.Equal(0, _printer.WaitingJobs);
            Assert.Empty(_finished);
        }

        [Fact]
        public async Task The_service_tells_its_name_and_the_printers()
        {
            Start();

            Assert.Equal("200 {\"name\":\"PrintHTML\",\"version\":\"2.0.0\"}", await Read(await _client.GetAsync("/")));
            var printers = (List<object?>)JsonParser.Parse(await _client.GetStringAsync("/printers"))!;
            Dictionary<string, object?> standard = Assert.Single(printers.Cast<Dictionary<string, object?>>(), printer => (bool)printer["default"]!);
            Assert.Equal(new object[] { _printer.Address, true, "Ready" }, new[] { standard["name"], standard["ready"], standard["status"] });
        }

        [Fact]
        public void HEAD_is_answered_like_GET_without_the_body()
        {
            PrintServer server = Start();
            string get = Send(server, "GET / HTTP/1.1\r\nHost: localhost\r\n\r\n");

            Assert.Equal(get.Substring(0, get.IndexOf('{')), Send(server, "HEAD / HTTP/1.1\r\nHost: localhost\r\n\r\n"));
        }

        [Theory]
        [InlineData("GET / HTTP/1.1\r\nHost: localhost\r\n\r\n", 200)]
        [InlineData("GET /x HTTP/1.1\r\nHost: localhost\r\n\r\n", 404)]
        [InlineData("GET / HTTP/1.1\r\n\r\n", 400)]
        [InlineData("nonsense\r\n\r\n", 400)]
        [InlineData("OPTIONS / HTTP/1.1\r\nHost: localhost\r\n\r\n", 204)]
        public void Browsers_neither_keep_nor_misread_an_answer(string request, int status)
        {
            string answer = Send(Start(), request);

            Assert.StartsWith("HTTP/1.1 " + status + " ", answer);
            foreach (string header in new[] { "Connection: close", "X-Content-Type-Options: nosniff", "Cache-Control: no-store" }) Assert.Contains("\r\n" + header + "\r\n", answer);
            if (status != 204) Assert.Contains("\r\nContent-Length: " + (answer.Length - answer.IndexOf("\r\n\r\n", StringComparison.Ordinal) - 4) + "\r\n", answer);
        }

        [Theory]
        [InlineData("GET /print", 405, "POST, OPTIONS")] // Every page can cause a GET, for example with a picture.
        [InlineData("HEAD /print", 405, "POST, OPTIONS")]
        [InlineData("PUT /preview", 405, "POST, OPTIONS")]
        [InlineData("post /print", 405, "POST, OPTIONS")]
        [InlineData("POST /", 405, "GET, HEAD, OPTIONS")]
        [InlineData("DELETE /printers", 405, "GET, HEAD, OPTIONS")]
        [InlineData("POST /Print", 404, null)]
        [InlineData("POST /print/", 404, null)]
        [InlineData("POST /%70rint", 404, null)]
        [InlineData("GET /../", 404, null)]
        public void Wrong_addresses_and_methods_are_refused(string request, int status, string? allowed)
        {
            string answer = Send(Start(), request + "?printer=x HTTP/1.1\r\nHost: localhost\r\nContent-Length: 5\r\n\r\nHello");

            Assert.StartsWith("HTTP/1.1 " + status + " ", answer);
            if (allowed != null) Assert.Contains("\r\nAllow: " + allowed + "\r\n", answer);
            Assert.Empty(_finished);
        }

        [Theory]
        [InlineData("Host: pos.example.com")]
        [InlineData("Host: localhost\r\nOrigin: https://example.com")]
        [InlineData("Host: localhost\r\nOrigin: null")]
        [InlineData("Host: localhost\r\nSec-Fetch-Site: cross-site")]
        [InlineData("Host: pos.example.com\r\nOrigin: http://localhost")]
        public void A_foreign_page_can_neither_print_nor_read_why(string headers)
        {
            // A browser sends this without asking first.
            string answer = Send(Start(), "POST /print HTTP/1.1\r\n" + headers + "\r\nContent-Type: text/plain\r\nContent-Length: 5\r\n\r\nHello");

            Assert.StartsWith("HTTP/1.1 403 ", answer);
            Assert.DoesNotContain("Access-Control", answer);
            Assert.Empty(_finished);
            Assert.Equal(0, _printer.WaitingJobs);
        }

        [Theory]
        [InlineData("POST /print HTTP/1.1\r\nX-Token: secret\r\nContent-Length: 5\r\n\r\nHello", 200)]
        [InlineData("POST /print?copys=2 HTTP/1.1\r\nX-Token: secret\r\nContent-Length: 5\r\n\r\nHello", 400)]
        [InlineData("POST /print HTTP/1.1\r\nX-Token: secret\r\nContent-Length: 5\r\nContent-Length: 6\r\n\r\nHello", 400)]
        [InlineData("POST /print HTTP/1.1\r\nX-Token: secret\r\nContent-Length: 99999999\r\n\r\nHello", 413)]
        [InlineData("POST /print HTTP/1.1\r\nContent-Length: 5\r\n\r\nHello", 401)]
        [InlineData("GET /x HTTP/1.1\r\n\r\n", 401)]
        [InlineData("GET /x HTTP/1.1\r\nX-Token: secret\r\n\r\n", 404)]
        [InlineData("GET /print HTTP/1.1\r\nX-Token: secret\r\n\r\n", 405)]
        [InlineData("OPTIONS /print HTTP/1.1\r\n\r\n", 204)]
        public void An_allowed_page_can_read_every_answer(string request, int status)
        {
            PrintServer server = Start(options =>
            {
                options.AllowedOrigins.Add("https://pos.example.com");
                options.Token = "secret";
            });

            string answer = Send(server, request.Insert(request.IndexOf('\n') + 1, "Host: localhost\r\nOrigin: https://pos.example.com\r\n"));

            Assert.StartsWith("HTTP/1.1 " + status + " ", answer);
            Assert.Contains("\r\nAccess-Control-Allow-Origin: https://pos.example.com\r\nVary: Origin\r\n", answer);
            if (status >= 400) Assert.Contains("\r\n\r\n{\"ok\":false,\"error\":\"", answer);
        }

        [Fact]
        public void Browsers_learn_what_a_page_may_send()
        {
            PrintServer server = Start(options => options.Token = "secret");
            const string question = "OPTIONS /print HTTP/1.1\r\nHost: localhost\r\nOrigin: http://localhost:3000\r\nAccess-Control-Request-Method: POST\r\n";

            string answer = Send(server, question + "\r\n");
            Assert.StartsWith("HTTP/1.1 204 ", answer);
            Assert.Contains("\r\nAccess-Control-Allow-Methods: GET, HEAD, POST\r\nAccess-Control-Allow-Headers: Content-Type, Authorization, X-Token\r\nAccess-Control-Max-Age: 3600\r\n", answer);
            Assert.DoesNotContain("Private-Network", answer);
            Assert.EndsWith("\r\n\r\n", answer);

            Assert.Contains("\r\nAccess-Control-Allow-Private-Network: true\r\n", Send(server, question + "Access-Control-Request-Private-Network: true\r\n\r\n"));
            Assert.StartsWith("HTTP/1.1 403 ", Send(server, question.Replace("http://localhost:3000", "https://example.com") + "\r\n"));
        }

        [Fact]
        public async Task A_request_cannot_choose_a_printer_that_is_not_installed()
        {
            Start();
            using (var other = new FakePrinter())
            {
                foreach (string name in new[] { other.Address, " " + other.Address.ToUpperInvariant(), _printer.Address + "0", @"\\server\printer", "No such printer" })
                {
                    foreach (string address in new[] { "/print", "/preview" })
                    {
                        string answer = await Read(await Post(address, "{\"content\":\"x\",\"printer\":" + Json.Quote(name) + "}", "application/json"));
                        Assert.StartsWith("400 {\"ok\":false,\"error\":\"There is no printer " + Json.Quote(name.Trim()).Trim('"'), answer);
                    }
                }
                Assert.Equal(0, other.WaitingJobs + _printer.WaitingJobs);
            }

            Assert.Equal("200 {\"ok\":true}", await Read(await Post("/print?printer=" + _printer.Address.ToUpperInvariant(), "x", "text/plain")));
            _printer.NextJob();
        }

        [Fact]
        public async Task A_page_cannot_find_out_which_files_exist()
        {
            Start();
            string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName())).FullName;
            try
            {
                string existing = Path.Combine(folder, "logo.png");
                File.WriteAllBytes(existing, new PrinterService().RenderPng("Logo"));

                byte[][] previews = await Task.WhenAll(new[] { existing, "file:///" + existing.Replace('\\', '/'), Path.Combine(folder, "none", "logo.png") }
                    .Select(async path => await (await Post("/preview", "<picture>" + path + "\n<img src=\"" + path + "\">", "text/html")).Content.ReadAsByteArrayAsync()));

                Assert.Equal(previews[2], previews[0]);
                Assert.Equal(previews[2], previews[1]);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task Paths_in_error_texts_stay_on_this_computer()
        {
            Start();

            string answer = await Read(await Post("/print", "{\"content\":\"{{#if C:\\\\Users\\\\Ayşe x y}}\",\"data\":{}}", "application/json"));

            Assert.StartsWith("400 {\"ok\":false,\"error\":\"The template cannot be filled: ", answer);
            Assert.DoesNotContain("Users", answer);
            Assert.Contains(@"C:\Users\Ayşe", Assert.Single(_finished).Error); // The person at the computer may know.
        }

        [Fact]
        public void Text_of_a_request_never_becomes_a_header_of_the_answer()
        {
            string answer = Send(Start(), "POST /print?printer=x%0D%0AX-Evil:+1%0D%0A%0D%0A HTTP/1.1\r\nHost: localhost\r\nContent-Length: 5\r\n\r\nHello");

            Assert.StartsWith("HTTP/1.1 400 ", answer);
            Assert.DoesNotContain("\nX-Evil", answer);
            Assert.Contains("x\\r\\nX-Evil: 1", answer);
        }

        [Fact]
        public async Task Every_print_is_reported_with_its_printer_and_its_error()
        {
            Start();
            await Post("/print", "{{#each}}", "text/plain"); // no template without data
            string template = await Read(await Post("/print", "{\"content\":\"{{#each}}\",\"data\":{}}", "application/json"));
            string setting = await Read(await Post("/print?copys=2", "x", "text/plain"));

            Assert.StartsWith("400 {\"ok\":false,\"error\":\"The template cannot be filled: ", template);
            Assert.Contains("(line 1, column 1)", template);
            Assert.All(_finished, job => Assert.Equal(_printer.Address, job.Printer));
            Assert.Equal(new[] { "{\"ok\":false,\"error\":null}", template.Substring(4), setting.Substring(4) }, _finished.Select(job => "{\"ok\":false,\"error\":" + Json.Quote(job.Error) + "}"));
        }

        [Fact]
        public async Task Another_printer_can_be_chosen_while_receipts_arrive()
        {
            PrintServerOptions options = null!;
            Start(started => options = started);
            string body = "{\"content\":\"x\",\"data\":\"" + new string('x', 200000) + "\"}"; // Reading it takes long enough for a change.
            using (var end = new CancellationTokenSource())
            {
                PrintOptions[] choices = { options.Defaults, new PrintOptions { PrinterName = _printer.Address + "/" } }; // two names for the same printer
                Task choosing = Task.Run(() =>
                {
                    for (int i = 0; !end.IsCancellationRequested; i ^= 1)
                    {
                        options.Defaults = choices[i];
                        Thread.Yield();
                    }
                });

                string[] answers = await Task.WhenAll(Enumerable.Range(0, 30).Select(async number => await Read(await Post("/print", body, "application/json"))));
                end.Cancel();
                await choosing;

                Assert.All(answers, answer => Assert.Equal("200 {\"ok\":true}", answer));
            }
        }

        [Fact]
        public async Task A_printer_that_cannot_be_reached_is_an_error_of_the_service()
        {
            using (var closed = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
            {
                closed.Bind(new IPEndPoint(IPAddress.Loopback, 0)); // Nobody listens there, and nobody else can take the port.
                Start(options => options.Defaults.PrinterName = "tcp://" + closed.LocalEndPoint);

                Assert.Equal($"500 {{\"ok\":false,\"error\":\"Printer {closed.LocalEndPoint} cannot be reached.\"}}", await Read(await Post("/print", "x", "text/plain")));
                Assert.Equal(new[] { "tcp://" + closed.LocalEndPoint, $"Printer {closed.LocalEndPoint} cannot be reached." }, _finished.SelectMany(job => new[] { job.Printer, job.Error }));
                Assert.Contains("\"default\":true,\"ready\":false", await _client.GetStringAsync("/printers"));
            }
        }

        [Fact]
        public async Task An_error_in_the_program_around_the_service_does_not_make_clients_print_again()
        {
            Start().Finished += job => throw new InvalidOperationException();

            Assert.Equal("200 {\"ok\":true}", await Read(await Post("/print", "x", "text/plain")));
        }

        [Fact]
        public void A_client_that_sends_too_much_still_sees_the_answer()
        {
            string answer = Send(Start(), "POST /print HTTP/1.1\r\nHost: localhost\r\nContent-Length: 12000000\r\n\r\n" + new string('x', 12000000));

            Assert.StartsWith("HTTP/1.1 413 ", answer);
            Assert.EndsWith("}", answer);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)] // It ends its side of the connection right after the request.
        public void A_client_that_reads_late_gets_the_whole_answer(bool endsFirst)
        {
            PrintServer server = Start();
            string content = string.Concat(Enumerable.Range(1, 300).Select(number => $"{number * 7919}\n"));
            using (TcpClient client = Connect(server, bufferSize: 4096))
            {
                string answer = Send(client, $"POST /preview?dpi=600 HTTP/1.1\r\nHost: localhost\r\nContent-Length: {content.Length}\r\n\r\n{content}", beforeReading: () =>
                {
                    if (endsFirst) client.Client.Shutdown(SocketShutdown.Send);
                    Assert.True(SpinWait.SpinUntil(() => client.Available > 0, 20000));
                    Thread.Sleep(200); // The service has sent the rest too, but most of it does not fit into the small buffer.
                });

                Assert.StartsWith("HTTP/1.1 200 ", answer);
                Assert.Contains("IEND", answer); // The end of every PNG picture.
            }
        }

        [Theory]
        [InlineData("POST /print HTTP/1.1\r\nHo", 1000, "HTTP/1.1 408 ")]
        [InlineData("POST /print HTTP/1.1\r\nHost: localhost\r\nContent-Length: 5\r\n\r\nHel", 10000, "HTTP/1.1 408 ")]
        [InlineData("", 200, "")] // Browsers open connections in advance.
        public void A_client_that_stops_sending_is_disconnected(string start, int headerTimeout, string answer)
        {
            PrintServer server = Start(options =>
            {
                options.HeaderTimeout = TimeSpan.FromMilliseconds(headerTimeout);
                options.BodyTimeout = TimeSpan.FromMilliseconds(200);
            });

            Assert.Equal(answer, Regex.Match(Send(server, start), "^(HTTP/1.1 [0-9]+ )?").Value);
            Assert.Empty(_finished);
        }

        [Fact]
        public async Task Broken_clients_do_not_stop_the_service()
        {
            PrintServer server = Start();
            var random = new Random(1);
            for (int i = 0; i < 40; i++)
            {
                var garbage = new byte[i * 50];
                random.NextBytes(garbage);
                string start = i % 2 == 0 ? "" : "POST /print HTTP/1.1\r\nHost: localhost\r\nTransfer-Encoding: chunked\r\n\r\n";
                using (TcpClient client = Connect(server))
                {
                    byte[] bytes = Encoding.ASCII.GetBytes(start).Concat(garbage).ToArray();
                    client.GetStream().Write(bytes, 0, bytes.Length);
                    if (i % 3 == 0) client.LingerState = new LingerOption(true, 0); // Closing resets the connection.
                }
            }

            Assert.Equal("200 {\"ok\":true}", await Read(await Post("/print", "Hello", "text/plain")));
            Assert.Equal(Picture("Hello"), new EscPosReader(_printer.NextJob()).Pictures[0].Data);
        }

        [Fact]
        public async Task Forty_receipts_at_once_are_all_printed()
        {
            Start();
            string[] receipts = Enumerable.Range(1, 40).Select(number => "Receipt " + number).ToArray();

            string[] answers = await Task.WhenAll(receipts.Select(async receipt => await Read(await Post("/print", receipt, "text/plain"))));

            Assert.All(answers, answer => Assert.Equal("200 {\"ok\":true}", answer));
            string[] received = receipts.Select(receipt => Convert.ToBase64String(new EscPosReader(_printer.NextJob()).Pictures[0].Data)).ToArray();
            Assert.Equal(receipts.Select(receipt => Convert.ToBase64String(Picture(receipt))).OrderBy(picture => picture, StringComparer.Ordinal), received.OrderBy(picture => picture, StringComparer.Ordinal));
        }

        [Fact]
        public async Task Too_many_clients_are_asked_to_come_back_later()
        {
            PrintServer server = Start(options => options.BusyTimeout = TimeSpan.FromMilliseconds(300));
            List<TcpClient> clients = Enumerable.Range(0, 32).Select(number => Connect(server)).ToList();
            try
            {
                await WaitFor(HttpStatusCode.ServiceUnavailable);
                var watch = Stopwatch.StartNew();
                string[] answers = await Task.WhenAll(Enumerable.Range(0, 20).Select(async number => await Read(await _client.GetAsync("/"))));

                Assert.All(answers, answer => Assert.StartsWith("503 {\"ok\":false,", answer));
                Assert.InRange(watch.Elapsed.TotalSeconds, 0, 4); // They wait at the same time. One after the other it would take 6 s.
            }
            finally
            {
                clients.ForEach(client => client.Close());
            }
            await WaitFor(HttpStatusCode.OK);

            async Task WaitFor(HttpStatusCode status)
            {
                for (int i = 0; (await _client.GetAsync("/")).StatusCode != status; i++) Assert.True(i < 100, $"The service never answers {status}.");
            }
        }

        [Fact]
        public void The_service_can_only_be_reached_from_this_computer()
        {
            int port = PortOf(Start());

            IPEndPoint[] listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Where(listener => listener.Port == port).ToArray();
            Assert.NotEmpty(listeners);
            Assert.All(listeners, listener => Assert.True(IPAddress.IsLoopback(listener.Address)));
        }

        [Fact]
        public async Task The_service_also_listens_on_IPv6()
        {
            Assert.SkipUnless(Socket.OSSupportsIPv6, "This computer has no IPv6.");
            int port = PortOf(Start());

            Assert.StartsWith("200 ", await Read(await _client.GetAsync("http://[::1]:" + port + "/")));
        }

        [Fact]
        public async Task A_port_that_is_in_use_is_a_readable_error()
        {
            PrintServer first = Start();
            int port = PortOf(first);

            var second = new PrintServer(new PrintServerOptions { Port = port });
            Assert.StartsWith($"Port {port} is already in use.", Assert.Throws<PrintException>(second.Start).Message);
            Assert.Throws<ObjectDisposedException>(second.Start); // It must not look as if it worked now.
            second.Dispose();

            Assert.StartsWith("200 ", await Read(await _client.GetAsync("/")));
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(65536)]
        public void A_port_that_does_not_exist_is_a_readable_error(int port)
            => Assert.Contains(" " + port, Assert.Throws<PrintException>(new PrintServer(new PrintServerOptions { Port = port }).Start).Message);

        /// <summary>Windows refuses some of these, others it allows.</summary>
        [Theory]
        [InlineData("127.0.0.1", false)]
        [InlineData("127.0.0.1", true)]
        [InlineData("0.0.0.0", false)]
        [InlineData("0.0.0.0", true)]
        public async Task No_other_program_can_receive_what_is_meant_for_the_printer(string address, bool byForce)
        {
            int port = PortOf(Start());
            using (var other = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
            {
                if (byForce) other.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                Exception? refused = Record.Exception(() =>
                {
                    other.Bind(new IPEndPoint(IPAddress.Parse(address), port));
                    other.Listen(10);
                });

                if (refused != null) Assert.IsType<SocketException>(refused);
                for (int i = 0; i < 5; i++) Assert.StartsWith("200 ", await Read(await _client.GetAsync("http://127.0.0.1:" + port + "/")));
            }
        }

        [Fact]
        public async Task Clients_that_keep_their_connections_open_do_not_delay_the_end_and_the_next_start()
        {
            PrintServer server = Start();
            using (TcpClient idle = Connect(server), answered = Connect(server))
            {
                // After this answer the service knows both connections.
                Assert.StartsWith("HTTP/1.1 200 ", Send(answered, "GET / HTTP/1.1\r\nHost: localhost\r\n\r\n"));

                var watch = Stopwatch.StartNew();
                server.Dispose();
                Assert.InRange(watch.Elapsed.TotalSeconds, 0, 2);

                Start(options => options.Port = PortOf(server));
                Assert.StartsWith("200 ", await Read(await _client.GetAsync("/")));
            }
        }

        [Fact]
        public async Task A_receipt_that_is_being_printed_gets_its_answer_when_the_service_stops()
        {
            using (var printed = new ManualResetEventSlim())
            using (var goOn = new ManualResetEventSlim())
            {
                PrintServer server = Start();
                server.Finished += job =>
                {
                    printed.Set();
                    goOn.Wait(TimeSpan.FromSeconds(20));
                };
                Task<HttpResponseMessage> printing = Post("/print", "x", "text/plain");
                Assert.True(printed.Wait(TimeSpan.FromSeconds(20)));

                // Task.Delay would need the thread pool, and other tests can keep that busy for seconds.
                var stopping = new Thread(server.Dispose);
                stopping.Start();
                Assert.False(stopping.Join(100));
                goOn.Set();

                Assert.Equal("200 {\"ok\":true}", await Read(await printing));
                stopping.Join();
            }
        }

        [Fact]
        public async Task Receipts_that_still_wait_when_the_service_stops_are_not_printed()
        {
            using (var arrived = new ManualResetEventSlim())
            using (var goOn = new ManualResetEventSlim())
            {
                IEnumerable<string> Lines()
                {
                    arrived.Set();
                    yield return "x";
                }

                PrintServer server = Start(options => options.Defaults.Data = Lines());
                Task other = AsyncPrintTask.RunAsync(() => goOn.Wait(TimeSpan.FromSeconds(20))); // a receipt that takes long
                Task<HttpResponseMessage> waiting = Post("/print", "{{#each .}}{{.}}{{/each}}", "text/plain");
                Assert.True(arrived.Wait(TimeSpan.FromSeconds(20)));
                server.Dispose();
                goOn.Set();
                await other;

                // Without an answer the client would send the receipt again although it is printed later.
                string answer = await Read(await waiting);
                Assert.StartsWith("503 {\"ok\":false,\"error\":\"The print service was stopped before the receipt was printed.", answer);
                Assert.Contains(Json.Quote(Assert.Single(_finished).Error), answer);
                await AsyncPrintTask.RunAsync(() => { });
                Assert.Equal(0, _printer.WaitingJobs);
            }
        }

        private PrintServer Start(Action<PrintServerOptions>? change = null)
        {
            var options = new PrintServerOptions { Port = 0, Defaults = { PrinterName = _printer.Address } };
            change?.Invoke(options);
            PrintServer server = Start(options);
            server.Finished += _finished.Enqueue;
            _servers.Add(server);
            if (_servers.Count == 1) _client.BaseAddress = new Uri(server.Address);
            return server;
        }

        /// <summary>With port 0 the system chooses one that is free for IPv4. Another program can have it for IPv6, so there are more tries.</summary>
        internal static PrintServer Start(PrintServerOptions options)
        {
            for (int tries = 1; ; tries++)
            {
                var server = new PrintServer(options);
                try
                {
                    server.Start();
                    return server;
                }
                catch (PrintException) when (options.Port == 0 && tries < 5)
                {
                }
            }
        }

        private static int PortOf(PrintServer server) => new Uri(server.Address).Port;

        private Task<HttpResponseMessage> Post(string address, string body, string contentType)
            => _client.PostAsync(address, new StringContent(body, Encoding.UTF8, contentType));

        /// <summary>For example "200 {"ok":true}".</summary>
        private static async Task<string> Read(HttpResponseMessage answer) => (int)answer.StatusCode + " " + await answer.Content.ReadAsStringAsync();

        private static TcpClient Connect(PrintServer server, int bufferSize = 64 * 1024)
        {
            var client = new TcpClient { ReceiveBufferSize = bufferSize, ReceiveTimeout = 30000, SendTimeout = 30000 };
            client.Connect(IPAddress.Loopback, PortOf(server));
            return client;
        }

        /// <summary>Sends exactly this and returns everything that comes back until the service closes the connection.</summary>
        private static string Send(PrintServer server, string request)
        {
            using (TcpClient client = Connect(server)) return Send(client, request);
        }

        private static string Send(TcpClient client, string request, Action? beforeReading = null)
        {
            NetworkStream stream = client.GetStream();
            byte[] bytes = Encoding.ASCII.GetBytes(request);
            stream.Write(bytes, 0, bytes.Length);
            beforeReading?.Invoke();
            return new StreamReader(stream, Encoding.UTF8).ReadToEnd();
        }

        /// <summary>The dots that the library itself prints for this content.</summary>
        private static byte[] Picture(string content, PrintOptions? options = null) => new EscPosReader(new PrinterService().RenderEscPos(content, options)).Pictures[0].Data;
    }
}
