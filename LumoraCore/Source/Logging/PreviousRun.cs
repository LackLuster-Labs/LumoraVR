// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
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

            string name = Path.GetFileName(previous);
            string last = tail.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim() ?? "(empty)";
            Logger.Warn($"The last run ({name}) did not shut down: it crashed, hung and was closed, or lost power. Its last line: {last}");

            if (OperatingSystem.IsWindows())
                ReportWindowsRecords(previous);
        }
        catch (Exception ex)
        {
            Logger.Debug($"PreviousRun: could not read the last run: {ex.Message}");
        }
    }

    private static string ReadTail(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        stream.Seek(System.Math.Max(0, stream.Length - TailBytes), SeekOrigin.Begin);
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
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "wevtutil.exe"))
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var arg in new[] { "qe", "Application", "/q:" + query, "/c:40", "/rd:true", "/f:xml" })
            start.ArgumentList.Add(arg);

        using var process = Process.Start(start);
        if (process == null)
            return;
        process.ErrorDataReceived += static (_, _) => { };
        process.BeginErrorReadLine();
        var output = process.StandardOutput.ReadToEndAsync();
        if (!output.Wait(TimeSpan.FromSeconds(10)))
        {
            try { process.Kill(); } catch { }
            return;
        }

        int found = 0;
        foreach (Match record in Regex.Matches(output.Result, "<Event .*?</Event>", RegexOptions.Singleline))
        {
            string xml = record.Value;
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
}
