using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using PrintHTML.Core.Services;

namespace PrintHTML
{
    /// <summary>
    /// Decides who may use the print service. Every web page that is open on this computer can send requests to it,
    /// so this checks what the browser says about the page (Host, Origin, Sec-Fetch-Site). A page cannot change that.
    /// </summary>
    internal sealed class AccessRules
    {
        private const string ThisComputer = @"(localhost|127\.0\.0\.1|\[::1\])(:[0-9]{1,5})?\z";
        private static readonly Regex LocalHost = new Regex("^" + ThisComputer, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex LocalOrigin = new Regex("^https?://" + ThisComputer, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private readonly bool _everyPage;
        private readonly HashSet<string> _origins;
        private readonly string _token;

        /// <exception cref="PrintException">An allowed web page is not an address, or the token is empty or cannot be sent.</exception>
        public AccessRules(PrintServerOptions options)
        {
            _everyPage = options.AllowedOrigins.Contains("*");
            _origins = new HashSet<string>(options.AllowedOrigins.Where(page => page != "*").Select(page => ToOrigin(page)
                ?? throw new PrintException($"'{page}' is not the address of a web page. Example: https://pos.example.com")), StringComparer.OrdinalIgnoreCase);
            _token = (options.Token ?? "").Trim();
            if (options.Token != null && _token.Length == 0) throw new PrintException("The token is empty. Choose a text for it, or start the service without a token.");
            if (_token.Any(c => c < ' ' || c > '~'))
                throw new PrintException("The token may only have English letters, digits and signs, because browsers cannot send others.");
        }

        /// <summary>
        /// Refuses requests for other names. A hostile page can give its own name the address 127.0.0.1 (DNS rebinding).
        /// Then the browser takes this service for a part of the page, but it still sends that name.
        /// </summary>
        public static void CheckHost(HttpRequest request)
        {
            string host = request.Header("Host") ?? throw new HttpException(400, "The Host header is missing.");
            if (!LocalHost.IsMatch(host)) throw new HttpException(403, "Use the print service as http://localhost, not with another name or address.");
        }

        /// <summary>Refuses web pages that are not allowed. Returns the origin of the page, or null when the request does not name one.</summary>
        public string? CheckOrigin(HttpRequest request)
        {
            string? origin = request.Header("Origin");
            // Pictures and links of a page come without its origin, but browsers tell when the page is a foreign one.
            bool isForeign = origin == null
                ? string.Equals(request.Header("Sec-Fetch-Site"), "cross-site", StringComparison.OrdinalIgnoreCase)
                : !LocalOrigin.IsMatch(origin) && !_origins.Contains(origin);
            if (isForeign && !_everyPage)
                throw new HttpException(403, $"The web page '{origin ?? "unknown"}' may not use the print service. "
                    + "Start the service with --allow and the address of the page, or with --allow * for every page.");
            return origin;
        }

        public void CheckToken(HttpRequest request)
        {
            if (_token.Length == 0) return;
            string authorization = request.Header("Authorization") ?? "";
            string bearer = authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? authorization.Substring(7).Trim() : "";
            if (!IsToken(bearer) && !IsToken(request.Header("X-Token") ?? ""))
                throw new HttpException(401, "The token is missing or wrong. Send the header Authorization: Bearer <token> or X-Token: <token>.", "WWW-Authenticate: Bearer");
        }

        /// <summary>Takes the same time wherever the first wrong character is. Otherwise the token could be guessed one character after the other.</summary>
        private bool IsToken(string text)
        {
            int difference = text.Length ^ _token.Length;
            for (int i = 0; i < text.Length; i++) difference |= text[i] ^ _token[i % _token.Length];
            return difference == 0;
        }

        /// <summary>
        /// Writes the address of a page like browsers do: "https://POS.example.com:443/sales" becomes "https://pos.example.com",
        /// and the letters of other languages become xn--... Returns null when it is not the address of a web page.
        /// </summary>
        public static string? ToOrigin(string page)
        {
            try
            {
                var address = new Uri(page.Trim());
                if (address.IsFile || address.Host.Length == 0) return null;
                string host = address.HostNameType == UriHostNameType.Dns ? address.IdnHost : address.Host;
                return address.Scheme + "://" + host + (address.IsDefaultPort ? "" : ":" + address.Port);
            }
            catch (UriFormatException)
            {
                return null; // no address, or one with characters that no address can have
            }
        }
    }
}
