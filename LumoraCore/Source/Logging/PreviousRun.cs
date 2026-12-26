// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Lumora.Core.Logging;

// query prior process crash records when the last log lacks a clean shutdown marker - xlinka
internal static class PreviousRun
{
    public const string CleanExitLine = "Lumora shut down cleanly";

    private const int TailBytes = 4096;
    private const int MaxReportChars = 3000;
    private static readonly TimeSpan RecordSlack = TimeSpan.FromMinutes(5);

    private static volatile string? _uncleanLog;
    private static volatile bool _checked;

    // the last run's log when it never wrote its clean shutdown line, null when it did or there was none
    public static string? UncleanLog => _uncleanLog;

    // false till the first log line of this run picked the file, the check runs straight after
    public static bool Checked => _checked;

    public static void Report(string directory, string currentLog)
    {
        try
        {
            var previous = Directory.GetFiles(directory, "lumora_*.log")
                .Where(f => !string.Equals(f, currentLog, StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.Ordinal)
                .LastOrDefault();
            if (previous == null)
                return;

            string tail = ReadTail(previous);
            if (tail.Contains(CleanExitLine, StringComparison.Ordinal))
                return;

            // before the record digging below, that can take a while
            _uncleanLog = previous;
            _checked = true;
            string name = Path.GetFileName(previous);
            string last = tail.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim() ?? "(empty)";
            Logger.Warn($"The last run ({name}) did not shut down: it crashed, hung and was closed, or lost power. Its last line: {last}");

            ReportEngineCrash(directory);
            if (OperatingSystem.IsWindows())
                ReportWindowsRecords(previous);
        }
        catch (Exception ex)
        {
            Logger.Debug($"PreviousRun: could not read the last run: {ex.Message}");
        }
        finally
        {
            _checked = true;
        }
    }

    private const string EngineLog = "godot.log";
    private const string CrashLine = "Program crashed";
    private const string BacktraceEnd = "-- END OF C++ BACKTRACE --";
    private const int EngineTailBytes = 16384;

    // the engine's crash handler writes the signal and a backtrace into its own log beside ours, and ours just stops.
    // the engine copies the last run's log aside as it starts, so the newest copy is that run's and an older one is an
    // older run's. a copy with no crash in it means a hang that got closed or killed, which nobody can tell from
    // our log alone - xlinka
    private static void ReportEngineCrash(string directory)
    {
        var copy = Directory.GetFiles(directory, "godot*.log")
            .Where(f => !string.Equals(Path.GetFileName(f), EngineLog, StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal)
            .LastOrDefault();
        if (copy == null || DateTime.UtcNow - File.GetLastWriteTimeUtc(copy) > RecordSlack)
            return;

        string tail = ReadTail(copy, EngineTailBytes);
        int at = tail.IndexOf(CrashLine, StringComparison.Ordinal);
        if (at < 0)
        {
            Logger.Log($"The engine log of that run ({Path.GetFileName(copy)}) has no crash in it: it hung and was closed, was killed, or lost power.");
            return;
        }
        int end = tail.IndexOf(BacktraceEnd, at, StringComparison.Ordinal);
        string text = string.Join(" | ", tail.Substring(at, (end < 0 ? tail.Length : end) - at)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        if (text.Length > MaxReportChars)
            text = text.Substring(0, MaxReportChars) + "...";
        Logger.Warn($"The engine log of that run ({Path.GetFileName(copy)}) has its crash: {text}");
    }

    private static string ReadTail(string path, int bytes = TailBytes)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        stream.Seek(System.Math.Max(0, stream.Length - bytes), SeekOrigin.Begin);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    // Application Error: faulting module and code. .NET Runtime: managed stack. Application Hang: froze and was
    // closed
    // contents differ per Windows version, so pass all of it on
    private static void ReportWindowsRecords(string previousLog)
    {
        var from = File.GetCreationTimeUtc(previousLog);
        var to = File.GetLastWriteTimeUtc(previousLog) + RecordSlack;
        string exe = Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? string.Empty);

        string query = "*[System[(Provider[@Name='Application Error'] or Provider[@Name='.NET Runtime'] or Provider[@Name='Application Hang'])"
                     + " and TimeCreated[timediff(@SystemTime) <= 1209600000]]]";
        int found = 0;
        foreach (string xml in QueryLog("Application", query, 40))
        {
            var when = Regex.Match(xml, "SystemTime='([^']+)'");
            if (!when.Success || !DateTime.TryParse(when.Groups[1].Value, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at) || at < from || at > to)
                continue;

            var parts = new List<string>();
            foreach (Match data in Regex.Matches(xml, "<Data(?: Name='([^']*)')?>(.*?)</Data>", RegexOptions.Singleline))
            {
                string value = WebUtility.HtmlDecode(data.Groups[2].Value).Trim();
                if (value.Length > 0)
                    parts.Add(data.Groups[1].Success ? $"{data.Groups[1].Value}={value}" : value);
            }
            string text = string.Join(" | ", parts);
            if (exe.Length > 0 && !text.Contains(exe, StringComparison.OrdinalIgnoreCase))
                continue;

            string provider = Regex.Match(xml, "Provider Name='([^']+)'").Groups[1].Value;
            if (text.Length > MaxReportChars)
                text = text.Substring(0, MaxReportChars) + "...";
            Logger.Warn($"Windows recorded for that run, {provider} at {at.ToLocalTime():yyyy-MM-dd HH:mm:ss}: {text}");
            found++;
        }
        if (found == 0)
            Logger.Log("Windows has no crash or hang on record for that run.");
    }

    // the event log api straight, newest first, same xml the command line tool prints. spawning that tool is what
    // scanners flag -xlinka
    private const int QueryChannelPath = 0x1;
    private const int QueryReverseDirection = 0x200;
    private const int RenderEventXml = 1;
    private const int InsufficientBuffer = 122;

    [DllImport("wevtapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr EvtQuery(IntPtr session, string path, string query, int flags);

    [DllImport("wevtapi.dll", SetLastError = true)]
    private static extern bool EvtNext(IntPtr results, int size, IntPtr[] events, int timeout, int flags, out int returned);

    [DllImport("wevtapi.dll", SetLastError = true)]
    private static extern bool EvtRender(IntPtr context, IntPtr fragment, int flags, int bufferSize, byte[] buffer, out int bufferUsed, out int propertyCount);

    [DllImport("wevtapi.dll")]
    private static extern bool EvtClose(IntPtr handle);

    private static List<string> QueryLog(string channel, string query, int max)
    {
        var found = new List<string>();
        IntPtr results = EvtQuery(IntPtr.Zero, channel, query, QueryChannelPath | QueryReverseDirection);
        if (results == IntPtr.Zero)
            return found;
        try
        {
            var batch = new IntPtr[10];
            byte[] buffer = new byte[8192];
            while (found.Count < max && EvtNext(results, batch.Length, batch, 10000, 0, out int returned))
            {
                for (int i = 0; i < returned; i++)
                {
                    try
                    {
                        if (found.Count >= max)
                            continue;
                        if (!EvtRender(IntPtr.Zero, batch[i], RenderEventXml, buffer.Length, buffer, out int used, out _))
                        {
                            if (Marshal.GetLastWin32Error() != InsufficientBuffer)
                                continue;
                            buffer = new byte[used];
                            if (!EvtRender(IntPtr.Zero, batch[i], RenderEventXml, buffer.Length, buffer, out used, out _))
                                continue;
                        }
                        found.Add(Encoding.Unicode.GetString(buffer, 0, used).TrimEnd('\0'));
                    }
                    finally
                    {
                        EvtClose(batch[i]);
                    }
                }
            }
        }
        finally
        {
            EvtClose(results);
        }
        return found;
    }
}
