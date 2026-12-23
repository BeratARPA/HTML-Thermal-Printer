using System;
using System.Runtime.InteropServices;

namespace PrintHTML.Tests
{
    /// <summary>
    /// Tells how much stack the current thread has needed so far. A stack overflow cannot be caught: it ends the whole test run and names no test.
    /// </summary>
    internal static class StackMeter
    {
        private const uint Commit = 0x1000, ReadWrite = 0x04;

        /// <summary>The most bytes that were in use at the same time since the thread was started.</summary>
        public static long PeakBytes()
        {
            GetCurrentThreadStackLimits(out long low, out long high);
            long address = low;
            while (address < high)
            {
                if (VirtualQuery((IntPtr)address, out Region region, (IntPtr)Marshal.SizeOf<Region>()) == IntPtr.Zero) break;
                long end = Math.Min(high, (long)region.BaseAddress + (long)region.Size);
                // What was never used is still zero. Guard pages and pages without memory must not be touched.
                if (region.State == Commit && region.Protect == ReadWrite)
                    for (; address < end; address += 8)
                        if (Marshal.ReadInt64((IntPtr)address) != 0) return high - address;
                address = end;
            }
            return 0;
        }

        [DllImport("kernel32.dll")]
        private static extern void GetCurrentThreadStackLimits(out long low, out long high);

        [DllImport("kernel32.dll")]
        private static extern IntPtr VirtualQuery(IntPtr address, out Region region, IntPtr length);

        [StructLayout(LayoutKind.Sequential)]
        private struct Region
        {
            public IntPtr BaseAddress, AllocationBase;
            public uint AllocationProtect;
            public IntPtr Size;
            public uint State, Protect, Type;
        }
    }
}
