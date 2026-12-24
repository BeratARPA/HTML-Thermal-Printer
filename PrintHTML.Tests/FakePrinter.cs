using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace PrintHTML.Tests
{
    /// <summary>A network printer for tests. It takes one connection after the other and keeps what each of them sent.</summary>
    internal sealed class FakePrinter : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly BlockingCollection<byte[]> _jobs = new BlockingCollection<byte[]>();
        private readonly Dictionary<byte, byte> _status;

        /// <param name="status">Answers to DLE EOT n; other questions stay without an answer.</param>
        public FakePrinter(Dictionary<byte, byte>? status = null, IPAddress? address = null)
        {
            _status = status ?? new Dictionary<byte, byte>();
            _listener = new TcpListener(address ?? IPAddress.Loopback, 0);
            _listener.Start();
            Address = "tcp://" + _listener.LocalEndpoint;
            new Thread(Listen) { IsBackground = true }.Start();
        }

        public string Address { get; }

        public int WaitingJobs => _jobs.Count;

        /// <summary>The bytes of the next connection, after it was closed.</summary>
        public byte[] NextJob()
            => _jobs.TryTake(out byte[]? job, TimeSpan.FromSeconds(20)) ? job : throw new TimeoutException("The printer received nothing.");

        public void Dispose() => _listener.Stop();

        private void Listen()
        {
            try
            {
                while (true)
                {
                    using (TcpClient client = _listener.AcceptTcpClient())
                    using (NetworkStream stream = client.GetStream())
                        _jobs.Add(Receive(stream));
                }
            }
            catch (Exception ex) when (ex is SocketException || ex is InvalidOperationException || ex is IOException)
            {
                // The test is over.
            }
        }

        private byte[] Receive(NetworkStream stream)
        {
            var received = new List<byte>();
            var buffer = new byte[4096];
            for (int count; (count = stream.Read(buffer, 0, buffer.Length)) > 0;)
            {
                for (int i = 0; i < count; i++)
                {
                    received.Add(buffer[i]);
                    int n = received.Count;
                    if (n >= 3 && received[n - 3] == 0x10 && received[n - 2] == 0x04 && _status.TryGetValue(received[n - 1], out byte answer))
                        stream.WriteByte(answer);
                }
            }
            return received.ToArray();
        }
    }
}
