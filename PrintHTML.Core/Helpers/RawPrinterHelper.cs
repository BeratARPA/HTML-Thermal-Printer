using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Printing;
using System.Runtime.InteropServices;

namespace PrintHTML.Core.Helpers
{
    /// <summary>Sends bytes to a Windows printer without the help of its driver.</summary>
    public static class RawPrinterHelper
    {
        /// <summary>DOC_INFO_1 of the Windows API.</summary>
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public class DOCINFOA
        {
            public string? pDocName;
            public string? pOutputFile;
            public string? pDataType;
        }

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool OpenPrinter(string szPrinter, out IntPtr hPrinter, IntPtr pd);
        [DllImport("winspool.drv", SetLastError = true)]
        public static extern bool ClosePrinter(IntPtr hPrinter);
        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool StartDocPrinter(IntPtr hPrinter, Int32 level, DOCINFOA di);
        [DllImport("winspool.drv", SetLastError = true)]
        public static extern bool EndDocPrinter(IntPtr hPrinter);
        [DllImport("winspool.drv", SetLastError = true)]
        public static extern bool StartPagePrinter(IntPtr hPrinter);
        [DllImport("winspool.drv", SetLastError = true)]
        public static extern bool EndPagePrinter(IntPtr hPrinter);
        [DllImport("winspool.drv", SetLastError = true)]
        public static extern bool WritePrinter(IntPtr hPrinter, byte[] pBytes, Int32 dwCount, out Int32 dwWritten);

        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool WritePrinter(IntPtr hPrinter, ref byte pBytes, Int32 dwCount, out Int32 dwWritten);
        [DllImport("winspool.drv", EntryPoint = "GetPrinterW", SetLastError = true)]
        private static extern bool GetPrinterInfo(IntPtr hPrinter, Int32 level, IntPtr pPrinter, Int32 cbBuf, out Int32 pcbNeeded);
        [DllImport("winspool.drv", EntryPoint = "GetPrinterDriverW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetPrinterDriver(IntPtr hPrinter, string? pEnvironment, Int32 level, IntPtr pDriverInfo, Int32 cbBuf, out Int32 pcbNeeded);

        private const int ErrorInvalidDatatype = 1804;

        /// <summary>The first part of DRIVER_INFO_8 of the Windows API.</summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct DriverInfo
        {
            public int Version;
            public IntPtr Name, Environment, DriverPath, DataFile, ConfigFile, HelpFile, DependentFiles, MonitorName, DefaultDataType, PreviousNames;
            public System.Runtime.InteropServices.ComTypes.FILETIME DriverDate;
            public long DriverVersion;
            public IntPtr Manufacturer, ManufacturerUrl, HardwareId, Provider, PrintProcessor, VendorSetup, ColorProfiles, InfPath;
            public int Attributes;
        }

        /// <summary>Ends the document that <see cref="GetPrinter"/> started and closes the printer.</summary>
        public static void EndPrinter(IntPtr hPrinter)
        {
            EndPagePrinter(hPrinter);
            EndDocPrinter(hPrinter);
            ClosePrinter(hPrinter);
        }

        /// <summary>Opens a printer and starts a RAW document. Finish it with <see cref="EndPrinter"/>.</summary>
        /// <exception cref="Win32Exception">Windows refused.</exception>
        public static IntPtr GetPrinter(string szPrinterName) => StartDocument(szPrinterName, "Document");

        /// <summary>Sends bytes to a printer as one print job, whatever kind of driver it has.</summary>
        /// <exception cref="Win32Exception">Windows refused.</exception>
        public static void SendBytesToPrinter(string szPrinterName, byte[] pBytes) => SendBytesToPrinter(szPrinterName, pBytes, "Document");

        /// <summary>Sends bytes to a printer as one print job, whatever kind of driver it has.</summary>
        /// <param name="jobName">Name shown in the Windows print queue.</param>
        /// <exception cref="Win32Exception">Windows refused.</exception>
        public static void SendBytesToPrinter(string szPrinterName, byte[] pBytes, string jobName)
        {
            if (pBytes == null) throw new ArgumentNullException(nameof(pBytes));
            SendBytesToPrinter(szPrinterName, new[] { pBytes }, jobName);
        }

        /// <summary>Sends all parts, one after the other, as one print job.</summary>
        internal static void SendBytesToPrinter(string printerName, IEnumerable<byte[]> parts, string jobName)
        {
            IntPtr printer = StartDocument(printerName, jobName);
            try
            {
                foreach (byte[] part in parts)
                {
                    for (int sent = 0; sent < part.Length;)
                    {
                        if (!WritePrinter(printer, ref part[sent], part.Length - sent, out int written)) BombWin32();
                        if (written <= 0) throw new IOException("The printer takes no data.");
                        sent += written;
                    }
                }
            }
            finally
            {
                EndPrinter(printer);
            }
        }

        /// <summary>Reads the attributes and the status of a printer.</summary>
        internal static void ReadState(string printerName, out int attributes, out PrintQueueStatus status)
        {
            if (!OpenPrinter(printerName, out IntPtr printer, IntPtr.Zero)) BombWin32();
            IntPtr info = IntPtr.Zero;
            try
            {
                GetPrinterInfo(printer, 2, IntPtr.Zero, 0, out int size);
                info = Marshal.AllocHGlobal(size);
                if (!GetPrinterInfo(printer, 2, info, size, out _)) BombWin32();
                // PRINTER_INFO_2: 13 pointers, then the attributes, four other numbers and the status.
                attributes = Marshal.ReadInt32(info, 13 * IntPtr.Size);
                status = (PrintQueueStatus)Marshal.ReadInt32(info, 13 * IntPtr.Size + 5 * sizeof(int));
            }
            finally
            {
                Marshal.FreeHGlobal(info);
                ClosePrinter(printer);
            }
        }

        private static IntPtr StartDocument(string printerName, string jobName)
        {
            if (!OpenPrinter(printerName, out IntPtr printer, IntPtr.Zero)) BombWin32();
            // A driver based on XPS, such as every "version 4" driver, would read RAW data as a document.
            var document = new DOCINFOA { pDocName = jobName, pDataType = IsXpsDriver(printer) ? "XPS_PASS" : "RAW" };
            bool isStarted = StartDocPrinter(printer, 1, document);
            if (!isStarted && document.pDataType != "RAW" && Marshal.GetLastWin32Error() == ErrorInvalidDatatype)
            {
                document.pDataType = "RAW";
                isStarted = StartDocPrinter(printer, 1, document);
            }
            if (isStarted && StartPagePrinter(printer)) return printer;

            var error = new Win32Exception(Marshal.GetLastWin32Error());
            ClosePrinter(printer);
            throw error;
        }

        private static bool IsXpsDriver(IntPtr printer)
        {
            const int driverXps = 2;
            GetPrinterDriver(printer, null, 8, IntPtr.Zero, 0, out int size);
            if (size < Marshal.SizeOf<DriverInfo>()) return false;

            IntPtr info = Marshal.AllocHGlobal(size);
            try
            {
                return GetPrinterDriver(printer, null, 8, info, size, out _)
                    && (Marshal.PtrToStructure<DriverInfo>(info).Attributes & driverXps) != 0;
            }
            finally
            {
                Marshal.FreeHGlobal(info);
            }
        }

        private static void BombWin32() => throw new Win32Exception(Marshal.GetLastWin32Error());
    }
}
