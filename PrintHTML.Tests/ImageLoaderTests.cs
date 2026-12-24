using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PrintHTML.Core.Rendering;
using PrintHTML.Core.Services;
using Xunit;

namespace PrintHTML.Tests
{
    public sealed class ImageLoaderTests : IDisposable
    {
        private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "PrintHTML " + Guid.NewGuid().ToString("N"))).FullName;

        public void Dispose() => Directory.Delete(_folder, true);

        // Files

        [Fact]
        public void Files_are_found_by_every_kind_of_path()
        {
            string path = Save("my logo.png", Png(30, 20));
            var loader = new ImageLoader(_folder);
            foreach (string source in new[] { path, "my logo.png", " \"my logo.png\" ", "'" + path + "'", "./my logo.png", new Uri(path).AbsoluteUri })
            {
                BitmapSource image = Loaded(loader, source);
                Assert.Equal((30, 20), (image.PixelWidth, image.PixelHeight));
                Assert.True(image.IsFrozen);
            }
        }

        [Fact]
        public void Relative_paths_start_from_the_current_folder_when_there_is_no_base_folder()
        {
            string name = Guid.NewGuid().ToString("N") + ".png";
            File.WriteAllBytes(name, Png(3, 2));
            try
            {
                Assert.Equal(3, Loaded(new ImageLoader(), name).PixelWidth);
                Assert.Equal(3, Loaded(new ImageLoader(""), name).PixelWidth);
            }
            finally
            {
                File.Delete(name);
            }
        }

        [Fact]
        public void Files_are_decoded_once_until_they_change_and_are_never_locked()
        {
            string path = Save("logo.png", Png(30, 20));
            BitmapSource first = Loaded(new ImageLoader(_folder), "logo.png");
            Assert.Same(first, Loaded(new ImageLoader(), path));

            Save("logo.png", Png(31, 20));
            Assert.Equal(31, Loaded(new ImageLoader(), path).PixelWidth);

            File.Delete(path);
            Assert.Equal("Image not found: logo.png", Problem(new ImageLoader(), path));
        }

        [Fact]
        public void A_new_picture_is_noticed_even_if_the_file_has_the_same_length_and_time()
        {
            string path = Save("code.bmp", EmptyBmp(100, 50));
            DateTime time = File.GetLastWriteTimeUtc(path);
            Assert.Equal(100, Loaded(new ImageLoader(), path).PixelWidth);

            Save("code.bmp", EmptyBmp(50, 100));
            File.SetLastWriteTimeUtc(path, time);
            Assert.Equal(50, Loaded(new ImageLoader(), path).PixelWidth);
        }

        [Fact]
        public void Unusable_files_give_a_reason_with_the_file_name()
        {
            Save("notes.txt", Encoding.ASCII.GetBytes("no image"));
            Save("empty.png", new byte[0]);
            using (FileStream big = File.Create(Path.Combine(_folder, "big.png"))) big.SetLength(20 * 1024 * 1024 + 1);
            var loader = new ImageLoader(_folder);

            Assert.Equal("Image not readable: notes.txt", Problem(loader, "notes.txt"));
            Assert.Equal("Image too large: big.png", Problem(loader, "big.png"));
            Assert.Equal("Image not found: empty.png", Problem(loader, "empty.png"));
            Assert.Equal("Image not found: missing.png", Problem(loader, "sub\\folder/missing.png"));
            Assert.Equal("Image not found: missing.png", Problem(loader, "file:///C:/no/such/folder/missing.png"));
            Assert.Equal("Image not found: missing.png", Problem(loader, @"\\?\C:\no\such\folder\missing.png"));
            Assert.Equal("Image not found: " + new string('x', 37) + "...", Problem(loader, new string('x', 50) + ".png"));
            Assert.StartsWith("Image not ", Problem(loader, "a|b<>*?.png"));
            Assert.StartsWith("Image not ", Problem(loader, "\0"));
            Assert.Equal("Image without a source", Problem(loader, null));
            Assert.Equal("Image without a source", Problem(loader, " \"\" "));
        }

        // Data URIs

        [Fact]
        public void Data_uris_can_be_base64_or_percent_encoded()
        {
            byte[] png = Png(17, 9);
            string base64 = Convert.ToBase64String(png);
            Assert.Contains("+", base64); // some decoders turn plus signs into blanks
            var loader = new ImageLoader(null, ImageSources.DataUri);
            foreach (string source in new[]
            {
                "data:image/png;base64," + base64,
                "DATA:image/png;name=a.png;BASE64," + base64.Insert(40, "\r\n  "),
                "data:image/png;base64," + base64.Replace("+", "%2B").Replace("/", "%2F").Replace("=", "%3D"),
                "data:image/png," + string.Concat(png.Select(b => "%" + b.ToString("x2"))),
                "data:," + string.Concat(png.Select(b => b == '+' || b >= '0' && b <= 'z' ? ((char)b).ToString() : "%" + b.ToString("X2")))
            })
            {
                Assert.Equal(17, Loaded(loader, source).PixelWidth);
            }
        }

        [Theory]
        [InlineData("data:image/png;base64,AAAA")]
        [InlineData("data:image/png;base64,%%%")]
        [InlineData("data:image/png;base64")]
        [InlineData("data:")]
        public void Broken_data_uris_give_a_reason_without_the_data(string source)
            => Assert.Equal("Image not readable: data URI", Problem(new ImageLoader(), source));

        // Allowed sources

        [Theory]
        [InlineData(@"\\10.255.255.1\share\logo.png")]
        [InlineData("//10.255.255.1/share/logo.png")]
        [InlineData("file://10.255.255.1/share/logo.png")]
        [InlineData("FILE:////10.255.255.1/share/logo.png")]
        [InlineData(@" ""\\10.255.255.1\share\logo.png"" ")]
        [InlineData(@"C:\logo.png")]
        [InlineData("logo.png")]
        public void Files_and_network_paths_are_refused_when_files_are_not_allowed(string source)
        {
            var watch = Stopwatch.StartNew();
            Assert.Equal("Image not allowed: logo.png", Problem(new ImageLoader(null, ImageSources.DataUri | ImageSources.Web), source));
            Assert.InRange(watch.ElapsedMilliseconds, 0, 2000); // looking for the other computer would take much longer
        }

        [Fact]
        public void Refused_images_are_neither_requested_nor_taken_from_the_cache()
        {
            using var server = new Server((path, stream) => Answer(stream, "200 OK", Png(5, 5)));
            string file = Save("logo.png", Png(5, 5)), url = server.Url("/logo.png");

            Assert.Equal("Image not allowed: logo.png", Problem(new ImageLoader(null, ImageSources.DataUri | ImageSources.LocalFiles), url));
            Assert.Empty(server.Requests);

            Loaded(new ImageLoader(), file);
            Loaded(new ImageLoader(), url);
            foreach (string source in new[] { file, url, "data:image/png;base64,AAAA" })
            {
                Assert.StartsWith("Image not allowed: ", Problem(new ImageLoader(null, ImageSources.None), source));
            }
        }

        // Web

        [Fact]
        public void Images_from_the_web_are_downloaded_once()
        {
            using var server = new Server((path, stream) => Answer(stream, "200 OK", Png(40, 10), "Last-Modified: Wed, 21 Oct 2015 07:28:00 GMT"));
            BitmapSource first = Loaded(new ImageLoader(), server.Url("/logo.png?v=1"));
            Assert.Equal(40, first.PixelWidth);
            Assert.True(first.IsFrozen);
            Assert.Same(first, Loaded(new ImageLoader(null, ImageSources.Web), server.Url("/logo.png?v=1")));
            Assert.Single(server.Requests);
        }

        [Theory]
        [InlineData(1, "Last-Modified: Wed, 21 Oct 2015 07:28:00 GMT")] // servers send this with files
        [InlineData(2, "Date: Wed, 21 Oct 2015 07:30:00 GMT\r\nLast-Modified: Wed, 21 Oct 2015 07:28:00 GMT")] // a new file
        [InlineData(1, "Cache-Control: public, max-age=86400")]
        [InlineData(2, "Content-Type: image/png")]
        [InlineData(2, "Cache-Control: max-age=5")]
        [InlineData(2, "Cache-Control: no-store\r\nLast-Modified: Wed, 21 Oct 2015 07:28:00 GMT")]
        [InlineData(2, "Cache-Control: no-cache, max-age=86400")]
        [InlineData(1, "Expires: Fri, 01 Jan 2100 00:00:00 GMT")]
        [InlineData(2, "Expires: 0\r\nLast-Modified: Wed, 21 Oct 2015 07:28:00 GMT")]
        public void A_picture_made_for_one_receipt_never_appears_on_the_next_one(int expected, string header)
        {
            int number = 0;
            using var server = new Server((path, stream) => Answer(stream, "200 OK", Png(Interlocked.Increment(ref number), 5), header));
            Assert.Equal(1, Loaded(new ImageLoader(), server.Url("/payment.png")).PixelWidth);
            Assert.Equal(expected, Loaded(new ImageLoader(), server.Url("/payment.png")).PixelWidth);
        }

        /// <summary>The pictures themselves may be used for a year.</summary>
        [Theory]
        [InlineData(2, "302 Found", "")]
        [InlineData(2, "302 Found", "\r\nLast-Modified: Wed, 21 Oct 2015 07:28:00 GMT")]
        [InlineData(2, "307 Temporary Redirect", "\r\nCache-Control: no-store")]
        [InlineData(1, "302 Found", "\r\nCache-Control: max-age=86400")]
        [InlineData(1, "301 Moved Permanently", "")]
        [InlineData(1, "308 Permanent Redirect", "")]
        [InlineData(2, "301 Moved Permanently", "\r\nCache-Control: no-cache")]
        public void A_redirect_that_leads_to_a_new_picture_every_time_is_followed_every_time(int expected, string status, string rules)
        {
            int number = 0;
            using var server = new Server((path, stream) =>
            {
                if (path == "/payment.png") Answer(stream, status, new byte[0], "Location: /" + Interlocked.Increment(ref number) + ".png" + rules);
                else Answer(stream, "200 OK", Png(int.Parse(path.Substring(1, 1)), 5), "Cache-Control: public, max-age=31536000, immutable");
            });
            Assert.Equal(1, Loaded(new ImageLoader(), server.Url("/payment.png")).PixelWidth);
            Assert.Equal(expected, Loaded(new ImageLoader(), server.Url("/payment.png")).PixelWidth);
        }

        [Fact]
        public void Failed_downloads_give_a_reason_and_are_remembered()
        {
            using var server = new Server((path, stream) => Answer(stream, path == "/page.png" ? "200 OK" : "404 Not Found", Encoding.ASCII.GetBytes("<html>")));
            for (int i = 0; i < 2; i++)
            {
                Assert.Equal("Image not loaded (HTTP 404): logo.png", Problem(new ImageLoader(), server.Url("/logo.png?v=1")));
                Assert.Equal("Image not readable: page.png", Problem(new ImageLoader(), server.Url("/page.png")));
            }
            Assert.Equal(2, server.Requests.Count);
        }

        [Fact]
        public void Servers_that_cannot_be_reached_give_a_reason()
        {
            string url;
            using (var server = new Server((path, stream) => { })) url = server.Url("/logo.png");
            Assert.Equal("Image not loaded: logo.png", Problem(new ImageLoader(), url));
            Assert.Equal("Image not loaded: logo.png", Problem(new ImageLoader(), "http://no such host/logo.png"));
        }

        [Fact]
        public void Redirects_are_followed_to_web_addresses_only()
        {
            string file = Save("secret.png", Png(5, 5));
            using var other = new Server((path, stream) => Answer(stream, "200 OK", Png(5, 5)));
            using var server = new Server((path, stream) => Answer(stream, path == "/new.png" ? "200 OK" : "302 Found", Png(6, 6), "Location: " + path switch
            {
                "/old.png" => "/new.png",
                "/moved.png" => other.Url("/other.png"),
                "/endless.png" => "/endless.png",
                "/ftp.png" => other.Url("/ftp.png").Replace("http:", "ftp:"),
                "/socket.png" => other.Url("/socket.png").Replace("http:", "ws:"), // HttpClient would ask this server
                "/share.png" => @"\\127.0.0.1\share\secret.png",
                _ => new Uri(file).AbsoluteUri
            }));
            var loader = new ImageLoader();

            Assert.Equal(6, Loaded(loader, server.Url("/old.png")).PixelWidth);
            Assert.Equal(5, Loaded(loader, server.Url("/moved.png")).PixelWidth);
            Assert.Equal("Image not loaded (HTTP 302): ftp.png", Problem(loader, server.Url("/ftp.png")));
            Assert.Equal("Image not loaded (HTTP 302): socket.png", Problem(loader, server.Url("/socket.png")));
            Assert.Equal("Image not loaded (HTTP 302): share.png", Problem(loader, server.Url("/share.png")));
            Assert.Equal("Image not loaded (HTTP 302): file.png", Problem(loader, server.Url("/file.png")));
            Assert.Equal("Image not loaded (HTTP 302): endless.png", Problem(loader, server.Url("/endless.png")));
            Assert.Equal(new[] { "/other.png" }, other.Requests);
        }

        [Theory]
        [InlineData("")]
        [InlineData("HTTP/1.1 200 OK\r\nContent-Length: 1000\r\n\r\nx")]
        public void Servers_that_do_not_finish_their_answer_cost_the_time_limit_only_once(string start)
        {
            using var server = new Server((path, stream) =>
            {
                Send(stream, start);
                Thread.Sleep(5000);
            });
            var loader = new ImageLoader { WebTimeout = TimeSpan.FromMilliseconds(300) };
            var watch = Stopwatch.StartNew();
            Assert.Equal("Image not loaded: 1.png", Problem(loader, server.Url("/1.png")));
            Assert.InRange(watch.ElapsedMilliseconds, 250, 4000);
            Assert.Equal("Image not loaded: 2.png", Problem(new ImageLoader(), server.Url("/2.png")));
            Assert.DoesNotContain("/2.png", server.Requests);
        }

        [Fact]
        public void Endless_downloads_are_stopped()
        {
            long sent = 0;
            using var server = new Server((path, stream) =>
            {
                Send(stream, "HTTP/1.1 200 OK\r\n\r\n");
                for (var chunk = new byte[1 << 16]; ; sent += chunk.Length) stream.Write(chunk, 0, chunk.Length);
            });
            Assert.Equal("Image not loaded: endless.png", Problem(new ImageLoader(), server.Url("/endless.png")));
            Assert.InRange(sent, 20 << 20, 30 << 20);
        }

        [Fact]
        public void A_UI_thread_can_wait_for_a_download() => Sta.Run(() =>
        {
            using var server = new Server((path, stream) => Answer(stream, "200 OK", Png(7, 7)));
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            Assert.Equal(7, Loaded(new ImageLoader(), server.Url("/logo.png")).PixelWidth);
        });

        // Size limits

        [Fact]
        public void Images_wider_than_any_receipt_printer_are_reduced()
        {
            Save("photo.png", Png(3400, 100));
            Save("wide.png", Png(1700, 10));
            BitmapSource photo = Loaded(new ImageLoader(_folder), "photo.png"), wide = Loaded(new ImageLoader(_folder), "wide.png");
            Assert.Equal((1700, 50), (photo.PixelWidth, photo.PixelHeight));
            Assert.Equal((1700, 10), (wide.PixelWidth, wide.PixelHeight));
        }

        [Fact]
        public void Very_large_images_are_remembered_too()
        {
            Save("long.bmp", EmptyBmp(1700, 9600)); // 16.3 million pixels
            Assert.Same(Loaded(new ImageLoader(_folder), "long.bmp"), Loaded(new ImageLoader(_folder), "long.bmp"));
        }

        [Theory]
        [InlineData(1700, 20000, "Image too large: bomb.bmp")] // 136 MB in memory, and not wide enough to be reduced
        [InlineData(30000, 30000, "Image too large: bomb.bmp", "Image not readable: bomb.bmp")] // 3.6 GB; Windows does not even open it
        public void Images_with_an_absurd_size_are_refused_before_they_are_decoded(int width, int height, params string[] expected)
        {
            Save("bomb.bmp", EmptyBmp(100, 50));
            Assert.Equal(100, Loaded(new ImageLoader(_folder), "bomb.bmp").PixelWidth); // only the size is wrong with the next one
            Save("bomb.bmp", EmptyBmp(width, height));
            Assert.Contains(Problem(new ImageLoader(_folder), "bomb.bmp"), expected);
        }

        [Theory]
        [InlineData(3000000, 30)] // crashed the scaling in Wine
        [InlineData(-5, 5)] // WPF says the same about a width of 4294967291
        [InlineData(0, 5)]
        public void Images_with_an_impossible_size_are_refused(int width, int height)
            => Assert.StartsWith("Image ", Problem(new ImageLoader(), "data:image/bmp;base64," + Convert.ToBase64String(EmptyBmp(width, height))));

        [Fact]
        public void Many_large_images_cannot_fill_the_memory()
        {
            // 19 million pixels in 1500 characters
            string image = "base64," + Convert.ToBase64String(EmptyBmp(1700, 11000)), file = Save("logo.png", Png(5, 5));
            var loader = new ImageLoader();
            for (int i = 0; i < 6; i++) Loaded(loader, "data:image/bmp;number=" + i + ";" + image);
            Assert.Equal("Image not loaded (too many large images): data URI", Problem(loader, "data:image/bmp;" + image));
            Assert.Equal("Image not loaded (too many large images): logo.png", Problem(loader, file));

            Loaded(new ImageLoader(), file); // other receipts are not affected
        }

        [Fact]
        public void A_receipt_loads_every_picture_only_once()
        {
            string file = Save("logo.png", Png(4, 4));
            var loader = new ImageLoader();
            BitmapSource first = Loaded(loader, file);
            File.Delete(file);
            Assert.Same(first, Loaded(loader, file)); // as often as it appears in the receipt
            Assert.Equal("Image not found: logo.png", Problem(new ImageLoader(), file));
        }

        private static BitmapSource Loaded(ImageLoader loader, string source)
        {
            BitmapSource? image = loader.Load(source, out string? error);
            Assert.Null(error);
            return image!;
        }

        private static string? Problem(ImageLoader loader, string? source)
        {
            Assert.Null(loader.Load(source, out string? error));
            return error;
        }

        private string Save(string name, byte[] data)
        {
            string path = Path.Combine(_folder, name);
            File.WriteAllBytes(path, data);
            return path;
        }

        private static byte[] Png(int width, int height)
        {
            var pixels = new byte[width * height];
            new Random(1).NextBytes(pixels);
            var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray8, null, pixels, width)) } };
            var stream = new MemoryStream();
            encoder.Save(stream);
            return stream.ToArray();
        }

        /// <summary>A valid file of 1 KB for a picture of any size. Its run-length encoded pixels end before the first one, so all have the same color.</summary>
        private static byte[] EmptyBmp(int width, int height)
        {
            var stream = new MemoryStream();
            var writer = new BinaryWriter(stream);
            writer.Write(new[] { 'B', 'M' });
            foreach (int value in new[] { 1080, 0, 1078, 40, width, height, 1 | 8 << 16, 1, 2, 2835, 2835, 0, 0 }) writer.Write(value);
            writer.Write(new byte[1024]); // palette
            writer.Write(new byte[] { 0, 1 }); // end of the picture
            return stream.ToArray();
        }

        private static void Answer(Stream stream, string status, byte[] body, string header = "X-Test: 1")
        {
            Send(stream, "HTTP/1.1 " + status + "\r\nConnection: close\r\nContent-Length: " + body.Length + "\r\n" + header + "\r\n\r\n");
            stream.Write(body, 0, body.Length);
        }

        private static void Send(Stream stream, string text) => stream.Write(Encoding.ASCII.GetBytes(text), 0, text.Length);

        /// <summary>A tiny web server on this computer. The callback writes the answer.</summary>
        private sealed class Server : IDisposable
        {
            private static int _count = 1;

            // Every server has its own address, because the loader remembers them and a port can be given out again.
            private readonly TcpListener _listener = new TcpListener(new IPAddress(new byte[] { 127, 0, 0, (byte)Interlocked.Increment(ref _count) }), 0);
            private readonly Action<string, Stream> _answer;

            public Server(Action<string, Stream> answer)
            {
                _answer = answer;
                _listener.Start();
                Task.Run(AcceptAsync);
            }

            /// <summary>The paths that were asked for.</summary>
            public ConcurrentQueue<string> Requests { get; } = new ConcurrentQueue<string>();

            public string Url(string path) => "http://" + _listener.LocalEndpoint + path;

            public void Dispose() => _listener.Stop();

            private async Task AcceptAsync()
            {
                while (true)
                {
                    TcpClient client = await _listener.AcceptTcpClientAsync(); // ends with an exception when the listener stops
                    new Thread(() => Serve(client)) { IsBackground = true }.Start();
                }
            }

            private void Serve(TcpClient client)
            {
                using (client)
                {
                    try
                    {
                        NetworkStream stream = client.GetStream();
                        var reader = new StreamReader(stream);
                        string? path = reader.ReadLine()?.Split(' ')[1];
                        while (!string.IsNullOrEmpty(reader.ReadLine())) { }
                        if (path == null) return; // connected without asking for anything
                        Requests.Enqueue(path);
                        _answer(path.Split('?')[0], stream);
                    }
                    catch (IOException)
                    {
                        // The other side has hung up.
                    }
                }
            }
        }
    }
}
