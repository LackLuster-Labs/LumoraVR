// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using Lumora.Core.Networking.Session;
using Lumora.Nexus.Assets;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Networking;

// local:// reads LocalDB or requests the missing asset from a session peer
// file:// reads disk, HTTP(S) downloads and builtin:// resolves bundled assets - xlinka
public static class AssetFetcher
{
    private static readonly HttpClient Http = new();

    // in-flight tasks keyed by URI string = (task, pending callbacks)
    private static readonly Dictionary<string, (Task<byte[]> task, List<Action<byte[]>> callbacks)> _active = new();

    // _active, written on worker threads, read and removed on the world thread. every access through this lock
    // callbacks run OUTSIDE it, a TCS continuation can run inline and re-enter FetchAsset -xlinka
    private static readonly object _lock = new();

    public static Func<string, byte[]?>? ResourcePackReader { get; set; }

    // callback gets the raw bytes on the calling thread once the fetch completes, via ProcessQueue
    // returns at once, duplicate requests share one in-flight task
    public static void FetchAsset(string uri, Action<byte[]> callback)
    {
        // local:// may need peer-to-peer transfer
        if (uri.StartsWith("local://", StringComparison.Ordinal))
        {
            FetchLocalAsset(uri, callback);
            return;
        }

        lock (_lock)
        {
            if (_active.TryGetValue(uri, out var existing))
            {
                existing.callbacks.Add(callback);
                return;
            }

            var task = Task.Run(() => FetchAsync(uri));
            _active[uri] = (task, [callback]);
        }
    }

    // fetches still running, background work checks it to stay off the disk while something loads
    public static int InFlight
    {
        get
        {
            lock (_lock)
                return _active.Count;
        }
    }

    // call every frame from the platform driver update loop
    public static void ProcessQueue()
    {
        if (_active.Count == 0)
            return;

        // collect completed fetches + remove them UNDER the lock, then fire callbacks OUTSIDE it, a callback is a TCS
        // completion whose continuation can run inline and re-enter FetchAsset -> deadlock if held -xlinka
        List<(Action<byte[]> cb, byte[] result, string uri)> ready = null!;
        // the frame never waits on this. taken, the next world or the next frame collects what finished
        if (!System.Threading.Monitor.TryEnter(_lock))
            return;
        try
        {
            if (_active.Count == 0)
                return;

            List<string> done = null!;
            foreach (var (uri, (task, callbacks)) in _active)
            {
                if (!task.IsCompleted)
                    continue;

                byte[] result = task.IsCompletedSuccessfully ? task.Result : null!;
                ready ??= new List<(Action<byte[]>, byte[], string)>();
                foreach (var cb in callbacks)
                    ready.Add((cb, result, uri));
                (done ??= new List<string>()).Add(uri);
            }

            if (done != null)
                foreach (var uri in done)
                    _active.Remove(uri);
        }
        finally
        {
            System.Threading.Monitor.Exit(_lock);
        }

        if (ready != null)
            foreach (var (cb, result, uri) in ready)
            {
                try { cb(result); }
                catch (Exception ex) { LumoraLogger.Error($"AssetFetcher: callback exception for '{uri}': {ex.Message}"); }
            }
    }

    private static void FetchLocalAsset(string uri, Action<byte[]> callback)
    {
        var engine = Engine.Current;
        var localDB = engine?.LocalDB;

        // 1. served from our own LocalDB?
        if (localDB != null)
        {
            if (localDB.Exists(uri))
            {
                lock (_lock)
                {
                    // coalesce, a blind overwrite drops an earlier requester's callback for the same URI
                    if (_active.TryGetValue(uri, out var existing))
                    {
                        existing.callbacks.Add(callback);
                        return;
                    }
                    // async file open can run before the first await so start outside this lock on a worker
                    // keep reads asynchronous and decrypt directly into decoder buffers - xlinka
                    var task = Task.Run(() => ReadHeld(localDB, uri));
                    _active[uri] = (task, [callback]);
                }
                return;
            }
        }

        // 2. from the session peer. read off the thread that finished the transfer
        // thats the session sync thread holding the data model, a large read there holds every worlds frame -xlinka
        GatherFromSession(uri, cachedPath =>
        {
            if (cachedPath == null)
            {
                callback(null!);
                return;
            }
            _ = Task.Run(async () =>
            {
                byte[] data;
                try
                {
                    data = localDB != null
                        ? (await localDB.ReadAssetBytesAsync(uri).ConfigureAwait(false))!
                        : await AssetFiles.ReadAllBytesAsync(cachedPath).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    LumoraLogger.Error($"AssetFetcher: error reading received asset '{cachedPath}': {ex.Message}");
                    data = null!;
                }
                callback(data);
            });
        });
    }

    private static async Task<byte[]> ReadHeld(LocalDB db, string uri)
        => (await db.ReadAssetBytesAsync(uri).ConfigureAwait(false))!;

    // adopted under the URI's hash, an import re-hashes and writes its record async, so the decoder after it finds no
    // record and no format. adoption is synchronous and keeps the extension the sender declared -xlinka
    private static void GatherFromSession(string uri, Action<string?> onFile, double deadline = 0, Action<long, long>? progress = null)
    {
        var engine = Engine.Current;
        var localDB = engine?.LocalDB;
        var transferer = SessionAssetTransferer.ForLocalAsset(uri) ?? engine?.ActiveSessionTransferer;
        if (transferer == null)
        {
            LumoraLogger.Warn($"AssetFetcher: '{uri}' not in LocalDB and no active session - cannot fetch");
            onFile(null);
            return;
        }

        LumoraLogger.Debug($"AssetFetcher: requesting remote asset '{uri}' from session");
        RequestInTurn(transferer, new Uri(uri), (_, localPath) =>
        {
            if (localPath == null)
            {
                bool derived = uri.IndexOf('~') >= 0;
                if (!derived && SessionAssetTransferer.OwnerLeft(uri) && (deadline == 0 || Now < deadline))
                {
                    Park(uri, onFile, deadline);
                    return;
                }
                if (derived)
                    LumoraLogger.Debug($"AssetFetcher: peer has no '{uri}'");
                else
                    LumoraLogger.Warn($"AssetFetcher: peer could not provide '{uri}'");
                onFile(null);
                return;
            }

            string? cachedPath;
            try
            {
                cachedPath = localDB?.AdoptGatheredAsset(uri, localPath) ?? localPath;
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"AssetFetcher: error adopting received asset '{localPath}': {ex.Message}");
                cachedPath = null;
            }
            onFile(cachedPath);
        }, progress == null ? null : (_, total, received) => progress(received, total));
    }

    // issue a bounded number of priority-ordered peer requests and start timeout only when each is sent - xlinka
    private static void RequestInTurn(SessionAssetTransferer transferer, Uri uri, Action<Uri, string> onGathered,
        Action<Uri, long, long>? onProgress)
    {
        var waiting = Nexus.Cloud.Cdn.ContentTurns.ForSession(transferer.TurnsKey).WaitAsync(Nexus.Cloud.Cdn.ContentAsk.Current);
        if (waiting.IsCompletedSuccessfully)
        {
            Send(waiting.Result);
            return;
        }
        waiting.ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully)
                Send(t.Result);
            else
                onGathered(uri, null!);
        }, TaskScheduler.Default);

        void Send(Nexus.Cloud.Cdn.ContentTurns.Turn turn)
        {
            try
            {
                transferer.RequestAsset(uri, (gathered, path) =>
                {
                    turn.Dispose();
                    onGathered(gathered, path);
                }, onProgress);
            }
            catch
            {
                turn.Dispose();
                throw;
            }
        }
    }

    // OWNER AWAY
    // owner seen and gone (drop, crash, rejoin) stays in progress, re-requested on return, fails after the window
    // failing early stays broken all session even after a rejoin. never-seen owner fails at once -xlinka
    internal static double OwnerAwaySeconds = 600;

    private sealed class ParkedFetch
    {
        public readonly List<Action<string?>> Waiters = new();
        public double Deadline;
    }

    private static readonly Dictionary<string, ParkedFetch> _parked = new();
    private static System.Threading.Timer? _parkTimer;

    private static double Now => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;

    // a fetch retried after its owner seemed back then lost again keeps its first deadline
    // an owners user hanging about after leaving mustnt stretch the wait -xlinka
    private static void Park(string uri, Action<string?> onFile, double deadline = 0)
    {
        lock (_parked)
        {
            if (!_parked.TryGetValue(uri, out var parked))
            {
                parked = new ParkedFetch { Deadline = deadline > 0 ? deadline : Now + OwnerAwaySeconds };
                _parked[uri] = parked;
                if (deadline == 0)
                    LumoraLogger.Log($"AssetFetcher: the owner of '{uri}' left the session; waiting up to {OwnerAwaySeconds:0}s for them to come back");
            }
            parked.Waiters.Add(onFile);
            _parkTimer ??= new System.Threading.Timer(_ => SweepParked(), null, 2000, 2000);
        }
    }

    private static void SweepParked()
    {
        List<(string Uri, List<Action<string?>> Waiters, bool Retry, double Deadline)> due = new();
        lock (_parked)
        {
            double now = Now;
            foreach (var (uri, parked) in _parked)
            {
                if (now >= parked.Deadline)
                    due.Add((uri, parked.Waiters, false, parked.Deadline));
                else if (SessionAssetTransferer.IsOwnerPresent(uri))
                    due.Add((uri, parked.Waiters, true, parked.Deadline));
            }
            foreach (var d in due)
                _parked.Remove(d.Uri);
        }

        foreach (var (uri, waiters, retry, deadline) in due)
        {
            if (!retry)
            {
                LumoraLogger.Warn($"AssetFetcher: the owner of '{uri}' did not come back; giving up on it");
                foreach (var w in waiters)
                    w(null);
                continue;
            }
            LumoraLogger.Debug($"AssetFetcher: the owner of '{uri}' is in the session; asking again");
            GatherFromSession(uri, file =>
            {
                foreach (var w in waiters)
                    w(file);
            }, deadline);
        }
    }

    // progress = received, total. off the sessions thread
    public static Task<bool> EnsureLocalAsync(string uri, Action<long, long>? progress = null)
    {
        var localDB = Engine.Current?.LocalDB;
        if (localDB != null && localDB.Exists(uri))
            return Task.FromResult(true);

        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        GatherFromSession(uri, file => done.TrySetResult(file != null), 0, progress);
        return done.Task;
    }

    // await downloads without blocking pool threads or queued continuations can starve behind waiting requests - xlinka
    private static async Task<byte[]> FetchAsync(string uri)
    {
        try
        {
            if (BuiltinAssetHelper.ValidPath(uri))
                return BuiltinAssetHelper.GetBuiltinAssetData(uri);

            var u = new Uri(uri);

            if (u.Scheme == Uri.UriSchemeFile)
                return ReadFile(u, uri);

            if (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps)
            {
                // remote downloads go through the shared content cache, dedup, disk LRU, persistence
                // direct uncached download only while the cache isnt up yet, early init
                var cache = Engine.Current?.ContentCache;
                if (cache != null)
                    return (await cache.Get(u).ConfigureAwait(false))!;

                return await Http.GetByteArrayAsync(u).ConfigureAwait(false);
            }

            LumoraLogger.Warn($"AssetFetcher: unsupported URI scheme '{u.Scheme}' in '{uri}'");
            return null!;
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"AssetFetcher: failed to fetch '{uri}': {ex.Message}");
            return null!;
        }
    }

    // an export has no res:// file on disk, the pack holds the raw file or only the importers output
    // the platform reader gets bytes from either. both names in the warning -xlinka
    private static byte[] ReadFile(Uri u, string uri)
    {
        if (AssetFiles.IsNetworkPath(u))
        {
            LumoraLogger.Warn($"AssetFetcher: refused a file address on another machine ({u.Host})");
            return null!;
        }
        var path = u.LocalPath;
        if (File.Exists(path))
            return AssetFiles.ReadAllBytes(path);

        var resPath = Engine.Current?.TryGetResourcePath(path);
        var reader = ResourcePackReader;
        if (resPath != null && reader != null)
        {
            var packed = reader(resPath);
            if (packed != null && packed.Length > 0)
            {
                LumoraLogger.Debug($"AssetFetcher: '{resPath}' served from the resource pack ({packed.Length} bytes)");
                return packed;
            }
        }

        LumoraLogger.Warn(resPath != null
            ? $"AssetFetcher: '{resPath}' is neither on disk at '{path}' nor in the resource pack"
            : $"AssetFetcher: file not found: '{uri}'");
        return null!;
    }
}
