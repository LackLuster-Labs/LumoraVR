// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace Lumora.Core;

// address-space walks belong off-frame and cannot identify allocation owners - xlinka
internal static class NativeMemorySplit
{
    private const uint MemCommit = 0x1000;
    private const uint MemPrivate = 0x20000;
    private const uint MemMapped = 0x40000;
    private const uint PageGuard = 0x100;
    private const uint PageNoAccess = 0x01;
    private const int LargestShown = 6;

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryBasicInformation
    {
        public IntPtr BaseAddress;
        public IntPtr AllocationBase;
        public uint AllocationProtect;
        public ushort PartitionId;
        public IntPtr RegionSize;
        public uint State;
        public uint Protect;
        public uint Type;
    }

    [DllImport("kernel32.dll")] private static extern IntPtr VirtualQuery(IntPtr address, out MemoryBasicInformation info, IntPtr size);
    [DllImport("kernel32.dll")] private static extern IntPtr GetProcessHeap();
    [DllImport("kernel32.dll")] private static extern uint GetProcessHeaps(uint count, [Out] IntPtr[] heaps);
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, out long value, IntPtr size, out IntPtr read);

    public static string Describe(long managedCommitted, long video)
    {
        if (!OperatingSystem.IsWindows() || IntPtr.Size != 8)
            return string.Empty;
        try
        {
            var text = new StringBuilder();
            AppendBlocks(text, managedCommitted, video);
            return text.ToString();
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    // HeapSummary locks the allocator and can race destroyed heaps
    // inspect segments through ReadProcessMemory so freed segments fail safely
    // signature is at 0x10 and owning heap at 0x28; large standalone blocks have no owner - xlinka
    private const long SegmentSignature = 0xFFEEFFEE;

    private static long SegmentOwner(IntPtr process, long allocation)
    {
        if (!ReadProcessMemory(process, (IntPtr)(allocation + 0x10), out long signature, (IntPtr)8, out _)
            || (signature & 0xFFFFFFFF) != SegmentSignature)
            return 0;
        return ReadProcessMemory(process, (IntPtr)(allocation + 0x28), out long heap, (IntPtr)8, out _) ? heap : 0;
    }

    private static HashSet<long> OtherHeaps()
    {
        uint count = GetProcessHeaps(0, Array.Empty<IntPtr>());
        var handles = new IntPtr[count + 8];
        count = GetProcessHeaps((uint)handles.Length, handles);
        long main = GetProcessHeap().ToInt64();
        var others = new HashSet<long>();
        for (int i = 0; i < count && i < handles.Length; i++)
        {
            if (handles[i].ToInt64() != main)
                others.Add(handles[i].ToInt64());
        }
        return others;
    }

    private static void AppendBlocks(StringBuilder text, long managedCommitted, long video)
    {
        var otherHeaps = OtherHeaps();
        long mainHeap = GetProcessHeap().ToInt64();
        long processHeap = 0;
        long otherHeapBytes = 0;
        var byAllocation = new Dictionary<long, long>();
        long privateBytes = 0, mappedWritable = 0;
        long address = 0;
        long size = Marshal.SizeOf<MemoryBasicInformation>();
        while (true)
        {
            if (VirtualQuery((IntPtr)address, out var info, (IntPtr)size) == IntPtr.Zero)
                break;
            long regionSize = info.RegionSize.ToInt64();
            if (regionSize <= 0)
                break;
            if (info.State == MemCommit && (info.Protect & (PageGuard | PageNoAccess)) == 0)
            {
                if (info.Type == MemPrivate)
                {
                    privateBytes += regionSize;
                    long key = info.AllocationBase.ToInt64();
                    byAllocation.TryGetValue(key, out long held);
                    byAllocation[key] = held + regionSize;
                }
                else if (info.Type == MemMapped && (info.Protect & 0x44) != 0)
                {
                    mappedWritable += regionSize;
                }
            }
            address = info.BaseAddress.ToInt64() + regionSize;
            if (address <= 0)
                break;
        }

        var process = GetCurrentProcess();
        foreach (var (allocation, bytes) in byAllocation)
        {
            long owner = allocation == mainHeap || otherHeaps.Contains(allocation) ? allocation : SegmentOwner(process, allocation);
            if (owner == 0)
                continue;
            if (owner == mainHeap)
                processHeap += bytes;
            else if (otherHeaps.Contains(owner))
                otherHeapBytes += bytes;
        }

        var sizes = new List<long>(byAllocation.Values);
        sizes.Sort((a, b) => b.CompareTo(a));
        text.Append($"; process heap {processHeap >> 20} MB, {otherHeaps.Count} library heaps {otherHeapBytes >> 20} MB");
        text.Append($"; {privateBytes >> 20} MB in {sizes.Count} private blocks, largest");
        for (int i = 0; i < sizes.Count && i < LargestShown; i++)
            text.Append(i == 0 ? " " : ", ").Append(sizes[i] >> 20);
        text.Append($"; {mappedWritable >> 20} MB writable mapped");
        long unexplained = privateBytes - processHeap - otherHeapBytes - managedCommitted - video;
        text.Append($"; {unexplained >> 20} MB private not in a heap, the managed heap or device memory");
    }
}
