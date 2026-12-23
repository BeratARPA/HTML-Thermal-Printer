using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PrintHTML.Core.Services;

namespace PrintHTML
{
    /// <summary>Switches the local print service on and off.</summary>
    public partial class ServiceWindow : Window
    {
        private readonly Settings _settings;
        private readonly PrintOptions _defaults;

        /// <param name="settings">Port and so on; changed when the service starts.</param>
        /// <param name="defaults">Printer and paper for requests that do not name them.</param>
        internal ServiceWindow(Settings settings, PrintOptions defaults)
        {
            _settings = settings;
            _defaults = defaults;
            InitializeComponent();
            PortBox.Text = settings.ServicePort.ToString(CultureInfo.InvariantCulture);
            TokenBox.Text = settings.ServiceToken;
            OriginsBox.Text = string.Join(Environment.NewLine, settings.ServiceOrigins);
            AutostartBox.IsChecked = Autostart.IsOn;
            ServiceIcon.Changed += ShowState;
            Closed += (sender, e) => ServiceIcon.Changed -= ShowState;
            ShowState();
        }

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

        private void Start_Click(object sender, RoutedEventArgs e)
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
            var options = new PrintServerOptions { Port = port, Token = TokenBox.Text.Trim().Length > 0 ? TokenBox.Text.Trim() : null, Defaults = _defaults };
            options.AllowedOrigins.AddRange(origins);
            try
            {
                new ServiceIcon(options).FollowsWindow = true;
            }
            catch (PrintException ex)
            {
                ShowProblem(ex.Message);
                return;
            }
            _settings.ServicePort = port;
            _settings.ServiceToken = options.Token ?? "";
            _settings.ServiceOrigins = origins;
            _settings.Save();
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
