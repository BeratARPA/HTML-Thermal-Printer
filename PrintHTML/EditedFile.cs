using System;
using System.IO;
using System.Windows.Controls;

namespace PrintHTML
{
    /// <summary>A text box and the file it belongs to.</summary>
    internal sealed class EditedFile
    {
        private string _saved = "", _shown = "";
        private DateTime _time; // last change of the file that is known here

        public EditedFile(TextBox box) => Box = box;

        public TextBox Box { get; }

        /// <summary>Full path, or null when the text does not come from a file.</summary>
        public string? Path { get; private set; }

        /// <summary>True when the text would be lost if the box showed something else.</summary>
        public bool HasChanges => Box.Text != _saved && (Path != null || !string.IsNullOrWhiteSpace(Box.Text));

        /// <summary>True when the user has written text here that has no file. A draft that is still the same as at the start does not count.</summary>
        public bool IsNewDraft => Path == null && HasChanges && Box.Text != _shown;

        /// <summary>True when another program has changed the file since it was read or saved here.</summary>
        public bool IsOutdated => Path is string path && TimeOf(path) is DateTime time && time != _time;

        /// <summary>Shows text that does not come from a file.</summary>
        /// <param name="isDraft">The user wrote it, so it counts as a change.</param>
        public void Show(string text, bool isDraft = false)
        {
            Path = null;
            SetText(text);
            _shown = Box.Text;
            _saved = isDraft ? "" : Box.Text;
        }

        public void Open(string path)
        {
            path = System.IO.Path.GetFullPath(path);
            DateTime? time = TimeOf(path); // first, so that a change while reading is noticed
            string text = ContentFile.Read(path);
            Path = path;
            _time = time ?? default;
            SetText(text);
            _saved = Box.Text;
        }

        public void Save(string path)
        {
            ContentFile.Write(path, Box.Text);
            Path = path;
            _time = TimeOf(path) ?? default;
            _saved = Box.Text;
        }

        private void SetText(string text)
        {
            // Forgets the steps so far. Undoing them would bring the text of one file into another.
            Box.IsUndoEnabled = false;
            Box.Text = text;
            Box.IsUndoEnabled = true;
            Box.ScrollToHome();
        }

        private static DateTime? TimeOf(string path)
        {
            var file = new FileInfo(path);
            return file.Exists ? file.LastWriteTimeUtc : (DateTime?)null;
        }
    }
}
