using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;
using PrintHTML.Core.Services;
using Clipboard = System.Windows.Clipboard;

namespace PrintHTML
{
    /// <summary>Runs the local print service with an icon in the notification area.</summary>
    internal sealed class ServiceIcon : IDisposable
    {
        /// <summary>The event that asks the program with the service for its window. The version belongs to it, so that a new program does not open an old one.</summary>
        private static readonly string CallName = $@"Local\PrintHTML {typeof(ServiceIcon).Assembly.GetName().Version}";

        private readonly PrintServer _server;
        private readonly NotifyIcon _icon;
        private readonly EventWaitHandle? _call;
        private readonly RegisteredWaitHandle? _waiting;

        /// <param name="given">What the command line says about printing. It stays in force whatever is chosen in the window.</param>
        /// <exception cref="PrintException">The service cannot start.</exception>
        public ServiceIcon(PrintServerOptions options, PrintOptions given)
        {
            Options = options;
            Given = given;
            _server = new PrintServer(options);
            _server.Finished += job => System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() => ShowResult(job)));
            try
            {
                _server.Start();
            }
            catch
            {
                _server.Dispose();
                throw;
            }

            var autostart = new ToolStripMenuItem(Texts.StartWithWindows, null, (sender, e) => Autostart.IsOn = !Autostart.IsOn);
            var menu = new ContextMenuStrip();
            menu.Items.Add(Texts.OpenDesigner, null, (sender, e) => App.ShowDesigner());
            menu.Items.Add(Texts.CopyAddress, null, (sender, e) => Clipboard.SetText(Address));
            menu.Items.Add(autostart);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Texts.StopService, null, (sender, e) => Dispose());
            menu.Opening += (sender, e) => autostart.Checked = Autostart.IsOn;

            _icon = new NotifyIcon { Text = "PrintHTML - " + Address, Icon = LoadIcon(), ContextMenuStrip = menu, Visible = true };
            _icon.DoubleClick += (sender, e) => App.ShowDesigner();
            try
            {
                _call = new EventWaitHandle(false, EventResetMode.AutoReset, CallName);
                _waiting = ThreadPool.RegisterWaitForSingleObject(
                    _call, (state, timedOut) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(App.ShowDesigner)), null, Timeout.Infinite, executeOnlyOnce: false);
            }
            catch (UnauthorizedAccessException)
            {
                // A program that runs as administrator offers a service too, and will show its window instead of this one.
            }
            Current = Last = this;
            Changed?.Invoke();
        }

        /// <summary>The running service, or null.</summary>
        public static ServiceIcon? Current { get; private set; }

        /// <summary>The service that runs, or the last one that did; null when there was none.</summary>
        public static ServiceIcon? Last { get; private set; }

        /// <summary>The service was started or stopped.</summary>
        public static event Action? Changed;

        public string Address => _server.Address;

        /// <summary>The port that is really used, also when the options leave the choice to Windows.</summary>
        public int Port => new Uri(Address).Port;

        public PrintServerOptions Options { get; }

        /// <summary>What the command line says about printing.</summary>
        public PrintOptions Given { get; }

        /// <summary>Takes over printer, paper and so on from the window, for requests that do not name them.</summary>
        public void Follow(Settings window) => Options.Defaults = window.Complete(Given);

        public void ShowMessage(string title, string text, bool isError = false)
            => _icon.ShowBalloonTip(5000, title, text, isError ? ToolTipIcon.Error : ToolTipIcon.Info);

        private void ShowResult(PrintServerJob job)
        {
            if (job.Error != null && Current == this) ShowMessage(Texts.PrintFailed(job.Printer), job.Error, isError: true);
        }

        private static System.Drawing.Icon LoadIcon()
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("PrintHTML.ico")!)
                return new System.Drawing.Icon(stream, SystemInformation.SmallIconSize);
        }

        /// <summary>
        /// Lets the program that runs the service show its window, because the service follows only that one. False when there is no such program.
        /// </summary>
        public static bool OpenOther()
        {
            try
            {
                if (!EventWaitHandle.TryOpenExisting(CallName, out EventWaitHandle? call)) return false;
                AllowSetForegroundWindow(-1); // otherwise the window could stay behind others
                using (call) return call.Set();
            }
            catch (UnauthorizedAccessException)
            {
                return false; // it runs as administrator
            }
        }

        [DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(int processId);

        /// <summary>Tells whether PrintHTML answers at this port, for example the service that was started with Windows.</summary>
        public static async Task<bool> IsOffered(int port)
        {
            using (var client = new TcpClient())
            {
                Task<string> answer = AskWhoIsThere(client, port);
                if (!await answer.EndsBefore(Task.Delay(TimeSpan.FromSeconds(2)))) return false;
                return answer.Result.Contains("\"name\":\"PrintHTML\"") || answer.Result.Contains("X-Token"); // it asks for its password
            }
        }

        private static async Task<string> AskWhoIsThere(TcpClient client, int port)
        {
            try
            {
                await client.ConnectAsync(IPAddress.Loopback, port);
                byte[] question = Encoding.ASCII.GetBytes($"GET / HTTP/1.1\r\nHost: localhost:{port}\r\nConnection: close\r\n\r\n");
                await client.GetStream().WriteAsync(question, 0, question.Length);
                var answer = new char[4096];
                int length = await new StreamReader(client.GetStream()).ReadBlockAsync(answer, 0, answer.Length);
                return new string(answer, 0, length);
            }
            catch (Exception ex) when (ex is IOException || ex is SocketException)
            {
                return ""; // nobody is there
            }
        }

        /// <summary>Stops the service.</summary>
        public void Dispose()
        {
            if (Current != this) return;
            Current = null;
            _icon.Visible = false; // otherwise the icon stays until the mouse touches it
            _icon.Dispose();
            _waiting?.Unregister(null);
            _call?.Dispose();
            _server.Dispose();
            Changed?.Invoke();
            App.EndIfIdle();
        }
    }
}
