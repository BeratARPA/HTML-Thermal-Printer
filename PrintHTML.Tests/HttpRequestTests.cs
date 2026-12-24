using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace PrintHTML.Tests
{
    public class HttpRequestTests
    {
        private static readonly Encoding Latin1 = Encoding.GetEncoding("ISO-8859-1");

        [Theory]
        [InlineData(1)]
        [InlineData(3)]
        [InlineData(1000)]
        public async Task A_request_is_read_whatever_the_size_of_its_pieces(int pieceSize)
        {
            HttpRequest request = await Read("POST /print?copies=2&x HTTP/1.1\r\nHost:localhost\r\ncontent-TYPE: \t Text/HTML ; a=b \r\nContent-Length: 7\r\n\r\nHe\r\nllo and more", pieceSize);

            Assert.Equal("POST", request.Method);
            Assert.Equal("/print", request.Path);
            Assert.Equal("copies=2&x", request.Query);
            Assert.Equal("localhost", request.Header("HOST"));
            Assert.Null(request.Header("Origin"));
            Assert.Equal("text/html", request.MediaType);
            Assert.Equal("He\r\nllo", Latin1.GetString(request.Body));
        }

        [Theory]
        [InlineData(1)]
        [InlineData(3)]
        [InlineData(1000)]
        public async Task A_body_in_chunks_is_put_together(int pieceSize)
        {
            HttpRequest request = await Read(Chunked + "5\r\nHello\r\n00001;name=\"a;b\"\r\n \r\nA \t;x\r\n0123456\r\n9\r\n000\r\nTrailer: x\r\nContent-Length: 3\r\n\r\nmore", pieceSize);

            Assert.Equal("Hello 0123456\r\n9", Latin1.GetString(request.Body));
        }

        [Theory]
        [InlineData("GET / HTTP/1.1\nHost: x\n\n")]
        [InlineData("GET / HTTP/1.1\r\nHost: x\n\r\n")]
        [InlineData("GET / HTTP/1.1\r\nHost: x\r\r\n\r\n")]
        [InlineData("GET / HTTP/1.1\r\nHost: x\ry\r\n\r\n")]
        [InlineData("GET / HTTP/1.1\r\nHost: x\0y\r\n\r\n")]
        [InlineData("GET / HTTP/1.1\r\nHost: x\x7F\r\n\r\n")]
        [InlineData("GET / HTTP/1.1\r\nHost : x\r\n\r\n")]
        [InlineData("GET / HTTP/1.1\r\nHost: x\r\n y\r\n\r\n")] // folded, an old way to write long headers
        [InlineData("GET / HTTP/1.1\r\n Host: x\r\n\r\n")]
        [InlineData("GET / HTTP/1.1\r\nHost\r\n\r\n")]
        [InlineData("GET / HTTP/1.1\r\n: x\r\n\r\n")]
        [InlineData("GET / HTTP/1.1\r\nHöst: x\r\n\r\n")]
        [InlineData("\r\nGET / HTTP/1.1\r\n\r\n")]
        [InlineData("GET /\r\n\r\n")]
        [InlineData("GET / HTTP/2.0\r\n\r\n")]
        [InlineData("GET / http/1.1\r\n\r\n")]
        [InlineData("GET  / HTTP/1.1\r\n\r\n")]
        [InlineData("GET /a b HTTP/1.1\r\n\r\n")]
        [InlineData("GET /\tHTTP/1.1\r\n\r\n")]
        [InlineData("G@T / HTTP/1.1\r\n\r\n")]
        [InlineData("GET http://localhost/ HTTP/1.1\r\n\r\n")]
        [InlineData("OPTIONS * HTTP/1.1\r\n\r\n")]
        [InlineData("\x16\x03\x01\x02\x00\x01\x00\x01")] // what a browser sends first to an https:// address
        [InlineData("GET / HTTP/1.1\r\nHost: x")]
        [InlineData("GET / HTTP/1.1\r\nHost: x\r\n")]
        public async Task What_does_not_follow_the_rules_is_refused(string request) => Assert.Equal(400, await StatusOf(request));

        [Fact]
        public async Task A_header_that_was_sent_twice_is_refused()
        {
            HttpRequest request = await Read("GET / HTTP/1.1\r\nHost: localhost\r\nAccept: a\r\nhost: localhost\r\n\r\n");

            Assert.Equal("a", request.Header("Accept"));
            Assert.Equal(400, Assert.Throws<HttpException>(() => request.Header("Host")).Status);
        }

        [Fact]
        public async Task The_address_and_the_headers_may_have_16_KB_together()
        {
            const string start = "GET / HTTP/1.1\r\nHost: localhost\r\nX: ";
            string filler = new string('x', 16 * 1024 - start.Length - 4);

            Assert.Equal(filler, (await Read(start + filler + "\r\n\r\n")).Header("X"));
            Assert.Equal(431, await StatusOf(start + filler + "x\r\n\r\n"));
            Assert.Equal(431, await StatusOf("GET /" + filler + filler));
        }

        [Fact]
        public async Task Endless_headers_are_refused()
            => Assert.Equal(431, await StatusOf("GET / HTTP/1.1\r\n" + string.Concat(Enumerable.Repeat("X: y\r\n", 3000))));

        [Theory]
        [InlineData("Content-Length: ")]
        [InlineData("Content-Length: +5")]
        [InlineData("Content-Length: -5")]
        [InlineData("Content-Length: 0x5")]
        [InlineData("Content-Length: 5.0")]
        [InlineData("Content-Length: 5, 5")]
        [InlineData("Content-Length: 5\r\nContent-Length: 5")]
        [InlineData("Content-Length: 99999999999999999999")]
        [InlineData("Content-Length: 6")] // more than arrives
        [InlineData("Content-Length: 5\r\nTransfer-Encoding: chunked")]
        [InlineData("Transfer-Encoding: chunked\r\nTransfer-Encoding: chunked")]
        [InlineData("Transfer-Encoding: gzip, chunked")]
        [InlineData("Transfer-Encoding: identity")]
        public async Task A_body_without_a_clear_length_is_refused(string headers)
            => Assert.Equal(400, await StatusOf("POST / HTTP/1.1\r\n" + headers + "\r\n\r\nHello"));

        [Theory]
        [InlineData("Hello")]
        [InlineData("\r\nHello")]
        [InlineData("-5\r\nHello\r\n0\r\n\r\n")]
        [InlineData("0x5\r\nHello\r\n0\r\n\r\n")]
        [InlineData(" 5\r\nHello\r\n0\r\n\r\n")]
        [InlineData("FFFFFFFFFFFFFFFF\r\nHello\r\n0\r\n\r\n")]
        [InlineData("10000000000000005\r\nHello\r\n0\r\n\r\n")]
        [InlineData("5\nHello\r\n0\r\n\r\n")]
        [InlineData("5\r\nHello0\r\n\r\n")]
        [InlineData("4\r\nHello\r\n0\r\n\r\n")]
        [InlineData("5\r\nHello\r\n")]
        [InlineData("5\r\nHello\r\n0\r\n")]
        public async Task Wrong_chunks_are_refused(string body) => Assert.Equal(400, await StatusOf(Chunked + body));

        [Theory]
        [InlineData("Content-Length: 10485761\r\n\r\n")]
        [InlineData("Content-Length: 9223372036854775807\r\n\r\n")]
        [InlineData("Transfer-Encoding: chunked\r\n\r\nA00001\r\n")]
        [InlineData("Transfer-Encoding: chunked\r\n\r\n1\r\na\r\nA00000\r\n")]
        [InlineData("Transfer-Encoding: chunked\r\n\r\n1\r\na\r\n7FFFFFFFFFFFFFFF\r\n")]
        public async Task A_body_over_10_MB_is_refused_before_it_arrives(string rest)
        {
            using (var connection = new Connection("POST / HTTP/1.1\r\n" + rest, rest: ""))
            {
                HttpRequest request = (await HttpRequest.ReadAsync(connection, connection.TimeIsUp))!;

                Assert.Equal(413, (await Assert.ThrowsAsync<HttpException>(() => request.ReadBodyAsync(connection.TimeIsUp))).Status);
                Assert.Equal("", connection.Written);
            }
        }

        [Theory]
        [InlineData("Expect: 100-continue\r\n", "HTTP/1.1 100 Continue\r\n\r\n")]
        [InlineData("Expect: 100-Continue\r\n", "HTTP/1.1 100 Continue\r\n\r\n")]
        [InlineData("", "")]
        public async Task Only_a_client_that_asks_is_told_to_send_the_body(string header, string answer)
        {
            using (var connection = new Connection("POST / HTTP/1.1\r\n" + header + "Content-Length: 5\r\n\r\nHello"))
            {
                HttpRequest request = (await HttpRequest.ReadAsync(connection, connection.TimeIsUp))!;
                Assert.Equal("", connection.Written); // It may still be refused.

                await request.ReadBodyAsync(connection.TimeIsUp);
                Assert.Equal(answer, connection.Written);
                Assert.Equal("Hello", request.GetText());
            }
        }

        [Fact]
        public async Task A_client_that_expects_something_else_is_refused()
            => Assert.Equal(417, await StatusOf("POST / HTTP/1.1\r\nExpect: 200-ok\r\nContent-Length: 5\r\n\r\nHello"));

        [Theory]
        [InlineData("GET / HTTP/1.1\r\nHost: loc", "")]
        [InlineData("POST / HTTP/1.1\r\nContent-Length: 5\r\n\r\nHel", "")]
        [InlineData("POST / HTTP/1.1\r\nTransfer-Encoding: chunked\r\n\r\n5\r\nHello\r\n0\r\n", "Trailer: x\r\n")] // never stops sending
        public async Task A_client_does_not_get_more_time_than_the_limit(string start, string rest)
            => Assert.Equal(408, await StatusOf(start, rest));

        [Fact]
        public async Task A_connection_without_any_data_is_not_a_request()
        {
            foreach (string? rest in new[] { null, "" })
            {
                using (var connection = new Connection("", rest: rest)) Assert.Null(await HttpRequest.ReadAsync(connection, connection.TimeIsUp));
            }
        }

        [Theory]
        [InlineData("text/plain", "utf-8")]
        [InlineData("text/html;charset=UTF-8", "utf-8")]
        [InlineData("text/html; boundary=x; Charset = \"windows-1254\"", "windows-1254")]
        [InlineData("text/plain; charset=iso-8859-9", "iso-8859-9")]
        [InlineData("text/plain; charset=utf-16", "utf-16")]
        public void The_body_is_read_in_the_encoding_of_the_client(string contentType, string encoding)
        {
            const string text = "Çiğ köfte, ŞIŞ ışık İ";
            TestRequest.Get(); // makes the encodings of Windows known
            Encoding known = Encoding.GetEncoding(encoding);

            Assert.Equal(text, TestRequest.Post("/", contentType, known.GetBytes(text)).GetText());
            Assert.Equal(text, TestRequest.Post("/", contentType, known.GetPreamble().Concat(known.GetBytes(text)).ToArray()).GetText());
        }

        [Fact]
        public void Text_in_a_wrong_encoding_is_refused_instead_of_printed_wrong()
        {
            HttpException unnamed = Assert.Throws<HttpException>(() => TestRequest.Post("/", "text/plain", new byte[] { 0xDE, (byte)'i', 0xFE }).GetText());
            HttpException unknown = Assert.Throws<HttpException>(() => TestRequest.Post("/", "text/plain; charset=klingon", "x").GetText());

            Assert.Equal(400, unnamed.Status);
            Assert.Contains("charset=windows-1254", unnamed.Message);
            Assert.Equal(415, unknown.Status);
            Assert.Contains("klingon", unknown.Message);
        }

        [Fact]
        public void The_query_string_is_decoded()
        {
            HttpRequest request = TestRequest.Post("/?printer=K%C3%BCche+1%2B%26&&data={%22a%22:1}&x=a=b&flag&=y&Şube=ğ", "text/plain", "");

            Assert.Equal(new[] { "printer:Küche 1+&", "data:{\"a\":1}", "x:a=b", "flag:", ":y", "Şube:ğ" }, request.GetQuery().Select(pair => pair.Key + ":" + pair.Value));
        }

        [Theory]
        [InlineData("a=100%")]
        [InlineData("a=%2")]
        [InlineData("a=%zz")]
        [InlineData("a=%+1")]
        [InlineData("%u015E=1")]
        [InlineData("a=%DE")] // not UTF-8
        [InlineData("a=%C0%AF")]
        public void A_wrong_query_string_is_refused(string query)
        {
            HttpRequest request = TestRequest.Post("/?" + query, "text/plain", "");

            Assert.Equal(400, Assert.Throws<HttpException>(() => request.GetQuery().ToList()).Status);
        }

        private const string Chunked = "POST / HTTP/1.1\r\nTransfer-Encoding: Chunked\r\n\r\n";

        private static async Task<HttpRequest> Read(string sent, int pieceSize = 1000, string? rest = null)
        {
            using (var connection = new Connection(sent, pieceSize, rest))
            {
                HttpRequest request = (await HttpRequest.ReadAsync(connection, connection.TimeIsUp))!;
                await request.ReadBodyAsync(connection.TimeIsUp);
                return request;
            }
        }

        private static async Task<int> StatusOf(string sent, string? rest = null) => (await Assert.ThrowsAsync<HttpException>(() => Read(sent, rest: rest))).Status;

        /// <summary>The side of the server of a network connection.</summary>
        private sealed class Connection : MemoryStream
        {
            private readonly int _pieceSize;
            private readonly string? _rest;
            private readonly TaskCompletionSource<bool> _timeIsUp = new TaskCompletionSource<bool>();
            private int _repeated;

            /// <param name="pieceSize">How many bytes arrive at once.</param>
            /// <param name="rest">What the client does at the end: null = it closes the connection, "" = nothing at all, otherwise it sends this again and again.</param>
            public Connection(string sent, int pieceSize = 1000, string? rest = null) : base(Latin1.GetBytes(sent))
            {
                _pieceSize = pieceSize;
                _rest = rest;
            }

            /// <summary>What the server has sent.</summary>
            public string Written { get; private set; } = "";

            /// <summary>Ends as soon as the client only wastes the time of the server.</summary>
            public Task TimeIsUp => _timeIsUp.Task;

            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            {
                if (Position < Length || _rest == null) return base.ReadAsync(buffer, offset, Math.Min(count, _pieceSize), cancellationToken);
                _timeIsUp.TrySetResult(true);
                if (_rest.Length == 0) return new TaskCompletionSource<int>().Task;
                if (++_repeated > 100) throw new InvalidOperationException("Nobody stops this client.");
                return Task.FromResult(Latin1.GetBytes(_rest, 0, _rest.Length, buffer, offset));
            }

            public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            {
                Written += Latin1.GetString(buffer, offset, count);
                return Task.CompletedTask;
            }
        }
    }
}
