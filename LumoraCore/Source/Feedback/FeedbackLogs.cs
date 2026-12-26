// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Logging;
using Lumora.Core.Security;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Feedback;

// a log as it leaves: blanked, how many things were blanked, gzipped. Cut = only the newest part fitted
public sealed record FeedbackLog(string FileName, string Text, int Blanked, byte[] Gzip, bool Cut)
{
    public FeedbackFile File => new(Gzip, FeedbackLimits.LogType, FileName);
}

// this session's log, and the last one when that run never closed cleanly. the newest 8 MB of each, blanked here and
// again on the service. read only, nothing new gets written anywhere -xlinka
public static class FeedbackLogs
{
    public const int TailBytes = 8 * 1024 * 1024;
    private const int MaxCuts = 6;

    // the startup check found the last run never shut down: crashed, hung and got closed, or lost power
    public static bool LastRunUnclean => PreviousRun.UncleanLog != null;

    // false for the first moments of a run, before the check has looked
    public static bool LastRunKnown => PreviousRun.Checked;

    public static bool HasSessionLog => Logger.LogFile is { Length: > 0 } file && System.IO.File.Exists(file);

    // main thread, the names come off the live user lists
    public static FeedbackBlanker Blanker()
    {
        var own = new List<string?>();
        var others = new List<string?>();
        var engine = Engine.Current;
        if (engine != null)
        {
            own.Add(engine.LocalAccount?.Username);
            own.Add(engine.LocalUserName);
        }
        own.Add(Environment.UserName);
        try
        {
            foreach (var world in engine?.WorldManager?.Worlds.ToArray() ?? Array.Empty<World>())
            {
                if (world == null || world.IsDisposed || world.IsDestroyed)
                    continue;
                foreach (var user in world.GetAllUsers())
                {
                    if (user == null || user.IsDestroyed)
                        continue;
                    (user.IsLocal ? own : others).Add(user.UserName.Value);
                }
            }
        }
        catch (InvalidOperationException)
        {
            // a world list that moved mid copy, the names in the log lines still get picked up
        }

        string? machineKey = null;
        try
        {
            machineKey = MachineIdentity.Local.MachineId;
        }
        catch (Exception)
        {
            // no machine identity, nothing of it to blank
        }
        return new FeedbackBlanker(own, others, Environment.MachineName,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), new[] { machineKey });
    }

    // worker thread. previous only does anything when LastRunUnclean
    public static Task<IReadOnlyList<FeedbackLog>> ReadAsync(FeedbackBlanker blanker, bool session = true, bool previous = false,
        FeedbackLogRules? rules = null, CancellationToken ct = default)
        => Task.Run(() => Read(blanker, session, previous, rules ?? new FeedbackLogRules(), ct), ct);

    private static IReadOnlyList<FeedbackLog> Read(FeedbackBlanker blanker, bool session, bool previous, FeedbackLogRules rules,
        CancellationToken ct)
    {
        var sources = new List<(string Name, string Path)>(2);
        if (session && Logger.LogFile is { Length: > 0 } current && System.IO.File.Exists(current))
            sources.Add((FeedbackLimits.SessionLogName, current));
        if (previous && PreviousRun.UncleanLog is { } last && System.IO.File.Exists(last))
            sources.Add((FeedbackLimits.PreviousLogName, last));

        var raw = new List<(string Name, string Text, bool Cut)>(sources.Count);
        foreach (var (name, path) in sources)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                string text = ReadTail(path, System.Math.Min(TailBytes, rules.MaxRawBytes), out bool cut);
                raw.Add((name, text, cut));
            }
            catch (IOException ex)
            {
                Logger.Warn($"Feedback: {name} could not be read: {ex.Message}");
            }
            catch (UnauthorizedAccessException ex)
            {
                Logger.Warn($"Feedback: {name} could not be read: {ex.Message}");
            }
        }

        // every log teaches the blanker its names before any of them is blanked, someone in the last run's log is still
        // someone in this one
        foreach (var (_, text, _) in raw)
            blanker.Learn(text);

        var logs = new List<FeedbackLog>(raw.Count);
        foreach (var (name, text, cut) in raw)
        {
            ct.ThrowIfCancellationRequested();
            string blanked;
            int count;
            try
            {
                blanked = blanker.Blank(text, out count);
            }
            catch (RegexMatchTimeoutException)
            {
                // half blanked is not blanked, that log stays home
                Logger.Warn($"Feedback: {name} took too long to blank and was left out");
                continue;
            }
            logs.Add(Fit(name, blanked, count, cut, rules));
        }
        return logs;
    }

    // over the service's limits the oldest half goes, cut at a line start
    private static FeedbackLog Fit(string name, string text, int count, bool cut, FeedbackLogRules rules)
    {
        byte[] gzip = Gzip(text, out int rawBytes);
        for (int i = 0; i < MaxCuts && (gzip.Length > rules.MaxGzipBytes || rawBytes > rules.MaxRawBytes) && text.Length > 0; i++)
        {
            text = FromLine(text, text.Length / 2);
            cut = true;
            gzip = Gzip(text, out rawBytes);
        }
        return new FeedbackLog(name, text, count, gzip, cut);
    }

    private static byte[] Gzip(string text, out int rawBytes)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        rawBytes = bytes.Length;
        using var output = new MemoryStream(bytes.Length / 6 + 64);
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
            gzip.Write(bytes, 0, bytes.Length);
        return output.ToArray();
    }

    // the log is still being written to, so share it every way
    private static string ReadTail(string path, int bytes, out bool cut)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        long length = stream.Length;
        cut = length > bytes;
        if (cut)
            stream.Seek(length - bytes, SeekOrigin.Begin);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: !cut);
        string text = reader.ReadToEnd();
        return cut ? FromLine(text, 0) : text;
    }

    // from the first whole line at or after the given place, so a cut never starts mid line or mid character
    private static string FromLine(string text, int from)
    {
        int newline = text.IndexOf('\n', System.Math.Clamp(from, 0, text.Length));
        return newline < 0 ? string.Empty : text[(newline + 1)..];
    }
}
