// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Lumora.Core.Logging;

// take kernel snapshots without suspending threads to avoid collector deadlocks
// module offsets are build-specific and stack scans may include stale frames - xlinka
internal static class StuckThreadReport
{
    private const uint CaptureThreads = 0x80;
    private const uint CaptureThreadContext = 0x100;
    private const uint ContextAmd64 = 0x100000 | 0x1 | 0x2;
    private const int WalkThreads = 3;
    private const int ErrorNoMoreItems = 259;
    private const int RspOffset = 0x98;
    private const int RipOffset = 0xF8;

    private const int MainFrames = 40;
    private const int BusyFrames = 8;
    private const int ScanBytes = 256 * 1024;
    private const int MaxBusyThreads = 12;
    private const double BusyCpuMs = 150.0;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint Low;
        public uint High;
        public readonly long Ticks => ((long)High << 32) | Low;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ThreadEntry
    {
        public uint ExitStatus;
        public IntPtr TebBaseAddress;
        public uint ProcessId;
        public uint ThreadId;
        public UIntPtr AffinityMask;
        public int Priority;
        public int BasePriority;
        public IntPtr LastSyscallFirstArgument;
        public ushort LastSyscallNumber;
        public FileTime CreateTime;
        public FileTime ExitTime;
        public FileTime KernelTime;
        public FileTime UserTime;
        public IntPtr Win32StartAddress;
        public FileTime CaptureTime;
        public uint Flags;
        public ushort SuspendCount;
        public ushort SizeOfContextRecord;
        public IntPtr ContextRecord;
    }

    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern int PssCaptureSnapshot(IntPtr process, uint flags, uint contextFlags, out IntPtr snapshot);
    [DllImport("kernel32.dll")] private static extern int PssFreeSnapshot(IntPtr process, IntPtr snapshot);
    [DllImport("kernel32.dll")] private static extern int PssWalkMarkerCreate(IntPtr allocator, out IntPtr marker);
    [DllImport("kernel32.dll")] private static extern int PssWalkMarkerFree(IntPtr marker);
    [DllImport("kernel32.dll")] private static extern int PssWalkSnapshot(IntPtr snapshot, int kind, IntPtr marker, out ThreadEntry entry, int size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, IntPtr size, out IntPtr read);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [DllImport("psapi.dll", SetLastError = true)] private static extern bool GetProcessMemoryInfo(IntPtr process, out MemoryCounters counters, uint size);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint Load;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryCounters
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
    }

    private readonly struct CodeRange
    {
        public readonly long Start;
        public readonly long End;
        public readonly long Base;
        public readonly string Name;

        public CodeRange(long start, long end, long moduleBase, string name)
        {
            Start = start;
            End = end;
            Base = moduleBase;
            Name = name;
        }
    }

    private readonly struct Seen
    {
        public readonly uint Id;
        public readonly long Cpu;
        public readonly long Rip;
        public readonly long Rsp;
        public readonly long Start;

        public Seen(uint id, long cpu, long rip, long rsp, long start)
        {
            Id = id;
            Cpu = cpu;
            Rip = rip;
            Rsp = rsp;
            Start = start;
        }
    }

    private static bool Supported => OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture == Architecture.X64;

    private const string CaptureOverlayModule = "nvspcap64";
    private const string CaptureOverlayHint = "the graphics driver's capture overlay (nvspcap64: instant replay, the in-game overlay) is stuck in this frame: "
        + "turning that overlay off, or setting the driver's Vulkan/OpenGL present method to prefer native for this game, gets past it";

    public static uint CurrentThreadId() => OperatingSystem.IsLinux() ? LinuxThreadReport.CurrentThreadId()
        : Supported ? GetCurrentThreadId() : 0;

    public static void Write(uint mainThread, double silentSeconds)
    {
        if (OperatingSystem.IsLinux())
        {
            LinuxThreadReport.Write(mainThread, silentSeconds);
            return;
        }
        if (!Supported || mainThread == 0)
            return;
        try
        {
            var before = Snapshot(out var _);
            uint faultsBefore = PageFaults();
            long started = Stopwatch.GetTimestamp();
            Thread.Sleep(1000);
            var after = Snapshot(out var _);
            double seconds = Stopwatch.GetElapsedTime(started).TotalSeconds;
            uint faults = PageFaults() - faultsBefore;
            if (before.Count == 0 || after.Count == 0)
                return;

            var code = CodeRanges();
            var line = new StringBuilder();
            line.Append($"Stuck frame, {silentSeconds:0} s: ");
            AppendMachine(line, faults, seconds);

            var cpuBefore = new Dictionary<uint, long>(before.Count);
            foreach (var seen in before)
                cpuBefore[seen.Id] = seen.Cpu;

            var waiting = new Dictionary<string, int>(StringComparer.Ordinal);
            var busy = new List<(Seen Thread, double CpuMs)>();
            Seen? main = null;
            foreach (var seen in after)
            {
                if (seen.Id == mainThread)
                    main = seen;
                cpuBefore.TryGetValue(seen.Id, out long was);
                double cpuMs = System.Math.Max(0L, seen.Cpu - was) / 10000.0;
                if (seen.Id != mainThread && cpuMs >= BusyCpuMs)
                {
                    busy.Add((seen, cpuMs));
                    continue;
                }
                if (seen.Id == mainThread)
                    continue;
                string where = ModuleOf(code, seen.Rip);
                waiting.TryGetValue(where, out int count);
                waiting[where] = count + 1;
            }

            if (main is { } mainSeen)
            {
                cpuBefore.TryGetValue(mainSeen.Id, out long was);
                line.Append($"\n  main, {System.Math.Max(0L, mainSeen.Cpu - was) / 10000.0:0} ms cpu over {seconds:0.0} s, at {Name(code, mainSeen.Rip)}: ");
                int framesFrom = line.Length;
                AppendFrames(line, code, mainSeen.Rsp, MainFrames);
                // the fucking capture overlay hooks every present and has been seen deadlocking inside it, waiting on
                // the driver it was called from while handling a window message
                // the frame never finishes -xlinka
                if (line.ToString(framesFrom, line.Length - framesFrom).Contains(CaptureOverlayModule, StringComparison.OrdinalIgnoreCase))
                    line.Append($"\n  {CaptureOverlayHint}");
            }
            else
            {
                line.Append("\n  main thread not in the snapshot");
            }

            busy.Sort((a, b) => b.CpuMs.CompareTo(a.CpuMs));
            for (int i = 0; i < busy.Count && i < MaxBusyThreads; i++)
            {
                var (thread, cpuMs) = busy[i];
                line.Append($"\n  busy {cpuMs:0} ms cpu, started at {Name(code, thread.Start)}, at {Name(code, thread.Rip)}: ");
                AppendFrames(line, code, thread.Rsp, BusyFrames);
            }

            line.Append($"\n  {after.Count} threads, {busy.Count} busy; the rest at: ");
            bool first = true;
            foreach (var pair in waiting)
            {
                if (!first)
                    line.Append(", ");
                first = false;
                line.Append($"{pair.Key} x{pair.Value}");
            }
            Logger.Warn(line.ToString());
        }
        catch (Exception)
        {
            // snapshot APIs may be absent and diagnostics must not terminate the game - xlinka
        }
    }

    private static void AppendMachine(StringBuilder line, uint faults, double seconds)
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (GlobalMemoryStatusEx(ref status))
        {
            line.Append($"machine has {status.AvailPhys >> 20} MB of {status.TotalPhys >> 20} MB free, "
                + $"{status.AvailPageFile >> 20} MB of {status.TotalPageFile >> 20} MB commit left; ");
        }
        line.Append($"{faults / System.Math.Max(seconds, 0.001):0} page faults a second");
    }

    private static uint PageFaults()
    {
        return GetProcessMemoryInfo(GetCurrentProcess(), out var counters, (uint)Marshal.SizeOf<MemoryCounters>())
            ? counters.PageFaultCount
            : 0;
    }

    private static List<Seen> Snapshot(out int error)
    {
        var result = new List<Seen>();
        IntPtr process = GetCurrentProcess();
        error = PssCaptureSnapshot(process, CaptureThreads | CaptureThreadContext, ContextAmd64, out var snapshot);
        if (error != 0)
            return result;
        IntPtr marker = IntPtr.Zero;
        try
        {
            error = PssWalkMarkerCreate(IntPtr.Zero, out marker);
            if (error != 0)
                return result;
            int size = Marshal.SizeOf<ThreadEntry>();
            while (true)
            {
                int walked = PssWalkSnapshot(snapshot, WalkThreads, marker, out var entry, size);
                if (walked == ErrorNoMoreItems)
                    break;
                if (walked != 0)
                {
                    error = walked;
                    break;
                }
                if (entry.ContextRecord == IntPtr.Zero)
                    continue;
                long rsp = Marshal.ReadInt64(entry.ContextRecord, RspOffset);
                long rip = Marshal.ReadInt64(entry.ContextRecord, RipOffset);
                result.Add(new Seen(entry.ThreadId, entry.KernelTime.Ticks + entry.UserTime.Ticks, rip, rsp, entry.Win32StartAddress.ToInt64()));
            }
        }
        finally
        {
            if (marker != IntPtr.Zero)
                PssWalkMarkerFree(marker);
            PssFreeSnapshot(process, snapshot);
        }
        return result;
    }

    private static void AppendFrames(StringBuilder line, List<CodeRange> code, long rsp, int limit)
    {
        var stack = new byte[ScanBytes];
        // stack ends somewhere in the buffer, read a page at a time until the read fails
        int have = 0;
        IntPtr process = GetCurrentProcess();
        var page = new byte[4096];
        long pageStart = rsp & ~4095L;
        int skip = (int)(rsp - pageStart);
        while (have < ScanBytes - page.Length)
        {
            if (!ReadProcessMemory(process, (IntPtr)pageStart, page, (IntPtr)page.Length, out var read) || read.ToInt64() != page.Length)
                break;
            Buffer.BlockCopy(page, skip, stack, have, page.Length - skip);
            have += page.Length - skip;
            skip = 0;
            pageStart += page.Length;
        }

        int found = 0;
        for (int i = 0; i + 8 <= have && found < limit; i += 8)
        {
            long value = BitConverter.ToInt64(stack, i);
            if (Find(code, value) is not { } range || !FollowsCall(process, value))
                continue;
            if (found > 0)
                line.Append(' ');
            line.Append(range.Name).Append("+0x").Append((value - range.Base).ToString("x"));
            found++;
        }
        if (found == 0)
            line.Append("(no code address on the stack)");
    }

    // a return address sits right after a call, cheap filter for the other code pointers on the stack
    private static bool FollowsCall(IntPtr process, long address)
    {
        var before = new byte[7];
        if (!ReadProcessMemory(process, (IntPtr)(address - before.Length), before, (IntPtr)before.Length, out var read) || read.ToInt64() != before.Length)
            return false;
        if (before[2] == 0xE8)
            return true;
        for (int length = 2; length <= 7; length++)
        {
            int at = before.Length - length;
            if (before[at] == 0xFF && (before[at + 1] & 0x38) == 0x10)
                return true;
        }
        return false;
    }

    private static string Name(List<CodeRange> code, long address)
    {
        return Find(code, address) is { } range ? $"{range.Name}+0x{(address - range.Base):x}" : "unnamed code";
    }

    private static string ModuleOf(List<CodeRange> code, long address)
    {
        return Find(code, address)?.Name ?? "unnamed code";
    }

    private static CodeRange? Find(List<CodeRange> code, long address)
    {
        int low = 0, high = code.Count - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            var range = code[middle];
            if (address < range.Start)
                high = middle - 1;
            else if (address >= range.End)
                low = middle + 1;
            else
                return range;
        }
        return null;
    }

    private static List<CodeRange> CodeRanges()
    {
        var result = new List<CodeRange>();
        using var self = Process.GetCurrentProcess();
        foreach (ProcessModule module in self.Modules)
        {
            using (module)
            {
                long moduleBase = module.BaseAddress.ToInt64();
                if (!AddExecutableSections(result, module.BaseAddress, moduleBase, module.ModuleName))
                    result.Add(new CodeRange(moduleBase, moduleBase + module.ModuleMemorySize, moduleBase, module.ModuleName));
            }
        }
        result.Sort((a, b) => a.Start.CompareTo(b.Start));
        return result;
    }

    // checked read, a module can unload between the listing and here, a plain read would kill the process
    private static bool AddExecutableSections(List<CodeRange> into, IntPtr image, long moduleBase, string name)
    {
        const uint Execute = 0x20000000;
        var head = new byte[4096];
        if (!ReadProcessMemory(GetCurrentProcess(), image, head, (IntPtr)head.Length, out var read) || read.ToInt64() != head.Length)
            return false;
        if (BitConverter.ToInt16(head, 0) != 0x5A4D)
            return false;
        int headers = BitConverter.ToInt32(head, 0x3C);
        if (headers < 0 || headers > head.Length - 24 || BitConverter.ToInt32(head, headers) != 0x4550)
            return false;
        int sections = BitConverter.ToUInt16(head, headers + 6);
        int optional = BitConverter.ToUInt16(head, headers + 20);
        int table = headers + 24 + optional;
        if (table + sections * 40 > head.Length)
            return false;
        bool any = false;
        for (int i = 0; i < sections; i++)
        {
            int at = table + i * 40;
            uint size = BitConverter.ToUInt32(head, at + 8);
            uint address = BitConverter.ToUInt32(head, at + 12);
            uint flags = BitConverter.ToUInt32(head, at + 36);
            if ((flags & Execute) == 0 || size == 0)
                continue;
            into.Add(new CodeRange(moduleBase + address, moduleBase + address + size, moduleBase, name));
            any = true;
        }
        return any;
    }
}
