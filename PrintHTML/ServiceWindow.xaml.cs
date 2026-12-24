using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PrintHTML.Core.Services;

namespace PrintHTML
{
    /// <summary>Switches the local print service on and off.</summary>
    public partial class ServiceWindow : Window
    {
        private readonly Settings _window;
        private readonly PrintOptions _given;
        private (string Port, string Token, string Origins) _shown; // when they were read or stored; only what is changed here is stored

        /// <param name="window">Printer, paper and so on of the main window, for requests that do not name them.</param>
        /// <param name="given">What the command line of the main window says besides that, for example the language.</param>
        internal ServiceWindow(Settings window, PrintOptions given)
        {
            _window = window;
            InitializeComponent();
            // A service that was started with a command line has other values than the saved ones, and starts with them again.
            ServiceIcon? service = ServiceIcon.Last;
            Settings settings = Settings.Load();
            _given = service?.Given ?? given;
            PortBox.Text = (service?.Port ?? settings.ServicePort).ToString(CultureInfo.InvariantCulture);
            TokenBox.Text = service != null ? service.Options.Token ?? "" : settings.ServiceToken;
            OriginsBox.Text = string.Join(Environment.NewLine, service?.Options.AllowedOrigins ?? settings.ServiceOrigins);
            if (_given.PrinterName != null) DefaultsText.Text = Texts.ServicePrinter(_given.PrinterName);
            _shown = Service;
            AutostartBox.IsChecked = Autostart.IsOn;
            ServiceIcon.Changed += ShowState;
            Closed += (sender, e) => ServiceIcon.Changed -= ShowState;
            Loaded += async (sender, e) => await FindOther();
            ShowState();
        }

        private (string Port, string Token, string Origins) Service => (PortBox.Text, TokenBox.Text, OriginsBox.Text);

        private void ShowState()
        {
            string? address = ServiceIcon.Current?.Address;
            bool isOn = address != null;
            StateText.Text = isOn ? Texts.ServiceIsOn(address!) : Texts.ServiceIsOff;
            StateText.Foreground = (Brush)FindResource("Ink");
            Light.Fill = isOn ? Lights.Good : Lights.Unknown;
            StartButton.Content = isOn ? Texts.Stop : Texts.Start;
            Fields.IsEnabled = !isOn;
        }

        /// <summary>Another PrintHTML can offer the service already, for example the one that was started with Windows.</summary>
        private async Task FindOther()
        {
            if (ServiceIcon.Current != null || !int.TryParse(PortBox.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int port)) return;
            if (await ServiceIcon.IsOffered(port) && ServiceIcon.Current == null) ShowProblem(Texts.ServiceIsElsewhere(port));
        }

        private async void Start_Click(object sender, RoutedEventArgs e)
        {
            if (ServiceIcon.Current != null)
            {
                ServiceIcon.Current.Dispose();
                return;
            }
            if (!int.TryParse(PortBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int port) || port < 1 || port > 65535)
            {
                ShowProblem(Texts.WrongPort);
                return;
            }

            List<string> origins = OriginsBox.Text.Split(new[] { ' ', ',', ';', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            var options = new PrintServerOptions { Port = port, Token = TokenBox.Text.Trim().Length > 0 ? TokenBox.Text.Trim() : null, Defaults = _window.Complete(_given) };
            options.AllowedOrigins.AddRange(origins);
            try
            {
                new ServiceIcon(options, _given);
            }
            catch (PrintException ex)
            {
                bool isPortTaken = ex.InnerException is SocketException;
                ShowProblem(isPortTaken ? Texts.PortTaken(port) : ex.Message);
                if (isPortTaken) await FindOther();
                return;
            }
            if (Service == _shown) return;
            if (!Settings.Change(settings => (settings.ServicePort, settings.ServiceToken, settings.ServiceOrigins) = (port, options.Token ?? "", origins))) return;
            _shown = Service;
            Autostart.UseSavedSettings(_given);
        }

        private void ShowProblem(string text)
        {
            StateText.Text = text;
            StateText.Foreground = Light.Fill = Lights.Bad;
        }

        private void Autostart_Click(object sender, RoutedEventArgs e) => Autostart.IsOn = AutostartBox.IsChecked == true;

        private void Field_Changed(object sender, TextChangedEventArgs e)
        {
            string token = TokenBox.Text.Trim();
            ExampleBox.Text =
                $"await fetch(\"http://localhost:{PortBox.Text.Trim()}/print\", {{\n" +
                "  method: \"POST\",\n" +
                "  headers: { \"Content-Type\": \"application/json\"" + (token.Length > 0 ? $", \"X-Token\": {Json.Quote(token)}" : "") + " },\n" +
                "  body: JSON.stringify({\n" +
                "    content: \"<C11>{{title}}\\n<L>{{name}}<R>{{price:N2}}\\n<CUT>\",\n" +
                $"    data: {{ title: {Json.Quote(Texts.SampleTitle)}, name: {Json.Quote(Texts.SampleProduct)}, price: 12.5 }}\n" +
                "  })\n" +
                "});";
        }

        private void Copy_Click(object sender, RoutedEventArgs e)
        {
            ExampleBox.Focus();
            ExampleBox.SelectAll();
            ExampleBox.Copy();
        }
    }
}
