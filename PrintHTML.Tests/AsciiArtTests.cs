using System;
using System.Diagnostics;
using System.Linq;
using PrintHTML.Core.Rendering;
using Xunit;

namespace PrintHTML.Tests
{
    public class AsciiArtTests
    {
        // The expected drawings were made with the original FIGlet program.

        [Fact]
        public void Letters_merge_where_they_meet() => AssertDrawing("www.a-b.com {[(&)]}", """
                                                      _                             ____ _____ __ ____
             __      ____      ____      ____ _      | |__   ___ ___  _ __ ___     / / _/ ( _ )\ \_ \ \
             \ \ /\ / /\ \ /\ / /\ \ /\ / / _` |_____| '_ \ / __/ _ \| '_ ` _ \   | || | |/ _ \/\ | || |
              \ V  V /  \ V  V /  \ V  V / (_| |_____| |_) | (_| (_) | | | | | | < < | | | (_>  < | | > >
               \_/\_/    \_/\_/    \_/\_(_)__,_|     |_.__(_)___\___/|_| |_| |_|  | || | |\___/\/ | || |
                                                                                   \_\__\_\    /_/__/_/
            """);

        [Fact]
        public void Digits_after_a_comma_are_not_cut() => AssertDrawing("10,90 TL", """
              _  ___   ___   ___    _____ _
             / |/ _ \ / _ \ / _ \  |_   _| |
             | | | | | (_) | | | |   | | | |
             | | |_| |\__, | |_| |   | | | |___
             |_|\___( ) /_/ \___/    |_| |_____|
                    |/
            """);

        [Fact]
        public void Turkish_letters_are_drawn_with_their_marks() => AssertDrawing("ığüşöç İĞÜŞÖÇ", """
                \___/ _   _     _   _        _[] _\/_ _   _ ____  _   _  ____
              _  __ _(_) (_)___(_)_(_) ___  |_ _/ ___(_) (_) ___|(_)_(_)/ ___|
             | |/ _` | | | / __|/ _ \ / __|  | | |  _| | | \___ \ / _ \| |
             | | (_| | |_| \__ \ (_) | (__   | | |_| | |_| |___) | |_| | |___
             |_|\__, |\__,_|___/\___/ \___| |___\____|\___/|____/ \___/ \____|
                |___/        )_)       )_)                    )__)        )_)
            """);

        [Fact]
        public void Every_printable_character_is_drawn_without_blanks_at_the_ends_of_lines()
        {
            foreach (string text in Enumerable.Range('!', '~' - '!' + 1).Select(c => ((char)c).ToString()).Append("a b").Append(" x "))
            {
                string[] lines = AsciiArt.Render(text);
                Assert.NotEmpty(lines);
                Assert.All(lines, line => Assert.True(line.Length > 0 && line == line.TrimEnd(), text));
            }
        }

        [Fact]
        public void Characters_the_font_does_not_have_are_left_out()
        {
            Assert.Equal(AsciiArt.Render("AB"), AsciiArt.Render("漢A\t😀B\n"));
            Assert.Empty(AsciiArt.Render("漢"));
            Assert.Empty(AsciiArt.Render(" "));
            Assert.Empty(AsciiArt.Render(""));
        }

        [Fact]
        public void Very_long_texts_do_not_block()
        {
            var watch = Stopwatch.StartNew();
            AsciiArt.Render(new string('.', 300000));
            Assert.InRange(watch.Elapsed.TotalSeconds, 0, 10);
        }

        private static void AssertDrawing(string text, string expected)
            => Assert.Equal(expected.Replace("\r", "").Split('\n'), AsciiArt.Render(text));
    }
}
