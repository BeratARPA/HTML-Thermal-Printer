using System;
using System.Collections.Generic;

namespace PrintHTML
{
    /// <summary>Refuses a request with an HTTP status code and a reason for the client.</summary>
    internal sealed class HttpException : Exception
    {
        /// <param name="headers">Complete header lines for the answer, for example "Allow: POST".</param>
        public HttpException(int status, string message, params string[] headers) : base(message)
        {
            Status = status;
            Headers = headers;
        }

        public int Status { get; }

        public IReadOnlyList<string> Headers { get; }
    }
}
