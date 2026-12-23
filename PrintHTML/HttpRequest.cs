using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace PrintHTML
{
    /// <summary>
    /// One HTTP/1.1 request. Reading is strict: what can be understood in two ways is refused, because it could be used
    /// to get around the rules of the print service.
    /// </summary>
    internal sealed class HttpRequest
    {
        /// <summary>Limit for the request line and all headers together, in bytes.</summary>
        public const int MaxHeadSize = 16 * 1024;

        /// <summary>Limit for the body, in bytes.</summary>
        public const int MaxBodySize = 10 * 1024 * 1024;

        private static readonly Regex Name = new Regex(@"^[!#$%&'*+\-.^_`|~0-9A-Za-z]+\z", RegexOptions.CultureInvariant); // of a method or header
        private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, throwOnInvalidBytes: true);

        private readonly Stream _stream;
        private readonly List<KeyValuePair<string, string>> _headers = new List<KeyValuePair<string, string>>();
        private readonly byte[] _buffer = new byte[8192];
        private int _position, _end; // of the bytes in the buffer that are still to be read
        private Task _deadline;

#if NET
        // .NET Framework knows the encodings of all languages without this.
        static HttpRequest() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
#endif

        private HttpRequest(Stream stream, Task deadline)
        {
            _stream = stream;
            _deadline = deadline;
        }

        public string Method { get; private set; } = "";

        /// <summary>The path exactly as it was sent, without the query string.</summary>
        public string Path { get; private set; } = "";

        /// <summary>What follows the question mark, still encoded.</summary>
        public string Query { get; private set; } = "";

        /// <summary>Empty until <see cref="ReadBodyAsync"/> has read it.</summary>
        public byte[] Body { get; private set; } = Array.Empty<byte>();

        /// <summary>For example "application/json", in lower case; empty when the client does not name it.</summary>
        public string MediaType => (Header("Content-Type") ?? "").Split(';')[0].Trim().ToLowerInvariant();

        /// <summary>Reads the request line and the headers. Returns null when nothing was sent at all.</summary>
        /// <param name="deadline">Ends when the time is over.</param>
        /// <exception cref="HttpException">The request cannot be understood, or it did not arrive in time.</exception>
        public static async Task<HttpRequest?> ReadAsync(Stream stream, Task deadline)
        {
            var request = new HttpRequest(stream, deadline);
            try
            {
                await request.ReceiveAsync();
            }
            catch (HttpException)
            {
                return null; // Browsers open connections in advance and close many of them without using them.
            }
            await request.ReadHeadAsync();
            return request;
        }

        /// <summary>The value of a header, or null.</summary>
        /// <exception cref="HttpException">The header was sent more than once, so nobody knows which one counts.</exception>
        public string? Header(string name)
        {
            string[] values = _headers.Where(header => header.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(header => header.Value).ToArray();
            if (values.Length > 1) throw new HttpException(400, $"The header {name} was sent {values.Length} times. Send it once.");
            return values.FirstOrDefault();
        }

        /// <summary>Reads the <see cref="Body"/>, if there is one.</summary>
        /// <param name="deadline">Ends when the time is over.</param>
        /// <exception cref="HttpException">The body cannot be understood, is too large, or did not arrive in time.</exception>
        public async Task ReadBodyAsync(Task deadline)
        {
            _deadline = deadline;
            string? length = Header("Content-Length"), coding = Header("Transfer-Encoding"), expectation = Header("Expect");
            long size = 0;
            if (length != null && coding != null) throw new HttpException(400, "Send either Content-Length or Transfer-Encoding, not both.");
            if (length != null && !long.TryParse(length, NumberStyles.None, CultureInfo.InvariantCulture, out size))
                throw new HttpException(400, "Content-Length has to be the number of bytes in the body.");
            if (coding != null && !Is(coding, "chunked")) throw new HttpException(400, "The only Transfer-Encoding that can be used here is chunked.");
            if (expectation != null && !Is(expectation, "100-continue")) throw new HttpException(417, "The only Expect header that can be used here is 100-continue.");
            CheckBodySize(size);

            if (expectation != null)
            {
                // The client waits for this before it sends the body.
                byte[] go = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");
                await _stream.WriteAsync(go, 0, go.Length);
            }
            using (var body = new MemoryStream())
            {
                if (coding == null) await CopyAsync(body, size);
                else await CopyChunksAsync(body);
                Body = body.ToArray();
            }
        }

        /// <summary>The body as text, in the encoding of the Content-Type header or in UTF-8.</summary>
        /// <exception cref="HttpException">The encoding is not known or wrong. A wrong letter would only be noticed on paper.</exception>
        public string GetText()
        {
            Match charset = Regex.Match(Header("Content-Type") ?? "", @";\s*charset\s*=\s*""?([^"";\s]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            string name = charset.Success ? charset.Groups[1].Value : "utf-8";
            try
            {
                string text = Encoding.GetEncoding(name, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback).GetString(Body);
                return text.StartsWith("\uFEFF", StringComparison.Ordinal) ? text.Substring(1) : text; // byte order mark
            }
            catch (DecoderFallbackException)
            {
                throw new HttpException(400, $"The body is not valid {name} text. Send it as UTF-8, or name its encoding: Content-Type: text/plain; charset=windows-1254");
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException)
            {
                throw new HttpException(415, $"The encoding '{name}' is not known. Use utf-8.");
            }
        }

        /// <summary>The names and values of the query string.</summary>
        /// <exception cref="HttpException">The query string is not encoded correctly.</exception>
        public IEnumerable<KeyValuePair<string, string>> GetQuery()
            => from part in Query.Split('&')
               where part.Length > 0
               let mark = part.IndexOf('=')
               select mark < 0
                   ? new KeyValuePair<string, string>(DecodeUrl(part), "")
                   : new KeyValuePair<string, string>(DecodeUrl(part.Substring(0, mark)), DecodeUrl(part.Substring(mark + 1)));

        private static bool Is(string value, string expected) => value.Equals(expected, StringComparison.OrdinalIgnoreCase);

        private static void CheckBodySize(long size)
        {
            if (size > MaxBodySize) throw new HttpException(413, $"The body is too large. At most {MaxBodySize >> 20} MB are allowed.");
        }

        private async Task ReadHeadAsync()
        {
            int left = MaxHeadSize;
            string line = await ReadLineAsync(left);
            string[] parts = line.Split(' ');
            if (parts.Length != 3 || !Name.IsMatch(parts[0]) || !parts[1].StartsWith("/", StringComparison.Ordinal) || (parts[2] != "HTTP/1.1" && parts[2] != "HTTP/1.0"))
                throw NotHttp();
            Method = parts[0];
            int mark = parts[1].IndexOf('?');
            Path = mark < 0 ? parts[1] : parts[1].Substring(0, mark);
            Query = mark < 0 ? "" : parts[1].Substring(mark + 1);

            while (true)
            {
                left -= line.Length + 2;
                line = await ReadLineAsync(left);
                if (line.Length == 0) return;
                // A blank in front of the colon or at the beginning of the line (an old way to continue the line before) is no part of a name.
                int colon = line.IndexOf(':');
                if (colon < 0 || !Name.IsMatch(line.Substring(0, colon))) throw NotHttp();
                _headers.Add(new KeyValuePair<string, string>(line.Substring(0, colon), line.Substring(colon + 1).Trim(' ', '\t')));
            }
        }

        private static HttpException NotHttp()
            => new HttpException(400, "This is not a correct HTTP/1.1 request. The address has to start with http://, not https://, and a blank in it is written as %20.");

        /// <summary>Reads up to the next line end (always CR LF) and returns the line without it. Every character stands for one byte.</summary>
        private async Task<string> ReadLineAsync(int maxSize)
        {
            var line = new StringBuilder();
            while (true)
            {
                if (_position == _end) await ReceiveAsync();
                char c = (char)_buffer[_position++];
                bool afterReturn = line.Length > 0 && line[line.Length - 1] == '\r';
                if (afterReturn && c == '\n') return line.ToString(0, line.Length - 1);
                if (afterReturn || (c < ' ' && c != '\t' && c != '\r') || c == '\x7F') throw NotHttp();
                if (line.Length + 1 >= maxSize)
                    throw new HttpException(431, $"The address and the headers are too long. At most {MaxHeadSize >> 10} KB are allowed; send long texts in the body.");
                line.Append(c);
            }
        }

        private async Task CopyAsync(Stream target, long count)
        {
            while (count > 0)
            {
                if (_position == _end) await ReceiveAsync();
                int part = (int)Math.Min(count, _end - _position);
                target.Write(_buffer, _position, part);
                _position += part;
                count -= part;
            }
        }

        /// <summary>Reads the parts of a body whose size the client did not know in advance. Each part starts with its size on a line.</summary>
        private async Task CopyChunksAsync(Stream target)
        {
            while (true)
            {
                string line = await ReadLineAsync(MaxHeadSize);
                // The size may be followed by an extension that nobody uses.
                if (!long.TryParse(line.Split(';')[0].TrimEnd(' ', '\t'), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out long size) || size < 0)
                    throw NotChunked();
                if (size == 0) break;
                CheckBodySize(size);
                CheckBodySize(target.Length + size);
                await CopyAsync(target, size);
                if ((await ReadLineAsync(MaxHeadSize)).Length > 0) throw NotChunked();
            }
            while ((await ReadLineAsync(MaxHeadSize)).Length > 0) { } // headers at the end, which nobody uses either
        }

        private static HttpException NotChunked() => new HttpException(400, "The body does not follow the rules of Transfer-Encoding: chunked.");

        /// <summary>Fills the buffer with what has arrived.</summary>
        private async Task ReceiveAsync()
        {
            Task<int> receiving = _stream.ReadAsync(_buffer, 0, _buffer.Length);
            if (!await receiving.EndsBefore(_deadline)) throw new HttpException(408, "The request did not arrive in time. Send it again.");
            _position = 0;
            _end = receiving.Result;
            if (_end == 0) throw new HttpException(400, "The request ends too early.");
        }

        /// <summary>Reads percent-encoding: "K%C3%BCche+1" is "Küche 1".</summary>
        private static string DecodeUrl(string text)
        {
            var bytes = new List<byte>(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] != '%')
                {
                    bytes.Add(text[i] == '+' ? (byte)' ' : (byte)text[i]);
                    continue;
                }
                if (i + 2 >= text.Length || !Uri.IsHexDigit(text[i + 1]) || !Uri.IsHexDigit(text[i + 2]))
                    throw new HttpException(400, "The query string is not encoded correctly. Write a percent sign as %25.");
                bytes.Add(Convert.ToByte(text.Substring(i + 1, 2), 16));
                i += 2;
            }
            try
            {
                return StrictUtf8.GetString(bytes.ToArray());
            }
            catch (DecoderFallbackException)
            {
                throw new HttpException(400, "The query string is not encoded correctly. Encode special characters as UTF-8.");
            }
        }
    }
}
