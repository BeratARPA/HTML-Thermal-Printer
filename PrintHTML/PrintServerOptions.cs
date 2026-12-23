using System;
using System.Collections.Generic;
using PrintHTML.Core.Services;

namespace PrintHTML
{
    /// <summary>How the local print service works.</summary>
    internal sealed class PrintServerOptions
    {
        public const int DefaultPort = 9123;

        /// <summary>0 = any free port.</summary>
        public int Port { get; set; } = DefaultPort;

        /// <summary>Web pages that may print besides those on this computer, for example "https://pos.example.com"; "*" = every page.</summary>
        public List<string> AllowedOrigins { get; } = new List<string>();

        /// <summary>When set, every request has to send this text.</summary>
        public string? Token { get; set; }

        /// <summary>Printer, paper and so on for requests that do not name them.</summary>
        public PrintOptions Defaults { get; set; } = new PrintOptions();

        /// <summary>Time for a client to send the request line and the headers.</summary>
        public TimeSpan HeaderTimeout { get; set; } = TimeSpan.FromSeconds(10);

        /// <summary>Time for a client to send the body.</summary>
        public TimeSpan BodyTimeout { get; set; } = TimeSpan.FromSeconds(30);

        /// <summary>How long a client waits for its turn when too many others are connected.</summary>
        public TimeSpan BusyTimeout { get; set; } = TimeSpan.FromSeconds(5);
    }
}
