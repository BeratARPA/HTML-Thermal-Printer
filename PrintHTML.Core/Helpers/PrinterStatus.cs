using System;
using System.Collections.Generic;

namespace PrintHTML.Core.Helpers
{
    /// <summary>What is wrong with a printer.</summary>
    [Flags]
    public enum PrinterProblems
    {
        /// <summary>Nothing.</summary>
        None = 0,

        /// <summary>There is no such printer, or a network printer does not answer, for example because it is switched off.</summary>
        Unreachable = 1,

        /// <summary>The printer takes no jobs at the moment. Windows also says this about a USB printer that is switched off.</summary>
        Offline = 2,

        /// <summary>The Windows print queue is paused.</summary>
        Paused = 4,

        /// <summary>The paper is used up.</summary>
        PaperOut = 8,

        /// <summary>The paper is running low. The printer still prints.</summary>
        PaperLow = 16,

        /// <summary>The paper is jammed.</summary>
        PaperJam = 32,

        /// <summary>The cover is open.</summary>
        CoverOpen = 64,

        /// <summary>Another error, for example of the paper cutter.</summary>
        Error = 128
    }

    /// <summary>The state of a printer at the moment of the question.</summary>
    public sealed class PrinterStatus
    {
        internal PrinterStatus(PrinterProblems problems, string? text = null)
        {
            Problems = problems;
            Text = text ?? Describe(problems);
        }

        /// <summary>True when the printer can print. Low paper alone does not count as a problem.</summary>
        public bool IsReady => (Problems & ~PrinterProblems.PaperLow) == PrinterProblems.None;

        /// <summary>Everything that is wrong.</summary>
        public PrinterProblems Problems { get; }

        /// <summary>The state in words, for example "Out of paper, cover open".</summary>
        public string Text { get; }

        /// <inheritdoc />
        public override string ToString() => Text;

        private static string Describe(PrinterProblems problems)
        {
            var parts = new List<string>();
            void Add(PrinterProblems problem, string text)
            {
                if ((problems & problem) != 0) parts.Add(text);
            }

            Add(PrinterProblems.Unreachable, "not reachable");
            Add(PrinterProblems.Offline, "offline");
            Add(PrinterProblems.Paused, "paused");
            Add(PrinterProblems.PaperOut, "out of paper");
            Add(PrinterProblems.PaperLow, "paper low");
            Add(PrinterProblems.PaperJam, "paper jam");
            Add(PrinterProblems.CoverOpen, "cover open");
            Add(PrinterProblems.Error, "error");
            if (parts.Count == 0) parts.Add("ready");
            string joined = string.Join(", ", parts);
            return char.ToUpperInvariant(joined[0]) + joined.Substring(1);
        }
    }
}
