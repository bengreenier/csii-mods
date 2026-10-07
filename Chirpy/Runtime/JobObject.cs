using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Chirpy.Runtime
{
    // A Windows job object that kills its processes when the last handle to it
    // closes, which happens when the game exits for any reason, crashes
    // included. Without it a crashed game would leave llama-server holding
    // gigabytes of RAM/VRAM in the background.
    internal static class JobObject
    {
        private const int JobObjectExtendedLimitInformation = 9;
        private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;

        // Never closed: it must live exactly as long as the game process.
        private static IntPtr s_Handle;

        public static void Assign(Process process)
        {
            try
            {
                if (s_Handle == IntPtr.Zero)
                {
                    var handle = CreateJobObject(IntPtr.Zero, null);
                    if (handle == IntPtr.Zero)
                        throw new InvalidOperationException($"CreateJobObject failed ({Marshal.GetLastWin32Error()})");

                    var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                    info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
                    var size = Marshal.SizeOf(typeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION));
                    var ptr = Marshal.AllocHGlobal(size);
                    try
                    {
                        Marshal.StructureToPtr(info, ptr, false);
                        if (!SetInformationJobObject(handle, JobObjectExtendedLimitInformation, ptr, (uint)size))
                            throw new InvalidOperationException($"SetInformationJobObject failed ({Marshal.GetLastWin32Error()})");
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(ptr);
                    }
                    s_Handle = handle;
                }

                if (!AssignProcessToJobObject(s_Handle, process.Handle))
                    throw new InvalidOperationException($"AssignProcessToJobObject failed ({Marshal.GetLastWin32Error()})");
            }
            catch (Exception e)
            {
                // Not fatal: OnDispose still stops the server on a normal exit.
                Mod.LOG.Warn(e, "Couldn't tie llama-server to the game's lifetime; it may keep running if the game crashes");
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IO_COUNTERS
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(IntPtr hJob, int infoType, IntPtr lpJobObjectInfo, uint cbJobObjectInfoLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);
    }
}
