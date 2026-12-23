using System;
using System.IO;
using System.Windows.Controls;
using System.Windows.Interop;
using Xunit;

namespace PrintHTML.Tests
{
    public sealed class EditedFileTests : IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(), "PrintHTML " + Guid.NewGuid() + ".html");

        public void Dispose() => File.Delete(_path);

        [Fact]
        public void Changes_are_noticed_until_they_are_saved() => Sta.Run(() =>
        {
            File.WriteAllText(_path, "one\r\ntwo\n");
            var file = new EditedFile(new TextBox());
            Assert.False(file.HasChanges);

            file.Open(_path);
            Assert.Equal("one\r\ntwo\n", file.Box.Text);
            Assert.Equal(_path, file.Path);
            Assert.False(file.HasChanges);

            file.Box.Text += "üç";
            Assert.True(file.HasChanges);
            file.Save(_path);
            Assert.False(file.HasChanges);
            Assert.False(file.IsOutdated);
            Assert.Equal("one\r\ntwo\nüç", File.ReadAllText(_path));

            file.Box.Text = "";
            Assert.True(file.HasChanges); // the file is not empty
        });

        [Fact]
        public void Text_without_a_file_only_counts_when_the_user_wrote_it() => Sta.Run(() =>
        {
            var file = new EditedFile(new TextBox());
            file.Show("sample");
            Assert.False(file.HasChanges);
            file.Box.Text = "sample, but better";
            Assert.True(file.HasChanges);
            file.Box.Text = " \r\n";
            Assert.False(file.HasChanges);

            file.Show("draft of the last time", isDraft: true);
            Assert.True(file.HasChanges);
            file.Show("", isDraft: true);
            Assert.False(file.HasChanges);
        });

        [Fact]
        public void A_draft_is_new_when_it_was_written_here_and_has_no_file() => Sta.Run(() =>
        {
            var file = new EditedFile(new TextBox());
            file.Show("sample");
            Assert.False(file.IsNewDraft);
            file.Box.Text = "sample, but better";
            Assert.True(file.IsNewDraft);
            file.Box.Text = " ";
            Assert.False(file.IsNewDraft);

            file.Show("draft of the last time", isDraft: true);
            Assert.False(file.IsNewDraft);
            file.Box.Text += ", continued";
            Assert.True(file.IsNewDraft);
            file.Save(_path);
            file.Box.Text += ", and more";
            Assert.False(file.IsNewDraft);
        });

        [Fact]
        public void Undo_never_brings_the_text_of_another_file() => Sta.Run(() =>
        {
            File.WriteAllText(_path, "file");
            var file = new EditedFile(new TextBox());
            using var window = new HwndSource(new HwndSourceParameters()) { RootVisual = file.Box }; // a box without a window remembers no steps
            file.Box.UpdateLayout();
            file.Show("sample");
            file.Box.SelectAll();
            file.Box.SelectedText = "typed";
            Assert.True(file.Box.CanUndo);

            file.Open(_path);
            Assert.False(file.Box.CanUndo);
            file.Box.SelectAll();
            file.Box.SelectedText = "typed";
            file.Box.Undo();
            Assert.Equal("file", file.Box.Text);
            Assert.False(file.Box.CanUndo);
        });

        [Fact]
        public void Changes_of_another_program_are_noticed() => Sta.Run(() =>
        {
            File.WriteAllText(_path, "one");
            var file = new EditedFile(new TextBox());
            Assert.False(file.IsOutdated);
            file.Open(_path);
            Assert.False(file.IsOutdated);

            File.WriteAllText(_path, "two");
            File.SetLastWriteTimeUtc(_path, DateTime.UtcNow.AddMinutes(-5)); // an older version was copied over it
            Assert.True(file.IsOutdated);
            file.Open(_path);
            Assert.False(file.IsOutdated);
            Assert.Equal("two", file.Box.Text);

            File.Delete(_path); // editors that write a new file and rename it
            Assert.False(file.IsOutdated);
        });
    }
}
