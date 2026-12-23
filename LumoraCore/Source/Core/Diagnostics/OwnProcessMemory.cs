// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;

namespace Lumora.Core;

// use direct Windows counters to avoid Process enumerating all processes and threads
// return false on other platforms so callers can use their fallback - xlinka
public static class OwnProcessMemory
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Counters
    {
        public uint Size;
        public uint PageFaultCount;
        public UIntPtr PeakWorkingSetSize;
        public UIntPtr WorkingSetSize;
        public UIntPtr QuotaPeakPagedPoolUsage;
        public UIntPtr QuotaPagedPoolUsage;
        public UIntPtr QuotaPeakNonPagedPoolUsage;
        public UIntPtr QuotaNonPagedPoolUsage;
        public UIntPtr PagefileUsage;
        public UIntPtr PeakPagefileUsage;
        public UIntPtr PrivateUsage;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll", EntryPoint = "K32GetProcessMemoryInfo")] private static extern bool GetProcessMemoryInfo(IntPtr process, out Counters counters, uint size);
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    public static bool TryRead(out long workingSet, out long privateBytes, out long pageFaults)
        => TryRead(out workingSet, out privateBytes, out pageFaults, out _);

    // peakPrivate is the counter Process.PeakPagedMemorySize64 reads
    public static bool TryRead(out long workingSet, out long privateBytes, out long pageFaults, out long peakPrivate)
    {
        workingSet = privateBytes = pageFaults = peakPrivate = 0;
        if (!OperatingSystem.IsWindows())
            return false;
        try
        {
            if (!GetProcessMemoryInfo(GetCurrentProcess(), out var counters, (uint)Marshal.SizeOf<Counters>()))
                return false;
            workingSet = (long)counters.WorkingSetSize;
            privateBytes = (long)counters.PrivateUsage;
            pageFaults = counters.PageFaultCount;
            peakPrivate = (long)counters.PeakPagefileUsage;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    // percent of the machines memory in use, -1 where it cant be asked
    public static int MachineLoad()
    {
        if (!OperatingSystem.IsWindows())
            return -1;
        try
        {
            var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            return GlobalMemoryStatusEx(ref status) ? (int)status.MemoryLoad : -1;
        }
        catch (Exception)
        {
            return -1;
        }
    }
}
