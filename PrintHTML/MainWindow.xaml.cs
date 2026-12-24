using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using PrintHTML.Core.Helpers;
using PrintHTML.Core.Services;
using PrintHTML.Core.Templates;

namespace PrintHTML
{
    /// <summary>The designer: receipt and data at the left, the paper at the right, the printer below.</summary>
    public partial class MainWindow : Window
    {
        private readonly PrinterService _service = new PrinterService();
        private readonly PrintOptions _given = new PrintOptions(); // settings of the command line that this window does not show
        private readonly bool _isForFile; // started for a certain file, so the text of the last time stays in the settings for the next start
        private readonly EditedFile _receipt;
        private readonly EditedFile _data;
        private readonly DispatcherTimer _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        private readonly DispatcherTimer _printerTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        private readonly Settings _settings = Settings.Load(); // as they were at the start, with the text that this window has stored since then
        private readonly Settings _shown; // what the window showed when it read or wrote them; only what is different now belongs into the settings
        private static int _jobs; // that are being printed or exported now, also in windows that are closed already
        private bool _isPrinting, _isClosed;
        private int _preview, _printerQuestion; // counters that tell whether an answer from the background is still wanted
        private Action? _statusAction;
        private bool _isResult; // the status tells how printing, saving and so on ended

        /// <param name="line">Names the file to open, its data, the printer and so on; null opens what was open the last time.</param>
        internal MainWindow(CommandLine? line = null)
        {
            InitializeComponent();
            _receipt = new EditedFile(ReceiptBox);
            _data = new EditedFile(DataBox);

            foreach (Sample sample in Sample.All) AddItem(SamplesButton, sample.Name, "", () => ShowSample(sample));
            AddItem(SamplesButton, Texts.EmptyReceipt, "", () => Replace("", ""));
            AddInsertMenu();

            RestoreSettings();
            if (line != null)
            {
                ShowOptions(line.Options);
                _given = new PrintOptions { Culture = line.Options.Culture, Dpi = line.Options.Dpi, OpenCashDrawer = line.Options.OpenCashDrawer };
                _isForFile = Open(_receipt, line.File!);
            }
            if (!_isForFile)
            {
                if (!RestoreText()) _receipt.Show(Sample.All[0].Receipt);
            }
            else if (line!.DataFile == null || !Open(_data, line.DataFile))
            {
                _data.Show(line.Options.Data as string ?? ""); // typed on the command line
            }
            _shown = ReadSettings();

            _previewTimer.Tick += (sender, e) => UpdatePreview();
            _printerTimer.Tick += (sender, e) => CheckPrinter();
            Viewer.SizeChanged += (sender, e) => PaperInfo.Text = Texts.PaperSize(Viewer.Width / 96 * 25.4, Viewer.ActualHeight / 96 * 25.4);
            CommandManager.AddPreviewExecutedHandler(Viewer, Viewer_PreviewExecuted);
            ServiceIcon.Changed += Service_Changed;
            ShowService();
            Loaded += (sender, e) =>
            {
                UpdatePreview();
                FindPrinters();
                Watch(_receipt);
                Watch(_data);
                ReceiptBox.Focus();
            };
        }

        // ---------------------------------------------------------------- settings

        private void RestoreSettings()
        {
            PrinterBox.Text = _settings.Printer;
            PaperBox.Text = _settings.Paper;
            CharactersBox.Text = _settings.Characters;
            EscPosBox.IsChecked = _settings.EscPos;
            CutBox.IsChecked = _settings.Cut;
            SetZoom(_settings.Zoom);
            if (_settings.Width >= MinWidth && _settings.Height >= MinHeight) (Width, Height) = (_settings.Width, _settings.Height);
            // The screens of tills are often small, and a part of the window that lies outside cannot be reached.
            Width = Math.Min(Width, SystemParameters.WorkArea.Width);
            Height = Math.Min(Height, SystemParameters.WorkArea.Height);
            if (_settings.Maximized) WindowState = WindowState.Maximized;
        }

        private void ShowOptions(PrintOptions options)
        {
            if (!string.IsNullOrEmpty(options.PrinterName)) PrinterBox.Text = options.PrinterName;
            if (options.PaperWidth > 0) PaperBox.Text = options.PaperWidth.ToString(CultureInfo.CurrentCulture);
            if (options.CharactersPerLine > 0) CharactersBox.Text = options.CharactersPerLine.ToString(CultureInfo.CurrentCulture);
            CopiesBox.Text = options.Copies.ToString(CultureInfo.CurrentCulture);
            if (options.Mode == PrintMode.EscPos) EscPosBox.IsChecked = true;
            if (options.CutPaper) CutBox.IsChecked = true;
        }

        /// <summary>Shows what was open the last time.</summary>
        private bool RestoreText()
        {
            if (!File.Exists(_settings.DataFile) || !Open(_data, _settings.DataFile))
                _data.Show(_settings.Data, isDraft: Sample.All.All(sample => sample.Data != _settings.Data));

            if (File.Exists(_settings.ReceiptFile) && Open(_receipt, _settings.ReceiptFile)) return true;
            if (_settings.Receipt == null) return false;
            _receipt.Show(_settings.Receipt, isDraft: Sample.All.All(sample => sample.Receipt != _settings.Receipt));
            return true;
        }

        /// <summary>What the window shows now.</summary>
        private Settings ReadSettings()
        {
            Settings now = _settings.Copy();
            now.Printer = PrinterBox.Text.Trim();
            now.Paper = PaperBox.Text.Trim();
            now.Characters = CharactersBox.Text.Trim();
            now.EscPos = EscPosBox.IsChecked == true;
            now.Cut = CutBox.IsChecked == true;
            now.ReceiptFile = _receipt.Path ?? "";
            now.Receipt = _receipt.Path == null ? ReceiptBox.Text : null;
            now.DataFile = _data.Path ?? "";
            now.Data = _data.Path == null ? DataBox.Text : "";
            now.Maximized = WindowState == WindowState.Maximized;
            now.Width = RestoreBounds.IsEmpty ? Width : RestoreBounds.Width;
            now.Height = RestoreBounds.IsEmpty ? Height : RestoreBounds.Height;
            now.Zoom = PaperScale.ScaleX;
            return now;
        }

        /// <summary>Stores what was changed in this window. False when there is a new text and the settings cannot keep it.</summary>
        public bool SaveSettings()
        {
            Settings now = ReadSettings();
            bool isNewText = !now.HasTextOf(_shown), hasRoom = false;
            bool isStored = Settings.Change(stored =>
            {
                hasRoom = !_isForFile && stored.HasTextOf(_settings); // otherwise the text of another window is in there now
                stored.TakeChanges(_shown, now);
                if (isNewText && hasRoom) stored.TakeText(now);
            });
            if (!isStored) return !isNewText;
            _shown.TakeChanges(_shown, now);
            if (!isNewText) return true;
            if (!hasRoom) return false;
            _settings.TakeText(now);
            _shown.TakeText(now);
            return true;
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            // Text without a file is kept in the settings. The user is only asked about it when that is not possible.
            bool mayClose = Files.All(file => file.Path == null || MayReplace(file)) && (SaveSettings() || Files.All(file => !file.IsNewDraft || MayReplace(file)));
            e.Cancel = !mayClose;
        }

        /// <summary>Closes the window because Windows ends. False when something would be lost, or when the user wants to stay.</summary>
        public bool TryClose()
        {
            foreach (Window dialog in OwnedWindows.Cast<Window>().ToList()) dialog.Close(); // the one for the service has nothing to lose
            if (IsWindowEnabled(new WindowInteropHelper(this).Handle))
            {
                Close();
                return _isClosed;
            }
            // A message box or a file dialog is open, and nothing else can be asked before it is answered.
            bool isKept = SaveSettings();
            return !Files.Any(file => file.Path != null ? file.HasChanges : file.IsNewDraft && !isKept);
        }

        /// <summary>False while a dialog of this window is open.</summary>
        [DllImport("user32.dll")]
        private static extern bool IsWindowEnabled(IntPtr window);

        private void Window_Closed(object sender, EventArgs e)
        {
            _isClosed = true;
            ServiceIcon.Changed -= Service_Changed;
            ServiceIcon.Current?.ShowMessage("PrintHTML", Texts.ServiceGoesOn);
            App.EndIfIdle();
        }

        // ---------------------------------------------------------------- files

        private EditedFile[] Files => new[] { _receipt, _data };

        private EditedFile Current => Tabs.SelectedIndex == 1 ? _data : _receipt;

        private void Open_Executed(object sender, ExecutedRoutedEventArgs e)
        {
            string receipts = $"{Texts.ReceiptFiles}|*.html;*.htm;*.txt", data = $"{Texts.DataFiles}|*.json";
            var dialog = new OpenFileDialog { Filter = (Current == _data ? data + "|" + receipts : receipts + "|" + data) + $"|{Texts.AllFiles}|*.*" };
            if (dialog.ShowDialog(this) == true) OpenDocument(dialog.FileName);
        }

        private void OpenDocument(string path)
        {
            EditedFile target = path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? _data : _receipt;
            if (MayReplace(target) && Open(target, path)) Tabs.SelectedIndex = target == _data ? 1 : 0;
        }

        private bool Open(EditedFile target, string path)
        {
            try
            {
                target.Open(path);
                ShowTitle();
                _isResult = false;
                return true;
            }
            catch (Exception ex) when (IsFileProblem(ex))
            {
                ShowError(ex);
                return false;
            }
        }

        /// <summary>Another editor may work on the same file. The window follows its changes as long as nothing was changed here.</summary>
        private async void Watch(EditedFile file)
        {
            while (IsLoaded)
            {
                await Task.Delay(1000);
                // In the background, because a network drive can take long to answer.
                if (file.HasChanges || !await Task.Run(() => file.IsOutdated) || file.HasChanges) continue;
                try
                {
                    file.Open(file.Path!);
                    ShowTitle();
                }
                catch (Exception ex) when (IsFileProblem(ex))
                {
                    // Still being written. The next look finds the change again.
                }
            }
        }

        private void Save_Executed(object sender, ExecutedRoutedEventArgs e) => Save(Current);

        private bool Save(EditedFile file)
        {
            string? path = file.Path ?? AskForPath(file);
            if (path != null && file.IsOutdated && Ask(Texts.OverwriteNewer(Path.GetFileName(path)), MessageBoxButton.YesNo) != MessageBoxResult.Yes) return false;
            while (path != null)
            {
                try
                {
                    file.Save(path);
                    ShowTitle();
                    ShowResult(Texts.Saved(Path.GetFileName(path)), Lights.Good);
                    return true;
                }
                catch (Exception ex) when (IsFileProblem(ex))
                {
                    // The file can be read-only, or its drive is gone. The text has to get out of here nevertheless.
                    ShowError(ex);
                    if (MessageBox.Show(this, Texts.NotSaved(ex.Message), "PrintHTML", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return false;
                    path = AskForPath(file);
                }
            }
            return false;
        }

        private string? AskForPath(EditedFile file)
            => file == _data ? AskForPath($"{Texts.DataFiles}|*.json", ".json", file.Path) : AskForPath($"{Texts.ReceiptFiles}|*.html;*.htm;*.txt", ".html", file.Path);

        /// <param name="path">Its name is offered.</param>
        private string? AskForPath(string filter, string extension, string? path = null)
        {
            var dialog = new SaveFileDialog { Filter = filter + $"|{Texts.AllFiles}|*.*", DefaultExt = extension, FileName = path == null ? "" : Path.GetFileName(path) };
            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        }

        /// <summary>Asks what to do with unsaved changes. False means: leave everything as it is.</summary>
        private bool MayReplace(EditedFile file)
        {
            if (!file.HasChanges) return true;
            string name = file.Path != null ? Path.GetFileName(file.Path) : file == _data ? Texts.Data : Texts.Receipt;
            MessageBoxResult answer = Ask(Texts.SaveChanges(name), MessageBoxButton.YesNoCancel);
            return answer == MessageBoxResult.No || (answer == MessageBoxResult.Yes && Save(file));
        }

        private MessageBoxResult Ask(string question, MessageBoxButton answers)
            => MessageBox.Show(this, question, "PrintHTML", answers, MessageBoxImage.Question);

        private void ShowSample(Sample sample) => Replace(sample.Receipt, sample.Data);

        private void Replace(string receipt, string data)
        {
            if (!MayReplace(_receipt) || !MayReplace(_data)) return;
            _receipt.Show(receipt);
            _data.Show(data);
            Tabs.SelectedIndex = 0;
            _isResult = false;
            ShowTitle();
            ReceiptBox.Focus();
        }

        private void ShowTitle()
        {
            Title = (_receipt.Path == null ? "" : (_receipt.HasChanges ? "*" : "") + Path.GetFileName(_receipt.Path) + " - ") + "PrintHTML";
            DataTab.Header = Texts.Data + (_data.Path != null && _data.HasChanges ? " *" : "");
        }

        private void Window_DragOver(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return; // dragging text inside the editor
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }

        private void Window_Drop(object sender, DragEventArgs e)
        {
            if (!(e.Data.GetData(DataFormats.FileDrop) is string[] files)) return;
            e.Handled = true;
            foreach (string file in files)
            {
                if (IsPicture(file)) InsertPicture(file);
                else OpenDocument(file);
            }
        }

        private static bool IsPicture(string path)
            => new[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff" }.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

        private static bool IsFileProblem(Exception ex)
            => ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException || ex is System.Security.SecurityException;

        // ---------------------------------------------------------------- menus

        private void Menu_Click(object sender, RoutedEventArgs e)
        {
            var button = (Button)sender;
            button.ContextMenu!.PlacementTarget = button;
            button.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            button.ContextMenu.IsOpen = true;
        }

        private static void AddItem(Button button, string text, string hint, Action action)
        {
            button.ContextMenu ??= new ContextMenu();
            var item = new MenuItem { Header = text.Replace("_", "__"), InputGestureText = hint };
            item.Click += (sender, e) => action();
            button.ContextMenu.Items.Add(item);
        }

        private void AddInsertMenu()
        {
            // Text between the two bars is selected afterwards, ready to be replaced.
            void Add(string name, string tag) => AddItem(InsertButton, name, tag.Replace("¦", "").Split('\n')[0], () => Insert(tag));
            void Separate() => InsertButton.ContextMenu!.Items.Add(new Separator());

            Add(Texts.InsertLine, $"<C>¦{Texts.SampleTitle}¦");
            Add(Texts.InsertPrice, $"<L>¦{Texts.SampleLeft}¦<R>100,00");
            Add(Texts.InsertTitle, $"<T>¦{Texts.SampleTitle}¦");
            Add(Texts.InsertBig, $"<C11>¦{Texts.SampleTitle}¦");
            Separate();
            Add(Texts.InsertColumns, $"<J:L,R,R>¦{Texts.SampleColumns}¦");
            Add(Texts.InsertRule, "<F>¦-¦");
            Add(Texts.InsertBox, $"<BX>¦{Texts.SampleBox}¦");
            Add(Texts.InsertArt, "<ascii>¦Hello¦");
            Separate();
            Add(Texts.InsertQr, "<C><QR w:120>¦https://example.com¦");
            Add(Texts.InsertBarcode, "<C><BARCODE:EAN13 w:200 h:50>¦123456789012¦");
            AddItem(InsertButton, Texts.InsertPicture, "<picture w:200>", ChoosePicture);
            Separate();
            Add(Texts.InsertValue, "{{¦name¦}}");
            Add(Texts.InsertNow, "{{now:¦dd.MM.yyyy HH:mm¦}}");
            Add(Texts.InsertLoop, "{{#each ¦items¦}}\n<J:L,R>{{name}}|{{price:N2}}\n{{/each}}");
            Add(Texts.InsertCondition, "{{#if ¦note¦}}\n<L>{{note}}\n{{/if}}");
            Separate();
            Add(Texts.InsertFeed, "<FEED:¦2¦>");
            Add(Texts.InsertCut, "<CUT>");
            Add(Texts.InsertDrawer, "<CASHDRAWER>");
            Add(Texts.InsertBeep, "<BEEP:¦2¦>");
        }

        /// <summary>Inserts a tag at the cursor; tags that belong at the start of a line get a line of their own.</summary>
        private void Insert(string tag)
        {
            Tabs.SelectedIndex = 0;
            string text = ReceiptBox.Text;
            int start = ReceiptBox.SelectionStart, end = start + ReceiptBox.SelectionLength;
            if (tag[0] == '<' || tag.IndexOf('\n') >= 0)
            {
                int lineStart = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
                if (text.Substring(lineStart, start - lineStart).Trim().Length > 0) tag = "\n" + tag;
                if (end < text.Length && text[end] != '\n' && text[end] != '\r') tag += "\n";
            }

            int select = tag.IndexOf('¦'), length = select < 0 ? 0 : tag.LastIndexOf('¦') - select - 1;
            tag = tag.Replace("¦", "").Replace("\n", Environment.NewLine);
            ReceiptBox.SelectedText = tag;
            if (select < 0) ReceiptBox.Select(start + tag.Length, 0);
            else ReceiptBox.Select(start + select + (tag.StartsWith(Environment.NewLine, StringComparison.Ordinal) ? Environment.NewLine.Length - 1 : 0), length);
            ReceiptBox.Focus();
        }

        private void ChoosePicture()
        {
            var dialog = new OpenFileDialog { Filter = $"{Texts.Pictures}|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff" };
            if (dialog.ShowDialog(this) == true) InsertPicture(dialog.FileName);
        }

        private void InsertPicture(string path) => Insert("<C><picture w:¦200¦>" + path);

        // ---------------------------------------------------------------- editor

        private void Text_Changed(object sender, TextChangedEventArgs e)
        {
            if (_data == null) return; // still starting
            DataHint.Visibility = DataBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            ShowTitle();
            RequestPreview();
        }

        private void Editor_SelectionChanged(object sender, RoutedEventArgs e)
        {
            var box = (TextBox)sender;
            int line = box.GetLineIndexFromCharacterIndex(box.CaretIndex);
            if (line >= 0) PositionText.Text = Texts.Position(line + 1, box.CaretIndex - box.GetCharacterIndexFromLineIndex(line) + 1);
        }

        private void Editor_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Tab || Keyboard.Modifiers != ModifierKeys.None) return;
            var box = (TextBox)sender;
            box.SelectedText = "  ";
            box.Select(box.SelectionStart + 2, 0);
            e.Handled = true;
        }

        private void GoTo(EditedFile file, int line, int column)
        {
            Tabs.SelectedIndex = file == _data ? 1 : 0;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                TextBox box = file.Box;
                box.Focus();
                if (line > box.LineCount) return;
                int start = box.GetCharacterIndexFromLineIndex(line - 1);
                box.CaretIndex = Math.Min(box.Text.Length, start + Math.Min(column - 1, box.GetLineLength(line - 1)));
                box.ScrollToLine(line - 1);
            }));
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.F5) return;
            FindPrinters();
            UpdatePreview();
            e.Handled = true;
        }

        // ---------------------------------------------------------------- settings of the print

        private void Setting_Changed(object sender, RoutedEventArgs e)
        {
            if (_data == null) return; // still starting
            PaperHint.Visibility = PaperBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            CharactersHint.Visibility = CharactersBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            RequestPreview();
        }

        private void Printer_Changed(object sender, TextChangedEventArgs e)
        {
            // A network printer always gets ESC/POS commands.
            EscPosBox.IsEnabled = !PrinterBox.Text.TrimStart().StartsWith("tcp:", StringComparison.OrdinalIgnoreCase);
            _printerQuestion++;
            PrinterLight.Fill = Lights.Unknown;
            _printerTimer.Stop();
            _printerTimer.Start();
            RequestPreview();
        }

        /// <summary>Tells whether paper and characters can be used, and shows what is wrong with them.</summary>
        private bool CheckPaper()
        {
            if (!Settings.TryRead(PaperBox.Text, Settings.MinPaper, Settings.MaxPaper, out double _)) return Refuse(PaperBox, Texts.WrongPaper);
            if (!Settings.TryRead(CharactersBox.Text, Settings.MinCharacters, Settings.MaxCharacters, out int _)) return Refuse(CharactersBox, Texts.WrongCharacters);
            return true;
        }

        private bool Refuse(Control box, string message)
        {
            ShowStatus(message, Lights.Bad, () => box.Focus());
            return false;
        }

        /// <summary>Reads what the user chose, or shows what is wrong with it.</summary>
        private PrintOptions? ReadOptions(bool withData = true)
        {
            if (!CheckPaper()) return null;
            if (!Settings.TryRead(CopiesBox.Text, 1, 1000, out int copies))
            {
                Refuse(CopiesBox, Texts.WrongCopies);
                return null;
            }

            object? data = new Dictionary<string, object?>(); // {{now}} works without data
            if (withData && !string.IsNullOrWhiteSpace(DataBox.Text))
            {
                try
                {
                    data = JsonParser.Parse(DataBox.Text);
                }
                catch (TemplateException ex)
                {
                    ShowStatus($"{Texts.Data}: {ex.Message}", Lights.Bad, () => GoTo(_data, ex.Line, ex.Column));
                    return null;
                }
            }

            PrintOptions options = ReadSettings().Complete(_given);
            options.Copies = copies;
            options.Data = data;
            options.BaseDirectory = _receipt.Path == null ? null : Path.GetDirectoryName(_receipt.Path);
            options.JobName = _receipt.Path == null ? null : Path.GetFileName(_receipt.Path);
            return options;
        }

        // ---------------------------------------------------------------- preview

        private void RequestPreview()
        {
            _previewTimer.Stop();
            _previewTimer.Start();
        }

        private async void UpdatePreview()
        {
            _previewTimer.Stop();
            int preview = ++_preview;
            var clock = Stopwatch.StartNew();
            // First, because an error in the receipt or its data has nothing to do with the requests to the service.
            TellService(isNew: false);
            PrintOptions? options = ReadOptions();
            if (options == null) return; // the status says why, the last good preview stays
            try
            {
                FlowDocument document = await _service.CreatePreviewAsync(ReceiptBox.Text, options);
                if (preview != _preview) return; // the text has changed meanwhile
                Viewer.Width = document.PageWidth;
                Viewer.Document = document;
                // Long receipts take longer. Then wait longer before the next preview, so that typing stays smooth.
                _previewTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(300, Math.Min(2000, clock.ElapsedMilliseconds * 2)));
                if (!_isResult) ShowStatus(Texts.Ready, Lights.Good);
            }
            catch (PrintException ex)
            {
                if (preview == _preview) ShowError(ex, isResult: false);
            }
        }

        private void Desk_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) SetZoom(PaperScale.ScaleX * (e.Delta > 0 ? 1.1 : 1 / 1.1));
            else DeskScroller.ScrollToVerticalOffset(DeskScroller.VerticalOffset - e.Delta);
            e.Handled = true;
        }

        private void ZoomOut_Click(object sender, RoutedEventArgs e) => SetZoom(PaperScale.ScaleX / 1.25);

        private void ZoomIn_Click(object sender, RoutedEventArgs e) => SetZoom(PaperScale.ScaleX * 1.25);

        private void ZoomReset_Click(object sender, RoutedEventArgs e) => SetZoom(1);

        private void SetZoom(double zoom)
        {
            zoom = Math.Max(0.5, Math.Min(3, zoom));
            PaperScale.ScaleX = PaperScale.ScaleY = zoom;
            ZoomText.Content = zoom.ToString("P0", CultureInfo.CurrentCulture);
        }

        /// <summary>The viewer would open its own print dialog.</summary>
        private void Viewer_PreviewExecuted(object sender, ExecutedRoutedEventArgs e)
        {
            if (e.Command != ApplicationCommands.Print) return;
            e.Handled = true;
            Print();
        }

        // ---------------------------------------------------------------- printer

        private void Refresh_Click(object sender, RoutedEventArgs e) => FindPrinters();

        private async void FindPrinters()
        {
            try
            {
                string? chosen = PrinterBox.Text.Trim();
                (List<string> names, string? standard) = await Task.Run(() =>
                {
                    PrinterInfo.ResetCache();
                    return (PrinterInfo.GetPrinterNames().OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToList(), PrinterInfo.GetDefaultPrinterName());
                });
                string text = PrinterBox.Text;
                PrinterBox.ItemsSource = names;
                if (text.Length == 0 && chosen.Length == 0 && standard != null)
                {
                    text = standard;
                    if (_shown.Printer.Length == 0) _shown.Printer = standard; // Nobody has chosen it, so it does not belong into the settings.
                }
                PrinterBox.Text = text;
            }
            catch (PrintException ex)
            {
                ShowError(ex);
            }
            CheckPrinter();
        }

        private async void CheckPrinter()
        {
            _printerTimer.Stop();
            int question = ++_printerQuestion;
            string printer = PrinterBox.Text.Trim();
            PrinterStatus status = await Task.Run(() => PrinterInfo.GetStatus(printer));
            if (question != _printerQuestion) return; // another printer was chosen meanwhile
            PrinterLight.Fill = !status.IsReady ? Lights.Bad : status.Problems == PrinterProblems.None ? Lights.Good : Lights.Warning;
            PrinterLight.ToolTip = Texts.Describe(status);
        }

        private void Print_Executed(object sender, ExecutedRoutedEventArgs e) => Print();

        private async void Print()
        {
            if (_isPrinting) return;
            if (string.IsNullOrWhiteSpace(ReceiptBox.Text))
            {
                ShowStatus(Texts.NothingToPrint, Lights.Bad);
                return;
            }
            PrintOptions? options = ReadOptions();
            if (options == null) return;

            await Work(async () =>
            {
                var clock = Stopwatch.StartNew();
                await _service.PrintAsync(ReceiptBox.Text, options);
                ShowResult(Texts.Printed(options.PrinterName ?? Texts.DefaultPrinter, clock.Elapsed.TotalSeconds), Lights.Good);
            });
            CheckPrinter();
        }

        /// <summary>True while something is being printed or exported. The program has to go on until it is done.</summary>
        public static bool IsWorking => _jobs > 0;

        /// <summary>Runs something that takes a moment; meanwhile nothing else can be printed.</summary>
        private async Task Work(Func<Task> action)
        {
            _isPrinting = true;
            PrintButton.IsEnabled = false;
            ShowResult(Texts.Printing, Lights.Warning);
            try
            {
                _jobs++;
                try
                {
                    await action();
                }
                finally
                {
                    _jobs--; // at once, because Windows does not have to wait until somebody has read the message
                }
            }
            catch (Exception ex) when (ex is PrintException || IsFileProblem(ex) || ex is ExternalException)
            {
                if (_isClosed) App.ShowError(ex.Message); // nobody can see the status any more
                else ShowError(ex);
            }
            finally
            {
                _isPrinting = false;
                PrintButton.IsEnabled = true;
                App.EndIfIdle(); // the window can be closed already
            }
        }

        // ---------------------------------------------------------------- export

        private void ExportPng_Click(object sender, RoutedEventArgs e) => ExportAs("PNG|*.png", ".png", _service.RenderPng);

        private void ExportCommands_Click(object sender, RoutedEventArgs e) => ExportAs("ESC/POS|*.bin;*.prn", ".bin", _service.RenderEscPos);

        private async void ExportAs(string filter, string extension, Func<string, PrintOptions, byte[]> render)
        {
            PrintOptions? options = ReadOptions();
            string? path = options == null ? null : AskForPath(filter, extension);
            if (path == null) return;
            string receipt = ReceiptBox.Text;
            await Work(async () =>
            {
                await Task.Run(() => ContentFile.Write(path, render(receipt, options!)));
                ShowResult(Texts.Saved(Path.GetFileName(path)), Lights.Good);
            });
        }

        private async void CopyPicture_Click(object sender, RoutedEventArgs e)
        {
            PrintOptions? options = ReadOptions();
            if (options == null) return;
            string receipt = ReceiptBox.Text;
            await Work(async () =>
            {
                byte[] png = await Task.Run(() => _service.RenderPng(receipt, options));
                Clipboard.SetImage(BitmapFrame.Create(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad));
                ShowResult(Texts.Copied, Lights.Good);
            });
        }

        private async void CopyCommandLine_Click(object sender, RoutedEventArgs e)
        {
            PrintOptions? options = ReadOptions(withData: false);
            if (options == null) return;
            if (_receipt.Path == null || (_data.Path == null && !string.IsNullOrWhiteSpace(DataBox.Text)))
            {
                ShowResult(Texts.SaveFileFirst, Lights.Bad);
                return;
            }
            string command = CommandText.Print(_receipt.Path, string.IsNullOrWhiteSpace(DataBox.Text) ? null : _data.Path, options);
            await Work(() =>
            {
                Clipboard.SetText(command);
                ShowResult(Texts.Copied, Lights.Good);
                return Task.CompletedTask;
            });
        }

        // ---------------------------------------------------------------- service

        private void Service_Click(object sender, RoutedEventArgs e)
        {
            if (CheckPaper()) new ServiceWindow(ReadSettings(), _given) { Owner = this }.ShowDialog();
        }

        private void Service_Changed()
        {
            ShowService();
            TellService(isNew: true);
        }

        /// <summary>
        /// The service prints where this window prints. That is stored at once, because it has to be the same when Windows starts the service
        /// the next time, and computers in shops are often just switched off.
        /// </summary>
        /// <param name="isNew">The service was started in this window just now.</param>
        private void TellService(bool isNew)
        {
            if (ServiceIcon.Current == null) return;
            Settings now = ReadSettings();
            if (!CheckPaper()) (now.Paper, now.Characters) = (_shown.Paper, _shown.Characters); // a new printer counts all the same
            ServiceIcon.Current.Follow(now);
            if (ServiceIcon.Current.Given.PrinterName != null || (!isNew && now.HasPrinterOf(_shown))) return;
            if (Settings.Change(stored => stored.TakeChanges(stored, now))) _shown.TakeChanges(_shown, now);
        }

        private void ShowService()
        {
            string? address = ServiceIcon.Current?.Address;
            ServiceLight.Fill = address != null ? Lights.Good : Lights.Unknown;
            ServiceButton.ToolTip = address != null ? Texts.ServiceIsOn(address) : Texts.ServiceTip;
        }

        // ---------------------------------------------------------------- status

        /// <summary>Shows how printing, saving and so on ended. That stays until the next result, or until the preview finds an error.</summary>
        private void ShowResult(string text, Brush light)
        {
            ShowStatus(text, light);
            _isResult = true;
        }

        private void ShowStatus(string text, Brush light, Action? action = null)
        {
            _isResult = false;
            StatusText.Text = text;
            StatusLight.Fill = light;
            StatusButton.ToolTip = text.Length > 60 ? text : null;
            StatusButton.Cursor = action == null ? null : Cursors.Hand;
            _statusAction = action;
        }

        private void ShowError(Exception error, bool isResult = true)
        {
            Exception cause = error;
            while (cause.InnerException != null && !(cause is TemplateException)) cause = cause.InnerException;
            if (cause is TemplateException template) ShowStatus($"{Texts.Receipt}: {template.Message}", Lights.Bad, () => GoTo(_receipt, template.Line, template.Column));
            else if (isResult) ShowResult(error.Message, Lights.Bad);
            else ShowStatus(error.Message, Lights.Bad);
        }

        private void Status_Click(object sender, RoutedEventArgs e) => _statusAction?.Invoke();
    }
}
