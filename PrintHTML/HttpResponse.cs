using System;
using System.Collections.Generic;
using System.Net;
using System.Text;

namespace PrintHTML
{
    /// <summary>One HTTP answer. The connection is closed after it.</summary>
    internal sealed class HttpResponse
    {
        private readonly string? _contentType;
        private readonly byte[] _body;

        /// <param name="contentType">Null for an answer without a body.</param>
        public HttpResponse(int status, string? contentType = null, byte[]? body = null)
        {
            Status = status;
            _contentType = contentType;
            _body = body ?? Array.Empty<byte>();
        }

        public int Status { get; }

        /// <summary>Complete lines for this answer only, for example "Allow: POST".</summary>
        public List<string> Headers { get; } = new List<string>();

        // Some old clients read text without a charset in the code page of Windows.
        public static HttpResponse FromJson(string json, int status = 200)
            => new HttpResponse(status, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json));

        public static HttpResponse Error(int status, string message) => FromJson("{\"ok\":false,\"error\":" + Json.Quote(message) + "}", status);

        /// <param name="withoutBody">For the answer to HEAD, which has the headers of the answer to GET.</param>
        public byte[] ToBytes(bool withoutBody = false)
        {
            var head = new StringBuilder("HTTP/1.1 " + Status + " " + (HttpStatusCode)Status + "\r\n");
            if (_contentType != null) head.Append("Content-Type: " + _contentType + "\r\nContent-Length: " + _body.Length + "\r\n");
            foreach (string header in Headers) head.Append(header).Append("\r\n");
            // Browsers must neither guess another type nor keep the answer.
            head.Append("X-Content-Type-Options: nosniff\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");

            byte[] headBytes = Encoding.GetEncoding("iso-8859-1").GetBytes(head.ToString());
            if (withoutBody || _body.Length == 0) return headBytes;
            var answer = new byte[headBytes.Length + _body.Length];
            headBytes.CopyTo(answer, 0);
            _body.CopyTo(answer, headBytes.Length);
            return answer;
        }
    }
}
