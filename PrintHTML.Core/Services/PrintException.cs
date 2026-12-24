using System;

namespace PrintHTML.Core.Services
{
    /// <summary>Printing or previewing failed. <see cref="Exception.InnerException"/> holds the original error.</summary>
    public class PrintException : Exception
    {
        /// <summary>Creates the exception with a message for the user.</summary>
        public PrintException(string message) : base(message) { }

        /// <summary>Creates the exception with a message for the user and the original error.</summary>
        public PrintException(string message, Exception innerException) : base(message, innerException) { }
    }
}
