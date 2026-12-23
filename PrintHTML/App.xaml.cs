using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Threading;

namespace PrintHTML
{
    /// <summary>Starts the designer window, a command or the local print service.</summary>
    public partial class App : Application
    {
        private bool _isDesktop;
        private bool _showingError;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            ShutdownMode = ShutdownMode.OnExplicitShutdown; // the print service goes on without a window
            DispatcherUnhandledException += OnUnhandledException;
            CommandLine line = CommandLine.Parse(e.Args);
            _isDesktop = line.Kind == CommandKind.OpenWindow || line.Kind == CommandKind.Preview || line.Kind == CommandKind.Serve;
            int exitCode = Cli.Run(line, StartDesktop, out string message);
            if (!_isDesktop || exitCode != 0) End(message, exitCode);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            ServiceIcon.Current?.Dispose(); // Windows may end the program while the service runs
            base.OnExit(e);
        }

        private void End(string message, int exitCode)
        {
            bool isReadable = ConsoleOutput.Write(message, isError: exitCode != 0);
            // The window and the service are usually started by a shortcut, without a console. All other commands never show a dialog.
            if (!isReadable && _isDesktop && Environment.UserInteractive) ShowError(message);
            Shutdown(exitCode);
        }

        private static void StartDesktop(CommandLine line)
        {
            switch (line.Kind)
            {
                case CommandKind.Serve:
                    Settings.Load().Complete(line);
                    new ServiceIcon(line.Server); // stays in ServiceIcon.Current
                    break;
                case CommandKind.Preview:
                    new MainWindow(Path.GetFullPath(line.File!), line.Options).Show();
                    break;
                default:
                    ShowDesigner();
                    break;
            }
        }

        /// <summary>Opens the designer window or brings it to the front.</summary>
        public static void ShowDesigner()
        {
            MainWindow window = Current.Windows.OfType<MainWindow>().FirstOrDefault() ?? new MainWindow();
            window.Show();
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
        }

        /// <summary>Ends the program when neither a window nor the print service is left.</summary>
        public static void EndIfIdle()
        {
            if (ServiceIcon.Current == null && !Current.Windows.OfType<MainWindow>().Any()) Current.Shutdown();
        }

        /// <summary>Ends a command. An error of the user interface must not end the program, because the text in the editor would be lost.</summary>
        private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            e.Handled = true;
            if (!_isDesktop)
            {
                End(e.Exception.Message, 1);
            }
            else if (!_showingError) // the program runs on behind the dialog, and the same error may come again and again
            {
                _showingError = true;
                ShowError(Texts.SomethingWentWrong(e.Exception.Message));
                _showingError = false;
            }
        }

        private static void ShowError(string message) => MessageBox.Show(message, "PrintHTML", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
