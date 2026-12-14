// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace Lumora.Core.Files;

// enumerate on a dedicated thread and stream row batches while listing
// sort off-thread and publish the complete sorted list at the end - xlinka
public sealed class FolderListing
{
    public const int MaxRows = 500_000;

    private const int BatchRows = 2000;
    private const long BatchMs = 150;

    private readonly ConcurrentQueue<FileRow[]> _batches = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private volatile bool _abandoned;
    private volatile bool _finished;
    private long _lastSignMs;

    public string Path { get; }
    public bool ServerOnly { get; }

    // full sorted list, set right before Finished
    public FileRow[]? Sorted { get; private set; }
    public Exception? Error { get; private set; }
    public PathKind Kind { get; private set; }
    public bool HitCap { get; private set; }
    public bool Finished => _finished;
    public int RowsRead { get; private set; }

    public double Seconds => _clock.Elapsed.TotalSeconds;
    public double SecondsSinceSign => (_clock.ElapsedMilliseconds - Interlocked.Read(ref _lastSignMs)) / 1000.0;
    public bool HasSign => Interlocked.Read(ref _lastSignMs) > 0;

    public FolderListing(string path, bool serverOnly)
    {
        Path = path;
        ServerOnly = serverOnly;
    }

    public static FolderListing Start(string path, bool serverOnly, IFileSource source)
    {
        var listing = new FolderListing(path, serverOnly);
        var thread = new Thread(() => listing.Run(source)) { IsBackground = true, Name = "Folder listing" };
        thread.Start();
        return listing;
    }

    public void Abandon() => _abandoned = true;

    public bool TryTakeBatch(out FileRow[] rows) => _batches.TryDequeue(out rows!);

    private void Run(IFileSource source)
    {
        var all = new List<FileRow>();
        var batch = new List<FileRow>(BatchRows);
        long lastBatch = 0;
        try
        {
            Kind = ServerOnly ? PathKind.Folder : source.Stat(Path);
            Sign();
            if (Kind == PathKind.Folder)
            {
                var rows = ServerOnly ? source.ListShares(Path) : source.List(Path);
                foreach (var row in rows)
                {
                    if (_abandoned)
                        return;
                    all.Add(row);
                    batch.Add(row);
                    Sign();
                    if (all.Count >= MaxRows)
                    {
                        HitCap = true;
                        break;
                    }
                    if (batch.Count >= BatchRows || _clock.ElapsedMilliseconds - lastBatch >= BatchMs)
                    {
                        _batches.Enqueue(batch.ToArray());
                        batch.Clear();
                        lastBatch = _clock.ElapsedMilliseconds;
                        RowsRead = all.Count;
                    }
                }
            }
            if (_abandoned)
                return;
            RowsRead = all.Count;
            var sorted = all.ToArray();
            Array.Sort(sorted, CompareRows);
            Sorted = sorted;
        }
        catch (Exception ex)
        {
            Error = ex;
        }
        finally
        {
            _finished = true;
        }
    }

    private void Sign() => Interlocked.Exchange(ref _lastSignMs, System.Math.Max(1, _clock.ElapsedMilliseconds));

    private static int CompareRows(FileRow a, FileRow b)
    {
        if (a.IsDirectory != b.IsDirectory)
            return a.IsDirectory ? -1 : 1;
        return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
    }
}
