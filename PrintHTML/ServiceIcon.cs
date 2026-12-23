using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Forms;
using Clipboard = System.Windows.Clipboard;

namespace PrintHTML
{
    /// <summary>Runs the local print service with an icon in the notification area.</summary>
    internal sealed class ServiceIcon : IDisposable
    {
        private readonly PrintServerOptions _options;
        private readonly PrintServer _server;
        private readonly NotifyIcon _icon;

        /// <exception cref="PrintHTML.Core.Services.PrintException">The service cannot start.</exception>
        public ServiceIcon(PrintServerOptions options)
        {
            _options = options;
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
            Current = this;
            Changed?.Invoke();
        }

        /// <summary>The running service, or null.</summary>
        public static ServiceIcon? Current { get; private set; }

        /// <summary>The service was started or stopped.</summary>
        public static event Action? Changed;

        public string Address => _server.Address;

        /// <summary>True when the service was started in the window and takes printer and paper from there.</summary>
        public bool FollowsWindow { get; set; }

        /// <summary>Changes printer, paper and so on for requests that do not name them.</summary>
        public void SetDefaults(Core.Services.PrintOptions defaults) => _options.Defaults = defaults;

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

        /// <summary>Stops the service.</summary>
        public void Dispose()
        {
            if (Current != this) return;
            Current = null;
            _icon.Visible = false; // otherwise the icon stays until the mouse touches it
            _icon.Dispose();
            _server.Dispose();
            Changed?.Invoke();
            App.EndIfIdle();
        }
    }
}
