using System;

namespace PrintHTML.Core.Templates
{
    /// <summary>The template or its data cannot be used.</summary>
    public class TemplateException : FormatException
    {
        /// <summary>Creates the exception for a position in the text (both start at 1).</summary>
        public TemplateException(string message, int line, int column)
            : this(message, line, column, null) { }

        private TemplateException(string message, int line, int column, Exception? innerException)
            : base($"{message} (line {line}, column {column})", innerException)
        {
            Line = line;
            Column = column;
        }

        /// <summary>Line of the error, starting at 1.</summary>
        public int Line { get; }

        /// <summary>Column of the error, starting at 1.</summary>
        public int Column { get; }

        /// <summary>Creates the exception for an index in the text.</summary>
        internal static TemplateException At(string text, int index, string message, Exception? innerException = null)
        {
            int line = 1, lineStart = 0;
            for (int i = 0; i < index; i++)
            {
                bool lineEnd = text[i] == '\n' || (text[i] == '\r' && (i + 1 == text.Length || text[i + 1] != '\n'));
                if (!lineEnd) continue;
                line++;
                lineStart = i + 1;
            }
            return new TemplateException(message, line, index - lineStart + 1, innerException);
        }
    }
}
