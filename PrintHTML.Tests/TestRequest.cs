using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace PrintHTML.Tests
{
    /// <summary>Makes HTTP requests for tests that need no network.</summary>
    internal static class TestRequest
    {
        /// <param name="headers">Complete lines, for example "Host: localhost".</param>
        public static HttpRequest Get(params string[] headers) => Read("GET / HTTP/1.1", headers, new byte[0]);

        public static HttpRequest Post(string address, string contentType, string body) => Post(address, contentType, Encoding.UTF8.GetBytes(body));

        public static HttpRequest Post(string address, string contentType, byte[] body)
            => Read("POST " + address + " HTTP/1.1", new[] { "Content-Type: " + contentType, "Content-Length: " + body.Length }, body);

        private static HttpRequest Read(string firstLine, string[] headers, byte[] body)
        {
            byte[] head = Encoding.UTF8.GetBytes(string.Join("\r\n", new[] { firstLine }.Concat(headers)) + "\r\n\r\n");
            Task never = new TaskCompletionSource<bool>().Task;
            HttpRequest request = HttpRequest.ReadAsync(new MemoryStream(head.Concat(body).ToArray()), never).GetAwaiter().GetResult()!;
            request.ReadBodyAsync(never).GetAwaiter().GetResult();
            return request;
        }
    }
}
