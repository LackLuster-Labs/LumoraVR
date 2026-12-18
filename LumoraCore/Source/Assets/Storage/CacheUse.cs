// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Lumora.Core.Assets;

// blobs in the per-machine caches (GpuCache, MeshLod, Shapes) that a reader or writer reached for this run
// the budget never deletes one of these, and stamps its write time now and then so a later run sees how recently it
// was used. last access times are no good for that, half the file systems out there never update them
public static class CacheUse
{
    private static readonly TimeSpan StampEvery = TimeSpan.FromHours(1);
    private const int StampsPerRest = 64;

    private static readonly ConcurrentDictionary<string, Mark> Marks = new(StringComparer.Ordinal);

    // anything written since is this run's own, or another instance's that is running now
    public static DateTime RunStartUtc { get; } = ProcessStart();

    private sealed class Mark
    {
        public readonly string Path;
        public long Touched;
        public long Stamped;

        public Mark(string path) => Path = path;
    }

    // call before the file is looked for, opened or written, never after. memory only, fine on any thread
    public static void Touch(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return;
        string name = System.IO.Path.GetFileName(path);
        if (name.Length == 0)
            return;
        var mark = Marks.GetOrAdd(name, static (_, at) => new Mark(at), path);
        Volatile.Write(ref mark.Touched, DateTime.UtcNow.Ticks);
    }

    public static bool UsedThisRun(string name) => Marks.ContainsKey(name);

    public static int Count => Marks.Count;

    // background only. write time = last use, at most once an hour a file and never moved backwards
    public static async Task<int> StampAsync(CancellationToken ct)
    {
        int stamped = 0;
        foreach (var mark in Marks.Values)
        {
            ct.ThrowIfCancellationRequested();
            long touched = Volatile.Read(ref mark.Touched);
            long done = Volatile.Read(ref mark.Stamped);
            if (touched <= done || (done != 0 && touched - done < StampEvery.Ticks))
                continue;
            Volatile.Write(ref mark.Stamped, touched);
            try
            {
                var info = new FileInfo(mark.Path);
                if (!info.Exists || info.LastWriteTimeUtc.Ticks >= touched)
                    continue;
                info.LastWriteTimeUtc = new DateTime(touched, DateTimeKind.Utc);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            if (++stamped % StampsPerRest == 0)
                await Task.Delay(20, ct).ConfigureAwait(false);
        }
        return stamped;
    }

    private static DateTime ProcessStart()
    {
        try
        {
            using var self = System.Diagnostics.Process.GetCurrentProcess();
            return self.StartTime.ToUniversalTime();
        }
        catch (Exception)
        {
            return DateTime.UtcNow;
        }
    }
}
