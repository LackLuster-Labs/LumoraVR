// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace Lumora.Core.Logging;

internal static class LinuxThreadReport
{
    private const int ReadLimit = 4096;
    private const int ThreadLimit = 96;
    private const int ShownLimit = 8;

    internal readonly record struct Sample(uint Id, string Name, string State, string Wait, ulong? CpuTicks);

    public static uint CurrentThreadId() => ParseThreadId(Read("/proc/thread-self/status"));

    internal static uint ParseThreadId(string status)
        => uint.TryParse(Field(status, "Pid:"), NumberStyles.None, CultureInfo.InvariantCulture, out uint id) ? id : 0;

    public static void Write(uint mainThread, double silentSeconds)
    {
        if (mainThread == 0)
        {
            Logger.Warn($"Linux thread sample, {silentSeconds:0} s without a frame: main thread ID unavailable from /proc/thread-self/status");
            return;
        }
        try
        {
            var before = Capture(mainThread);
            long started = Stopwatch.GetTimestamp();
            Thread.Sleep(250);
            var after = Capture(mainThread);
            double milliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            var line = new StringBuilder($"Linux thread wait states, {silentSeconds:0} s without a frame, {milliseconds:0} ms sample: main ");
            Append(line, after[mainThread], before);
            var others = new List<Sample>();
            foreach (var sample in after.Values)
                if (sample.Id != mainThread)
                    others.Add(sample);
            others.Sort((a, b) => Delta(b, before).CompareTo(Delta(a, before)));
            int shown = System.Math.Min(others.Count, ShownLimit);
            for (int i = 0; i < shown; i++)
            {
                line.Append("; thread ");
                Append(line, others[i], before);
            }
            line.Append($"; sampled {after.Count} threads (limit {ThreadLimit})");
            Logger.Warn(line.ToString());
            // a wait state says what kind of sleep, not on what. the call, its file and the far end come next
            if (OperatingSystem.IsLinux())
                LinuxWaitDetail.Report(mainThread, silentSeconds, after);
        }
        catch (Exception ex)
        {
            Logger.Warn($"Linux thread sample unavailable: {ex.GetType().Name}");
        }
    }

    private static Dictionary<uint, Sample> Capture(uint mainThread)
    {
        var samples = new Dictionary<uint, Sample> { [mainThread] = ReadThread("/proc/self/task", mainThread) };
        try
        {
            int visited = 0;
            foreach (string directory in Directory.EnumerateDirectories("/proc/self/task"))
            {
                if (++visited >= ThreadLimit)
                    break;
                if (uint.TryParse(Path.GetFileName(directory), NumberStyles.None, CultureInfo.InvariantCulture, out uint id)
                    && id != mainThread)
                    samples[id] = ReadThread("/proc/self/task", id);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return samples;
    }

    internal static Sample ReadThread(string taskRoot, uint id)
    {
        string directory = Path.Combine(taskRoot, id.ToString(CultureInfo.InvariantCulture));
        string status = Read(Path.Combine(directory, "status"));
        string wait = Read(Path.Combine(directory, "wchan")).Trim();
        return new Sample(id, Field(status, "Name:"), Field(status, "State:"),
            wait.Length == 0 || wait == "0" ? "unavailable" : wait,
            ParseCpuTicks(Read(Path.Combine(directory, "stat"))));
    }

    internal static ulong? ParseCpuTicks(string stat)
    {
        int end = stat.LastIndexOf(')');
        if (end < 0 || end + 2 >= stat.Length)
            return null;
        string[] fields = stat[(end + 2)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length <= 12
            || !ulong.TryParse(fields[11], NumberStyles.None, CultureInfo.InvariantCulture, out ulong user)
            || !ulong.TryParse(fields[12], NumberStyles.None, CultureInfo.InvariantCulture, out ulong kernel)
            || ulong.MaxValue - user < kernel)
            return null;
        return user + kernel;
    }

    private static ulong Delta(Sample sample, Dictionary<uint, Sample> before)
        => before.TryGetValue(sample.Id, out var prior) && sample.CpuTicks is { } now && prior.CpuTicks is { } was && now >= was
            ? now - was : 0;

    private static void Append(StringBuilder line, Sample sample, Dictionary<uint, Sample> before)
    {
        line.Append(sample.Id).Append(" '").Append(sample.Name).Append("' state=").Append(sample.State)
            .Append(" wait=").Append(sample.Wait).Append(" cpu=");
        if (sample.CpuTicks is { } now && before.TryGetValue(sample.Id, out var prior)
            && prior.CpuTicks is { } was && now >= was)
            line.Append('+').Append(Delta(sample, before)).Append(" ticks");
        else
            line.Append("unavailable");
    }

    private static string Field(string status, string key)
    {
        foreach (string line in status.Split('\n'))
            if (line.StartsWith(key, StringComparison.Ordinal))
                return line[key.Length..].Trim();
        return "unavailable";
    }

    private static string Read(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            byte[] bytes = new byte[ReadLimit];
            int count = 0;
            while (count < bytes.Length)
            {
                int read = stream.Read(bytes, count, bytes.Length - count);
                if (read == 0)
                    break;
                count += read;
            }
            return Encoding.UTF8.GetString(bytes, 0, count);
        }
        catch (IOException) { return string.Empty; }
        catch (UnauthorizedAccessException) { return string.Empty; }
    }
}
