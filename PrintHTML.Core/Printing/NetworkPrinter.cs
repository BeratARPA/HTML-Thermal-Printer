using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using PrintHTML.Core.Helpers;
using PrintHTML.Core.Services;

namespace PrintHTML.Core.Printing
{
    /// <summary>A printer that takes ESC/POS commands over TCP.</summary>
    internal sealed class NetworkPrinter
    {
        private const int DefaultPort = 9100;
        private const int ConnectTimeout = 5000;
        private const int StatusConnectTimeout = 2000;
        private const int SendTimeout = 15000;
        private const int AnswerTimeout = 1000;
        private const int ChunkSize = 8192;

        /// <summary>For every printer a task that ends with its last job and never fails.</summary>
        private static readonly Dictionary<string, Task> Lines = new Dictionary<string, Task>();

        private readonly string _host;
        private readonly int _port;
        private readonly string _name;

        /// <param name="address"><c>tcp://host[:port]</c>, with IPv6 addresses in brackets.</param>
        public NetworkPrinter(string address)
        {
            bool isPortZero = address.TrimEnd(' ', '/').EndsWith(":0", StringComparison.Ordinal); // for .NET Framework that is the same as no port
            if (!Uri.TryCreate(address.Trim(), UriKind.Absolute, out Uri? uri) || uri.Host.Length == 0 || uri.PathAndQuery.Trim('/').Length > 0 || isPortZero)
                throw new PrintException($"'{address}' is not a printer address. Example: tcp://192.168.1.50:9100");
            _host = uri.DnsSafeHost;
            _port = uri.Port < 0 ? DefaultPort : uri.Port;
            _name = uri.Host + ":" + _port;
        }

        public override string ToString() => _name;

        public static bool IsAddress(string? printerName)
            => printerName != null && printerName.TrimStart().StartsWith("tcp://", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Sends the parts in the background, after all earlier jobs of the same printer. A printer that is switched off costs many seconds,
        /// and the others must not wait for it. The token cancels the job as long as nothing has been sent.
        /// </summary>
        public Task SendAsync(IEnumerable<byte[]> parts, CancellationToken cancellationToken)
        {
            lock (Lines)
            {
                Task earlier = Lines.TryGetValue(_name, out Task? line) ? line : Task.CompletedTask;
                // LongRunning is a thread of its own, because the thread pool can be busy.
                Task job = earlier.ContinueWith(_ => Send(parts), cancellationToken, TaskContinuationOptions.LongRunning, TaskScheduler.Default);
                // A cancelled job ends at once, but the next one still waits for those before it. An error is only for the one who prints.
                Lines[_name] = Task.WhenAll(earlier, job).ContinueWith(both => both.Exception, CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                return job;
            }
        }

        /// <summary>Waits until everything is sent, for a program that ends.</summary>
        public static void WaitForAll(TimeSpan timeout)
        {
            Task[] lines;
            lock (Lines) lines = Lines.Values.ToArray();
            Task.WaitAll(lines, timeout);
        }

        /// <summary>Sends all parts, one after the other, over one connection.</summary>
        public void Send(IEnumerable<byte[]> parts)
        {
            using (Socket socket = Connect(ConnectTimeout))
            {
                try
                {
                    // Every chunk gets the full timeout, because the printer takes the data only as fast as it prints.
                    foreach (byte[] part in parts)
                        for (int sent = 0; sent < part.Length;)
                            sent += socket.Send(part, sent, Math.Min(ChunkSize, part.Length - sent), SocketFlags.None);
                }
                catch (SocketException ex)
                {
                    throw new PrintException($"Printer {_name} stopped accepting data. It may be out of paper.", ex);
                }
                Finish(socket);
            }
        }

        /// <summary>Asks for the printer status. A printer that does not answer counts as ready, because it accepted the connection.</summary>
        public PrinterProblems GetProblems()
        {
            using (Socket socket = Connect(StatusConnectTimeout))
            {
                var problems = PrinterProblems.None;
                foreach (byte question in new byte[] { 1, 2, 4 })
                {
                    byte? answer = Ask(socket, question);
                    if (answer == null) break;
                    problems |= Decode(question, answer.Value);
                }
                Finish(socket);
                return problems;
            }
        }

        /// <summary>Reads the answer to DLE EOT 1 (printer), 2 (reason for being offline) or 4 (paper sensors).</summary>
        internal static PrinterProblems Decode(byte question, byte answer)
        {
            var problems = PrinterProblems.None;
            switch (question)
            {
                case 1:
                    if ((answer & 0x08) != 0) problems |= PrinterProblems.Offline;
                    break;
                case 2:
                    if ((answer & 0x04) != 0) problems |= PrinterProblems.CoverOpen;
                    if ((answer & 0x20) != 0) problems |= PrinterProblems.PaperOut;
                    if ((answer & 0x40) != 0) problems |= PrinterProblems.Error;
                    break;
                case 4:
                    if ((answer & 0x0C) != 0) problems |= PrinterProblems.PaperLow;
                    if ((answer & 0x60) != 0) problems |= PrinterProblems.PaperOut;
                    break;
            }
            return problems;
        }

        private static byte? Ask(Socket socket, byte question)
        {
            try
            {
                socket.Send(new byte[] { 0x10, 0x04, question });
                socket.ReceiveTimeout = AnswerTimeout;
                var answer = new byte[1];
                for (int i = 0; i < 64 && socket.Receive(answer) == 1; i++)
                {
                    // Bits 1 and 4 are always set, bits 0 and 7 never. Other bytes are messages nobody asked for.
                    if ((answer[0] & 0x93) == 0x12) return answer[0];
                }
            }
            catch (SocketException)
            {
                // no answer
            }
            return null;
        }

        private Socket Connect(int timeout)
        {
            // This constructor makes a socket for IPv4 and IPv6.
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { SendTimeout = SendTimeout };
            Exception? problem = null;
            // On a thread of its own: BeginConnect would wait for the thread pool, and in a busy program that can take seconds.
            var connecting = new Thread(() =>
            {
                try
                {
                    socket.Connect(_host, _port);
                }
                catch (Exception ex)
                {
                    problem = ex;
                }
            }) { IsBackground = true };
            connecting.Start();
            // Taken before the socket is closed, because that gives a thread that is still trying another problem.
            Exception? reason = connecting.Join(timeout) ? problem : new SocketException((int)SocketError.TimedOut);
            if (reason == null) return socket;
            socket.Dispose(); // also ends the thread
            throw new PrintException($"Printer {_name} cannot be reached.", reason);
        }

        /// <summary>
        /// Says that nothing more follows and waits a moment for the printer to close the connection.
        /// Closing at once could reset the connection and lose what the printer has not read yet.
        /// </summary>
        private static void Finish(Socket socket)
        {
            try
            {
                socket.Shutdown(SocketShutdown.Send);
                socket.ReceiveTimeout = AnswerTimeout;
                var ignored = new byte[256];
                Stopwatch watch = Stopwatch.StartNew();
                while (socket.Receive(ignored) > 0 && watch.ElapsedMilliseconds < AnswerTimeout) { }
            }
            catch (SocketException)
            {
                // The data has been handed over, so this is no reason to report a failed print.
            }
        }
    }
}
