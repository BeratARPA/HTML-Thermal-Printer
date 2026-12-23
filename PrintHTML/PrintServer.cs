using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using PrintHTML.Core.Services;

namespace PrintHTML
{
    /// <summary>
    /// Lets programs and web pages on this computer print over HTTP. This class takes the connections, one request each;
    /// <see cref="PrintApi"/> knows the answers.
    /// </summary>
    internal sealed class PrintServer : IDisposable
    {
        private const int MaxConnections = 32;
        private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(3);

        private readonly PrintServerOptions _options;
        private readonly List<TcpListener> _listeners = new List<TcpListener>();
        private readonly ConcurrentDictionary<TcpClient, Task> _connections = new ConcurrentDictionary<TcpClient, Task>();
        private readonly SemaphoreSlim _free = new SemaphoreSlim(MaxConnections);
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();
        private int _port;

        public PrintServer(PrintServerOptions options)
        {
            _options = options;
            _port = options.Port;
        }

        /// <summary>For example "http://localhost:9123"; known after <see cref="Start"/>.</summary>
        public string Address => "http://localhost:" + _port;

        /// <summary>Raised on a background thread after every POST /print that was printed, or that failed because of its content or the printer.</summary>
        public event Action<PrintServerJob>? Finished;

        /// <exception cref="PrintException">The port cannot be used, or one of the options is wrong.</exception>
        public void Start()
        {
            var api = new PrintApi(_options, job => Finished?.Invoke(job));
            if (_port < 0 || _port > IPEndPoint.MaxPort) throw new PrintException($"There is no port {_port}. Choose a number from 1 to {IPEndPoint.MaxPort}.");
            foreach (IPAddress address in new[] { IPAddress.Loopback, IPAddress.IPv6Loopback })
            {
                try
                {
                    // Exclusive, so that no other program can take over the port and receive what is meant for the printer.
                    var listener = new TcpListener(address, _port) { ExclusiveAddressUse = true };
                    listener.Start();
                    _listeners.Add(listener);
                    _port = ((IPEndPoint)listener.LocalEndpoint).Port;
                }
                catch (SocketException ex)
                    when (_listeners.Count == 0 || ex.SocketErrorCode == SocketError.AddressAlreadyInUse || ex.SocketErrorCode == SocketError.AccessDenied)
                {
                    Dispose();
                    throw new PrintException($"Port {_port} is already in use. If the print service is not running already, choose another port.", ex);
                }
                catch (SocketException)
                {
                    // IPv6 is switched off on this computer.
                }
            }
            // Task.Run also keeps all this away from the thread of a window.
            foreach (TcpListener listener in _listeners) Task.Run(() => AcceptAsync(listener, api));
        }

        /// <summary>Stops the service. Jobs that are being printed get a moment to end.</summary>
        public void Dispose()
        {
            _stop.Cancel();
            foreach (TcpListener listener in _listeners) listener.Stop();
            Task.WaitAll(_connections.Values.ToArray(), StopTimeout);
            foreach (TcpClient client in _connections.Keys) client.Close();
        }

        private async Task AcceptAsync(TcpListener listener, PrintApi api)
        {
            while (!_stop.IsCancellationRequested)
            {
                TcpClient? client = null;
                try
                {
                    client = await listener.AcceptTcpClientAsync();
                    bool isFree = await _free.WaitAsync(_options.BusyTimeout, _stop.Token);
                    Task serving = Task.Run(() => ServeAsync(client, isFree ? api : null));
                    _connections[client] = serving;
                    _ = serving.ContinueWith(ended => _connections.TryRemove(client, out Task? _));
                }
                catch (Exception)
                {
                    // The client is gone already, or the service stops. The short pause saves the processor when an error comes again and again.
                    client?.Close();
                    await Task.Delay(10);
                }
            }
        }

        /// <param name="api">Null when too many clients are connected.</param>
        private async Task ServeAsync(TcpClient client, PrintApi? api)
        {
            try
            {
                NetworkStream stream = client.GetStream();
                byte[]? answer = api == null
                    ? HttpResponse.Error(503, "The print service is busy. Try again in a moment.").ToBytes()
                    : await api.AnswerAsync(stream, _stop.Token);
                if (answer == null || !await stream.WriteAsync(answer, 0, answer.Length).EndsBefore(Task.Delay(SendTimeout))) return;

                // Closing at once would reset the connection when something is left to read, and the client could lose the answer.
                // Windows also gives an exclusive port free only after both sides have ended their connections.
                client.Client.Shutdown(SocketShutdown.Send);
                Task end = Task.Delay(CloseTimeout);
                var rest = new byte[64 * 1024];
                Task<int> reading;
                do reading = stream.ReadAsync(rest, 0, rest.Length);
                while (await reading.EndsBefore(end) && await reading > 0);
            }
            catch (Exception)
            {
                // This client is gone. The service goes on for the others.
            }
            finally
            {
                client.Close();
                if (api != null) _free.Release();
            }
        }
    }

    /// <summary>One finished print request.</summary>
    internal sealed class PrintServerJob
    {
        public PrintServerJob(string printer, string? error)
        {
            Printer = printer;
            Error = error;
        }

        /// <summary>Name of the printer; empty for the default printer.</summary>
        public string Printer { get; }

        /// <summary>Why it failed, or null.</summary>
        public string? Error { get; }
    }
}
