// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace Lumora.Server.Stats;

// the process's own cpu and memory, read once a second. Linux reads /proc, Windows its own counters, anything else
// falls back to what the runtime knows - xlinka
public sealed class ProcessReadings
{
    private TimeSpan _lastCpu;
    private long _lastAt;
    private TimeSpan _lastPause;

    public double CpuPercent { get; private set; }
    public long MemoryUsed { get; private set; }
    public long MemoryTotal { get; private set; }
    public double GcMsPerMinute { get; private set; }

    public void Sample()
    {
        long now = Stopwatch.GetTimestamp();
        var cpu = CpuTime();
        var pause = GC.GetTotalPauseDuration();
        if (_lastAt != 0)
        {
            double seconds = (now - _lastAt) / (double)Stopwatch.Frequency;
            if (seconds > 0)
            {
                double used = (cpu - _lastCpu).TotalSeconds / (seconds * System.Math.Max(1, Environment.ProcessorCount));
                CpuPercent = System.Math.Clamp(used * 100.0, 0, 100);
                double gc = (pause - _lastPause).TotalMilliseconds / seconds * 60.0;
                GcMsPerMinute = GcMsPerMinute <= 0 ? gc : GcMsPerMinute * 0.8 + gc * 0.2;
            }
        }
        _lastAt = now;
        _lastCpu = cpu;
        _lastPause = pause;

        if (OperatingSystem.IsLinux() && TryLinux(out long used2, out long total))
        {
            MemoryUsed = used2;
            MemoryTotal = total;
            return;
        }
        if (OperatingSystem.IsWindows() && Lumora.Core.OwnProcessMemory.TryRead(out long workingSet, out _, out _))
            MemoryUsed = workingSet;
        else
            MemoryUsed = Environment.WorkingSet;
        MemoryTotal = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
    }

    private static TimeSpan CpuTime()
    {
        if (OperatingSystem.IsLinux() && TryLinuxCpu(out var linux))
            return linux;
        try
        {
            using var self = Process.GetCurrentProcess();
            return self.TotalProcessorTime;
        }
        catch (Exception)
        {
            return TimeSpan.Zero;
        }
    }

    // utime and stime, fields 14 and 15 after the name in brackets, in clock ticks - xlinka
    public static bool TryParseStat(string stat, long ticksPerSecond, out TimeSpan cpu)
    {
        cpu = TimeSpan.Zero;
        int close = stat.LastIndexOf(')');
        if (close < 0 || ticksPerSecond <= 0)
            return false;
        var fields = stat.Substring(close + 2).Split(' ');
        // state is field 3, so utime (14) and stime (15) sit at 11 and 12 here - xlinka
        if (fields.Length < 13 || !long.TryParse(fields[11], NumberStyles.None, CultureInfo.InvariantCulture, out long user)
            || !long.TryParse(fields[12], NumberStyles.None, CultureInfo.InvariantCulture, out long system))
            return false;
        cpu = TimeSpan.FromSeconds((user + system) / (double)ticksPerSecond);
        return true;
    }

    private static bool TryLinuxCpu(out TimeSpan cpu)
    {
        cpu = TimeSpan.Zero;
        try
        {
            // the kernel reports in 100ths of a second on every architecture this runs on - xlinka
            return TryParseStat(File.ReadAllText("/proc/self/stat"), 100, out cpu);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool TryLinux(out long used, out long total)
    {
        used = total = 0;
        try
        {
            used = Kilobytes(File.ReadAllText("/proc/self/status"), "VmRSS:") * 1024;
            total = Kilobytes(File.ReadAllText("/proc/meminfo"), "MemTotal:") * 1024;
            return used > 0 && total > 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    // "VmRSS:     123456 kB" - xlinka
    public static long Kilobytes(string text, string field)
    {
        int at = text.IndexOf(field, StringComparison.Ordinal);
        if (at < 0)
            return 0;
        int start = at + field.Length;
        int end = text.IndexOf('\n', start);
        var line = (end < 0 ? text.Substring(start) : text.Substring(start, end - start)).Trim();
        int space = line.IndexOf(' ');
        var number = space < 0 ? line : line.Substring(0, space);
        return long.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out long value) ? value : 0;
    }
}
