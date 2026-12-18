// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using Lumora.Core.Networking;
using Lumora.Core.Networking.Sync;
using Lumora.Nexus.Transport;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Networking.Session;

// Request, Start, NextChunk(-1), then acknowledged chunk windows. an asset we cant serve answers AssetNotAvailable
// requests dedupe and a missing asset is relayed once, waits are bounded and so are the slots a quiet receiver holds
// 64-bit sizes go after the legacy fields and files over 2 GB only go to wide-capable peers
// runs outside the world thread and the model lock - xlinka
public class SessionAssetTransferer : IDisposable
{

    private readonly struct JobID : IEquatable<JobID>
    {
        public readonly IConnection Connection;
        public readonly int ID;

        public JobID(IConnection connection, int id) { Connection = connection; ID = id; }
        public bool Equals(JobID other) => Connection == other.Connection && ID == other.ID;
        public override bool Equals(object? obj) => obj is JobID j && Equals(j);
        public override int GetHashCode() => HashCode.Combine(Connection, ID);
    }

    // a chunk goes out as one burst and live data behind it waits for the whole thing at a thin links bottleneck
    // 64 KB is 21 ms at 3 MB/s, 32 KB half that -xlinka
    private const int ChunkSize = 32 * 1024;
    private const int MaxReceiveRuns = 4096;
    // unacked bytes per file and per peer. 64 chunks is 2 MB, 20 MB/s on a 100 ms path for one file
    // a peers whole window covers a fast long link with several files going -xlinka
    private const long JobWindow = 64L * ChunkSize;
    private const long PeerWindow = 16L * 1024 * 1024;
    // read ahead of the window, one disk read at a time per file
    private const int ReadAheadChunks = 16;
    // what a link that says how much it holds unsent may hold of ours. more just queues behind and undoes the order
    // files go in, the link drains it in well under a round trip at any rate worth having -xlinka
    private const long BacklogCushion = 256 * 1024;
    // chunks per disk write from a file's backlog
    private const int WriteBatchChunks = 32;


    private sealed class FileTransmitJob : IDisposable
    {
        public IConnection Target { get; }
        public int ID { get; }
        public Uri AssetUri { get; }

        private readonly string _filePath;
        private readonly string _format;
        private Stream? _source;
        private long _offset;
        private byte[]? _scratch;

        public bool AllSent => _source != null && _offset >= TotalBytes;

        public long TotalBytes { get; private set; }
        public long SentBytes => _offset;

        public bool Loading;
        public bool Reading;
        public bool Busy => Loading || Reading;
        public int Generation;
        // chunks read and waiting for window room, file order from SentBytes on
        public readonly Queue<(ControlMessage Chunk, int Size)> Prepared = new();
        public long ReadTo;

        public void ResumeAt(long offset)
        {
            if (offset < 0 || offset > TotalBytes)
                throw new InvalidDataException("Asset resume offset exceeds its length.");
            _offset = offset;
            ReadTo = offset;
            ClearPrepared();
        }

        public void Advance(int size) => _offset += size;

        public void ClearPrepared()
        {
            while (Prepared.TryDequeue(out var stale))
                stale.Chunk.Dispose();
        }

        public double LastHeard;
        public int Starts;
        public double StartSentAt;

        // send time of the oldest unacked chunk, 0 with none out
        public double OldestOut()
        {
            double oldest = 0;
            foreach (var (at, _) in _byOffset.Values)
                if (oldest == 0 || at < oldest)
                    oldest = at;
            if (_inOrder.TryPeek(out var first) && (oldest == 0 || first.At < oldest))
                oldest = first.At;
            return oldest;
        }

        public bool Ready;
        public bool Lanes;

        // unacked chunks, by offset for a receiver that names offsets, in order otherwise
        // last chunk to an older receiver isnt tracked cos it never gets acked
        private readonly Dictionary<long, (double At, int Size)> _byOffset = new();
        private readonly Queue<(double At, int Size)> _inOrder = new();
        public long OutBytes { get; private set; }
        public bool Drained => _byOffset.Count == 0 && _inOrder.Count == 0;

        public void Track(long offset, double at, int size)
        {
            if (Lanes)
                _byOffset[offset] = (at, size);
            else
                _inOrder.Enqueue((at, size));
            OutBytes += size;
        }

        public (double At, int Size) Acked(long? offset)
        {
            (double At, int Size) hit;
            if (Lanes)
            {
                if (offset is not long at || !_byOffset.Remove(at, out hit))
                    return default;
            }
            else if (!_inOrder.TryDequeue(out hit))
            {
                return default;
            }
            OutBytes -= hit.Size;
            return hit;
        }

        public long ClearFlight()
        {
            long had = OutBytes;
            _byOffset.Clear();
            _inOrder.Clear();
            OutBytes = 0;
            return had;
        }

        public FileTransmitJob(string filePath, Uri assetUri, IConnection target, int id)
        {
            Target = target;
            ID = id;
            AssetUri = assetUri;
            _filePath = filePath;
            // local:// is a content hash with no format so send the records extension, decoders dispatch on it -xlinka
            var db = Engine.Current?.LocalDB;
            var filed = db?.GetExtension(assetUri.OriginalString);
            _format = !string.IsNullOrEmpty(filed) ? filed! : Path.GetExtension(filePath) ?? string.Empty;
            long plain = db?.GetPlainSize(assetUri.OriginalString) ?? -1;
            if (plain >= 0)
                TotalBytes = plain;
            else
            {
                try { TotalBytes = new FileInfo(filePath).Length; }
                catch { TotalBytes = 0; }
            }
        }

        // queued job holds the path never the bytes, reading at queue time would run on the sync thread under the
        // lock
        // sealed file goes through a decrypting stream a chunk at a time so the peer gets plaintext and the address
        // hash holds -xlinka
        public bool Load(LocalDB? db)
        {
            if (_source != null)
                return true;
            try
            {
                var uriStr = AssetUri.OriginalString;
                var stored = db?.OpenRead(uriStr);
                if (stored != null)
                {
                    _source = stored;
                }
                else if (db != null && db.OwnsPath(_filePath))
                {
                    return false;
                }
                else
                {
                    _source = new FileStream(_filePath, FileMode.Open, FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete, ChunkSize, FileOptions.SequentialScan);
                }
                TotalBytes = _source.Length;
                return true;
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"AssetTransferer: cannot read '{_filePath}' for {AssetUri.OriginalString}: {ex.Message}");
                Dispose();
                return false;
            }
        }

        // new start defaults to offset 0, a receiver with retained ranges sends its resume offset
        public ControlMessage Initialize()
        {
            Generation++;
            ClearPrepared();
            _offset = 0;
            ReadTo = 0;
            Ready = false;
            var msg = new ControlMessage(ControlMessage.Message.AssetTransmissionStart);
            msg.Targets.Add(Target);
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write(ID);
            w.Write(AssetUri.OriginalString);
            w.Write((int)System.Math.Min(TotalBytes, int.MaxValue));
            // appended after the old fields, an older reader stops cleanly at the length and gets no format
            w.Write(_format);
            w.Write(TotalBytes);
            msg.Payload = ms.ToArray();
            return msg;
        }

        // up to count chunks of piece bytes from offset, one pass over the file. disk thread, never two at once per job
        public List<(ControlMessage Chunk, int Size)> ReadChunks(long offset, int count, int piece)
        {
            var chunks = new List<(ControlMessage, int)>(count);
            for (int i = 0; i < count && offset < TotalBytes; i++)
            {
                int size = (int)System.Math.Min(piece, TotalBytes - offset);
                chunks.Add((GetChunk(offset, size), size));
                offset += size;
            }
            return chunks;
        }

        public ControlMessage GetChunk(long offset, int size)
        {
            _scratch ??= new byte[ChunkSize];
            int read = 0;
            if (size > 0)
            {
                _source!.Position = offset;
                while (read < size)
                {
                    int n = _source.Read(_scratch, read, size - read);
                    if (n <= 0)
                        throw new EndOfStreamException($"{_filePath} ended at {offset + read} of {TotalBytes} bytes");
                    read += n;
                }
            }

            var msg = new ControlMessage(ControlMessage.Message.AssetChunk);
            msg.Targets.Add(Target);
            using var ms = new MemoryStream(size + 32);
            using var w = new BinaryWriter(ms);
            w.Write(ID);
            w.Write((int)System.Math.Min(offset, int.MaxValue));
            w.Write(size);
            w.Write(_scratch, 0, size);
            w.Write(offset);
            msg.Payload = ms.ToArray();
            return msg;
        }

        public void Dispose()
        {
            ClearPrepared();
            _source?.Dispose();
            _source = null;
        }
    }


    private sealed class FileReceiveJob : IDisposable
    {
        public int ID { get; }
        public Uri AssetUri { get; }
        public IConnection Source { get; }

        private readonly long _totalSize;
        private long _received;
        // sorted runs of [start, end). chunks land in any order, re-sends included
        // address is the content so bytes at an offset are the same from any pass
        private readonly List<(long Start, long End)> _runs = new();
        private readonly string _tempPath;
        private FileStream? _sink;
        // with a store to adopt into bytes land sealed from the first chunk and the key goes into the store record
        // with the file
        // only a run with no store keeps a plain temp file
        private Lumora.Nexus.Storage.SealedScatterWriter? _sealed;
        private bool _finished;

        public bool IsDone => _received >= _totalSize;

        public long TotalBytes => _totalSize;
        public long ReceivedBytes => _received;
        public long ResumeOffset => _runs.Count > 0 && _runs[0].Start == 0 ? _runs[0].End : 0;

        public double LastProgress;
        public readonly Queue<(byte[] Payload, long Arrived)> PendingChunks = new();
        public long PendingBytes;
        public bool Writing;
        public bool RestartPending;

        // tempPathFor gets the declared format cos the local database adopts the temp name and an
        // extension-dispatching
        // decoder has only that extension to go on. lose it and every later load of the asset is fucked -xlinka
        public byte[]? SealKey { get; }

        public FileReceiveJob(IConnection source, BinaryReader reader, Func<string, string> tempPathFor, bool seal)
        {
            Source = source;
            ID = reader.ReadInt32();
            // bound the URI string before new Uri does its parsing
            AssetUri = new Uri(reader.ReadBoundedString(NetworkLimits.MaxAssetUriBytes));
            long total = reader.ReadInt32();

            // absent from builds before the format field, the stream ends exactly here then
            string? declaredFormat = null;
            if (HasMore(reader))
                declaredFormat = reader.ReadBoundedString(NetworkLimits.MaxAssetFormatBytes);
            if (reader.BaseStream.CanSeek && reader.BaseStream.Length - reader.BaseStream.Position >= sizeof(long))
                total = reader.ReadInt64();
            Format = SanitizeFormat(declaredFormat);

            // size is peer-supplied and the file gets written to our disk as bytes arrive, cap it before opening anything
            if (total < 0 || total > NetworkLimits.MaxAssetTransferTotalBytes)
                throw new InvalidDataException($"Asset transfer total size {total} out of bounds (cap {NetworkLimits.MaxAssetTransferTotalBytes}).");
            _totalSize = total;

            _tempPath = tempPathFor(Format);
            if (seal)
            {
                SealKey = Lumora.Nexus.Storage.SealedKeys.NewKey();
                _sealed = new Lumora.Nexus.Storage.SealedScatterWriter(_tempPath, total, SealKey);
            }
            else
            {
                _sink = new FileStream(_tempPath, FileMode.Create, FileAccess.Write, FileShare.None, ChunkSize);
            }
        }

        public string Format { get; }

        private static bool HasMore(BinaryReader reader)
        {
            var stream = reader.BaseStream;
            return stream.CanSeek && stream.Position < stream.Length;
        }

        // writes the chunk at its offset and returns the offset for the ack. a chunk already fully here is a repeat, skipped
        public long ApplyChunk(BinaryReader reader)
        {
            long offset = reader.ReadInt32();
            int size = reader.ReadInt32();

            // bound chunk size, reject negative offsets, chunk must land inside the declared length
            if (size < 0 || size > NetworkLimits.MaxAssetChunkBytes)
                throw new InvalidDataException($"Asset chunk size {size} out of bounds (cap {NetworkLimits.MaxAssetChunkBytes}).");

            var data = reader.ReadBoundedBytes(size, NetworkLimits.MaxAssetChunkBytes);
            if (HasMore(reader))
                offset = reader.ReadInt64();
            if (offset < 0 || offset > _totalSize - size)
                throw new InvalidDataException($"Asset chunk offset {offset} + size {size} exceeds length {_totalSize}.");

            if (size == 0 || Covers(offset, offset + size))
                return offset;
            // a sender scatters no further than its window, a few hundred runs at most
            // a peer laying slivers to grow the list forever isnt sending a file, its taking the piss
            if (_runs.Count >= MaxReceiveRuns)
                throw new InvalidDataException($"Asset chunks scattered over more than {MaxReceiveRuns} runs.");
            if (_sealed != null)
            {
                _sealed.Write(offset, data.AsSpan(0, size));
            }
            else
            {
                _sink!.Position = offset;
                _sink.Write(data, 0, size);
            }
            Cover(offset, offset + size);
            return offset;
        }

        private bool Covers(long start, long end)
        {
            int i = RunAtOrBefore(start);
            return i >= 0 && _runs[i].End >= end;
        }

        // index of the last run starting at or before `at`, or -1
        private int RunAtOrBefore(long at)
        {
            int lo = 0, hi = _runs.Count - 1, found = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (_runs[mid].Start <= at) { found = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return found;
        }

        private void Cover(long start, long end)
        {
            int i = RunAtOrBefore(start);
            if (i < 0 || _runs[i].End < start)
                i++;
            long had = 0;
            int j = i;
            while (j < _runs.Count && _runs[j].Start <= end)
            {
                start = System.Math.Min(start, _runs[j].Start);
                end = System.Math.Max(end, _runs[j].End);
                had += _runs[j].End - _runs[j].Start;
                j++;
            }
            _runs.RemoveRange(i, j - i);
            _runs.Insert(i, (start, end));
            _received += end - start - had;
        }

        // ack = offset of the chunk that landed, -1 for ready, then microseconds it sat here between the wire and
        // this ack
        // older builds without offsets read the id and stop
        public ControlMessage NextChunkRequest(IConnection target, long offset, int heldMicros = 0)
        {
            var msg = new ControlMessage(ControlMessage.Message.AssetNextChunkRequest);
            msg.Targets.Add(target);
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write(ID);
            w.Write(offset);
            w.Write(heldMicros);
            if (offset == -1)
                w.Write(ResumeOffset);
            msg.Payload = ms.ToArray();
            return msg;
        }

        public string FinalizeAndGetFile()
        {
            if (_sealed != null)
            {
                _sealed.Complete();
                _sealed = null;
            }
            else
            {
                _sink!.Flush();
                _sink.Dispose();
                _sink = null;
            }
            _finished = true;
            return _tempPath;
        }

        // disposing an unfinished job deletes its partial file
        public void Dispose()
        {
            if (_sealed != null)
            {
                try { _sealed.Dispose(); } catch { }
                _sealed = null;
            }
            if (_sink != null)
            {
                try { _sink.Dispose(); } catch { }
                _sink = null;
            }
            if (!_finished)
            {
                try { File.Delete(_tempPath); } catch { }
            }
        }
    }

    private const int MaxTransmitJobsPerPeer = 32;
    private const int MaxTransmitJobs = 128;

    private sealed class PeerSend
    {
        public readonly List<FileTransmitJob> Jobs = new();
        // latest send time of any chunk this peer acked
        // once its past what a file waits on the link carried newer data, so that files chunks or start got lost on
        // the far side
        public double AckedSentAt;
        // last ack of anything from this peer. a peer that acks something is alive, its quiet files are only waiting
        // their turn -xlinka
        public double HeardAt = Now;
    }

    private readonly Dictionary<IConnection, PeerSend> _peers = new();

    private PeerSend PeerFor(IConnection target)
    {
        if (!_peers.TryGetValue(target, out var peer))
            _peers[target] = peer = new PeerSend();
        return peer;
    }

    // SENDER STALLS
    // restart only if silent for StallSeconds while acking newer chunks, a slow or full link acks nothing newer
    // past MaxStarts or DropSeconds the file gets dropped with an explicit no and the slot frees up -xlinka
    internal static double StallSeconds = 15;
    internal static double DropSeconds = 300;
    private const int MaxStarts = 3;
    private const double OvertakeSlackSeconds = 2;

    // REQUESTER RETRIES
    // retry after RequestRetrySeconds, doubling to 4x
    // fail after GiveUpSeconds of no asset traffic from the sender. stuck behind a live senders other files just wait -xlinka
    internal static double RequestRetrySeconds = 10;
    internal static double GiveUpSeconds = 300;
    internal static double ReceiveIdleSeconds = 120;
    private const double SweepIntervalSeconds = 0.5;

    // last start or chunk time per peer, for the give-up rule
    private readonly Dictionary<IConnection, double> _heardFrom = new();

    private const string UnknownFormat = ".asset";

    // peer-controlled path fragment that ends up in a filename so only a leading dot plus a short ASCII alphanumeric
    // run
    // a refusal only costs the neutral extension plus the decoders content sniff -xlinka
    private static string SanitizeFormat(string? format)
    {
        if (string.IsNullOrEmpty(format) || format![0] != '.' || format.Length < 2 || format.Length > 12)
            return UnknownFormat;

        for (int i = 1; i < format.Length; i++)
        {
            char c = format[i];
            bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
            if (!ok)
                return UnknownFormat;
        }

        return format;
    }

    // distinct assets the host fetches from owners at once. excess queues, refusing would leave a joiners avatar grey
    // queue is bounded too, a peer could request a flood of addresses -xlinka
    private const int MaxConcurrentRelays = 16;
    private const int MaxQueuedRelays = 8192;

    // Uri.ToString() fucking LOWERCASES the authority and machine ids are case-sensitive, key on OriginalString -xlinka
    private static string UriKey(Uri uri) => uri.OriginalString;

    private static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    // derived address like a texture sidecar or smaller rung is speculative, a miss is routine so no warning
    private static bool IsDerived(string uriStr) => uriStr.IndexOf('~') >= 0;

    // verify bare SHA-256 local asset names before storage, callbacks or relay because aliases share the cached file
    // derived names contain no source hash to verify - xlinka
    private static bool HoldsWhatItNames(string uriStr, string path, byte[]? sealKey)
    {
        if (!uriStr.StartsWith("local://", StringComparison.Ordinal))
            return true;
        var parts = uriStr.Substring(8).Split('/');
        if (parts.Length < 2 || parts[1].Length != 64)
            return true;
        foreach (var c in parts[1])
        {
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
                return true;
        }
        using var stream = AssetFiles.Open(path, sealKey);
        var actual = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)).ToLowerInvariant();
        return actual == parts[1];
    }

    private sealed class GatherCallbacks
    {
        public readonly Action<Uri, string> OnGathered;
        public readonly Action<Uri, long, long>? OnProgress; // (uri, totalBytes, receivedBytes)
        public GatherCallbacks(Action<Uri, string> onGathered, Action<Uri, long, long>? onProgress)
        {
            OnGathered = onGathered;
            OnProgress = onProgress;
        }

        private Task _notifications = Task.CompletedTask;

        // callbacks run in order per consumer outside every transfer lock, a blocking decoder or consumer mustnt
        // stall other files or sessions -xlinka
        public void Gathered(Uri uri, string path) => Notify(() => OnGathered(uri, path));
        public void Progress(Uri uri, long total, long received)
        {
            if (OnProgress != null)
                Notify(() => OnProgress(uri, total, received));
        }

        private void Notify(Action action)
        {
            _notifications = _notifications.ContinueWith(_ =>
            {
                try { action(); }
                catch (Exception ex) { LumoraLogger.Warn($"AssetTransferer: asset callback failed: {ex.Message}"); }
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    private sealed class PendingFetch
    {
        // a LIST cos nine meshes of one avatar routinely resolve to the same asset. drop a callback and its gather
        // task
        // waits forever, permanent fucking hang. every waiter completes from the one transfer
        public readonly List<GatherCallbacks> Waiters = new();
        public readonly IConnection Target;
        public readonly double Since = Now;
        public double LastProgress = Now;
        public double LastAsked = Now;
        public int Asks = 1;

        public PendingFetch(IConnection target)
        {
            Target = target;
        }
    }

    private readonly object _lock = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<ControlMessage> _incoming = new();
    private readonly AutoResetEvent _incomingSignal = new(false);
    private readonly Thread _worker;
    private volatile bool _disposed;
    private readonly Dictionary<JobID, FileTransmitJob> _transmitJobs = new();
    private readonly Dictionary<JobID, FileReceiveJob> _receiveJobs = new();
    private readonly Dictionary<string, PendingFetch> _fetches = new();

    // outbound transfers waiting for an initialize slot. not a FIFO, RefreshJobs picks the least recently served
    // target so one peer flooding requests cant starve another -xlinka
    private readonly List<FileTransmitJob> _transmitJobsToInitialize = new();
    // last-served ordinal per connection, lower = waited longer, absent = never served = -1 -xlinka
    private readonly Dictionary<IConnection, int> _connectionIndexes = new();
    private int _globalConnectionIndex;

    private readonly Dictionary<string, List<IConnection>> _pendingRelays = new();
    private readonly HashSet<string> _relaysStarted = new();
    private readonly Queue<string> _relayBacklog = new();

    private int _outboundIdPool;
    private double _nextSweep;

    public Session Session { get; }

    // for the Network debug tab, what the transfer thread last saw
    public int UploadJobCount => Volatile.Read(ref _seen).Uploads;
    public int DownloadJobCount => Volatile.Read(ref _seen).Downloads.Length;
    public int PendingAssetRequestCount => Volatile.Read(ref _seen).Fetches;
    public int PendingRelayCount => Volatile.Read(ref _seen).Relays;

    // READ ON THE FRAME, NEVER UNDER THE LOCK. -xlinka
    // a busy receive takes the jobs lock back for every chunk, thousands a second, and a frame waiting its turn lost
    // that race for seconds while an avatar came in, every arrival readout froze every machine it was on. the transfer
    // thread swaps in what it sees at most every SeenEverySeconds and readers take that
    private sealed record Seen(
        (string Address, long Received, long Total)[] Downloads,
        AssetTransfer[] Transfers,
        int Uploads,
        int Fetches,
        int Relays);

    private Seen _seen = new(Array.Empty<(string, long, long)>(), Array.Empty<AssetTransfer>(), 0, 0, 0);
    private double _seenAt;
    private const double SeenEverySeconds = 0.1;

    // under _lock
    private void TakeSeen(double now)
    {
        _seenAt = now;
        var downloads = new (string Address, long Received, long Total)[_receiveJobs.Count + _fetches.Count];
        var transfers = new AssetTransfer[_transmitJobs.Count + _receiveJobs.Count];
        int d = 0, t = 0;
        foreach (var job in _transmitJobs.Values)
            transfers[t++] = new AssetTransfer(job.AssetUri, true, job.SentBytes, job.TotalBytes);
        foreach (var job in _receiveJobs.Values)
        {
            downloads[d++] = (UriKey(job.AssetUri), job.ReceivedBytes, job.TotalBytes);
            transfers[t++] = new AssetTransfer(job.AssetUri, false, job.ReceivedBytes, job.TotalBytes);
        }
        foreach (var pair in _fetches)
            downloads[d++] = (pair.Key, 0, 0);
        Volatile.Write(ref _seen, new Seen(downloads, transfers, _transmitJobs.Count + _transmitJobsToInitialize.Count,
            _fetches.Count, _pendingRelays.Count));
    }

    // transfer thread, between messages
    private void SeeSoon()
    {
        double now = Now;
        if (now - _seenAt < SeenEverySeconds)
            return;
        lock (_lock)
        {
            if (!_disposed)
                TakeSeen(now);
        }
    }

    public readonly struct AssetTransfer
    {
        public readonly Uri Uri;
        public readonly bool IsUpload;
        public readonly long Transferred;
        public readonly long Total;

        public AssetTransfer(Uri uri, bool isUpload, long transferred, long total)
        {
            Uri = uri;
            IsUpload = isUpload;
            Transferred = transferred;
            Total = total;
        }

        public float Fraction => Total > 0 ? (float)Transferred / Total : 0f;
    }

    // safe from the render/UI thread, a tenth of a second old at most while anything moves
    public List<AssetTransfer> GetActiveTransfers() => new(Volatile.Read(ref _seen).Transfers);

    public void CollectDownloads(List<(string Address, long Received, long Total)> into)
        => into.AddRange(Volatile.Read(ref _seen).Downloads);

    // one per session, newest last. a machine can be in several since its home is hosted too
    // so a fetch has to go to the session whose peers can serve it
    private static readonly List<SessionAssetTransferer> _live = new();

    private readonly HashSet<string> _seenMachines = new();

    private void NoteMachines()
    {
        var users = Session?.World?.GetAllUsers();
        if (users == null)
            return;
        lock (_seenMachines)
        {
            foreach (var u in users)
            {
                var id = u.MachineID?.Value;
                if (!string.IsNullOrEmpty(id))
                    _seenMachines.Add(id!);
            }
        }
    }

    private static List<SessionAssetTransferer> Live()
    {
        lock (_live)
            return _live.Where(t => t.Session?.World is { IsDisposed: false } && !t.Session.IsDisposed).ToList();
    }

    public static bool IsOwnerPresent(string uri)
    {
        if (!uri.StartsWith("local://", StringComparison.Ordinal))
            return false;
        var machineId = ExtractMachineId(uri);
        foreach (var t in Live())
        {
            var users = t.Session.World.GetAllUsers();
            if (users != null && users.Any(u => !u.IsLocal && u.MachineID?.Value == machineId))
                return true;
        }
        return false;
    }



    public SessionAssetTransferer(Session session)
    {
        Session = session;
        lock (_live)
            _live.Add(this);
        _worker = new Thread(ProcessIncoming)
        {
            Name = "SessionAssetTransfer",
            IsBackground = true,
            Priority = ThreadPriority.AboveNormal
        };
        _worker.Start();
    }

    // one reader keeps start/chunk order without tying disk work to a frame or the decode thread
    // the queue owns the message from here, also while the session closes -xlinka
    internal void EnqueueMessage(ControlMessage message)
    {
        if (_disposed)
        {
            message.Dispose();
            return;
        }
        _incoming.Enqueue(message);
        _incomingSignal.Set();
    }

    // own thread not the pool cos an avatar load eats every bloody pool thread for seconds and would stall chunks and acks -xlinka
    private void ProcessIncoming()
    {
        double nextSweep = Now + SweepIntervalSeconds;
        while (!_disposed)
        {
            double wait = nextSweep - Now;
            if (wait > 0 && _incoming.IsEmpty && _asks.IsEmpty)
                _incomingSignal.WaitOne(TimeSpan.FromSeconds(wait));
            TakeAsks();
            while (_incoming.TryDequeue(out var message))
            {
                try
                {
                    ProcessMessage(message);
                    TakeAsks();
                    SeeSoon();
                }
                catch (Exception ex)
                {
                    LumoraLogger.Warn($"AssetTransferer: processing {message.ControlMessageType} failed: {ex.Message}");
                }
                finally
                {
                    message.Dispose();
                }
            }
            if (Now >= nextSweep)
            {
                nextSweep = Now + SweepIntervalSeconds;
                try
                {
                    Update();
                    SeeSoon();
                }
                catch (Exception ex)
                {
                    LumoraLogger.Warn($"AssetTransferer: sweep failed: {ex.Message}");
                }
            }
        }
        while (_incoming.TryDequeue(out var left))
            left.Dispose();
    }

    // use two dedicated disk threads so one stalled file cannot block all session transfers - xlinka
    private static class Disk
    {
        private static readonly System.Collections.Concurrent.BlockingCollection<Action> _work = Start();

        private static System.Collections.Concurrent.BlockingCollection<Action> Start()
        {
            var work = new System.Collections.Concurrent.BlockingCollection<Action>();
            for (int i = 0; i < 2; i++)
            {
                new Thread(() =>
                {
                    foreach (var item in work.GetConsumingEnumerable())
                    {
                        try { item(); }
                        catch (Exception ex) { LumoraLogger.Warn($"AssetTransferer: disk work failed: {ex.Message}"); }
                    }
                })
                {
                    Name = "SessionAssetDisk",
                    IsBackground = true,
                    Priority = ThreadPriority.AboveNormal
                }.Start();
            }
            return work;
        }

        public static void Run(Action action) => _work.Add(action);
    }

    public static SessionAssetTransferer? ForLocalAsset(string uri)
    {
        var live = Live();
        if (live.Count == 0)
            return null;

        var machineId = uri.StartsWith("local://", StringComparison.Ordinal) ? ExtractMachineId(uri) : null;
        if (!string.IsNullOrEmpty(machineId))
        {
            for (int i = live.Count - 1; i >= 0; i--)
            {
                var world = live[i].Session.World;
                var users = world.GetAllUsers();
                if (users != null && users.Any(u => !u.IsLocal && u.MachineID?.Value == machineId))
                    return live[i];
            }
        }

        SessionAssetTransferer? joined = null, focused = null;
        for (int i = live.Count - 1; i >= 0; i--)
        {
            var world = live[i].Session.World;
            if (!world.IsAuthority && live[i].Session.Connections?.HostConnection != null)
            {
                if (world.IsFocused)
                    return live[i];
                joined ??= live[i];
            }
            if (world.IsFocused)
                focused ??= live[i];
        }
        return joined ?? focused ?? live[^1];
    }

    // download turns for this session's peer requests, see AssetFetcher.RequestInTurn
    internal string TurnsKey => _turnsKey ??= "session:" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
    private string? _turnsKey;

    // AssetRequest goes to the host on clients, to the owners connection on the authority. a caller that finds the
    // jobs lock taken leaves its ask for the transfer thread, behind any ask already left so they go out in the order
    // asked, and gets its answer from there like every other answer. a frame never waits behind a busy receive
    public void RequestAsset(Uri assetUri, Action<Uri, string> onGathered, Action<Uri, long, long>? onProgress = null)
    {
        if (!_asks.IsEmpty || !Monitor.TryEnter(_lock))
        {
            _asks.Enqueue((assetUri, onGathered, onProgress));
            _incomingSignal.Set();
            if (_disposed)
                AnswerLeftAsks();
            return;
        }
        try
        {
            AskHeld(assetUri, onGathered, onProgress);
        }
        finally
        {
            Monitor.Exit(_lock);
        }
    }

    private readonly System.Collections.Concurrent.ConcurrentQueue<(Uri Uri, Action<Uri, string> Gathered, Action<Uri, long, long>? Progress)> _asks = new();

    // transfer thread
    private void TakeAsks()
    {
        if (_asks.IsEmpty)
            return;
        lock (_lock)
        {
            while (_asks.TryDequeue(out var ask))
                AskHeld(ask.Uri, ask.Gathered, ask.Progress);
        }
    }

    // after leaving nothing takes asks any more, whoever waits on one hears no
    private void AnswerLeftAsks()
    {
        while (_asks.TryDequeue(out var ask))
        {
            try
            {
                ask.Gathered(ask.Uri, null!);
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"AssetTransferer: answering an ask for {ask.Uri.OriginalString} on leaving threw: {ex.Message}");
            }
        }
    }

    // under _lock
    private void AskHeld(Uri assetUri, Action<Uri, string> onGathered, Action<Uri, long, long>? onProgress)
    {
        if (_disposed)
        {
            onGathered(assetUri, null!);
            return;
        }
        var uriStr = UriKey(assetUri);
        if (_fetches.TryGetValue(uriStr, out var waiting))
        {
            // already in flight, add to its waiters
            waiting.Waiters.Add(new GatherCallbacks(onGathered, onProgress));
            return;
        }

        IConnection target;
        if (Session.World.IsAuthority)
        {
            // Authority -> request from the machine that owns this local:// asset
            var machineId = ExtractMachineId(assetUri);
            var owner = Session.World.GetAllUsers()
                ?.FirstOrDefault(u => u.MachineID?.Value == machineId);
            if (owner == null || !Session.Connections.TryGetConnection(owner, out target))
            {
                LumoraLogger.Warn($"AssetTransferer: no peer for machine '{machineId}', cannot fetch {uriStr}");
                onGathered(assetUri, null!);
                return;
            }
        }
        else
        {
            target = Session.Connections.HostConnection;
        }

        if (target == null)
        {
            onGathered(assetUri, null!);
            return;
        }

        var fetch = new PendingFetch(target);
        fetch.Waiters.Add(new GatherCallbacks(onGathered, onProgress));
        _fetches[uriStr] = fetch;
        SendAssetRequest(assetUri, target);
        LumoraLogger.Debug($"AssetTransferer: requested {uriStr}");
    }

    private void SendAssetRequest(Uri assetUri, IConnection target)
    {
        var msg = new ControlMessage(ControlMessage.Message.AssetRequest);
        msg.Targets.Add(target);
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(UriKey(assetUri));
        msg.Payload = ms.ToArray();
        Session.Sync.EnqueueForTransmission(msg);
    }

    // reason byte, sent after the address. older builds stop reading before it
    private const byte NotHeld = 0;
    private const byte OwnerGone = 1;

    private void SendNotAvailable(string uriStr, IConnection target, bool ownerGone = false)
    {
        if (target == null)
            return;

        var msg = new ControlMessage(ControlMessage.Message.AssetNotAvailable);
        msg.Targets.Add(target);
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(uriStr);
        w.Write(ownerGone ? OwnerGone : NotHeld);
        msg.Payload = ms.ToArray();
        Session.Sync.EnqueueForTransmission(msg);
    }

    // addresses that failed cos the owner left, not a refusal. read once by the fetch waiter to pick wait vs missing
    // lock-free cos its read inside another transferers callback and this lock there would order two sessions locks -xlinka
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, double> _ownerGone = new();

    // true when a fetch of this address just failed cos its owner left and we saw that owner in the session, worth
    // waiting
    // consumes the note
    public static bool OwnerLeft(string uri)
    {
        if (!uri.StartsWith("local://", StringComparison.Ordinal))
            return false;
        var machineId = ExtractMachineId(uri);
        double now = Now;
        foreach (var t in Live())
        {
            if (!t._ownerGone.TryRemove(uri, out var at) || now - at >= 120)
                continue;
            t.NoteMachines();
            lock (t._seenMachines)
            {
                if (t._seenMachines.Contains(machineId))
                    return true;
            }
        }
        return false;
    }

    public void ProcessMessage(ControlMessage message)
    {
        lock (_lock)
        {
            if (_disposed || message.Sender?.IsOpen != true)
                return;
            try
            {
                switch (message.ControlMessageType)
                {
                    case ControlMessage.Message.AssetRequest:       HandleAssetRequest(message);       break;
                    case ControlMessage.Message.AssetTransmissionStart: HandleTransmissionStart(message); break;
                    case ControlMessage.Message.AssetChunk:         HandleChunk(message);              break;
                    case ControlMessage.Message.AssetNextChunkRequest: HandleNextChunkRequest(message); break;
                    case ControlMessage.Message.AssetNotAvailable:  HandleNotAvailable(message);       break;
                }
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"AssetTransferer: dropped malformed {message.ControlMessageType} from {message.Sender?.Identifier}: {ex.Message}");
            }
            RefreshJobs();
        }
    }

    // independent of world frames. retries silent peers, expires idle receives, fills free slots
    public void Update()
    {
        lock (_lock)
        {
            if (_disposed)
                return;
            double now = Now;
            if (now < _nextSweep)
                return;
            _nextSweep = now + SweepIntervalSeconds;
            NoteMachines();

            try
            {
                foreach (var job in _transmitJobs.Values.ToList())
                {
                    if (job.Busy)
                        continue;
                    var peer = PeerFor(job.Target);
                    if (job.Ready && job.OutBytes == 0)
                    {
                        job.LastHeard = now;
                        continue;
                    }
                    double silent = now - job.LastHeard;
                    var key = new JobID(job.Target, job.ID);
                    // a link still holding our data unsent is busy with it, not stuck
                    if (silent >= StallSeconds && job.Target.BulkBacklogBytes == 0
                        && _transmitJobsToInitialize.Any(pending => pending.Target == job.Target))
                    {
                        // waiting files get a turn even when every active file is silent
                        // waiting for a newer ack here deadlocks the whole bloody queue, none of those files can
                        // start to produce one
                        DropTransmit(key, dispose: false);
                        _transmitJobsToInitialize.Add(job);
                        continue;
                    }
                    // nothing newer than this files wait got acked so its queued behind a full link or the receiver
                    // froze, not lost
                    double waitingOn = job.Ready ? job.OldestOut() : job.StartSentAt;
                    if (waitingOn <= 0 || peer.AckedSentAt <= waitingOn + OvertakeSlackSeconds)
                    {
                        if (silent >= DropSeconds && now - peer.HeardAt >= DropSeconds)
                            GiveUpTransmit(key, job, $"nothing acked by {job.Target.Identifier} for {silent:0} s");
                        continue;
                    }
                    if (silent < StallSeconds)
                        continue;
                    if (job.Starts >= MaxStarts)
                    {
                        GiveUpTransmit(key, job, $"{job.Target.Identifier} answered none of {job.Starts} starts");
                        continue;
                    }
                    Restart(job, now, $"no answer for {silent:0}s");
                }

                int asked = 0;
                string? firstAsked = null;
                List<string>? givenUp = null;
                foreach (var (uriStr, fetch) in _fetches)
                {
                    if (fetch.Target == null || !fetch.Target.IsOpen)
                        continue;
                    double waited = now - fetch.LastProgress;
                    double quiet = now - System.Math.Max(fetch.Since, _heardFrom.TryGetValue(fetch.Target, out var heard) ? heard : 0);
                    if (waited >= GiveUpSeconds && quiet >= GiveUpSeconds)
                    {
                        (givenUp ??= new List<string>()).Add(uriStr);
                        continue;
                    }
                    double wait = RequestRetrySeconds * System.Math.Min(1 << System.Math.Min(fetch.Asks - 1, 2), 4);
                    if (now - fetch.LastAsked < wait || waited < wait)
                        continue;
                    fetch.Asks++;
                    fetch.LastAsked = now;
                    asked++;
                    firstAsked ??= $"{uriStr} from {fetch.Target.Identifier} (ask {fetch.Asks})";
                    SendAssetRequest(new Uri(uriStr), fetch.Target);
                }
                if (asked > 0)
                    LumoraLogger.Warn($"AssetTransferer: nothing back yet on {asked} request(s), asked again; first {firstAsked}");
                if (givenUp != null)
                {
                    LumoraLogger.Warn($"AssetTransferer: giving up on {givenUp.Count} request(s), nothing from their sender for {GiveUpSeconds:0} s; first {givenUp[0]}");
                    foreach (var uriStr in givenUp)
                        FailFetch(uriStr);
                }

                List<JobID>? idle = null;
                foreach (var (key, job) in _receiveJobs)
                {
                    if (now - job.LastProgress >= ReceiveIdleSeconds)
                        (idle ??= new List<JobID>()).Add(key);
                }
                if (idle != null)
                {
                    foreach (var key in idle)
                    {
                        LumoraLogger.Debug($"AssetTransferer: letting go of an idle receive of {_receiveJobs[key].AssetUri} from {key.Connection?.Identifier}");
                        DropReceive(key);
                    }
                }
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"AssetTransferer: sweep failed: {ex.Message}");
            }

            RefreshJobs();
            // a link kept just fed gets its next chunks on its acks, this catches one that drained between them
            foreach (var peer in _peers.Values.ToList())
                Pump(peer);
        }
    }

    // fresh start under the same id, the receiver resumes retained ranges or asks for the whole file
    private void Restart(FileTransmitJob job, double now, string why)
    {
        job.Starts++;
        job.LastHeard = now;
        var log = job.Starts == 2 ? (Action<string>)LumoraLogger.Warn : LumoraLogger.Debug;
        log($"AssetTransferer: {why} from {job.Target.Identifier} on {UriKey(job.AssetUri)} (job {job.ID}), sending its start again (start {job.Starts})");
        job.ClearFlight();
        job.StartSentAt = now;
        Session.Sync.EnqueueForTransmission(job.Initialize());
    }

    private void GiveUpTransmit(JobID key, FileTransmitJob job, string why)
    {
        LumoraLogger.Warn($"AssetTransferer: dropping upload of {UriKey(job.AssetUri)} (job {job.ID}): {why}");
        DropTransmit(key);
        SendNotAvailable(UriKey(job.AssetUri), job.Target);
    }

    private void DropTransmit(JobID key, bool dispose = true)
    {
        if (!_transmitJobs.Remove(key, out var job))
            return;
        if (_peers.TryGetValue(job.Target, out var peer))
        {
            job.ClearFlight();
            peer.Jobs.Remove(job);
        }
        if (dispose && !job.Busy)
            job.Dispose();
    }

    private void DropReceive(JobID key)
    {
        if (_receiveJobs.Remove(key, out var job))
        {
            job.PendingChunks.Clear();
            job.PendingBytes = 0;
            if (!job.Writing)
                job.Dispose();
        }
    }

    public void ConnectionClosed(IConnection connection)
    {
        lock (_lock)
        {
            if (_disposed)
                return;
            foreach (var key in _transmitJobs.Keys.Where(k => k.Connection == connection).ToList())
                DropTransmit(key);
            _peers.Remove(connection);
            _heardFrom.Remove(connection);

            foreach (var key in _receiveJobs.Keys.Where(k => k.Connection == connection).ToList())
                DropReceive(key);

            // keyed on target not receive jobs, to catch a request the peer never started
            // on the authority a target is an owner and an owner leaving doesnt mean the asset is gone
            var asked = _fetches.Where(kv => kv.Value.Target == connection).Select(kv => kv.Key).ToList();
            foreach (var uriStr in asked)
                FailFetch(uriStr, ownerGone: Session.World?.IsAuthority == true);

            var emptiedRelays = new List<string>();
            foreach (var kvp in _pendingRelays)
            {
                kvp.Value.RemoveAll(c => c == connection);
                if (kvp.Value.Count == 0)
                    emptiedRelays.Add(kvp.Key);
            }
            foreach (var uriStr in emptiedRelays)
                _pendingRelays.Remove(uriStr);

            _transmitJobsToInitialize.RemoveAll(j => j.Target == connection);
            _connectionIndexes.Remove(connection);

            PumpRelayBacklog();
            RefreshJobs();
        }
    }

    private void HandleAssetRequest(ControlMessage message)
    {
        string uriStr;
        using (var ms = new MemoryStream(message.Payload))
        using (var r = new BinaryReader(ms))
            uriStr = r.ReadBoundedString(NetworkLimits.MaxAssetUriBytes);

        var assetUri = new Uri(uriStr);

        var existing = FindTransmitJob(message.Sender, uriStr);
        if (existing != null)
        {
            if (!existing.Busy && _transmitJobs.ContainsKey(new JobID(existing.Target, existing.ID))
                && Now - existing.LastHeard >= StallSeconds && !WaitingItsTurn(existing))
                Restart(existing, Now, "asked again");
            return;
        }

        var localDB = Engine.Current?.LocalDB;
        string localPath = null!;
        if (assetUri.Scheme == "local" && localDB != null)
            localPath = localDB.GetFilePath(uriStr);

        if (localPath != null && File.Exists(localPath))
        {
            var id = _outboundIdPool++;
            _transmitJobsToInitialize.Add(new FileTransmitJob(localPath, assetUri, message.Sender, id));
            LumoraLogger.Debug($"AssetTransferer: queued outbound transfer for {uriStr} (job {id})");
            return;
        }

        var ourMachineId = localDB?.MachineId;
        var assetMachineId = ExtractMachineId(assetUri);
        bool canRelay = Session.World.IsAuthority
            && assetUri.Scheme == "local"
            && !string.IsNullOrEmpty(assetMachineId)
            && assetMachineId != ourMachineId;

        if (canRelay)
        {
            RelayFromOwner(assetUri, message.Sender);
            return;
        }

        if (IsDerived(uriStr))
            LumoraLogger.Debug($"AssetTransferer: no {uriStr} here");
        else
            LumoraLogger.Warn($"AssetTransferer: cannot serve {uriStr} - not found locally");
        SendNotAvailable(uriStr, message.Sender);
    }

    // queued behind other files on a busy link and nothing newer acked, so not lost, a fresh start would only send it twice
    private bool WaitingItsTurn(FileTransmitJob job)
    {
        if (!_peers.TryGetValue(job.Target, out var peer))
            return false;
        double waitingOn = job.Ready ? job.OldestOut() : job.StartSentAt;
        bool overtaken = waitingOn > 0 && peer.AckedSentAt > waitingOn + OvertakeSlackSeconds;
        return !overtaken && job.Target.BulkBacklogBytes > 0;
    }

    private FileTransmitJob? FindTransmitJob(IConnection target, string uriStr)
    {
        foreach (var job in _transmitJobs.Values)
        {
            if (job.Target == target && UriKey(job.AssetUri) == uriStr)
                return job;
        }
        foreach (var job in _transmitJobsToInitialize)
        {
            if (job.Target == target && UriKey(job.AssetUri) == uriStr)
                return job;
        }
        return null;
    }

    private void RelayFromOwner(Uri assetUri, IConnection requester)
    {
        var uriStr = UriKey(assetUri);

        bool alreadyInFlight = _pendingRelays.ContainsKey(uriStr) || _fetches.ContainsKey(uriStr);
        AddPendingRelay(uriStr, requester);
        if (alreadyInFlight)
            return;

        if (ResolveOwner(uriStr) == null)
        {
            LumoraLogger.Warn($"AssetTransferer: no connected peer owns {uriStr}, cannot relay");
            FailPendingRelays(uriStr, ownerGone: true);
            return;
        }

        if (_relaysStarted.Count >= MaxConcurrentRelays)
        {
            if (_relayBacklog.Count >= MaxQueuedRelays)
            {
                LumoraLogger.Warn($"AssetTransferer: {MaxQueuedRelays} relays already waiting, refusing {uriStr}");
                FailPendingRelays(uriStr);
                return;
            }
            _relayBacklog.Enqueue(uriStr);
            return;
        }

        StartRelay(uriStr);
    }

    private IConnection? ResolveOwner(string uriStr)
    {
        var machineId = ExtractMachineId(uriStr);
        var owner = Session.World.GetAllUsers()?.FirstOrDefault(u => u.MachineID?.Value == machineId);
        if (owner == null || !Session.Connections.TryGetConnection(owner, out var ownerConn))
            return null;
        return ownerConn;
    }

    private void StartRelay(string uriStr)
    {
        var ownerConn = ResolveOwner(uriStr);
        if (ownerConn == null)
        {
            FailPendingRelays(uriStr, ownerGone: true);
            return;
        }
        _relaysStarted.Add(uriStr);
        _fetches[uriStr] = new PendingFetch(ownerConn);
        SendAssetRequest(new Uri(uriStr), ownerConn);
        LumoraLogger.Debug($"AssetTransferer: relaying {uriStr} from {ownerConn.Identifier}");
    }

    // starts waiting relays up to the cap. skips ones whose requesters all left or that are already being fetched
    private void PumpRelayBacklog()
    {
        while (_relaysStarted.Count < MaxConcurrentRelays && _relayBacklog.Count > 0)
        {
            var uriStr = _relayBacklog.Dequeue();
            if (!_pendingRelays.ContainsKey(uriStr) || _fetches.ContainsKey(uriStr))
                continue;
            StartRelay(uriStr);
        }
    }

    private void AddPendingRelay(string uriStr, IConnection requester)
    {
        if (requester == null)
            return;

        if (_pendingRelays.TryGetValue(uriStr, out var list))
        {
            if (!list.Contains(requester))
                list.Add(requester);
        }
        else
        {
            _pendingRelays[uriStr] = new List<IConnection> { requester };
        }
    }

    private void ServePendingRelays(Uri assetUri, string localPath)
    {
        var uriStr = UriKey(assetUri);
        _relaysStarted.Remove(uriStr);
        if (_pendingRelays.TryGetValue(uriStr, out var requesters))
        {
            _pendingRelays.Remove(uriStr);

            // one job per requester with its own send cursor, the job reads the file as it sends -xlinka
            foreach (var requester in requesters)
            {
                if (requester == null || FindTransmitJob(requester, uriStr) != null)
                    continue;
                var id = _outboundIdPool++;
                _transmitJobsToInitialize.Add(new FileTransmitJob(localPath, assetUri, requester, id));
            }
            LumoraLogger.Debug($"AssetTransferer: relayed {uriStr} to {requesters.Count} requester(s)");
        }
        PumpRelayBacklog();
    }

    private void FailPendingRelays(string uriStr, bool ownerGone = false)
    {
        _relaysStarted.Remove(uriStr);
        if (_pendingRelays.TryGetValue(uriStr, out var requesters))
        {
            _pendingRelays.Remove(uriStr);
            foreach (var requester in requesters)
                SendNotAvailable(uriStr, requester, ownerGone);
        }
        PumpRelayBacklog();
    }

    private void FailFetch(string uriStr, bool ownerGone = false)
    {
        if (ownerGone)
            _ownerGone[uriStr] = Now;
        if (_fetches.Remove(uriStr, out var fetch))
        {
            var uri = new Uri(uriStr);
            foreach (var cb in fetch.Waiters)
                cb.Gathered(uri, null!);
        }
        foreach (var key in _receiveJobs.Where(kv => UriKey(kv.Value.AssetUri) == uriStr).Select(kv => kv.Key).ToList())
            DropReceive(key);
        FailPendingRelays(uriStr, ownerGone);
    }

    private void NoteProgress(string uriStr, double now)
    {
        if (_fetches.TryGetValue(uriStr, out var fetch))
            fetch.LastProgress = now;
    }

    private void HandleTransmissionStart(ControlMessage message)
    {
        // temp name comes from the senders declared format which is only known after the header, so the path is a callback
        var localDB = Engine.Current?.LocalDB;

        // a file is only taken from the peer it was requested from. a start from anyone else would land in the store
        // under
        // whatever address it names, even another users, and go to whoever waits on that address -xlinka
        using (var peek = new BinaryReader(new MemoryStream(message.Payload)))
        {
            peek.ReadInt32();
            if (!_fetches.TryGetValue(peek.ReadBoundedString(NetworkLimits.MaxAssetUriBytes), out var asked) || asked.Target != message.Sender)
                return;
        }

        using var ms = new MemoryStream(message.Payload);
        using var r = new BinaryReader(ms);
        var job = new FileReceiveJob(message.Sender, r, format =>
            localDB?.GetTempFilePath() ?? Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + format), seal: localDB != null);
        double now = Now;
        job.LastProgress = now;
        _heardFrom[message.Sender] = now;
        // a repeated start for the same content keeps its verified ranges
        var key = new JobID(message.Sender, job.ID);
        if (_receiveJobs.TryGetValue(key, out var previous)
            && UriKey(previous.AssetUri) == UriKey(job.AssetUri) && previous.TotalBytes == job.TotalBytes
            && previous.Format == job.Format)
        {
            job.Dispose();
            job = previous;
            job.LastProgress = now;
        }
        else
        {
            DropReceive(key);
            _receiveJobs[key] = job;
        }
        NoteProgress(UriKey(job.AssetUri), now);

        if (job.Writing)
        {
            job.RestartPending = true;
            return;
        }
        if (job.IsDone)
        {
            // empty file is complete at start
            WriteChunk(key, job);
            return;
        }
        Session.Sync.EnqueueForTransmission(job.NextChunkRequest(message.Sender, -1));
        LumoraLogger.Debug($"AssetTransferer: receiving {job.AssetUri} as '{job.Format}' ({job.ID}, {job.TotalBytes} bytes)");
    }

    private void HandleChunk(ControlMessage message)
    {
        using var ms = new MemoryStream(message.Payload);
        using var r = new BinaryReader(ms);
        int id = r.ReadInt32();
        var key = new JobID(message.Sender, id);
        _heardFrom[message.Sender] = Now;
        if (!_receiveJobs.TryGetValue(key, out var job))
            return;

        if (job.PendingBytes + message.Payload.Length > 2 * PeerWindow)
        {
            DropReceive(key);
            throw new InvalidDataException("Too many asset bytes waiting for disk.");
        }
        job.PendingChunks.Enqueue((message.Payload, message.Arrived));
        job.PendingBytes += message.Payload.Length;
        WriteChunk(key, job);
    }

    // one write at a time per file on a disk thread, taking whatever chunks piled up since the last
    // disk wait and final flush hold no session lock so a slow destination cant hold up another downloads acks -xlinka
    private void WriteChunk(JobID key, FileReceiveJob job)
    {
        if (job.Writing || (job.PendingChunks.Count == 0 && !job.IsDone))
            return;
        job.Writing = true;
        var batch = new List<(byte[] Payload, long Arrived)>(System.Math.Min(job.PendingChunks.Count, WriteBatchChunks));
        while (batch.Count < WriteBatchChunks && job.PendingChunks.TryDequeue(out var chunk))
        {
            job.PendingBytes -= chunk.Payload.Length;
            batch.Add(chunk);
        }
        Disk.Run(() =>
        {
            var offsets = new List<long>(batch.Count);
            string? path = null;
            Exception? failure = null;
            bool wrongBytes = false;
            try
            {
                foreach (var chunk in batch)
                {
                    using var reader = new BinaryReader(new MemoryStream(chunk.Payload));
                    reader.ReadInt32();
                    offsets.Add(job.ApplyChunk(reader));
                }
                if (job.IsDone)
                {
                    path = job.FinalizeAndGetFile();
                    if (!HoldsWhatItNames(UriKey(job.AssetUri), path, job.SealKey))
                    {
                        wrongBytes = true;
                        try { File.Delete(path); } catch { /* temp sweep gets it */ }
                        throw new InvalidDataException("the bytes are not the ones its address names");
                    }
                    var db = Engine.Current?.LocalDB;
                    // adopt once, before a local waiter or a relay uses the file
                    if (db != null)
                        path = db.AdoptGatheredAsset(UriKey(job.AssetUri), path, job.Format, job.SealKey)
                            ?? throw new IOException("Could not store the received asset.");
                }
            }
            catch (Exception ex) { failure = ex; }
            lock (_lock)
            {
                job.Writing = false;
                if (_disposed || !_receiveJobs.TryGetValue(key, out var current) || current != job)
                {
                    job.Dispose();
                    return;
                }
                if (failure != null)
                {
                    DropReceive(key);
                    LumoraLogger.Warn($"AssetTransferer: receiving {UriKey(job.AssetUri)} failed: {failure.Message}");
                    // the same peer would send the same bytes again, so fail now and let whoever waits try another address
                    if (wrongBytes)
                        FailFetch(UriKey(job.AssetUri));
                    return;
                }
                double now = Now;
                job.LastProgress = now;
                var uri = UriKey(job.AssetUri);
                NoteProgress(uri, now);
                if (job.RestartPending)
                {
                    job.RestartPending = false;
                    Session.Sync.EnqueueForTransmission(job.NextChunkRequest(job.Source, -1));
                }
                for (int i = 0; i < offsets.Count; i++)
                {
                    long arrived = batch[i].Arrived;
                    int held = arrived <= 0 ? 0 : (int)System.Math.Clamp(
                        (now - arrived / (double)Stopwatch.Frequency) * 1e6, 0, int.MaxValue);
                    Session.Sync.EnqueueForTransmission(job.NextChunkRequest(job.Source, offsets[i], held));
                }
                if (path != null)
                {
                    _receiveJobs.Remove(key);
                    job.PendingChunks.Clear();
                    job.PendingBytes = 0;
                    if (_fetches.Remove(uri, out var fetch))
                        foreach (var cb in fetch.Waiters)
                            cb.Gathered(job.AssetUri, path);
                    ServePendingRelays(job.AssetUri, path);
                    RefreshJobs();
                    return;
                }
                if (_fetches.TryGetValue(uri, out var progress))
                    foreach (var cb in progress.Waiters)
                        cb.Progress(job.AssetUri, job.TotalBytes, job.ReceivedBytes);
                WriteChunk(key, job);
            }
        });
    }

    private void HandleNextChunkRequest(ControlMessage message)
    {
        using var ms = new MemoryStream(message.Payload);
        using var r = new BinaryReader(ms);
        int id = r.ReadInt32();
        long? offset = ms.Length - ms.Position >= sizeof(long) ? r.ReadInt64() : null;
        if (ms.Length - ms.Position >= sizeof(int))
            r.ReadInt32();
        long resume = ms.Length - ms.Position >= sizeof(long) ? r.ReadInt64() : 0;

        var key = new JobID(message.Sender, id);
        if (!_transmitJobs.TryGetValue(key, out var job))
            return;
        var peer = PeerFor(message.Sender);
        job.LastHeard = Now;
        peer.HeardAt = job.LastHeard;

        if (!job.Ready)
        {
            // first request of this start. a chunk-naming receiver sends ready with -1 so an ack for the replaced
            // start doesnt count
            if (offset is long named && named != -1)
                return;
            if (offset == -1)
                job.ResumeAt(resume);
            job.Ready = true;
            job.Lanes = offset == -1;
        }
        else
        {
            var (at, size) = job.Acked(offset);
            if (size > 0)
                peer.AckedSentAt = System.Math.Max(peer.AckedSentAt, at);
        }

        if (job.AllSent && job.Drained)
        {
            DropTransmit(key);
            LumoraLogger.Debug($"AssetTransferer: finished sending job {id}");
        }
        Pump(peer);
    }

    // files in the order they were asked for. the first gets the link, the next only what the first cant use, so they
    // land one after another instead of all crawling in together and the host can pass each on as it lands
    // a file stuck on its own window never holds the ones behind it -xlinka
    private void Pump(PeerSend peer)
    {
        var jobs = peer.Jobs;
        if (jobs.Count == 0)
            return;
        var link = jobs[0].Target;
        double now = Now;
        long peerOut = 0;
        foreach (var queued in jobs)
            peerOut += queued.OutBytes;
        for (int i = 0; i < jobs.Count; i++)
        {
            var job = jobs[i];
            if (!job.Ready || job.AllSent)
                continue;
            while (true)
            {
                if (job.Prepared.Count < ReadAheadChunks && !job.Busy && job.ReadTo < job.TotalBytes)
                    ReadChunks(job);
                if (job.OutBytes + ChunkSize > JobWindow || peerOut + ChunkSize > PeerWindow)
                    break;
                if (link.BulkBacklogBytes >= BacklogCushion)
                {
                    RankPeer(peer, link);
                    return;
                }
                if (!job.Prepared.TryDequeue(out var prepared))
                    break;
                var chunk = prepared.Chunk;
                long offset = job.SentBytes;
                int size = prepared.Size;
                job.Advance(size);
                chunk.Bulk = job.Lanes;
                if (job.Lanes || !job.AllSent)
                {
                    job.Track(offset, now, size);
                    peerOut += size;
                }
                Session.Sync.EnqueueForTransmission(chunk);
                if (job.AllSent && job.Drained)
                {
                    DropTransmit(new JobID(job.Target!, job.ID));
                    LumoraLogger.Debug($"AssetTransferer: finished sending job {job.ID}");
                    i--;
                    break;
                }
                if (job.AllSent)
                    break;
            }
        }
        RankPeer(peer, link);
    }

    // what this peer still has coming, a link sharing its upload with others serves the least first
    private static void RankPeer(PeerSend peer, IConnection link)
    {
        long left = 0;
        foreach (var job in peer.Jobs)
            left += System.Math.Max(0, job.TotalBytes - job.SentBytes);
        link.RankBulk(left);
    }

    private void ReadChunks(FileTransmitJob job)
    {
        job.Reading = true;
        long offset = job.ReadTo;
        int count = ReadAheadChunks - job.Prepared.Count;
        int generation = job.Generation;
        int piece = PieceFor(job.Target);
        Disk.Run(() =>
        {
            List<(ControlMessage Chunk, int Size)>? chunks = null;
            Exception? failure = null;
            try { chunks = job.ReadChunks(offset, count, piece); }
            catch (Exception ex) { failure = ex; }
            lock (_lock)
            {
                job.Reading = false;
                var key = new JobID(job.Target, job.ID);
                bool live = !_disposed && _transmitJobs.TryGetValue(key, out var current) && current == job;
                if (!live || generation != job.Generation || offset != job.ReadTo)
                {
                    if (chunks != null)
                        foreach (var stale in chunks)
                            stale.Chunk.Dispose();
                    if (!live && !_transmitJobsToInitialize.Contains(job))
                        job.Dispose();
                    if (live)
                        Pump(PeerFor(job.Target));
                    return;
                }
                if (failure != null)
                {
                    LumoraLogger.Warn($"AssetTransferer: reading {UriKey(job.AssetUri)} failed: {failure.Message}");
                    DropTransmit(key);
                    SendNotAvailable(UriKey(job.AssetUri), job.Target);
                    RefreshJobs();
                    return;
                }
                foreach (var chunk in chunks!)
                {
                    job.Prepared.Enqueue(chunk);
                    job.ReadTo += chunk.Size;
                }
                Pump(PeerFor(job.Target));
            }
        });
    }

    // small pieces on a thin link, see IConnection.BulkPieceBytes. a receiver takes any size, the last piece of every
    // file was always short. LUMORA_VOICE_LANE=0 keeps whole chunks -xlinka
    private const int LeastPiece = 4 * 1024;

    private static int PieceFor(IConnection link)
        => VoiceLane.On ? System.Math.Clamp(link.BulkPieceBytes, LeastPiece, ChunkSize) : ChunkSize;

    private void HandleNotAvailable(ControlMessage message)
    {
        string uriStr;
        bool ownerGone = false;
        using (var ms = new MemoryStream(message.Payload))
        using (var r = new BinaryReader(ms))
        {
            uriStr = r.ReadBoundedString(NetworkLimits.MaxAssetUriBytes);
            if (ms.Position < ms.Length)
                ownerGone = r.ReadByte() == OwnerGone;
        }

        // only the queried peer can refuse. a refusal from another peer would fail a healthy fetch and on the host
        // every relay waiting on it
        if (!_fetches.TryGetValue(uriStr, out var failed) || (failed.Target != null && failed.Target != message.Sender))
            return;

        if (IsDerived(uriStr))
            LumoraLogger.Debug($"AssetTransferer: {message.Sender?.Identifier} has no {uriStr}");
        else
            LumoraLogger.Warn($"AssetTransferer: peer reported AssetNotAvailable for {uriStr}{(ownerGone ? " (its owner is not in the session)" : "")}");
        FailFetch(uriStr, ownerGone);
    }

    // read the ORIGINAL string, Uri.Host lowercases the authority, cheers .NET, mangling the case-sensitive id on
    // User.MachineID and breaking owner resolution -xlinka
    private static string ExtractMachineId(Uri assetUri)
    {
        var s = assetUri.OriginalString;
        const string prefix = "local://";
        if (!s.StartsWith(prefix, StringComparison.Ordinal))
            return assetUri.Host;
        return ExtractMachineId(s);
    }

    private static string ExtractMachineId(string s)
    {
        const string prefix = "local://";
        int start = prefix.Length;
        int slash = s.IndexOf('/', start);
        return slash > start ? s.Substring(start, slash - start) : s.Substring(start);
    }

    private void RefreshJobs()
    {
        Dictionary<IConnection, int>? active = null;
        while (_transmitJobs.Count < MaxTransmitJobs && _transmitJobsToInitialize.Count > 0)
        {
            if (active == null)
            {
                active = new Dictionary<IConnection, int>();
                foreach (var running in _transmitJobs.Values)
                {
                    active.TryGetValue(running.Target, out var load);
                    active[running.Target] = load + 1;
                }
            }

            int index = -1;
            int lowest = int.MaxValue;
            for (int i = 0; i < _transmitJobsToInitialize.Count; i++)
            {
                var candidate = _transmitJobsToInitialize[i];
                if (active.TryGetValue(candidate.Target, out var busy)
                    && busy >= MaxTransmitJobsPerPeer)
                    continue;
                if (!_connectionIndexes.TryGetValue(candidate.Target, out var served))
                    served = -1;
                if (served < lowest)
                {
                    index = i;
                    lowest = served;
                }
            }

            if (index < 0)
                break;

            var job = _transmitJobsToInitialize[index];
            _transmitJobsToInitialize.RemoveAt(index);

            _connectionIndexes.Remove(job.Target);
            _connectionIndexes[job.Target] = _globalConnectionIndex++;
            if (_globalConnectionIndex == int.MaxValue)
                _globalConnectionIndex = 0;

            job.LastHeard = Now;
            job.Starts++;
            var key = new JobID(job.Target, job.ID);
            _transmitJobs[key] = job;
            PeerFor(job.Target).Jobs.Add(job);
            active.TryGetValue(job.Target, out var had);
            active[job.Target] = had + 1;
            PrepareFile(job);
        }
    }

    private void PrepareFile(FileTransmitJob job)
    {
        job.Loading = true;
        job.Ready = false;
        Disk.Run(() =>
        {
            bool loaded = job.Load(Engine.Current?.LocalDB);
            lock (_lock)
            {
                job.Loading = false;
                var key = new JobID(job.Target, job.ID);
                if (_disposed || !_transmitJobs.TryGetValue(key, out var current) || current != job)
                {
                    job.Dispose();
                    return;
                }
                if (!loaded)
                {
                    DropTransmit(key);
                    SendNotAvailable(UriKey(job.AssetUri), job.Target);
                    RefreshJobs();
                    return;
                }
                job.LastHeard = job.StartSentAt = Now;
                Session.Sync.EnqueueForTransmission(job.Initialize());
                if (job.AllSent)
                    DropTransmit(key);
            }
        });
    }

    // fail pending requests on leave or gathers hang. reply after the lock, a waiter might retry another session -xlinka
    // the frame leaving a world only marks it gone, the rest waits its turn at the lock on the pool, a busy receive
    // held the leaving machine's frame for a second
    public void Dispose()
    {
        lock (_live)
            _live.Remove(this);
        if (Interlocked.Exchange(ref _closing, 1) != 0)
            return;
        _disposed = true;
        _incomingSignal.Set();
        Task.Run(Close);
    }

    private int _closing;

    private void Close()
    {
        List<(Uri Uri, List<GatherCallbacks> Waiters)> unanswered;
        lock (_lock)
        {
            unanswered = _fetches.Select(kv => (new Uri(kv.Key), kv.Value.Waiters.ToList())).ToList();
            foreach (var job in _transmitJobs.Values)
                if (!job.Busy)
                    job.Dispose();
            foreach (var job in _transmitJobsToInitialize)
                job.Dispose();
            foreach (var job in _receiveJobs.Values)
            {
                job.PendingChunks.Clear();
                job.PendingBytes = 0;
                if (!job.Writing)
                    job.Dispose();
            }
            _transmitJobs.Clear();
            _receiveJobs.Clear();
            _fetches.Clear();
            _pendingRelays.Clear();
            _relaysStarted.Clear();
            _relayBacklog.Clear();
            _transmitJobsToInitialize.Clear();
            _connectionIndexes.Clear();
            _peers.Clear();
            _heardFrom.Clear();
        }

        foreach (var (uri, waiters) in unanswered)
        {
            foreach (var waiter in waiters)
            {
                try
                {
                    waiter.Gathered(uri, null!);
                }
                catch (Exception ex)
                {
                    LumoraLogger.Warn($"AssetTransferer: answering a waiter for {uri.OriginalString} on leaving threw: {ex.Message}");
                }
            }
        }
        AnswerLeftAsks();
    }
}
