// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using Lumora.Core;
using Lumora.Core.Networking.Streams;
using Lumora.Core.Networking.Sync;
using Lumora.Nexus.Protocol;
using Lumora.Nexus.Transport;
using LegacyJoinGrantData = Lumora.Core.Networking.Messages.JoinGrantData;
using LegacyJoinRequestData = Lumora.Core.Networking.Messages.JoinRequestData;
using LegacyJoinRejectData = Lumora.Core.Networking.Messages.JoinRejectData;
using LegacyJoinChallengeData = Lumora.Core.Networking.Messages.JoinChallengeData;
using LegacyJoinAuthenticateData = Lumora.Core.Networking.Messages.JoinAuthenticateData;
using LumoraLogger = Lumora.Core.Logging.Logger;
// aliased not a blanket System.IO import cos Lumora.Core.Networking.Streams.Stream collides with System.IO.Stream, ffs
using MemoryStream = System.IO.MemoryStream;
using BinaryReader = System.IO.BinaryReader;
using BinaryWriter = System.IO.BinaryWriter;

namespace Lumora.Core.Networking.Session;

// three dedicated threads for decode, encode and sync
public partial class SessionSyncManager : IDisposable
{
    public enum SyncLoopStage
    {
        WaitingForSyncThreadEvent,
        RunningMessageProcessing,
        ExitedMessageProcessing,
        ProcessingStopped,
        ContinuingAfterRefreshFinished,
        GeneratingDeltaBatch,
        GeneratingCorrections,
        EncodingStreams,
        FinishingSyncCycle,
        ProcessingControlMessages,
        InitializingNewUsers,
        Finished
    }

    private Thread _decodeThread = null!;
    private Thread _encodeThread = null!;
    private Thread _bulkEncodeThread = null!;
    private Thread _syncThread = null!;

    private readonly AutoResetEvent _decodeThreadEvent = new(false);
    private readonly AutoResetEvent _encodeThreadEvent = new(false);
    private readonly AutoResetEvent _bulkEncodeThreadEvent = new(false);
    private readonly AutoResetEvent _syncThreadEvent = new(false);
    private readonly ManualResetEvent _syncThreadInitEvent = new(false);
    private readonly ManualResetEvent _refreshFinished = new(false);
    private readonly ManualResetEvent _lastProcessingStopped = new(false);

    private readonly ConcurrentQueue<RawInMessage> _rawInMessages = new();
    private readonly ConcurrentQueue<SyncMessage> _messagesToProcess = new();
    private readonly ConcurrentQueue<SyncMessage> _messagesToTransmit = new();
    // separate thread for asset chunks, in the shared queue a chunk window holds up poses, voice and world changes
    private readonly ConcurrentQueue<SyncMessage> _bulkToTransmit = new();
    // stream bundles jump the encode queue, voice and poses never wait behind a big world change or a join slice
    // being written out. off with LUMORA_VOICE_LANE=0 - xlinka
    private readonly ConcurrentQueue<SyncMessage> _streamsToTransmit = new();
    // LinkedList not Queue, replay has to stop at the head and leave the rest alone
    // order is the whole point so a batch we cant apply yet stays put
    private readonly LinkedList<DeltaBatch> _pendingDeltaBatches = new();

    // reused every sync cycle for released-drive corrections and stream gathering, no list per tick
    // SYNC-THREAD ONLY, safe while the cycle runs serially on one thread. parallelize encode and these need a fucking
    // re-audit for aliasing -xlinka
    private readonly List<SyncElement> _releasedDrivesScratch = new();
    private readonly List<StreamMessage> _streamsScratch = new();
    private readonly Queue<StreamMessage> _pendingStreamMessages = new();
    // past the ceiling bin the whole backlog and rebuild from full state, never drop
    // deltas are ops so dropping one leaves this peer wrong with nothing to notice it -xlinka
    private const long MaxPendingDeltaBytes = 64L * 1024 * 1024;
    // replay chunk per sync cycle, the cycle is gated on the worlds refresh signal
    // a background world at 10 Hz drains 10 x this, still several times what the authority generates so it catches up
    private const int PendingDeltaDrainChunk = 512;
    // streams are unreliable latest-value poses and a stale one is worthless so this cap can drop
    private const int MaxPendingStreamMessages = 512;

    private bool _running;
    private bool _isDisposed;
    private bool _acceptDeltas;
    private long _pendingDeltaBytes;

    // written on the sync thread, cleared from the transports disconnect callback, hence the lock
    // reconnect = new IConnection = new cursor which forces full state -xlinka
    private readonly Dictionary<IConnection, LinkSequenceState> _linkSequences = new();
    private readonly object _linkLock = new();
    private ulong _outSequence;

    // client side, set on a gap and cleared when full world state lands
    // while set every delta queues instead of applying. a held delta is recoverable, one applied over a hole isnt
    private bool _desynced;
    private ulong _lastFullStateRequestTick;
    private const int FullStateRequestCooldownTicks = 120;

    // deltas skipped till a full record arrives, theyre computed against a base this peer doesnt have
    // tick so an element missing on the authority cant blackhole its deltas forever -xlinka
    private readonly Dictionary<RefID, ulong> _elementsAwaitingResync = new();
    private readonly List<RefID> _resyncRequestQueue = new();
    private const int MaxResyncRefIDsPerMessage = 256;
    private const int ElementResyncTimeoutTicks = 600;

    // a change set whose confirmation never comes back, like the authority refusing the batch while we resynced,
    // would sit in _changesToConfirm forever
    private const int ChangeConfirmationMaxAgeTicks = 1200;

    private int _expectedComponents = 0;
    private int _receivedComponents = 0;
    private int _initializedComponents = 0;
    private readonly HashSet<RefID> _receivedComponentIds = new();
    private readonly object _progressLock = new();
    private bool _initialFullBatchReceived = false;

    private ulong? _initialStateEndTick;
    private int _lastInitialPendingCount = -1;
    private ulong _lastInitialProgressTick = 0;
    private bool _loggedInitialIncomplete = false;
    private int _fullStateRequestBudget = 1;            // re-request the full state this many times if stuck
    private const int InitialStateStuckTicks = 120;     // no progress this long -> recover, then enter anyway
                                                        // short so a stuck join is usable in a couple seconds, not ~30

    // client-side change confirmations, sync tick -> RefIDs
    private readonly Dictionary<ulong, HashSet<RefID>> _changesToConfirm = new();

    // pending data records that couldnt decode yet, missing elements
    private readonly Dictionary<RefID, PendingRecord> _pendingFullRecords = new();
    // deltas are ops on the previous value not snapshots. keep every record for a late element in arrival order or
    // list adds bloody vanish while it loads
    private readonly Dictionary<RefID, Queue<PendingRecord>> _pendingDeltaRecords = new();
    private readonly object _pendingLock = new();
    private const int PendingRecordMaxAttempts = 20;
    private const int PendingRecordMaxAgeTicks = 400;
    private const int MaxPendingRecordsPerElement = 256;
    private readonly List<User> _newUsersToInitialize = new();
    private readonly object _newUsersLock = new();

    // snapshot elements in RefID order and stream later deltas only after each elements slice
    // slow joiners split off without blocking other receivers - xlinka
    // A JOIN SEND WALKS THE WORLD A SLICE AT A TIME
    // the first slice used to copy every replicated id and element into two arrays, 4.2 million in a 40 avatar world,
    // a third of a second under the world lock and 68 MB of large-object memory. now the tag only takes the page keys
    // and every slice walks on through the map as it was at the tag, see RefIdMap.View. same elements, same order, same
    // live values. LUMORA_CHUNKED_JOIN=0 takes the whole snapshot at the tag as before -xlinka
    private static readonly bool ChunkedJoin = Environment.GetEnvironmentVariable("LUMORA_CHUNKED_JOIN") != "0";

    private sealed class FullStateSend
    {
        public readonly List<User> Users;
        public ulong[] Keys = Array.Empty<ulong>();
        public SyncElement[] Elements = Array.Empty<SyncElement>();
        public int Next;
        // the walk in place of Keys and Elements, Next then counts what it has passed
        public RefIdMap<SyncElement>.Cursor? Walk;
        public int Expected;
        public bool FirstOut;
        public ulong Tag;
        public bool Started;
        public bool Done;
        // cycles some of its joiners links have been full
        public int Waited;
        // type table entries the joiners hold, 0 till the tables own record is out
        public int TypesHeld;

        public FullStateSend(List<User> users) => Users = users;

        // same snapshot and place, for joiners leaving this send
        public FullStateSend SplitOff(List<User> users) => new(users)
        {
            Keys = Keys,
            Elements = Elements,
            Next = Next,
            Tag = Tag,
            Started = Started,
            TypesHeld = TypesHeld,
            Walk = Walk?.Fork(),
            Expected = Expected,
            FirstOut = FirstOut,
        };

        // already sent or never in the send, so a change to it reaches the joiner as a delta
        public bool Holds(RefID id)
        {
            if (Walk != null)
                return !Walk.Ahead(id, SyncController.Replicated);
            int at = Array.BinarySearch(Keys, (ulong)id);
            return at < 0 || at < Next;
        }

        public void Finish()
        {
            Done = true;
            Walk?.Close();
            Walk = null;
        }

        public string Place => Walk != null ? $"{Next}/{Expected}" : $"{Next}/{Elements.Length}";
    }

    private readonly Queue<FullStateSend> _queuedSends = new();

    // authority side, per peer link, under _linkLock cos the transports close callback drops entries
    private readonly Dictionary<IConnection, PeerBacklog> _backlogs = new();
    private readonly List<IConnection> _behindScratch = new();
    private const double OwedFlushBudgetMs = 1.5;
    private long _lastBacklogLog;
    private readonly List<FullStateSend> _sends = new();
    private readonly List<FullStateSend> _readySends = new();
    private readonly List<(User User, IConnection Link)> _sendLinks = new();
    private readonly List<IConnection> _sendTargets = new();
    // a cycles encode for every send together, shared by the ones whose link has room
    private const double SliceBudgetMs = 4.0;
    private const double MinSliceBudgetMs = 0.5;
    // a slice's record list past 2048 entries or its stream past 64 KB is a large-object allocation, and one made while
    // the collector works in the background waits for it with the world locked: 230-750 ms at record 2049 of a slice in
    // a 40 avatar world, most joins. a walked slice is cut before either and the budget carries on in a fresh one, all
    // of them queued once the budget is spent -xlinka
    private const int SliceRecordCap = 2048;
    private const int SlicePayloadCap = 60 * 1024;
    private readonly List<FullBatch> _cutSlices = new();
    // a link full this many cycles in a row splits off, a shorter wait is a blip and the send waits as one
    private const int SplitAfterCycles = 8;

    // local user pending init, waits for the sync-created User
    internal RefID LocalUserRefIDToInit { get; private set; }
    private string? _pendingLocalUserName;
    private ulong _pendingAllocationStart;
    private ulong _pendingAllocationEnd;

    public SyncLoopStage DEBUG_SyncLoopStage { get; private set; }
    public SyncMessage ProcessingSyncMessage { get; private set; } = null!;

    public int TotalProcessedMessages { get; private set; }
    public int TotalReceivedDeltas { get; private set; }
    public int TotalReceivedFulls { get; private set; }
    public int TotalReceivedStreams { get; private set; }
    public int TotalSentDeltas { get; private set; }
    public int TotalSentFulls { get; private set; }
    public int TotalSentStreams { get; private set; }
    public int TotalReceivedRawFrames { get; private set; }
    public int TotalSentRawFrames { get; private set; }
    public int TotalCorrections { get; private set; }
    public int LastGeneratedDeltaChanges { get; private set; }

    public int TotalDesyncs { get; private set; }
    public int TotalDuplicateDeltas { get; private set; }
    public int TotalListMismatches { get; private set; }
    public int TotalTargetedResyncs { get; private set; }
    public bool IsDesynced => _desynced;

    public long TotalCoalescedRecords { get; private set; }
    public long TotalOwedSent { get; private set; }
    public int PeersBehind { get; private set; }
    public long WorstPeerBacklog { get; private set; }
    public int WorstPeerOwed { get; private set; }

    // for the Network debug tab. ConcurrentQueue.Count is safe from any thread, the plain Queue count is a racy read
    // so display only
    public int MessagesToProcessCount => _messagesToProcess.Count;
    public int MessagesToTransmitCount => _messagesToTransmit.Count;
    public int IncomingRawCount => _rawInMessages.Count;
    public int PendingStreamCount => _pendingStreamMessages.Count;

    private StreamInterest? _interest;
    private StreamInterest Interest => _interest ??= new StreamInterest(World);
    public long StreamTargetsSkipped => _interest?.Skipped ?? 0;
    public long StreamTargetsPassed => _interest?.Passed ?? 0;
    public long StreamBytesSent => _interest?.SentBytes ?? 0;
    public long StreamBytesSkipped => _interest?.SkippedBytes ?? 0;
    public int PendingDeltaCount => _pendingDeltaBatches.Count;
    public long PendingDeltaBytes => _pendingDeltaBytes;

    public Session Session { get; private set; }
    public World World => (Session?.World) ?? null!;

    // Hz, from WorldSettings.NetworkTickRate, host-only. volatile cos the sync loop reads it off-thread before the lock -xlinka
    private volatile int _syncRate = WorldSettings.DefaultTickRate;
    private const double MessageDrainBudgetMs = 8.0;
    private const int MessageDrainMinBite = 4;

    // an avatar lands as delta batches of hundreds of records and four of those under the lock hold it ~36 ms
    // with the world update stuck waiting, bloody awful. a batch this big checks the clock like a full batch does -xlinka
    private const int HeavyBatchRecords = 64;
    private const int HeavyBatchBytes = 16 * 1024;

    private static bool Heavy(SyncMessage message)
        => message is BinaryMessageBatch batch && (batch.DataRecordCount >= HeavyBatchRecords || batch.PayloadByteSize >= HeavyBatchBytes);

    // validation, apply and relay go in slices without reordering records
    // each applied slice relays under its own number before host changes, the origin gets an empty numbered delta
    // and only the last part confirms
    // startups, changes and actions hold till the whole batch is in on every peer - xlinka
    private sealed class SlicedApply
    {
        public readonly DeltaBatch Batch;
        public readonly SyncController.ValidationPass Validation = new();
        public bool Validated;
        public int Next;
        public int Remaining;
        public int PassRemaining;
        public int Passes;
        public bool PartSent;
        public readonly List<int> Taken = new();
        public readonly List<RefID> Conflicting = new();

        // which call of StepSlicedApply this is and the calls the up-front judging ran in. a record judged in an earlier
        // call than the one applying it gets judged again first since the world ran in between
        public int Steps;
        public int JudgingFrom;
        public int JudgingTo;
        public int[]? JudgedIn;
        public readonly List<ValidationGroup.Rule> Rules = new();

        public bool JudgedThisStep(int i)
        {
            int judged = JudgedIn![i];
            if (judged == 0 && JudgingFrom == JudgingTo)
                judged = JudgingTo;
            return judged == Steps;
        }

        public SlicedApply(DeltaBatch batch) => Batch = batch;
    }

    // bound dependency retry passes because adversarial ordering can otherwise cost records squared
    // after the pass limit, remaining records count as never created - xlinka
    internal static int MostApplyPasses = 32;

    public int MostPassesSeen { get; private set; }
    public long RecordsRefusedOnRejudge { get; private set; }

    private const double ApplySliceBudgetMs = 3.0;
    private static readonly long ApplySliceTicks = (long)(ApplySliceBudgetMs * System.Diagnostics.Stopwatch.Frequency / 1000.0);
    private static readonly long DrainBudgetTicks = (long)(MessageDrainBudgetMs * System.Diagnostics.Stopwatch.Frequency / 1000.0);
    // a peer still waiting for the last part this long lets go of what it held rather than keep it for good
    private const int PartHoldMaxCycles = 900;

    private SlicedApply? _sliced;
    private long _sliceUntil = long.MaxValue;
    private HeldReactions? _held;
    private bool _heldForParts;

    public int SyncRate => _syncRate;

    internal void SetSyncRate(int rate)
    {
        _syncRate = System.Math.Clamp(rate, WorldSettings.MinTickRate, WorldSettings.MaxTickRate);
    }

    public SessionSyncManager(Session session)
    {
        Session = session;
    }

    public void Start()
    {
        if (_syncThread != null)
            throw new InvalidOperationException("Sync threads already started");

        int configured = World?.RootSlot?.GetComponent<WorldSettings>()?.NetworkTickRate.Value ?? 0;
        if (configured > 0)
            SetSyncRate(configured);

        _running = true;

        _decodeThread = new Thread(DecodeLoop)
        {
            Name = "SessionDecodeThread",
            IsBackground = true,
            Priority = ThreadPriority.AboveNormal
        };

        _encodeThread = new Thread(EncodeLoop)
        {
            Name = "SessionEncodeThread",
            IsBackground = true,
            Priority = ThreadPriority.AboveNormal
        };

        _bulkEncodeThread = new Thread(BulkEncodeLoop)
        {
            Name = "SessionBulkEncodeThread",
            IsBackground = true
        };

        _syncThread = new Thread(SyncLoop)
        {
            Name = "SessionSyncThread",
            IsBackground = true,
            Priority = ThreadPriority.AboveNormal
        };

        _decodeThread.Start();
        _encodeThread.Start();
        _bulkEncodeThread.Start();
        _syncThread.Start();
        Session?.Connections?.TakeEarlyMessages(this);

        // BOUNDED wait for the sync thread init, a stuck sync thread mustnt ever block the join handshake for good
        // SyncLoop sets it almost at once, 10 s is just a safety net -xlinka
        if (!_syncThreadInitEvent.WaitOne(10000))
        {
            LumoraLogger.Error("[Sync] SessionSyncManager: sync thread did not initialize within 10s - join may fail");
        }

        LumoraLogger.Debug("[Sync] SessionSyncManager: All threads started");
    }

    // main thread, after World.Update(). lets the sync thread past the refresh wait
    public void SignalRefreshFinished()
    {
        _refreshFinished.Set();
    }

    // sync thread parks on this while the main thread runs World.Update()
    public ManualResetEvent ProcessingStopped => _lastProcessingStopped;

    public WaitHandle RefreshFinished => _refreshFinished;

    public void StopProcessing()
    {
        _syncThreadEvent.Set();
    }

    public void QueueRawIncoming(RawInMessage message)
    {
        _rawInMessages.Enqueue(message);
        _decodeThreadEvent.Set();
    }

    public void EnqueueForTransmission(SyncMessage message)
    {
        if (message.Bulk)
        {
            _bulkToTransmit.Enqueue(message);
            _bulkEncodeThreadEvent.Set();
            return;
        }
        if (message is StreamRelayBatch && VoiceLane.On)
            _streamsToTransmit.Enqueue(message);
        else
            _messagesToTransmit.Enqueue(message);
        _encodeThreadEvent.Set();
    }

    // encode thread, streams first
    private bool NextToEncode(out SyncMessage message)
        => _streamsToTransmit.TryDequeue(out message!) || _messagesToTransmit.TryDequeue(out message!);

    private void EnqueueForProcessing(SyncMessage message)
    {
        _messagesToProcess.Enqueue(message);
        _syncThreadEvent.Set();
    }

    public void QueueUserForInitialization(User user)
    {
        LumoraLogger.Debug($"[Sync] QueueUserForInitialization: Queuing user '{user.UserName.Value}' (RefID: {user.ReferenceID})");
        // no live fan-out to this user until its full state is on the wire, re-enabled when init finishes
        // the flag defaults false, a re-init of an existing user needs the reset -xlinka
        user.StopTransmittingStreamData();
        lock (_newUsersLock)
        {
            _newUsersToInitialize.Add(user);
            LumoraLogger.Debug($"[Sync] QueueUserForInitialization: Queue now has {_newUsersToInitialize.Count} users");
        }
    }

    // DECODE THREAD

    // not tiered, a never-returning loop gets swapped mid-run and the fucking JIT runs right here
    // for SyncLoop thats inside the stream fan-out with the data model lock held -xlinka
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void DecodeLoop()
    {
        LumoraLogger.Debug("[Sync] DecodeLoop started");

        while (_running && !_isDisposed)
        {
            _decodeThreadEvent.WaitOne();

            if (_isDisposed) break;

            while (_rawInMessages.TryDequeue(out var rawMessage))
            {
                try
                {
                    var syncMessage = SyncMessage.Decode(rawMessage);

                    switch (syncMessage)
                    {
                        case DeltaBatch: TotalReceivedDeltas++; break;
                        case FullBatch: TotalReceivedFulls++; break;
                        case StreamMessage: TotalReceivedStreams++; break;
                        case StreamBundle: TotalReceivedStreams++; break;
                        case RawFrameMessage: TotalReceivedRawFrames++; break;
                    }

                    if (World?.IsAuthority == true && rawMessage.Sender != null
                        && Session?.Connections?.TryGetUser(rawMessage.Sender, out var from) == true)
                        from.CountReceived(syncMessage);

                    // raw frames skip the world too, a screen cast piece waiting on the sync loop waits a whole world
                    // frame here and again at every viewer
                    if (syncMessage is RawFrameMessage rawFrame)
                    {
                        RouteRawFrame(rawFrame);
                        rawFrame.Dispose();
                        continue;
                    }

                    // file chunks and acks skip the world, waiting on its frame ties throughput to rendering and file
                    // I/O to its lock -xlinka
                    if (syncMessage is ControlMessage { IsAssetTransfer: true } assetMessage)
                    {
                        if (Session?.AssetTransferer is { } transferer)
                            transferer.EnqueueMessage(assetMessage);
                        else
                            assetMessage.Dispose();
                    }
                    else if (syncMessage is StreamMessage or StreamBundle)
                    {
                        EnqueueStream(syncMessage);
                    }
                    else
                    {
                        EnqueueForProcessing(syncMessage);
                    }
                }
                catch (Exception ex)
                {
                    LumoraLogger.Error($"[Sync] DecodeLoop: Exception decoding message: {ex.Message}");
                }
                finally
                {
                    // every decoder copies what it keeps, so a lent array goes back as soon as its message is read
                    rawMessage.Release();
                }
            }
        }

        LumoraLogger.Debug("[Sync] DecodeLoop stopped");
    }

    // ENCODE THREAD

    private const int MaxKeptEncodeBytes = 256 * 1024;
    private MemoryStream _encodeStream = new();
    private BinaryWriter? _encodeWriter;
    private byte[]? _compressBuffer;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void EncodeLoop()
    {
        LumoraLogger.Debug("[Sync] EncodeLoop started");

        while (_running && !_isDisposed)
        {
            _encodeThreadEvent.WaitOne();

            if (_isDisposed) break;

            while (NextToEncode(out var message))
            {
                if (message is StreamRelayBatch relay)
                {
                    SendRelay(relay);
                    continue;
                }
                if (message.Targets.Count == 0)
                {
                    message.Dispose();
                    continue;
                }

                try
                {
                    switch (message)
                    {
                        case DeltaBatch: TotalSentDeltas++; break;
                        case FullBatch: TotalSentFulls++; break;
                        case StreamMessage: TotalSentStreams++; break;
                        case RawFrameMessage: TotalSentRawFrames++; break;
                    }

                    // this threads own stream and buffer, every link copies what its handed before the next message
                    // gets written -xlinka
                    var encodeWriter = _encodeWriter ??= new BinaryWriter(_encodeStream);
                    int length = message.EncodeInto(_encodeStream, encodeWriter);
                    var encoded = _encodeStream.GetBuffer();
                    int threshold = message.CompressionThreshold;
                    if (threshold > 0 && length >= threshold)
                        encoded = SyncFrameCodec.WrapCompressed(encoded, ref length, ref _compressBuffer);
                    Session.Connections.Broadcast(encoded, length, message.Targets, message.Reliable, message.Background, message.Bulk, message.Media);
                    // don't keep a full-state sized buffer around for the next pose
                    if (_encodeStream.Capacity > MaxKeptEncodeBytes)
                    {
                        _encodeStream = new MemoryStream();
                        _encodeWriter = null;
                    }
                    if (_compressBuffer != null && _compressBuffer.Length > MaxKeptEncodeBytes)
                        _compressBuffer = null;
                }
                catch (Exception ex)
                {
                    LumoraLogger.Error($"[Sync] EncodeLoop: Exception encoding message: {ex.Message}");
                }
                finally
                {
                    message.Dispose();
                }
            }
        }

        LumoraLogger.Debug("[Sync] EncodeLoop stopped");
    }

    private MemoryStream _bulkStream = new();
    private BinaryWriter? _bulkWriter;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void BulkEncodeLoop()
    {
        while (_running && !_isDisposed)
        {
            _bulkEncodeThreadEvent.WaitOne();
            if (_isDisposed) break;
            while (_bulkToTransmit.TryDequeue(out var message))
            {
                try
                {
                    if (message.Targets.Count == 0)
                        continue;
                    var writer = _bulkWriter ??= new BinaryWriter(_bulkStream);
                    int length = message.EncodeInto(_bulkStream, writer);
                    Session.Connections.Broadcast(_bulkStream.GetBuffer(), length, message.Targets, message.Reliable, message.Background, message.Bulk);
                }
                catch (Exception ex)
                {
                    LumoraLogger.Error($"[Sync] BulkEncodeLoop: Exception encoding message: {ex.Message}");
                }
                finally
                {
                    message.Dispose();
                }
            }
        }
        while (_bulkToTransmit.TryDequeue(out var left))
            left.Dispose();
    }

    // SYNC THREAD

    // a heavy avatar lands as one batch applied in one go under the data-model lock, and every component type in it
    // this machine never made got its first-use compile in there while the world waited, a quarter second and more.
    // each queued batch is read once here before the lock: the types it names get readied and nothing else, no record
    // decoded, nothing made in the world, the apply below runs as it always has -xlinka
    private readonly HashSet<Type> _arrivingTypes = new();

    private void WarmQueuedTypes()
    {
        foreach (var message in _messagesToProcess)
        {
            if (message is not BinaryMessageBatch batch || batch is not (DeltaBatch or FullBatch) || batch.TypesWarmed)
                continue;
            batch.TypesWarmed = true;
            _arrivingTypes.Clear();
            try
            {
                BatchTypeNames.Collect(batch.Payload, _arrivingTypes);
                foreach (var type in _arrivingTypes)
                    WorkerInitializer.WarmArriving(type);
            }
            catch (Exception ex)
            {
                // the apply readies whatever is left, as it always did
                LumoraLogger.Debug($"[Sync] readying a batch's component types stopped early: {ex.Message}");
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void SyncLoop()
    {
        LumoraLogger.Debug("[Sync] SyncLoop started");

        var controlMessagesToProcess = new List<ControlMessage>();
        ulong lastDeltaSyncTime = 0;

        _syncThreadInitEvent.Set();

        while (_running && !_isDisposed)
        {
            bool lockHeld = false;
            try
            {
                DEBUG_SyncLoopStage = SyncLoopStage.WaitingForSyncThreadEvent;

                PruneStreamCandidates();
                if (_messagesToProcess.IsEmpty)
                {
                    _syncThreadEvent.WaitOne(1000 / SyncRate);
                }

                if (_isDisposed) break;

                WarmQueuedTypes();

                if (!TakeDataModelLock())
                    break;
                lockHeld = true;

                DEBUG_SyncLoopStage = SyncLoopStage.RunningMessageProcessing;
                ForgetClosedLinks();
                SweepStreamOwners();

                // deferred messages stay at the front until StateVersion advances
                // bound draining and release the model lock between chunks so world updates can run - xlinka
                long drainStart = System.Diagnostics.Stopwatch.GetTimestamp();
                double drainTicksToMs = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                int drained = 0;

                while (_messagesToProcess.TryPeek(out var message))
                {
                    ProcessingSyncMessage = message;
                    // read before applying, a processed batch may already be released
                    bool heavy = Heavy(message);
                    // a heavy batch gets this cycle's slice and no more, false from it below means it carries on next cycle
                    _sliceUntil = System.Math.Min(drainStart + DrainBudgetTicks, System.Diagnostics.Stopwatch.GetTimestamp() + ApplySliceTicks);

                    bool taken;
                    try
                    {
                        taken = ProcessMessage(message, lastDeltaSyncTime, controlMessagesToProcess);
                    }
                    catch (Exception ex)
                    {
                        // left at the front a message that throws gets retried every cycle for good and nothing after
                        // it ever runs
                        // one old-style stream frame from a guest buggers the lot so it goes, once -xlinka
                        DropThrown(message, ex);
                        taken = true;
                    }

                    if (!taken)
                    {
                        // deferred, leave it at the front and stop draining. any other `return false` in
                        // ProcessMessage stalls the bloody drain here
                        ProcessingSyncMessage = null!;
                        break;
                    }

                    ProcessingSyncMessage = null!;
                    TotalProcessedMessages++;

                    _messagesToProcess.TryDequeue(out var dequeued);
                    if (!ReferenceEquals(message, dequeued))
                    {
                        // only this thread dequeues the front. a changed front means something is racing the queue
                        // and peek/process is fucked, fail loud -xlinka
                        throw new InvalidOperationException("Something outside the sync loop changed the head of the message queue");
                    }

                    // minimum bite, no clock read per small delta and progress even if one message is over budget
                    // full batches check the clock at once so one slice a cycle -xlinka
                    drained++;
                    if (drained < MessageDrainMinBite && message is not FullBatch && !heavy)
                        continue;
                    if ((System.Diagnostics.Stopwatch.GetTimestamp() - drainStart) * drainTicksToMs >= MessageDrainBudgetMs)
                        break;
                }

                DEBUG_SyncLoopStage = SyncLoopStage.ExitedMessageProcessing;

                // what the drain relayed leaves now, one bundle per receiver, not at the end of the cycle
                FlushRelay();

                // backlog replay, bounded per cycle. never discards to make room
                // a queued delta only dies to a tagged full batch superseding it or the byte ceiling blowing the
                // whole backlog away
                DrainPendingDeltas(PendingDeltaDrainChunk);
                ExpireStaleElementResyncs();

                ProcessPendingRecords();

                // every tick not just with records pending, ProcessPendingRecords early-returns when empty and a
                // joiner would hang -xlinka
                TryEnterRunningWhenComplete();

                TimeOutPartHold();

                // release loading before dropping the lock except while initial state or a batch still has pending records - xlinka
                if ((World.IsAuthority || _initialStateEndTick.HasValue) && _held == null)
                    World.SyncController.ReleaseHeldLoading(IsPendingTarget);

                if (World.IsAuthority)
                {
                    World.IncrementStateVersion();
                }

                World.HookManager?.DataModelUnlock();
                lockHeld = false;
                _lastProcessingStopped.Set();

                DEBUG_SyncLoopStage = SyncLoopStage.ProcessingStopped;

                // a world that isnt running never signals, its Update returns at the first line
                // waiting anyway burns the full second every cycle of a join, challenge, grant, then again behind the
                // world state, absolute pain -xlinka
                if (World.State == World.WorldState.Running && !WaitForRefresh())
                {
                    if (_newUsersToInitialize.Count > 0)
                    {
                        LumoraLogger.Warn("[Sync] SyncLoop: Timeout waiting for world refresh, continuing anyway");
                    }
                }

                if (_isDisposed) break;

                _lastProcessingStopped.Reset();
                _refreshFinished.Reset();

                DEBUG_SyncLoopStage = SyncLoopStage.ContinuingAfterRefreshFinished;

                if (!TakeDataModelLock())
                    break;
                lockHeld = true;

                DEBUG_SyncLoopStage = SyncLoopStage.GeneratingDeltaBatch;

                // null on an idle tick, nothing dirty so no batch. host alone skips sorting and encoding poses under
                // the
                // data model lock for a batch that just gets binned
                bool anyReceiver = !World.IsAuthority
                    || Session.Connections.ConnectionCount > 0 || _sends.Count > 0 || _queuedSends.Count > 0;
                if (World.IsAuthority)
                    UpdateBacklogs();
                World.SyncController.DropFieldDeltas = !anyReceiver;
                var deltaBatch = World.SyncController.CollectDeltaMessages(anyReceiver);
                LastGeneratedDeltaChanges = deltaBatch?.DataRecordCount ?? 0;

                if (deltaBatch != null && deltaBatch.DataRecordCount > 0)
                {
                    // stamped on the clock our stream samples carry, so a body sample from before a
                    // write here gets refused over it
                    deltaBatch.SetSenderTime(World.TotalTime);
                    if (World.IsAuthority)
                    {
                        deltaBatch.WriterByte = World.LocalUser?.ReferenceID.GetUserByte() ?? RefIDConstants.RESERVED_BYTE;
                        AddAuthorityFanoutTargets(deltaBatch);
                    }
                    else
                    {
                        var hostConnection = Session.Connections.HostConnection;
                        if (hostConnection != null)
                        {
                            deltaBatch.Targets.Add(hostConnection);
                        }
                    }

                    // a joiner mid slice-send gets this numbered batch too
                    bool toJoiners = World.IsAuthority && JoinersListening;
                    if (deltaBatch.Targets.Count > 0 || toJoiners)
                    {
                        if (!World.IsAuthority)
                        {
                            var confirmTime = deltaBatch.SenderSyncTick;
                            if (!_changesToConfirm.TryGetValue(confirmTime, out var ids))
                            {
                                ids = new HashSet<RefID>();
                                _changesToConfirm[confirmTime] = ids;
                            }

                            for (int i = 0; i < deltaBatch.DataRecordCount; i++)
                            {
                                ids.Add(deltaBatch.GetDataRecord(i).TargetID);
                            }
                        }

                        deltaBatch.LinkSequence = NextOutSequence();
                        if (toJoiners)
                            ShareWithJoiners(deltaBatch);
                        EnqueueDelta(deltaBatch);
                    }
                    else
                    {
                        deltaBatch.Dispose();
                    }
                }
                else
                {
                    deltaBatch?.Dispose();
                }

                // joiners next slice, right after the deltas in the same hold before anything else this cycle changes the world
                if (World.IsAuthority)
                {
                    SendFullStateSlices();
                    CarryOwed();
                }

                DEBUG_SyncLoopStage = SyncLoopStage.GeneratingCorrections;

                if (World.IsAuthority)
                {
                    var released = _releasedDrivesScratch;
                    released.Clear();
                    World.LinkManager?.GetReleasedDrives(released);

                    if (released.Count > 0 && anyReceiver)
                    {
                        // joiner mid-send skips this batch, what it holds rides the next delta in order and the rest
                        // comes in a later slice -xlinka
                        if (JoinersListening)
                        {
                            foreach (var element in released)
                            {
                                if (AnySendHolds(element.ReferenceID))
                                    element.InvalidateSyncElement();
                            }
                        }

                        // partial full batch so LinkSequence stays 0, repairs its records without moving a peers
                        // cursor past deltas in flight
                        var corrections = World.SyncController.EncodeFullBatch(released);

                        AddAuthorityFanoutTargets(corrections);

                        if (corrections.Targets.Count > 0)
                        {
                            TotalCorrections += released.Count;
                            EnqueueForTransmission(corrections);
                        }
                        else
                        {
                            corrections.Dispose();
                        }
                    }
                }

                DEBUG_SyncLoopStage = SyncLoopStage.EncodingStreams;

                if (World.State == World.WorldState.Running)
                {
                    var streams = _streamsScratch;
                    streams.Clear();
                    World.SyncController.GatherStreams(streams);

                    int sentCount = 0;
                    foreach (var stream in streams)
                    {
                        if (!World.IsAuthority && World.LocalUser is { } self && !Interest.OwnDue(self, stream.StreamGroup, stream.StreamTime))
                        {
                            stream.Dispose();
                            continue;
                        }
                        AddStreamTargets(stream, excludeSender: false);
                        if (World.IsAuthority && World.LocalUser is { } host)
                            Interest.ThinTargets(stream, host, Session.Connections, LinkBehindTest);
                        if (stream.Targets.Count > 0)
                        {
                            QueueRelay(stream);
                            sentCount++;
                        }
                        stream.Dispose();
                    }
                    // a guests groups go to the host in one send, the hosts own in one per receiver
                    FlushRelay();
                    NoteLockedGather();

                    // stream send summary every 60 ticks, ~1s at 60 fps
                    if (streams.Count > 0 && World.SyncTick % 60 == 0)
                    {
                        LumoraLogger.Debug($"[Sync] [Stream] Gathered {streams.Count} messages, sent {sentCount} (LocalUser streams: {World.LocalUser?.StreamCount ?? 0})");
                    }
                }

                DEBUG_SyncLoopStage = SyncLoopStage.FinishingSyncCycle;

                World.LocalUser?.ClearJustAddedStreams();

                lastDeltaSyncTime = World.StateVersion;
                World.IncrementSyncTick();

                DEBUG_SyncLoopStage = SyncLoopStage.ProcessingControlMessages;

                foreach (var controlMessage in controlMessagesToProcess)
                {
                    ProcessControlMessage(controlMessage);
                    controlMessage.Dispose();
                }
                controlMessagesToProcess.Clear();

                SendClockProbe();
                SendPendingResyncRequests();
                PruneStaleChangeConfirmations();

                // OnFullStateReceived can hold Running back waiting for the local user so pump the join every cycle
                // cheap and idempotent -xlinka
                World.PumpJoinProgress();

                DEBUG_SyncLoopStage = SyncLoopStage.InitializingNewUsers;

                if (World.IsAuthority)
                {
                    List<User> usersToInit = null!;
                    lock (_newUsersLock)
                    {
                        if (_newUsersToInitialize.Count > 0)
                        {
                            usersToInit = new List<User>(_newUsersToInitialize);
                            _newUsersToInitialize.Clear();
                        }
                    }

                    if (usersToInit != null && usersToInit.Count > 0)
                    {
                        LumoraLogger.Debug($"[Sync] Stage 8: {usersToInit.Count} new user(s) queued for the world in slices");
                        _queuedSends.Enqueue(new FullStateSend(usersToInit));
                    }
                }

                DEBUG_SyncLoopStage = SyncLoopStage.Finished;
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"[Sync] SyncLoop: Exception: {ex.Message}\n{ex.StackTrace}");
                // the world can be gone by now on teardown, a throw out of here kills the process -xlinka
                if (World?.HookManager?.Lock == HookManager.LockOwner.DataModel)
                {
                    World?.HookManager?.DataModelUnlock();
                }
            }
            finally
            {
                if (lockHeld)
                {
                    World?.HookManager?.DataModelUnlock();
                }
            }
        }

        LumoraLogger.Debug("[Sync] SyncLoop stopped");
    }

    private bool ProcessMessage(SyncMessage msg, ulong lastDeltaSyncTime, List<ControlMessage> controlMessagesToProcess)
    {
        MarkStreamConsumed(msg);
        try
        {
            // a batch begun in an earlier cycle carries on where it stopped, already sequenced and judged back then
            if (_sliced != null && ReferenceEquals(_sliced.Batch, msg))
            {
                // sender left half way, what's in stays and nothing more of theirs is applied, same as their later messages
                if (World.IsAuthority && !Session.Connections.TryGetUser(msg.Sender, out _))
                {
                    CutSlicedApplyShort();
                    return true;
                }
                return StepSlicedApply();
            }

            if (msg is not ControlMessage)
            {
                if (World.IsAuthority)
                {
                    if (!Session.Connections.TryGetUser(msg.Sender, out var user))
                    {
                        msg.Dispose();
                        return true;
                    }
                    msg.LinkSenderUser(user);
                }
            }

            switch (msg)
            {
                case DeltaBatch deltaBatch:
                    if (World.State != World.WorldState.Running)
                    {
                        EnqueuePendingDelta(deltaBatch, $"world state {World.State}");
                        break;
                    }

                    // authority defers a delta whose sender is at-or-ahead of our state at the last sync-cycle boundary. false keeps
                    // it at the queue front, next cycle validates against newer state. false otherwise only for a batch taking cycles -xlinka
                    if (World.IsAuthority && deltaBatch.SenderStateVersion >= lastDeltaSyncTime)
                    {
                        return false;
                    }

                    if (!World.IsAuthority && !_acceptDeltas)
                    {
                        EnqueuePendingDelta(deltaBatch, "JoinStartDelta not received yet");
                        break;
                    }

                    if (!World.IsAuthority && _desynced)
                    {
                        // gap before this batch, queue it in arrival order. the tagged full batch sets which of the
                        // backlog still gets replayed
                        EnqueuePendingDelta(deltaBatch, "awaiting full-state resync");
                        break;
                    }

                    // applied in one go, heavy or not. sliced and the world runs on half a batch, a right mess, a
                    // body reads bones
                    // that arent placed yet and keeps that pose and everything queued behind waits -xlinka
                    if (!ApplySequencedDelta(deltaBatch, mayTakeCycles: false))
                        return false;
                    break;

                case FullBatch fullBatch:
                    // authority only, a peers copy skips validation and a confirmations full decode throws on the
                    // authority
                    // before the message leaves the queue, parking this loop for good -xlinka
                    if (World.IsAuthority)
                    {
                        fullBatch.Dispose();
                        break;
                    }

                    if (World.InitState == World.InitializationState.InitializingDataModel)
                    {
                        TrackFullBatchProgress(fullBatch);
                    }

                    ApplyDataRecords(fullBatch);

                    World.SetStateVersion(fullBatch.SenderStateVersion);
                    NoteFullStateApplied(fullBatch);
                    // Running only on JoinStartDelta, not here, or we start before deltas are allowed

                    fullBatch.Dispose();
                    break;

                case ConfirmationMessage confirmation:
                    if (World.IsAuthority)
                    {
                        confirmation.Dispose();
                        break;
                    }

                    NoteLinkSequence(confirmation);

                    // isolate correction failures per element or one bad record retries the entire message forever - xlinka
                    for (int i = 0; i < confirmation.DataRecordCount; i++)
                    {
                        try
                        {
                            World.SyncController.DecodeCorrection(i, confirmation);
                        }
                        catch (Exception ex)
                        {
                            LumoraLogger.Warn($"[Sync] Correction for {confirmation.GetDataRecord(i).TargetID} could not be applied - {ex.Message}");
                        }
                    }

                    if (_changesToConfirm.TryGetValue(confirmation.ConfirmTime, out var confirmedIds))
                    {
                        World.SyncController.ApplyConfirmations(confirmedIds, confirmation.ConfirmTime);

                        foreach (var id in confirmedIds)
                        {
                            World.ReferenceController?.DeleteFromTrash(id);
                        }

                        _changesToConfirm.Remove(confirmation.ConfirmTime);
                    }
                    else
                    {
                        LumoraLogger.Debug($"[Sync] Confirmation received for unknown tick {confirmation.ConfirmTime}");
                    }

                    World.SetStateVersion(confirmation.SenderStateVersion);

                    confirmation.Dispose();
                    break;

                case StreamBundle bundle:
                    foreach (var block in bundle.Blocks)
                    {
                        block.Sender = bundle.Sender;
                        block.Arrived = bundle.Arrived;
                        block.SenderStateVersion = bundle.SenderStateVersion;
                        block.SenderSyncTick = bundle.SenderSyncTick;
                        ProcessStreamBlock(block);
                    }
                    bundle.Blocks.Clear();
                    bundle.Dispose();
                    break;

                case StreamMessage streamMessage:
                    ProcessStreamBlock(streamMessage);
                    break;

                case RawFrameMessage rawFrame:
                    RouteRawFrame(rawFrame);
                    rawFrame.Dispose();
                    break;

                case ControlMessage controlMessage:
                    controlMessagesToProcess.Add(controlMessage);
                    break;

                default:
                    LumoraLogger.Warn($"[Sync] Unknown message type: {msg.GetType()}");
                    msg.Dispose();
                    break;
            }

            return true;
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"[Sync] ProcessMessage: Exception: {ex.Message}");
            throw;
        }
    }

    // MESSAGES THAT THROW
    // dropped, each logged once with who sent it and counted per sender. a guest whose messages keep throwing gets
    // disconnected, an honest build sends none and each one is a full pass of work for nothing -xlinka
    private const int MostThrowsPerSender = 5;
    private readonly Dictionary<IConnection, int> _throwsBySender = new();

    public int TotalDroppedThrown { get; private set; }

    private void DropThrown(SyncMessage message, Exception ex)
    {
        TotalDroppedThrown++;
        var sender = message.Sender;
        int count = 1;
        if (sender != null)
        {
            _throwsBySender.TryGetValue(sender, out count);
            _throwsBySender[sender] = ++count;
        }
        LumoraLogger.Error($"[Sync] Dropped a {message.GetType().Name} from {LinkName(sender)} that could not be processed ({count} from them): {ex}");

        // a batch going in over several cycles stops with it
        if (_sliced != null && ReferenceEquals(_sliced.Batch, message))
        {
            _sliced = null;
            if (!_heldForParts)
                ReleaseHeld();
        }
        try { message.Dispose(); } catch { /* it threw once already */ }

        if (World.IsAuthority && sender != null && count >= MostThrowsPerSender
            && Session.Connections.TryGetUser(sender, out var user) && user != null)
        {
            _throwsBySender.Remove(sender);
            Session.Connections.DisconnectUser(user, $"sent {count} messages that could not be processed");
        }
    }

    // LINK SEQUENCING

    // sync thread only
    private ulong NextOutSequence() => ++_outSequence;

    private LinkSequenceState? GetLinkState(IConnection? connection)
    {
        if (connection == null)
        {
            return null;
        }

        lock (_linkLock)
        {
            if (!_linkSequences.TryGetValue(connection, out var state))
            {
                state = new LinkSequenceState();
                _linkSequences[connection] = state;
            }
            return state;
        }
    }

    private static string LinkName(IConnection? connection) => connection?.Identifier ?? "<no sender>";

    // drop the links cursor on close so a reconnect never resumes a delta run across the gap
    // a fresh IConnection gets a fresh cursor, only the tagged full batch the host sends on join sets it -xlinka
    public void OnConnectionClosed(IConnection connection)
    {
        if (connection == null)
        {
            return;
        }

        lock (_linkLock)
        {
            _linkSequences.Remove(connection);
            _backlogs.Remove(connection);
        }
        _closedLinks.Enqueue(connection);
    }

    // next on the link applies, at or behind the cursor is ignored, further ahead means lost batches
    // false while a heavy batch is still going in with mayTakeCycles, the cursor already moved and the rest comes
    // over the next cycles
    private bool ApplySequencedDelta(DeltaBatch batch, bool mayTakeCycles = false)
    {
        var state = GetLinkState(batch.Sender);
        if (state == null)
            return ApplyDeltaBatch(batch, mayTakeCycles);

        if (state.AwaitingResync)
        {
            // authority, this peers deltas build on state it was told to discard so applying them brings the
            // divergence back
            batch.Dispose();
            return true;
        }

        switch (state.Classify(batch.LinkSequence))
        {
            case LinkSequenceVerdict.Apply:
                state.Advance(batch.LinkSequence);
                return ApplyDeltaBatch(batch, mayTakeCycles);

            case LinkSequenceVerdict.Unsequenced:
                return ApplyDeltaBatch(batch, mayTakeCycles);

            case LinkSequenceVerdict.Duplicate:
                TotalDuplicateDeltas++;
                state.DuplicatesSinceLog++;
                if (!state.LoggedDuplicate)
                {
                    state.LoggedDuplicate = true;
                    LumoraLogger.Warn($"[Sync] Duplicate delta on link {LinkName(batch.Sender)}: sequence {batch.LinkSequence} is at or behind cursor {state.LastApplied} - ignoring (further duplicates on this link are counted, not logged)");
                }
                batch.Dispose();
                return true;

            default:
                TriggerDesync(state, batch.Sender, batch.LinkSequence, "delta sequence gap");
                if (World.IsAuthority)
                {
                    batch.Dispose();
                }
                else
                {
                    EnqueuePendingDelta(batch, "delta sequence gap");
                }
                return true;
        }
    }

    private void TriggerDesync(LinkSequenceState state, IConnection? sender, ulong sequence, string reason)
    {
        TotalDesyncs++;
        ulong missing = state.MissingBefore(sequence);

        if (World.IsAuthority)
        {
            state.AwaitingResync = true;
            LumoraLogger.Error($"[Sync] DESYNC ({reason}): {missing} delta batch(es) lost from {LinkName(sender)} - cursor {state.LastApplied}, received {sequence}. Refusing its deltas and pushing full world state. Total desyncs {TotalDesyncs}, duplicates {TotalDuplicateDeltas}, list mismatches {TotalListMismatches}.");
            if (sender != null)
            {
                Session.Connections.TryGetUser(sender, out var user);
                SendFullWorldState(sender, user, reason);
            }
            return;
        }

        _desynced = true;
        LumoraLogger.Error($"[Sync] DESYNC ({reason}): {missing} delta batch(es) lost from {LinkName(sender)} - cursor {state.LastApplied}, received {sequence}. Holding {_pendingDeltaBatches.Count} queued batch(es) and requesting full world state. Total desyncs {TotalDesyncs}, duplicates {TotalDuplicateDeltas}, list mismatches {TotalListMismatches}.");
        RequestFullStateFromHost(reason);
    }

    // sequence but no ops, the confirmation for a relayed delta so the unechoed sender still sees an unbroken run -xlinka
    private void NoteLinkSequence(BinaryMessageBatch message)
    {
        var state = GetLinkState(message.Sender);
        if (state == null)
        {
            return;
        }

        switch (state.Classify(message.LinkSequence))
        {
            case LinkSequenceVerdict.Apply:
                state.Advance(message.LinkSequence);
                break;
            case LinkSequenceVerdict.Gap:
                TriggerDesync(state, message.Sender, message.LinkSequence, "confirmation sequence gap");
                break;
            case LinkSequenceVerdict.Duplicate:
                TotalDuplicateDeltas++;
                break;
        }
    }

    // full state on a client, cursor moves to its tag and everything queued at or below the tag is superseded
    private void NoteFullStateApplied(FullBatch fullBatch)
    {
        // sequence 0 = PARTIAL full batch for drive corrections or a single-element resync, only fixes the records it
        // carries
        // moving the cursor would drop in-flight deltas for other elements as duplicates -xlinka
        if (fullBatch.LinkSequence == 0)
        {
            return;
        }

        var state = GetLinkState(fullBatch.Sender);
        if (state == null)
        {
            return;
        }

        state.AcceptFull(fullBatch.LinkSequence);
        int discarded = DiscardSupersededPendingDeltas(state.LastApplied);

        // full state supersedes a host batch still arriving in parts, its last part may be among the ones just discarded
        if (_heldForParts && _sliced == null)
        {
            _heldForParts = false;
            ReleaseHeld();
        }

        if (_desynced)
        {
            _desynced = false;
            LumoraLogger.Log($"[Sync] Resynced from full world state at sequence {state.LastApplied}: {discarded} superseded batch(es) discarded, {_pendingDeltaBatches.Count} still to replay.");
        }
    }

    // stops at the first batch past the tag, the rest are newer than the snapshot and still replay in order
    private int DiscardSupersededPendingDeltas(ulong tag)
    {
        int discarded = 0;
        while (_pendingDeltaBatches.Count > 0)
        {
            var head = _pendingDeltaBatches.First!.Value;
            if (head.LinkSequence == 0 || head.LinkSequence > tag)
            {
                break;
            }

            _pendingDeltaBatches.RemoveFirst();
            _pendingDeltaBytes -= head.PayloadByteSize;
            head.Dispose();
            discarded++;
        }

        if (_pendingDeltaBytes < 0)
        {
            _pendingDeltaBytes = 0;
        }
        return discarded;
    }

    private void RequestFullStateFromHost(string reason)
    {
        if (World.IsAuthority)
        {
            return;
        }

        var host = Session.Connections.HostConnection;
        if (host == null)
        {
            return;
        }

        // one request per cooldown, delivery is reliable and one per gapped batch re-encodes the world dozens of bloody times
        if (_lastFullStateRequestTick != 0 && World.SyncTick - _lastFullStateRequestTick < (ulong)FullStateRequestCooldownTicks)
        {
            return;
        }
        _lastFullStateRequestTick = World.SyncTick;

        var request = new ControlMessage(ControlMessage.Message.RequestFullState);
        request.Targets.Add(host);
        EnqueueForTransmission(request);
        LumoraLogger.Warn($"[Sync] Requested full world state from host ({reason})");
    }

    // full batch TAGGED with the current sequence, consumes none so it goes to one peer with no gap in other peers runs
    private void SendFullWorldState(IConnection connection, User? user, string reason)
    {
        if (!World.IsAuthority || connection == null)
        {
            return;
        }

        DropFromSends(user);

        var fullBatch = World.SyncController.EncodeFullBatch();
        fullBatch.LinkSequence = _outSequence;
        fullBatch.Targets.Add(connection);
        EnqueueForTransmission(fullBatch);

        var startDeltaMessage = new ControlMessage(ControlMessage.Message.JoinStartDelta);
        startDeltaMessage.Targets.Add(connection);
        EnqueueForTransmission(startDeltaMessage);

        // this path skips the Stage-8 init queue so its the only place this users fan-out gate opens
        // miss it and the peer gets full state then nothing ever moves again, piss easy to break. full batch is
        // queued first so
        // live traffic still trails it -xlinka
        user?.StartTransmittingStreamData();

        LumoraLogger.Log($"[Sync] Sent full world state to {LinkName(connection)} ({reason}): {fullBatch.DataRecordCount} records tagged at sequence {fullBatch.LinkSequence}");
    }

    private void SendFullStateSlices()
    {
        while (_queuedSends.Count > 0)
            _sends.Add(_queuedSends.Dequeue());
        if (_sends.Count == 0)
            return;

        _readySends.Clear();
        int count = _sends.Count;
        for (int i = 0; i < count; i++)
        {
            var send = _sends[i];
            if (!CollectSendTargets(send))
            {
                LumoraLogger.Log($"[Sync] Join slices: nobody left to send to, dropped at {send.Place}");
                send.Finish();
                continue;
            }
            // link still holds the last slices so next slice goes later with current state. queued slices only go
            // stale, records a joiner already holds get every change
            if (send.Started && !ReadyAfterSplit(send))
                continue;
            _readySends.Add(send);
        }

        if (_readySends.Count > 0)
        {
            double budgetMs = System.Math.Max(MinSliceBudgetMs, SliceBudgetMs / _readySends.Count);
            foreach (var send in _readySends)
                SendFullStateSlice(send, budgetMs);
            _readySends.Clear();
        }
        _sends.RemoveAll(static send => send.Done);
    }

    // true when the send takes a slice now. while some of its joiners links are full it waits a few cycles as one,
    // then those split off with their own place in the snapshot and the rest carry on -xlinka
    private bool ReadyAfterSplit(FullStateSend send)
    {
        var links = _sendLinks;
        links.Clear();
        foreach (var user in send.Users)
        {
            if (Session.Connections.TryGetConnection(user, out var connection))
                links.Add((user, connection));
        }
        List<User>? full = null;
        int ready = 0;
        lock (_linkLock)
        {
            foreach (var (user, connection) in links)
            {
                if (_backlogs.TryGetValue(connection, out var backlog) && backlog.Full)
                    (full ??= new List<User>()).Add(user);
                else
                    ready++;
            }
        }
        links.Clear();
        if (full == null)
        {
            send.Waited = 0;
            return true;
        }
        if (++send.Waited < SplitAfterCycles || ready == 0)
            return false;
        send.Waited = 0;
        foreach (var user in full)
            send.Users.Remove(user);
        _sends.Add(send.SplitOff(full));
        LumoraLogger.Debug($"[Sync] Join slices: {full.Count} joiner(s) on a full link go on at their own pace from {send.Place}");
        return true;
    }

    private void SendFullStateSlice(FullStateSend send, double budgetMs)
    {
        if (!CollectSendTargets(send))
            return;

        if (!send.Started)
        {
            if (ChunkedJoin)
            {
                send.Walk = World.SyncController.WalkReplicated();
                // the replicated count at the tag, what the snapshot's length was
                send.Expected = send.Walk.Expected;
            }
            else
            {
                (send.Keys, send.Elements) = World.SyncController.SnapshotReplicated();
                send.Expected = send.Elements.Length;
            }
            // tag not a consumed number. the slices supersede every delta so far, the joiners cursor starts here
            // and its first live delta is the next number
            send.Tag = _outSequence;
            send.Started = true;
            LumoraLogger.Debug($"[Sync] Join slices: {send.Expected} records for {_sendTargets.Count} joiner(s) from sequence {send.Tag}");
        }

        var slice = new FullBatch(World.StateVersion, World.SyncTick) { ExpectedRecords = send.Expected };
        // only the first slice moves the joiner's cursor, the rest are partial
        if (!send.FirstOut)
        {
            slice.LinkSequence = send.Tag;
            send.FirstOut = true;
        }

        var elements = send.Elements;
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        long budget = (long)(budgetMs * System.Diagnostics.Stopwatch.Frequency / 1000.0);
        // components carry a type table index and joiners hold the table as it was when their record went out, slices
        // ago
        // anything registered since goes by name in this slice
        var workers = World.Workers;
        var typeTable = workers?.TypeTable;
        if (workers != null)
            workers.NameIndexesFrom = send.TypesHeld;
        // a cycle that threw mid encode leaves its cut slices here, they never go to the next send's joiners -xlinka
        _cutSlices.Clear();
        bool walked = false;
        try
        {
            if (send.Walk is { } walk)
            {
                int stepped = 0;
                while (true)
                {
                    if (!walk.Next(SyncController.Replicated, out _, out var element))
                    {
                        walked = true;
                        break;
                    }
                    send.Next++;
                    if (!element.IsDisposed)
                    {
                        World.SyncController.EncodeFullRecord(element, slice);
                        if (ReferenceEquals(element, typeTable))
                            workers!.NameIndexesFrom = send.TypesHeld = workers.TypeCount;
                    }
                    if ((++stepped & 15) == 0 && System.Diagnostics.Stopwatch.GetTimestamp() - started >= budget)
                        break;
                    if (slice.DataRecordCount >= SliceRecordCap || slice.PayloadByteSize >= SlicePayloadCap)
                    {
                        _cutSlices.Add(slice);
                        slice = new FullBatch(World.StateVersion, World.SyncTick) { ExpectedRecords = send.Expected };
                    }
                }
            }
            else
            {
                while (send.Next < elements.Length)
                {
                    var element = elements[send.Next++];
                    if (!element.IsDisposed)
                    {
                        World.SyncController.EncodeFullRecord(element, slice);
                        if (ReferenceEquals(element, typeTable))
                            workers!.NameIndexesFrom = send.TypesHeld = workers.TypeCount;
                    }
                    if ((send.Next & 15) == 0 && System.Diagnostics.Stopwatch.GetTimestamp() - started >= budget)
                        break;
                }
            }
        }
        finally
        {
            if (workers != null)
                workers.NameIndexesFrom = int.MaxValue;
        }

        foreach (var cut in _cutSlices)
        {
            cut.Targets.AddRange(_sendTargets);
            EnqueueForTransmission(cut);
        }
        _cutSlices.Clear();
        slice.Targets.AddRange(_sendTargets);
        EnqueueForTransmission(slice);

        if (send.Walk != null ? !walked : send.Next < elements.Length)
            return;

        // all slices sent. JoinStartDelta follows then the gate opens, live traffic only ever trails full state
        var startDeltaMessage = new ControlMessage(ControlMessage.Message.JoinStartDelta);
        foreach (var user in send.Users)
        {
            if (Session.Connections.TryGetConnection(user, out var connection))
            {
                startDeltaMessage.Targets.Add(connection);
                user.StartTransmittingStreamData();
            }
        }
        LumoraLogger.Debug($"[Sync] Join slices: all {send.Next} records sent, JoinStartDelta to {startDeltaMessage.Targets.Count} joiner(s)");
        EnqueueForTransmission(startDeltaMessage);
        send.Finish();
    }

    // every numbered message live peers got also goes to joiners under the same number, minus records for elements a
    // later slice carries
    // sent even when empty, a number the joiner never sees reads as a hole -xlinka
    private void ShareWithJoiners(DeltaBatch batch)
    {
        foreach (var send in _sends)
        {
            if (!send.Started || send.Done || !CollectSendTargets(send))
                continue;

            var copy = new DeltaBatch(batch.SenderStateVersion, batch.SenderSyncTick)
            {
                LinkSequence = batch.LinkSequence,
                WriterByte = batch.WriterByte,
                Part = batch.Part,
                SenderTime = batch.SenderTime
            };
            for (int i = 0; i < batch.DataRecordCount; i++)
            {
                if (send.Holds(batch.GetDataRecord(i).TargetID))
                    batch.CopyDataRecordTo(i, copy);
            }
            copy.Targets.AddRange(_sendTargets);
            EnqueueDelta(copy);
        }
    }

    private bool JoinersListening
    {
        get
        {
            foreach (var send in _sends)
            {
                if (send.Started && !send.Done)
                    return true;
            }
            return false;
        }
    }

    private bool AnySendHolds(RefID id)
    {
        foreach (var send in _sends)
        {
            if (send.Started && !send.Done && send.Holds(id))
                return true;
        }
        return false;
    }

    // fills _sendTargets with the send's joiners that are still connected
    private bool CollectSendTargets(FullStateSend send)
    {
        _sendTargets.Clear();
        foreach (var user in send.Users)
        {
            if (Session.Connections.TryGetConnection(user, out var connection))
                _sendTargets.Add(connection);
        }
        return _sendTargets.Count > 0;
    }

    private void DropFromSends(User? user)
    {
        if (user == null)
            return;
        foreach (var send in _sends)
            send.Users.Remove(user);
        foreach (var queued in _queuedSends)
            queued.Users.Remove(user);
    }

    // LINK PACING

    private void UpdateBacklogs()
    {
        var connections = Session.Connections.GetAllConnections();
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        int behind = 0;
        long worst = 0;
        int worstOwed = 0;
        PeerBacklog? worstPeer = null;
        IConnection? worstLink = null;
        foreach (var connection in connections)
        {
            if (!connection.IsOpen)
                continue;
            ulong sent = connection.SentBytes;
            long pending = connection.PendingSendBytes;
            lock (_linkLock)
            {
                if (!_backlogs.TryGetValue(connection, out var backlog))
                    _backlogs[connection] = backlog = new PeerBacklog();
                backlog.Update(sent, pending, now);
                if (backlog.Behind)
                    behind++;
                if (pending >= worst)
                {
                    worst = pending;
                    worstPeer = backlog;
                    worstLink = connection;
                }
                worstOwed = System.Math.Max(worstOwed, backlog.OwedCount);
            }
        }
        lock (_linkLock)
        {
            if (_backlogs.Count > connections.Count)
            {
                foreach (var gone in _backlogs.Keys.Where(c => !c.IsOpen || !connections.Contains(c)).ToList())
                    _backlogs.Remove(gone);
            }
        }
        PeersBehind = behind;
        WorstPeerBacklog = worst;
        WorstPeerOwed = worstOwed;

        if (worstPeer is { Behind: true } && now - _lastBacklogLog > 10 * System.Diagnostics.Stopwatch.Frequency)
        {
            _lastBacklogLog = now;
            LumoraLogger.Log($"[Sync] {LinkName(worstLink)} is behind: {worst / 1024} KB waiting (peak {worstPeer.PeakPending / 1024} KB), "
                + $"drains ~{worstPeer.DrainRate / 1024:0} KB/s, {worstPeer.OwedCount} values owed; {TotalCoalescedRecords} skipped for newer so far");
        }
    }

    private Func<IConnection, bool>? _isLinkBehind;
    private Func<IConnection, bool>? LinkBehindTest => PeersBehind > 0 ? _isLinkBehind ??= IsLinkBehind : null;

    private bool IsLinkBehind(IConnection link)
    {
        lock (_linkLock)
            return _backlogs.TryGetValue(link, out var backlog) && backlog.Behind;
    }

    private bool AnyLinkFull(List<IConnection> links)
    {
        lock (_linkLock)
        {
            foreach (var link in links)
            {
                if (_backlogs.TryGetValue(link, out var backlog) && backlog.Full)
                    return true;
            }
        }
        return false;
    }

    // a peer thats behind gets a copy under the same number minus values a newer delta will carry, those elements go
    // on its owed list
    // creations, removals, list ops and one-off edits still arrive in order -xlinka
    private void EnqueueDelta(DeltaBatch batch)
    {
        if (World.IsAuthority && PeersBehind > 0 && batch.Targets.Count > 0)
            SplitBehind(batch);
        if (batch.Targets.Count > 0)
            EnqueueForTransmission(batch);
        else
            batch.Dispose();
    }

    private void SplitBehind(DeltaBatch batch)
    {
        var behind = _behindScratch;
        behind.Clear();
        lock (_linkLock)
        {
            for (int i = batch.Targets.Count - 1; i >= 0; i--)
            {
                if (_backlogs.TryGetValue(batch.Targets[i], out var backlog) && backlog.Behind)
                {
                    behind.Add(batch.Targets[i]);
                    batch.Targets.RemoveAt(i);
                }
            }

            foreach (var target in behind)
            {
                var backlog = _backlogs[target];
                var copy = new DeltaBatch(batch.SenderStateVersion, batch.SenderSyncTick)
                {
                    LinkSequence = batch.LinkSequence,
                    WriterByte = batch.WriterByte,
                    Part = batch.Part,
                    SenderTime = batch.SenderTime
                };
                int skipped = 0;
                for (int i = 0; i < batch.DataRecordCount; i++)
                {
                    var record = batch.GetDataRecord(i);
                    if (record.Coalescable)
                    {
                        backlog.Owe(record.TargetID);
                        skipped++;
                    }
                    else
                    {
                        batch.CopyDataRecordTo(i, copy);
                    }
                }
                TotalCoalescedRecords += skipped;
                int ownBytes = copy.PayloadByteSize;
                AppendOwed(copy, backlog);
                // owed values have no single writer or time, so the writer byte goes reserved
                if (copy.PayloadByteSize != ownBytes)
                {
                    copy.WriterByte = RefIDConstants.RESERVED_BYTE;
                    copy.SenderTime = 0;
                }
                copy.Targets.Add(target);
                EnqueueForTransmission(copy);
            }
        }
    }

    // owed values ride a numbered delta so a joiner or backlog replay applies each in order, not under older values -xlinka
    private void AppendOwed(DeltaBatch copy, PeerBacklog backlog)
    {
        backlog.Served = true;
        if (backlog.OwedCount == 0 || backlog.CycleRoom <= 0)
            return;
        long budget = (long)(OwedFlushBudgetMs * System.Diagnostics.Stopwatch.Frequency / 1000.0);
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        int before = copy.PayloadByteSize;
        long limit = before + backlog.CycleRoom;
        int appended = 0;
        while (copy.PayloadByteSize < limit && backlog.TryTakeOwed(out var id))
        {
            if (!World.SyncController.TryGetElement(id, out var element) || element.IsDisposed
                || element.IsLocalElement || !element.IsValid || !element.DeltaIsCurrentValue)
                continue;
            var writer = copy.BeginNewDataRecord(id);
            try
            {
                element.EncodeFull(writer, copy, forFullBatch: true);
                copy.FinishDataRecord(id);
                appended++;
            }
            catch (Exception ex)
            {
                copy.CancelDataRecord();
                LumoraLogger.Debug($"[Sync] owed value {id} skipped: {ex.Message}");
            }
            if ((appended & 63) == 0 && System.Diagnostics.Stopwatch.GetTimestamp() - started > budget)
                break;
        }
        backlog.CycleRoom -= copy.PayloadByteSize - before;
        TotalOwedSent += appended;
    }

    // owed values with no numbered delta this cycle get a dedicated one
    // it takes the next number, so it goes to every peer, empty to peers caught up
    private void CarryOwed()
    {
        if (PeersBehind == 0)
            return;
        bool waiting = false;
        lock (_linkLock)
        {
            foreach (var backlog in _backlogs.Values)
            {
                if (backlog.Behind && !backlog.Served && backlog.OwedCount > 0 && backlog.CycleRoom > 0)
                {
                    waiting = true;
                    break;
                }
            }
        }
        if (!waiting)
            return;

        var carrier = new DeltaBatch(World.StateVersion, World.SyncTick);
        AddAuthorityFanoutTargets(carrier);
        bool toJoiners = JoinersListening;
        if (carrier.Targets.Count == 0 && !toJoiners)
        {
            carrier.Dispose();
            return;
        }
        carrier.LinkSequence = NextOutSequence();
        if (toJoiners)
            ShareWithJoiners(carrier);
        EnqueueDelta(carrier);
    }

    private void NoteRelayedValues(DeltaBatch forward, IConnection? sender)
    {
        if (PeersBehind == 0)
            return;
        lock (_linkLock)
        {
            PeerBacklog? own = null;
            if (sender != null && _backlogs.TryGetValue(sender, out var found) && found.OwedCount > 0)
                own = found;
            for (int i = 0; i < forward.DataRecordCount; i++)
            {
                var id = forward.GetDataRecord(i).TargetID;
                own?.Forgive(id);
                if (World.SyncController.TryGetElement(id, out var element) && element.DeltaIsCurrentValue
                    && element.StampDelta(World.SyncTick))
                {
                    forward.MarkCoalescable(i);
                }
            }
        }
    }

    // ELEMENT-LEVEL RESYNC

    private bool IsAwaitingElementResync(RefID id) => _elementsAwaitingResync.ContainsKey(id);

    // sync thread, an element that cant rebuild from deltas asks the host for itself in full
    internal void ResyncElement(RefID id, string reason) => NoteElementNeedsResync(id, reason);

    private void NoteElementNeedsResync(RefID id, string reason)
    {
        TotalListMismatches++;

        if (World.IsAuthority)
        {
            LumoraLogger.Warn($"[Sync] Authority refused an out-of-sync collection delta for {id}: {reason}");
            return;
        }

        if (_elementsAwaitingResync.ContainsKey(id))
        {
            return;
        }

        _elementsAwaitingResync[id] = World.SyncTick;
        _resyncRequestQueue.Add(id);
        LumoraLogger.Warn($"[Sync] Collection desync on {id} ({reason}) - requesting a full re-encode of that element; its deltas are skipped until it lands. Total list mismatches {TotalListMismatches}.");
    }

    private void ClearElementResync(RefID id)
    {
        if (_elementsAwaitingResync.Remove(id))
        {
            LumoraLogger.Debug($"[Sync] Collection {id} repaired from a full record - resuming its deltas");
        }
    }

    // expire stale resyncs, better the next mismatch re-requests than the element gets ignored all session
    private void ExpireStaleElementResyncs()
    {
        if (_elementsAwaitingResync.Count == 0)
        {
            return;
        }

        ulong now = World.SyncTick;
        List<RefID>? stale = null;
        foreach (var kvp in _elementsAwaitingResync)
        {
            if (now - kvp.Value > (ulong)ElementResyncTimeoutTicks)
            {
                (stale ??= new List<RefID>()).Add(kvp.Key);
            }
        }

        if (stale == null)
        {
            return;
        }

        foreach (var id in stale)
        {
            _elementsAwaitingResync.Remove(id);
            LumoraLogger.Warn($"[Sync] Collection {id} never came back from its resync request - resuming its deltas anyway");
        }
    }

    private void SendPendingResyncRequests()
    {
        if (World.IsAuthority || _resyncRequestQueue.Count == 0)
        {
            return;
        }

        var host = Session.Connections.HostConnection;
        if (host == null)
        {
            _resyncRequestQueue.Clear();
            return;
        }

        while (_resyncRequestQueue.Count > 0)
        {
            int take = System.Math.Min(_resyncRequestQueue.Count, MaxResyncRefIDsPerMessage);
            byte[] payload;
            using (var ms = new MemoryStream())
            {
                using var writer = new BinaryWriter(ms);
                writer.Write7BitEncoded((ulong)take);
                for (int i = 0; i < take; i++)
                {
                    writer.WriteRefID(_resyncRequestQueue[i]);
                }
                writer.Flush();
                payload = ms.ToArray();
            }
            _resyncRequestQueue.RemoveRange(0, take);

            var request = new ControlMessage(ControlMessage.Message.ResyncElements) { Payload = payload };
            request.Targets.Add(host);
            EnqueueForTransmission(request);
            TotalTargetedResyncs++;
        }
    }

    // goes as a PARTIAL full batch, sequence 0, repairing one element mustnt move the peers cursor past deltas in
    // flight for the rest
    private void HandleResyncElementsRequest(ControlMessage message)
    {
        if (!World.IsAuthority || message.Sender == null || message.Payload == null || message.Payload.Length == 0)
        {
            return;
        }

        List<SyncElement>? elements = null;
        int requested;
        try
        {
            using var ms = new MemoryStream(message.Payload);
            using var reader = new BinaryReader(ms);
            int count = (int)reader.Read7BitEncoded();
            if (count <= 0 || count > MaxResyncRefIDsPerMessage)
            {
                LumoraLogger.Warn($"[Sync] ResyncElements from {LinkName(message.Sender)}: refusing a request for {count} element(s), cap is {MaxResyncRefIDsPerMessage}");
                return;
            }
            requested = count;
            for (int i = 0; i < count; i++)
            {
                var id = reader.ReadRefID();
                if (World.SyncController.TryGetElement(id, out var element))
                {
                    (elements ??= new List<SyncElement>()).Add(element);
                }
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"[Sync] ResyncElements from {LinkName(message.Sender)}: malformed payload - {ex.Message}");
            return;
        }

        if (elements == null || elements.Count == 0)
        {
            LumoraLogger.Warn($"[Sync] ResyncElements from {LinkName(message.Sender)}: none of the {requested} requested element(s) exist here");
            return;
        }

        var batch = World.SyncController.EncodeFullBatch(elements);
        batch.Targets.Add(message.Sender);
        EnqueueForTransmission(batch);
        TotalTargetedResyncs++;
        LumoraLogger.Debug($"[Sync] ResyncElements: re-encoded {elements.Count}/{requested} element(s) for {LinkName(message.Sender)}");
    }

    // authority refuses a resyncing peers deltas so those ticks never confirm and would sit here all session
    private void PruneStaleChangeConfirmations()
    {
        if (_changesToConfirm.Count == 0 || World.SyncTick < (ulong)ChangeConfirmationMaxAgeTicks)
        {
            return;
        }

        ulong cutoff = World.SyncTick - (ulong)ChangeConfirmationMaxAgeTicks;
        List<ulong>? stale = null;
        foreach (var tick in _changesToConfirm.Keys)
        {
            if (tick < cutoff)
            {
                (stale ??= new List<ulong>()).Add(tick);
            }
        }

        if (stale == null)
        {
            return;
        }

        foreach (var tick in stale)
        {
            _changesToConfirm.Remove(tick);
        }
        LumoraLogger.Debug($"[Sync] Dropped {stale.Count} change set(s) that were never confirmed within {ChangeConfirmationMaxAgeTicks} ticks");
    }

    private void EnqueuePendingDelta(DeltaBatch batch, string reason)
    {
        _pendingDeltaBatches.AddLast(batch);
        _pendingDeltaBytes += batch.PayloadByteSize;

        if (_pendingDeltaBytes <= MaxPendingDeltaBytes)
        {
            LumoraLogger.Debug($"[Sync] Queued delta batch ({reason}); backlog {_pendingDeltaBatches.Count} batches / {_pendingDeltaBytes / 1024} KB");
            return;
        }

        // ceiling. NOT dropping one batch, a single missing op is exactly what we cant recover from
        // this bins the whole backlog on purpose so full state rebuilds it
        int abandoned = _pendingDeltaBatches.Count;
        long bytes = _pendingDeltaBytes;
        while (_pendingDeltaBatches.Count > 0)
        {
            _pendingDeltaBatches.First!.Value.Dispose();
            _pendingDeltaBatches.RemoveFirst();
        }
        _pendingDeltaBytes = 0;

        TotalDesyncs++;
        LumoraLogger.Error($"[Sync] DESYNC (delta backlog ceiling): backlog reached {bytes / 1024} KB over {abandoned} batch(es) while '{reason}', past the {MaxPendingDeltaBytes / (1024 * 1024)} MB ceiling. Abandoning it and rebuilding from full state. Total desyncs {TotalDesyncs}.");

        if (!World.IsAuthority)
        {
            _desynced = true;
            RequestFullStateFromHost("delta backlog ceiling");
        }
    }

    private int DrainPendingDeltas(int maxBatches)
    {
        // never past a batch still going in, it came first
        if (_pendingDeltaBatches.Count == 0 || World.State != World.WorldState.Running || _sliced != null)
        {
            return 0;
        }

        if (!World.IsAuthority && (!_acceptDeltas || _desynced))
        {
            return 0;
        }

        int consumed = 0;
        while (consumed < maxBatches && _pendingDeltaBatches.Count > 0)
        {
            var batch = _pendingDeltaBatches.First!.Value;
            var state = GetLinkState(batch.Sender);
            if (state != null && !state.AwaitingResync && state.Classify(batch.LinkSequence) == LinkSequenceVerdict.Gap)
            {
                TriggerDesync(state, batch.Sender, batch.LinkSequence, "gap in queued delta backlog");
                break;
            }

            _pendingDeltaBatches.RemoveFirst();
            _pendingDeltaBytes -= batch.PayloadByteSize;
            if (_pendingDeltaBytes < 0)
            {
                _pendingDeltaBytes = 0;
            }

            ApplySequencedDelta(batch);
            consumed++;

            if (_desynced)
            {
                break;
            }
        }

        return consumed;
    }

    private void EnqueuePendingStream(StreamMessage streamMessage, string reason)
    {
        if (_pendingStreamMessages.Count >= MaxPendingStreamMessages)
        {
            LumoraLogger.Warn($"[Sync] ProcessMessage: Dropping stream message - pending limit reached ({MaxPendingStreamMessages})");
            streamMessage.Dispose();
            return;
        }

        LumoraLogger.Debug($"[Sync] ProcessMessage: Queueing stream message ({reason})");
        _pendingStreamMessages.Enqueue(streamMessage);
    }

    private void FlushPendingMessages()
    {
        if (World.State != World.WorldState.Running)
            return;

        // join backlog replays in full, the joiner isnt live till caught up
        // still goes through the sequence gate so anything the join snapshot superseded gets skipped
        DrainPendingDeltas(int.MaxValue);

        while (_pendingStreamMessages.Count > 0)
        {
            ApplyStreamMessage(_pendingStreamMessages.Dequeue());
        }
    }

    private byte _applyingWriter = RefIDConstants.RESERVED_BYTE;

    // writer of the delta being applied, as the host reports it. null for full state, corrections, records that
    // waited for their target, and users who left
    internal User? ApplyingWriter
    {
        get
        {
            if (_applyingWriter == RefIDConstants.RESERVED_BYTE)
                return null;
            foreach (var user in World.GetAllUsers())
            {
                if (user.ReferenceID.GetUserByte() == _applyingWriter)
                    return user;
            }
            return null;
        }
    }

    // same on the host, where a guests own batch has no writer byte and the link gives the user, plus the time on the
    // writers clock
    // a write on a streamed body uses this to refuse samples older than it
    private byte _applyingAuthor = RefIDConstants.RESERVED_BYTE;
    private double _applyingTime;

    internal bool ApplyingWrite(out byte author, out double time)
    {
        author = _applyingAuthor;
        time = _applyingTime;
        return author != RefIDConstants.RESERVED_BYTE;
    }

    private void BeginApplying(DeltaBatch batch)
    {
        _applyingWriter = batch.WriterByte;
        _applyingAuthor = World.IsAuthority
            ? batch.SenderUser?.ReferenceID.GetUserByte() ?? RefIDConstants.RESERVED_BYTE
            : batch.WriterByte;
        _applyingTime = batch.SenderTime;
    }

    private void EndApplying()
    {
        _applyingWriter = RefIDConstants.RESERVED_BYTE;
        _applyingAuthor = RefIDConstants.RESERVED_BYTE;
        _applyingTime = 0;
    }

    // true once it's in, false while a heavy batch from the drain is still going in and StepSlicedApply does the rest
    private bool ApplyDeltaBatch(DeltaBatch deltaBatch, bool mayTakeCycles = false)
    {
        if (mayTakeCycles && _sliced == null && Heavy(deltaBatch) && World.State == World.WorldState.Running)
        {
            _sliced = new SlicedApply(deltaBatch);
            return StepSlicedApply();
        }

        // validate before applying, host retransmits if needed
        World.SyncController.ValidateDeltaMessages(deltaBatch);

        var conflicting = new List<RefID>();
        deltaBatch.GetConflictingDataRecords(conflicting);
        deltaBatch.RemoveInvalidRecords();

        byte part = World.IsAuthority ? DeltaBatch.Whole : deltaBatch.Part;
        bool held = BeginPart(part);
        BeginApplying(deltaBatch);
        if (held)
            World.HoldReactions(_held!);
        try
        {
            ApplyDataRecords(deltaBatch);
        }
        finally
        {
            if (held)
                World.EndReactionHold();
            EndApplying();
        }

        if (World.IsAuthority)
        {
            // relay after the apply cos members of what this batch creates are judged during it, a refusal stays off
            // peers
            // nothing else takes a link sequence number between here and the validation above -xlinka
            deltaBatch.GetConflictingDataRecords(conflicting);
            deltaBatch.RemoveInvalidRecords();
            RetransmitDeltaBatch(deltaBatch, conflicting);
        }
        else
        {
            World.SetStateVersion(deltaBatch.SenderStateVersion);
        }

        deltaBatch.Dispose();
        EndPart(part);
        return true;
    }

    // one cycle's share of a heavy batch from where the last stopped, every record judged first then applied in the same
    // order and passes as a one-go apply. true once it's all in
    private bool StepSlicedApply()
    {
        var s = _sliced!;
        var batch = s.Batch;
        long until = _sliceUntil;
        s.Steps++;

        if (!s.Validated)
        {
            if (s.JudgingFrom == 0)
                s.JudgingFrom = s.Steps;
            if (!World.SyncController.ValidateDeltaMessages(batch, s.Validation, until))
                return false;
            s.JudgingTo = s.Steps;
            s.Validated = true;
            batch.GetConflictingDataRecords(s.Conflicting);
            batch.RemoveInvalidRecords();
            s.Remaining = batch.DataRecordCount;
            s.JudgedIn = new int[batch.DataRecordCount];
            if (s.Remaining > 0 && System.Diagnostics.Stopwatch.GetTimestamp() >= until)
                return false;
        }

        byte part = World.IsAuthority ? DeltaBatch.Whole : batch.Part;
        BeginPart(part);
        var held = _held ??= new HeldReactions();
        bool done;
        BeginApplying(batch);
        World.HoldReactions(held);
        try
        {
            done = StepRecords(s, until);
            if (done && s.Remaining > 0)
                LeaveUndecoded(batch, s.Remaining, s.Passes, s.Taken);
        }
        finally
        {
            World.EndReactionHold();
            EndApplying();
        }

        if (World.IsAuthority)
            RelaySlice(s, done);
        if (!done)
            return false;

        if (!World.IsAuthority)
            World.SetStateVersion(batch.SenderStateVersion);
        _sliced = null;
        batch.Dispose();
        EndPart(part);
        if (!_heldForParts)
            ReleaseHeld();
        return true;
    }

    // what this slice took goes out at once as a part under its own number, a batch that went in one slice goes whole
    private void RelaySlice(SlicedApply s, bool done)
    {
        var batch = s.Batch;
        if (done && !s.PartSent)
        {
            batch.GetConflictingDataRecords(s.Conflicting);
            batch.RemoveInvalidRecords();
            RetransmitDeltaBatch(batch, s.Conflicting);
            return;
        }
        if (!done && s.Taken.Count == 0)
            return;
        if (done)
            batch.GetConflictingDataRecords(s.Conflicting);
        RetransmitDeltaBatch(batch, s.Conflicting, s.Taken, done ? DeltaBatch.PartLast : DeltaBatch.PartMore);
        s.Taken.Clear();
        s.PartSent = true;
    }

    // keep the applied part of a departed sender's batch because peers already have it.
    // drop the remainder and any root slots whose parent record never arrived - xlinka
    private void CutSlicedApplyShort()
    {
        var s = _sliced!;
        var batch = s.Batch;
        _sliced = null;
        if (s.PartSent)
        {
            var last = new DeltaBatch(World.StateVersion, World.SyncTick) { Part = DeltaBatch.PartLast, LinkSequence = NextOutSequence() };
            AddAuthorityFanoutTargets(last, batch.Sender);
            ShareWithJoiners(last);
            EnqueueDelta(last);
        }
        if (_held is { } held)
        {
            var strays = new List<Slot>();
            foreach (var slot in held.Slots)
            {
                if (!slot.IsDestroyed && !slot.IsRootSlot && slot.Parent == null)
                    strays.Add(slot);
            }
            if (strays.Count > 0)
            {
                var world = World;
                held.Actions.Insert(0, () =>
                {
                    using (world.DataModelPermissions?.EnterSystemBypass())
                    {
                        foreach (var slot in strays)
                        {
                            if (!slot.IsDestroyed && slot.Parent == null)
                                slot.Destroy();
                        }
                    }
                });
            }
        }
        LumoraLogger.Log($"[Sync] A delta batch's sender left while it went in: {s.Remaining} of {batch.DataRecordCount} record(s) never applied");
        batch.Dispose();
        ReleaseHeld();
    }

    // a receiver applying one part of a hosts batch, what it sets off waits with the others for the last part
    private bool BeginPart(byte part)
    {
        if (part == DeltaBatch.Whole)
            return false;
        _held ??= new HeldReactions();
        _held.Cycles = 0;
        _heldForParts = true;
        return true;
    }

    private void EndPart(byte part)
    {
        if (part != DeltaBatch.PartLast)
            return;
        _heldForParts = false;
        if (_sliced == null)
            ReleaseHeld();
    }

    private void ReleaseHeld()
    {
        var held = _held;
        if (held == null)
            return;
        _held = null;
        World.ReleaseReactions(held);
    }

    private void TimeOutPartHold()
    {
        if (!_heldForParts || _sliced != null || _held == null)
            return;
        if (++_held.Cycles < PartHoldMaxCycles)
            return;
        LumoraLogger.Warn($"[Sync] A host batch sent in parts never sent its last within {PartHoldMaxCycles} cycles - letting go of what its parts held");
        _heldForParts = false;
        ReleaseHeld();
    }

    // one user's group. the host checks it, relays it into each receiver's bundle and applies it here when due, a guest
    // just applies it
    private void ProcessStreamBlock(StreamMessage streamMessage)
    {
        NoteTaken(streamMessage);
        if (streamMessage.RelayRejected)
        {
            streamMessage.Dispose();
            return;
        }
        bool skipHere = false;
        if (World.IsAuthority)
        {
            // sender UserID is peer-supplied so reject and dont relay unless it belongs to the connection it arrived on
            if (!ValidateUserSender(streamMessage.Sender, streamMessage.UserID, "StreamMessage")
                || !Session.Connections.TryGetUser(streamMessage.Sender, out var owner) || owner == null)
            {
                streamMessage.Dispose();
                return;
            }
            streamMessage.LinkSenderUser(owner);
            if (streamMessage.RelayedAhead && !World.SyncController.EntriesOwnedBy(streamMessage, owner))
            {
                NoteForeignStream(owner);
                streamMessage.Dispose();
                return;
            }
            if (!streamMessage.RelayedAhead)
            {
                if (!StreamBudgetAllows(owner, streamMessage))
                {
                    streamMessage.Dispose();
                    return;
                }
                if (!World.SyncController.EntriesOwnedBy(streamMessage, owner))
                {
                    NoteForeignStream(owner);
                    streamMessage.Dispose();
                    return;
                }
                RememberOwners(streamMessage, owner);
                AddStreamTargets(streamMessage, excludeSender: true);
                Interest.ThinTargets(streamMessage, owner, Session.Connections, LinkBehindTest);
                QueueRelay(streamMessage);
            }
            // host gets interest-thinned too, a far body applies here as often as it would be sent -xlinka
            skipHere = !Interest.DueHere(streamMessage, owner);
        }
        if (World.State != World.WorldState.Running || skipHere)
        {
            streamMessage.Dispose();
            return;
        }
        ApplyStreamMessage(streamMessage);
    }

    // STREAM BUDGET
    // cap each user's relay traffic above the expected tracker, face, finger, voice and device total.
    // count empty groups too. Clamp future timestamps to the host's view of the user clock and drop NaNs
    // so forged timestamps cannot bypass thinning - xlinka
    internal static double StreamBytesPerSecond = 256 * 1024;
    private const double StreamBurstBytes = 256 * 1024;
    private const int StreamBlockOverhead = 24;
    private const double StreamTimeSlack = 2.0;

    private sealed class SenderStreams
    {
        public double Tokens = StreamBurstBytes;
        public long Refilled;
        public double LastTime = double.NaN;
        public long LastArrival;
        public bool Logged;
    }

    // keyed by link not user. a departed users entry goes with their link in OnConnectionClosed and holds nothing of
    // theirs till then
    private readonly Dictionary<IConnection, SenderStreams> _senderStreams = new();
    private readonly ConcurrentQueue<IConnection> _closedLinks = new();

    // sync thread, drops what was kept for links that closed
    private void ForgetClosedLinks()
    {
        while (_closedLinks.TryDequeue(out var link))
        {
            _senderStreams.Remove(link);
            _throwsBySender.Remove(link);
        }
    }

    public long StreamGroupsOverBudget { get; private set; }
    public long StreamTimesPulledBack { get; private set; }

    private bool StreamBudgetAllows(User owner, StreamMessage block)
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        var link = block.Sender;
        if (link == null)
            return false;
        ForgetClosedLinks();
        if (!_senderStreams.TryGetValue(link, out var sender))
            _senderStreams[link] = sender = new SenderStreams { Refilled = now, LastArrival = now };
        sender.Tokens = System.Math.Min(StreamBurstBytes,
            sender.Tokens + (now - sender.Refilled) * StreamBytesPerSecond / System.Diagnostics.Stopwatch.Frequency);
        sender.Refilled = now;
        long cost = block.GetData().Length + StreamBlockOverhead;
        double time = block.StreamTime;
        if (sender.Tokens < cost || !double.IsFinite(time))
        {
            StreamGroupsOverBudget++;
            if (!sender.Logged)
            {
                sender.Logged = true;
                LumoraLogger.Warn($"[Sync] {owner.UserName?.Value} streams past {StreamBytesPerSecond / 1024:0} KB/s or with a broken time; the rest is dropped at the host");
            }
            return false;
        }
        sender.Tokens -= cost;

        if (!double.IsNaN(sender.LastTime))
        {
            double ran = (now - sender.LastArrival) / (double)System.Diagnostics.Stopwatch.Frequency;
            double most = sender.LastTime + ran + StreamTimeSlack;
            if (time > most)
            {
                block.StreamTime = time = sender.LastTime + ran;
                StreamTimesPulledBack++;
            }
        }
        if (double.IsNaN(sender.LastTime) || time > sender.LastTime)
        {
            sender.LastTime = time;
            sender.LastArrival = now;
        }
        return true;
    }

    private long _foreignStreamLogged;

    private void NoteForeignStream(User owner)
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (now - _foreignStreamLogged < 10 * System.Diagnostics.Stopwatch.Frequency)
            return;
        _foreignStreamLogged = now;
        LumoraLogger.Warn($"[Sync] Stream group from {owner.UserName?.Value} names a stream that is not theirs; dropped");
    }

    // STREAM BUNDLES
    // encode each due group once with its recipients. The encode thread builds one bundle per receiver.
    // flush after draining remote groups and again after gathering local streams - xlinka
    private readonly ConcurrentQueue<StreamRelayBatch> _spareRelays = new();
    private StreamRelayBatch? _relay;
    private Action<IConnection, byte[], int>? _sendBundle;

    private void QueueRelay(StreamMessage group)
    {
        if (group.Targets.Count == 0)
            return;
        if (_relay == null)
        {
            if (!_spareRelays.TryDequeue(out _relay))
                _relay = new StreamRelayBatch();
            _relay.Begin(World.StateVersion, World.SyncTick);
        }
        _relay.Add(group);
    }

    private void FlushRelay()
    {
        var relay = _relay;
        if (relay == null)
            return;
        _relay = null;
        EnqueueForTransmission(relay);
    }

    // encode thread
    private void SendRelay(StreamRelayBatch relay)
    {
        try
        {
            var writer = _encodeWriter ??= new BinaryWriter(_encodeStream);
            TotalSentStreams += relay.Send(_encodeStream, writer, _sendBundle ??= SendBundle);
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"[Sync] EncodeLoop: Exception sending stream bundles: {ex.Message}");
        }
        if (relay.Keep && !_isDisposed)
            _spareRelays.Enqueue(relay);
        else
            relay.Dispose();
    }

    private static void SendBundle(IConnection receiver, byte[] data, int length)
    {
        try
        {
            receiver.Send(data, length, false, false);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"[lnl] sending a {length} byte stream bundle to {receiver?.Identifier} failed: {ex.Message}");
        }
    }

    // one played early while the world was busy is only let go here
    private void ApplyStreamMessage(StreamMessage streamMessage)
    {
        if (World.State == World.WorldState.Running && !streamMessage.DecodedAhead)
        {
            LearnAheadAudio(streamMessage);
            World.SyncController.ApplyStreams(streamMessage);
        }
        streamMessage.Dispose();
    }

    // records is what a slice of a batch taking cycles applied, null for the whole batch. part is which part it is
    private void RetransmitDeltaBatch(DeltaBatch batch, List<RefID> conflicting, List<int>? records = null, byte part = DeltaBatch.Whole)
    {
        // one number both ways, others from the forward, the producing peer from its confirmation
        // forward even with zero records cos it carries the sequence, a missed number reads as a hole and resyncs the
        // whole bloody world -xlinka
        ulong relaySequence = NextOutSequence();

        var forward = records == null ? CopyDeltaBatch(batch) : CopyDeltaRecords(batch, records);
        forward.LinkSequence = relaySequence;
        forward.Part = part;
        NoteRelayedValues(forward, batch.Sender);

        AddAuthorityFanoutTargets(forward, batch.Sender);
        ShareWithJoiners(forward);
        EnqueueDelta(forward);

        if (batch.Sender != null && part == DeltaBatch.PartMore)
        {
            // no forward for the sender, an empty delta under each part's number keeps its run unbroken and the confirmation
            // comes with the last part
            var carrier = new DeltaBatch(World.StateVersion, World.SyncTick) { LinkSequence = relaySequence };
            carrier.Targets.Add(batch.Sender);
            EnqueueForTransmission(carrier);
        }
        else if (batch.Sender != null)
        {
            // confirm even with zero conflicts, without it the clients _changesToConfirm for clean ticks leaks
            // forever -xlinka
            var confirmation = new ConfirmationMessage(batch.SenderSyncTick, World.StateVersion, World.SyncTick)
            {
                LinkSequence = relaySequence
            };
            var corrected = WithKeptCollections(batch, conflicting);
            if (corrected.Count > 0)
            {
                TotalCorrections += corrected.Count;
                foreach (var id in corrected)
                {
                    World.SyncController.EncodeFull(id, confirmation);
                }
            }
            confirmation.Targets.Add(batch.Sender);
            EnqueueForTransmission(confirmation);
            ReturnKept(batch, corrected);
        }
    }

    // a collection that went through with some removals kept back is no conflict, its record went out, but the sender
    // still needs its state in the confirmation where a key it sent later cant be put back - xlinka
    private static List<RefID> WithKeptCollections(DeltaBatch batch, List<RefID> conflicting)
    {
        if (batch.Kept is not { Count: > 0 } kept)
            return conflicting;
        List<RefID>? corrected = null;
        foreach (var (collection, _) in kept)
        {
            var id = collection.ReferenceID;
            if (collection.IsDisposed || conflicting.Contains(id) || corrected?.Contains(id) == true)
                continue;
            (corrected ??= new List<RefID>(conflicting)).Add(id);
        }
        return corrected ?? conflicting;
    }

    // HOST. a removal refused here that its sender already made on its own machine. the confirmation above only puts the
    // keys back, an empty slot where everyone else still sees the thing in someones hand. the sender gets back the whole
    // of it as it stands here, a partial full batch behind the confirmation on the same ordered link - xlinka
    private void ReturnKept(DeltaBatch batch, List<RefID> conflicting)
    {
        if (batch.Kept is not { Count: > 0 } kept || batch.Sender == null)
            return;

        var ids = new HashSet<RefID>();
        var walk = new List<RefID>();
        var elements = new List<SyncElement>();
        foreach (var (collection, key) in kept)
        {
            if (!collection.IsDisposed && !conflicting.Contains(collection.ReferenceID) && ids.Add(collection.ReferenceID))
                elements.Add(collection);
            switch (World.ReferenceController?.GetObjectOrNull(in key))
            {
                case Slot { IsDestroyed: false, IsLocalElement: false } slot:
                    KeptParts(slot, walk);
                    break;
                case Component { IsDestroyed: false, IsLocalElement: false } component:
                    Components.UndoSerialization.CollectIdentities(component, walk);
                    break;
            }
            if (walk.Count > MostKeptReturned)
            {
                LumoraLogger.Debug($"[Sync] {LinkName(batch.Sender)} had a removal refused on something past {MostKeptReturned} parts, not sent back whole");
                return;
            }
        }
        foreach (var id in walk)
        {
            if (ids.Add(id) && World.SyncController.TryGetElement(id, out var element) && !element.IsLocalElement)
                elements.Add(element);
        }
        if (elements.Count == 0)
            return;

        var restore = World.SyncController.EncodeFullBatch(elements);
        restore.Targets.Add(batch.Sender);
        EnqueueForTransmission(restore);
        TotalCorrections += elements.Count;
    }

    // a modified game asking over and over to remove something huge it may not would have the host write all of it out
    // each time. past this the sender keeps only what the plain correction gives it - xlinka
    private const int MostKeptReturned = 65536;

    // every replicated part of a slot, its components and what is under it, the way a joiner gets them - xlinka
    private static void KeptParts(Slot top, List<RefID> into)
    {
        var pending = new Stack<Slot>();
        pending.Push(top);
        while (pending.Count > 0 && into.Count <= MostKeptReturned)
        {
            var slot = pending.Pop();
            Components.UndoSerialization.CollectIdentities(slot, into);
            foreach (var component in slot.Components)
            {
                if (!component.IsLocalElement && !component.IsDestroyed)
                    Components.UndoSerialization.CollectIdentities(component, into);
            }
            foreach (var child in slot.Children)
            {
                if (!child.IsLocalElement && !child.IsDestroyed)
                    pending.Push(child);
            }
        }
    }

    // client sends to the host, authority fans out to every other peer. any thread
    // false if the payload is over the cap, the stream isnt the local users or nobody would get it
    public bool EnqueueRawFrame(Stream stream, ushort sequence, ReadOnlySpan<byte> payload)
    {
        if (stream == null) return false;
        if (payload.Length > NetworkLimits.MaxRawFrameBytes || RawFrameRouter.IsToOwner(payload)) return false;
        if (World == null || _isDisposed) return false;

        var owner = stream.Owner;
        if (owner == null || !owner.IsLocal) return false;

        var msg = new RawFrameMessage(World.StateVersion, World.SyncTick)
        {
            UserID = (ulong)owner.ReferenceID,
            StreamRefID = stream.ReferenceID,
            Sequence = sequence,
        };
        msg.SetPayload(payload);

        // a host sharing skips the viewers its stream holds back, a guest only ever sends to the host
        if (World.IsAuthority)
            AddAuthorityFanoutTargets(msg, null, Session.RawFrames.TryGet(stream.ReferenceID, out var entry) ? entry.Sink : null);
        else
            AddStreamTargets(msg, excludeSender: false);
        if (msg.Targets.Count == 0)
        {
            msg.Dispose();
            return false;
        }

        EnqueueForTransmission(msg);
        return true;
    }

    // a viewer talking back to the stream's owner. a guest hands it to the host, the host straight to the owner's
    // link. any thread, payload must carry RawFrameRouter.ToOwner
    public bool EnqueueRawFrameToOwner(Stream stream, ushort sequence, ReadOnlySpan<byte> payload)
    {
        if (stream == null || payload.Length > NetworkLimits.MaxRawFrameBytes || !RawFrameRouter.IsToOwner(payload)) return false;
        var world = World;
        var local = world?.LocalUser;
        var owner = stream.Owner;
        if (world == null || _isDisposed || local == null || owner == null || owner.IsLocal) return false;

        IConnection? target;
        if (world.IsAuthority)
        {
            if (!Session.Connections.TryGetConnection(owner, out var ownerLink))
                return false;
            target = ownerLink;
        }
        else
        {
            target = Session.Connections.HostConnection;
        }
        if (target == null) return false;

        var msg = new RawFrameMessage(world.StateVersion, world.SyncTick)
        {
            UserID = (ulong)local.ReferenceID,
            StreamRefID = stream.ReferenceID,
            Sequence = sequence,
        };
        msg.SetPayload(payload);
        msg.Targets.Add(target);
        EnqueueForTransmission(msg);
        return true;
    }

    // raw frames dropped here, counted on the decode thread. the host checks who the link belongs to, that the stream
    // belongs to that user and that the role lets it send, a guest takes a stream's frames from the host alone
    private long _rawForwarded, _rawUnknown, _rawSpoofed, _rawRefused;
    public long RawFramesForwarded => Interlocked.Read(ref _rawForwarded);
    public long RawFramesUnknown => Interlocked.Read(ref _rawUnknown);
    public long RawFramesSpoofed => Interlocked.Read(ref _rawSpoofed);
    public long RawFramesRefused => Interlocked.Read(ref _rawRefused);
    private readonly HashSet<IConnection> _rawSpoofLogged = new();

    // DECODE THREAD. only thread safe reads: the connection map is locked, the router is concurrent
    private void RouteRawFrame(RawFrameMessage raw)
    {
        var world = World;
        var session = Session;
        if (world == null || session == null || _isDisposed)
            return;
        try
        {
            var payload = raw.Payload.Span;
            bool toOwner = RawFrameRouter.IsToOwner(payload);
            if (!session.RawFrames.TryGet(raw.StreamRefID, out var entry))
            {
                Interlocked.Increment(ref _rawUnknown);
                return;
            }

            if (world.IsAuthority)
            {
                // the link's own user and nobody else, a guest can never speak as the sharer
                if (raw.Sender == null || !session.Connections.TryGetUser(raw.Sender, out var from) || from == null
                    || (ulong)from.ReferenceID != raw.UserID)
                {
                    RawSpoofed(raw, "claims another user");
                    return;
                }
                if (toOwner)
                {
                    if (raw.UserID == entry.OwnerId)
                    {
                        RawSpoofed(raw, "talks back to its own stream");
                        return;
                    }
                    entry.Sink.OnPassing(raw.UserID, payload);
                    if (entry.Owner.IsLocal)
                    {
                        entry.Sink.OnRawFrame(raw.UserID, raw.Sequence, payload);
                        return;
                    }
                    if (!session.Connections.TryGetConnection(entry.Owner, out var ownerLink) || ownerLink == null)
                        return;
                    var back = raw.CloneForRelay();
                    back.Targets.Add(ownerLink);
                    EnqueueForTransmission(back);
                    return;
                }
                if (raw.UserID != entry.OwnerId)
                {
                    RawSpoofed(raw, "sends on a stream it doesnt own");
                    return;
                }
                if (!entry.Open)
                {
                    Interlocked.Increment(ref _rawRefused);
                    return;
                }
                var forwarded = raw.CloneForRelay();
                AddAuthorityFanoutTargets(forwarded, raw.Sender, entry.Sink);
                if (forwarded.Targets.Count > 0)
                {
                    Interlocked.Increment(ref _rawForwarded);
                    EnqueueForTransmission(forwarded);
                }
                else
                {
                    forwarded.Dispose();
                }
                entry.Sink.OnRawFrame(raw.UserID, raw.Sequence, payload);
                return;
            }

            if (raw.Sender == null || !ReferenceEquals(raw.Sender, session.Connections.HostConnection))
            {
                RawSpoofed(raw, "came from a peer that isnt the host");
                return;
            }
            if (toOwner)
            {
                if (entry.Owner.IsLocal)
                    entry.Sink.OnRawFrame(raw.UserID, raw.Sequence, payload);
                return;
            }
            if (raw.UserID != entry.OwnerId)
            {
                RawSpoofed(raw, "names a sender that isnt the stream's owner");
                return;
            }
            entry.Sink.OnRawFrame(raw.UserID, raw.Sequence, payload);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"[Sync] RawFrame for {raw.StreamRefID} threw in its handler: {ex.Message}");
        }
    }

    // logged once per link, a flood never floods the log
    private void RawSpoofed(RawFrameMessage raw, string why)
    {
        Interlocked.Increment(ref _rawSpoofed);
        var sender = raw.Sender;
        if (sender == null)
            return;
        lock (_rawSpoofLogged)
        {
            if (!_rawSpoofLogged.Add(sender))
                return;
        }
        LumoraLogger.Warn($"[Sync] RawFrame from {sender.Identifier} {why}, dropped (stream {raw.StreamRefID}, claimed user {raw.UserID}). Further ones from this link are counted, not logged.");
    }

    // authority only. on clients relayed messages carry the host connection as Sender, not the original peer
    private bool ValidateUserSender(IConnection sender, ulong claimedUserID, string typeName)
    {
        if (sender == null)
        {
            LumoraLogger.Warn($"[Sync] {typeName} with no Sender; dropping.");
            return false;
        }

        if (!Session.Connections.TryGetUser(sender, out var senderUser) || senderUser == null)
        {
            LumoraLogger.Warn($"[Sync] {typeName} from {sender.Identifier}: no user mapping; dropping.");
            return false;
        }

        if ((ulong)senderUser.ReferenceID != claimedUserID)
        {
            LumoraLogger.Warn($"[Sync] {typeName} sender mismatch: connection {sender.Identifier} is user {senderUser.UserName?.Value} ({(ulong)senderUser.ReferenceID}) but claimed UserID {claimedUserID}; dropping.");
            return false;
        }

        return true;
    }

    // stream-class fan-out, authority targets every other connection, client just the host. a user qualifies once
    // handed full world state when ReceiveStreams flips at JoinStartDelta, earlier traffic races the join
    // mid-handshake connection with no mapped user is always included. per-thread list for session links
    [ThreadStatic] private static List<IConnection>? t_fanout;

    // wants = a raw frame stream's sink, users it holds back get nothing
    private void AddAuthorityFanoutTargets(SyncMessage message, IConnection? excludeConnection = null, IRawFrameSink? wants = null)
    {
        var connections = t_fanout ??= new List<IConnection>();
        Session.Connections.CopyAllConnections(connections);
        message.Targets.EnsureCapacity(message.Targets.Count + connections.Count);
        foreach (var connection in connections)
        {
            if (excludeConnection != null && connection == excludeConnection)
            {
                continue;
            }

            // skip a mapped user without full state yet or opted out. unmapped connections still go in -xlinka
            if (Session.Connections.TryGetUser(connection, out var user) && user != null
                && (!user.ReceiveStreams || (wants != null && !wants.Wants((ulong)user.ReferenceID))))
            {
                continue;
            }

            message.Targets.Add(connection);
        }
    }

    private void AddStreamTargets(SyncMessage message, bool excludeSender)
    {
        if (World.IsAuthority)
        {
            AddAuthorityFanoutTargets(message, excludeSender ? message.Sender : null);
        }
        else
        {
            var hostConnection = Session.Connections.HostConnection;
            if (hostConnection != null)
            {
                message.Targets.Add(hostConnection);
            }
        }
    }


    private DeltaBatch CopyDeltaBatch(DeltaBatch source)
    {
        var copy = new DeltaBatch(World.StateVersion, World.SyncTick)
        {
            WriterByte = source.SenderUser?.ReferenceID.GetUserByte() ?? RefIDConstants.RESERVED_BYTE,
            SenderTime = source.SenderTime
        };

        for (int i = 0; i < source.DataRecordCount; i++)
            source.CopyDataRecordTo(i, copy);

        return copy;
    }

    private DeltaBatch CopyDeltaRecords(DeltaBatch source, List<int> records)
    {
        var copy = new DeltaBatch(World.StateVersion, World.SyncTick)
        {
            WriterByte = source.SenderUser?.ReferenceID.GetUserByte() ?? RefIDConstants.RESERVED_BYTE,
            SenderTime = source.SenderTime
        };
        foreach (int i in records)
        {
            if (source.GetDataRecord(i).Validity == MessageValidity.Valid)
                source.CopyDataRecordTo(i, copy);
        }
        return copy;
    }

    // a batch this heavy is usually a body or a world coming in, its new members get held loading in one go
    private const int HeldReserveFrom = 4096;

    private int ApplyDataRecords(BinaryMessageBatch batch)
    {
        int remaining = batch.DataRecordCount;
        int passes = 0;
        if (remaining >= HeldReserveFrom)
            World.SyncController.ReserveHeldLoading(remaining);

        while (remaining > 0)
        {
            int startRemaining = remaining;

            for (int i = 0; i < batch.DataRecordCount; i++)
            {
                if (!batch.IsProcessed(i) && ApplyRecord(batch, i))
                    remaining--;
            }

            if (remaining == startRemaining)
            {
                break;
            }

            passes++;
            if (passes > MostPassesSeen)
                MostPassesSeen = passes;
            if (passes >= MostApplyPasses)
                break;
        }

        if (remaining > 0)
            LeaveUndecoded(batch, remaining, passes, null);

        return remaining;
    }

    // a heavy batch's records from where its last slice stopped, same passes in the same order as a one-go apply. false
    // once the clock passes until with records left, taken gets every record the slice consumed
    private bool StepRecords(SlicedApply s, long until)
    {
        var batch = s.Batch;
        int count = batch.DataRecordCount;
        int ran = 0;
        while (s.Remaining > 0)
        {
            if (s.Next == 0)
                s.PassRemaining = s.Remaining;
            while (s.Next < count)
            {
                int i = s.Next++;
                if (batch.IsProcessed(i))
                    continue;
                if (Rejudged(s, i))
                    s.Remaining--;
                else if (ApplyRecord(batch, i))
                {
                    s.Remaining--;
                    s.Taken.Add(i);
                }
                if ((++ran & 7) == 0 && s.Remaining > 0 && System.Diagnostics.Stopwatch.GetTimestamp() >= until)
                    return false;
            }
            s.Next = 0;
            if (s.Remaining == s.PassRemaining)
                break;
            s.Passes++;
            if (s.Passes > MostPassesSeen)
                MostPassesSeen = s.Passes;
            if (s.Passes >= MostApplyPasses)
                break;
        }
        return true;
    }

    // HOST. a record judged before the world last ran gets judged again right before it goes in, same as the up-front
    // pass, so a slice only applies what judging it now would let in. something grabbed into a users hands, a role
    // taken away or a consent ended between two slices holds for the rest of the batch. true when its refused -xlinka
    private bool Rejudged(SlicedApply s, int i)
    {
        if (!World.IsAuthority || s.Batch.GetDataRecord(i).Validated == false || s.JudgedThisStep(i))
            return false;
        s.JudgedIn![i] = s.Steps;
        var judged = World.SyncController.ValidateLateRecord(s.Batch, i, s.Rules);
        if (judged == MessageValidity.Valid)
            return false;
        s.Batch.InvalidateDataRecord(i, judged == MessageValidity.Conflict);
        s.Batch.MarkDataRecordAsProcessed(i);
        RecordsRefusedOnRejudge++;
        return true;
    }

    // true when the record is consumed, applied, refused or handed to the pending queue. false leaves it for the next
    // pass since its target isnt there yet
    private bool ApplyRecord(BinaryMessageBatch batch, int i)
    {
        var targetID = batch.GetDataRecord(i).TargetID;

        // deltas need the full record's base. consume the record so the pass counts as progress, then wait
        if (batch is DeltaBatch && IsAwaitingElementResync(targetID))
        {
            batch.MarkDataRecordAsProcessed(i);
            return true;
        }

        // batch pass couldn't judge this one, its target didn't exist yet. judge it once the target exists, before a
        // byte decodes -xlinka
        if (batch is DeltaBatch lateBatch && World.IsAuthority && !lateBatch.GetDataRecord(i).Validated)
        {
            if (!World.SyncController.TryGetElement(targetID, out _))
                return false;

            var validity = World.SyncController.ValidateLateRecord(lateBatch, i);
            if (validity != MessageValidity.Valid)
            {
                lateBatch.InvalidateDataRecord(i, validity == MessageValidity.Conflict);
                lateBatch.MarkDataRecordAsProcessed(i);
                return true;
            }
            lateBatch.MarkDataRecordValidated(i);
        }

        if (batch is DeltaBatch && IsPendingTarget(targetID))
        {
            QueuePendingRecord(batch, i);
            batch.MarkDataRecordAsProcessed(i);
            return true;
        }
        try
        {
            bool decoded = batch switch
            {
                DeltaBatch delta => World.SyncController.DecodeDeltaMessage(i, delta),
                FullBatch full => World.SyncController.DecodeFullMessage(i, full),
                _ => false
            };

            if (decoded)
            {
                batch.MarkDataRecordAsProcessed(i);

                if (batch is FullBatch)
                {
                    // a full record replaces every earlier op for this element, replaying an older deferred one would
                    // undo the repair
                    lock (_pendingLock)
                    {
                        _pendingFullRecords.Remove(targetID);
                        _pendingDeltaRecords.Remove(targetID);
                    }
                    ClearElementResync(targetID);
                }
                if (batch is FullBatch && !World.IsAuthority)
                {
                    lock (_progressLock) { _initializedComponents++; }
                }
                return true;
            }
        }
        catch (ElementResyncRequiredException ex)
        {
            // collection refused the delta, senders pre-op count didnt match ours so nothing applied
            // retrying wont help, the base is wrong not the timing. consume it and resync the element in full
            batch.MarkDataRecordAsProcessed(i);
            NoteElementNeedsResync(ex.TargetID, ex.Message);
            return true;
        }
        catch (Exception ex)
        {
            // no immediate retry, may succeed next pass
            var dataRecord = batch.GetDataRecord(i);
            LumoraLogger.Debug($"[Sync] ApplyDataRecords: Decode failed for {dataRecord.TargetID}: {ex.Message}");
        }
        return false;
    }

    // what no pass could decode waits for its target, taken gets the waiting ones for a slice's relay
    private void LeaveUndecoded(BinaryMessageBatch batch, int remaining, int passes, List<int>? taken)
    {
        LumoraLogger.Debug($"[Sync] ApplyDataRecords: {remaining} records could not be decoded after {passes} passes");
        for (int i = 0; i < batch.DataRecordCount; i++)
        {
            if (!batch.IsProcessed(i))
            {
                var record = batch.GetDataRecord(i);
                var obj = World.ReferenceController?.GetObjectOrNull(record.TargetID);
                LumoraLogger.Debug($"[Sync]   FAILED RefID={record.TargetID} Type={obj?.GetType().Name ?? "NOT_FOUND"}");

                // authority never parks an unjudged record, its target wasnt created by this batch so write
                // permission couldnt be checked before relay
                // invalidate it so the relay drops it too -xlinka
                if (batch is DeltaBatch && World.IsAuthority && !record.Validated)
                {
                    batch.InvalidateDataRecord(i, conflict: false);
                    continue;
                }

                QueuePendingRecord(batch, i);
                taken?.Add(i);
            }
        }
    }

    private bool IsPendingTarget(RefID id)
    {
        lock (_pendingLock)
            return _pendingFullRecords.ContainsKey(id) || _pendingDeltaRecords.ContainsKey(id);
    }

    private void QueuePendingRecord(BinaryMessageBatch batch, int recordIndex)
    {
        if (World == null)
            return;

        var record = batch.GetDataRecord(recordIndex);
        var reader = batch.SeekDataRecord(recordIndex);
        var length = record.EndOffset - record.StartOffset;
        var buffer = length > 0 ? reader.ReadBytes(length) : Array.Empty<byte>();

        var pending = new PendingRecord
        {
            TargetID = record.TargetID,
            Data = buffer,
            SenderStateVersion = batch.SenderStateVersion,
            SenderSyncTick = batch.SenderSyncTick,
            Sender = batch.Sender,
            SenderUser = batch.SenderUser,
            FirstSeenTick = World.SyncTick,
            Attempts = 0
        };

        var isFull = batch is FullBatch;
        lock (_pendingLock)
        {
            if (!isFull)
            {
                if (!_pendingDeltaRecords.TryGetValue(record.TargetID, out var queue))
                    _pendingDeltaRecords[record.TargetID] = queue = new Queue<PendingRecord>();
                if (queue.Count >= MaxPendingRecordsPerElement)
                {
                    // op log cap for an element that never arrives. resync the full value, never trim ops out of the middle
                    NoteElementNeedsResync(record.TargetID, "pending operation limit reached");
                    DropPendingRecord(record.TargetID, isFull: false, "pending operation limit reached");
                    return;
                }
                queue.Enqueue(pending);
                return;
            }

            if (_pendingFullRecords.TryGetValue(record.TargetID, out var existing))
            {
                if (pending.SenderSyncTick < existing.SenderSyncTick)
                    return;
            }
            _pendingFullRecords[record.TargetID] = pending;
            // snapshot includes earlier deltas, only ops arriving AFTER it may replay
            // clear here not during replay or newer ops get fucking binned too
            _pendingDeltaRecords.Remove(record.TargetID);
            ClearElementResync(record.TargetID);
        }
    }

    private void ProcessPendingRecords()
    {
        if (World == null || World.ReferenceController == null || World.SyncController == null)
            return;

        List<PendingRecord> fullRecords;
        List<RefID> deltaTargets;

        lock (_pendingLock)
        {
            if (_pendingFullRecords.Count == 0 && _pendingDeltaRecords.Count == 0)
                return;

            fullRecords = new List<PendingRecord>(_pendingFullRecords.Values);
            deltaTargets = new List<RefID>(_pendingDeltaRecords.Keys);
        }

        foreach (var record in fullRecords)
        {
            ProcessPendingRecord(record, isFull: true);
        }

        TryEnterRunningWhenComplete();

        if (World.State == World.WorldState.Running && (_acceptDeltas || World.IsAuthority))
        {
            foreach (var id in deltaTargets)
            {
                // cap at 32 so one late element can't hog the sync cycle while its backlog clears
                for (int replayed = 0; replayed < 32; replayed++)
                {
                    PendingRecord record;
                    lock (_pendingLock)
                    {
                        if (!_pendingDeltaRecords.TryGetValue(id, out var queue) || queue.Count == 0)
                            break;
                        record = queue.Peek();
                    }
                    // a blocked earlier op stays ahead of every later op on this element
                    if (!ProcessPendingRecord(record, isFull: false))
                        break;
                }
            }
        }
    }

    private void TryEnterRunningWhenComplete()
    {
        if (World == null || World.IsAuthority) return;
        if (!_initialStateEndTick.HasValue) return;
        if (World.InitState != World.InitializationState.InitializingDataModel) return;

        int pending;
        lock (_pendingLock)
        {
            pending = _pendingFullRecords.Count;
        }

        // clean case, batch tracked and fully applied, enter now
        if (pending == 0 && _initialFullBatchReceived)
        {
            LumoraLogger.Log("[Sync] Initial full state fully applied - entering world (Running)");
            World.OnFullStateReceived();
            return;
        }

        // else the stall detector below force-enters after a short window
        // do NOT hard-require _initialFullBatchReceived here, if it never got set the join still has to become usable
        // not hang forever -xlinka

        if (pending != _lastInitialPendingCount)
        {
            _lastInitialPendingCount = pending;
            _lastInitialProgressTick = World.SyncTick;
            return;
        }

        if (World.SyncTick - _lastInitialProgressTick < (ulong)InitialStateStuckTicks)
            return;

        if (_fullStateRequestBudget > 0)
        {
            _fullStateRequestBudget--;
            LumoraLogger.Warn($"[Sync] Initial state stuck with {pending} record(s) - re-requesting full state from host ({_fullStateRequestBudget} retries left)");
            var request = new ControlMessage(ControlMessage.Message.RequestFullState);
            var host = Session.Connections.HostConnection;
            if (host != null)
            {
                request.Targets.Add(host);
                EnqueueForTransmission(request);
            }
            // reset the stall detector to wait for the resent batch, or it re-fires every tick
            _lastInitialProgressTick = World.SyncTick;
            _lastInitialPendingCount = -1;
            return;
        }

        if (!_loggedInitialIncomplete)
        {
            _loggedInitialIncomplete = true;
            LumoraLogger.Error($"[Sync] Initial full state STUCK with {pending} record(s) that never resolved their owner - entering world INCOMPLETE. Unresolved:");
            lock (_pendingLock)
            {
                foreach (var kvp in _pendingFullRecords)
                {
                    var obj = World.ReferenceController?.GetObjectOrNull(kvp.Key);
                    LumoraLogger.Error($"[Sync]   unresolved RefID={kvp.Key} owner={(obj?.GetType().Name ?? "NEVER CREATED")}");
                }
            }
        }

        LumoraLogger.Warn("[Sync] Entering world despite incomplete initial state (see unresolved records above)");
        World.OnFullStateReceived();
    }

    private bool ProcessPendingRecord(PendingRecord record, bool isFull)
    {
        if (World == null || World.ReferenceController == null || World.SyncController == null)
            return false;

        // A field in the first slice can belong to an object in the last. Start its retry
        // budget when the snapshot is in, even on a slow join.
        bool initialState = isFull && !World.IsAuthority && !_initialStateEndTick.HasValue
            && World.InitState == World.InitializationState.InitializingDataModel;
        ulong retryFrom = isFull && _initialStateEndTick is ulong joinedAt
            ? System.Math.Max(record.FirstSeenTick, joinedAt)
            : record.FirstSeenTick;
        if (!initialState && World.SyncTick - retryFrom > PendingRecordMaxAgeTicks)
        {
            DropPendingRecord(record.TargetID, isFull, "expired");
            return true;
        }

        if (!World.ReferenceController.ContainsObject(record.TargetID))
        {
            return false;
        }

        if (!isFull)
        {
            lock (_pendingLock)
            {
                if (_pendingFullRecords.ContainsKey(record.TargetID))
                    return false;
            }
            var syncElement = World.ReferenceController.GetObjectOrNull(record.TargetID) as SyncElement;
            if (syncElement != null && syncElement.IsSyncDirty)
            {
                // defer while local changes are still dirty
                return false;
            }
        }

        var decoded = TryDecodePendingRecord(record, isFull);
        if (decoded)
        {
            if (isFull)
                ClearElementResync(record.TargetID);
            if (isFull && !World.IsAuthority)
            {
                lock (_progressLock) { _initializedComponents++; }
            }
            lock (_pendingLock)
            {
                if (isFull)
                    _pendingFullRecords.Remove(record.TargetID);
                else if (_pendingDeltaRecords.TryGetValue(record.TargetID, out var queue))
                {
                    queue.Dequeue();
                    if (queue.Count == 0)
                        _pendingDeltaRecords.Remove(record.TargetID);
                }
            }
            return true;
        }

        if (!initialState && ++record.Attempts >= PendingRecordMaxAttempts)
        {
            DropPendingRecord(record.TargetID, isFull, "attempts exceeded");
            return true;
        }

        return false;
    }

    private bool TryDecodePendingRecord(PendingRecord record, bool isFull)
    {
        BinaryMessageBatch batch = isFull
            ? new FullBatch(record.SenderStateVersion, record.SenderSyncTick)
            : new DeltaBatch(record.SenderStateVersion, record.SenderSyncTick);
        batch.Sender = record.Sender;
        batch.SenderUser = record.SenderUser;

        try
        {
            var writer = batch.BeginNewDataRecord(record.TargetID);
            if (record.Data.Length > 0)
            {
                writer.Write(record.Data);
            }
            batch.FinishDataRecord(record.TargetID);

            return isFull
                ? World.SyncController.DecodeFullMessage(0, (FullBatch)batch)
                : World.SyncController.DecodeDeltaMessage(0, (DeltaBatch)batch);
        }
        catch (ElementResyncRequiredException ex)
        {
            // base-count mismatch never resolves by waiting, stop retrying and request the element in full
            NoteElementNeedsResync(ex.TargetID, ex.Message);
            DropPendingRecord(record.TargetID, isFull, "collection base-count mismatch");
            return false;
        }
        catch (InvalidOperationException ex)
        {
            // common case, delta on a locally dirty element, keep it pending
            LumoraLogger.Debug($"[Sync] TryDecodePendingRecord: Deferred {record.TargetID} ({(isFull ? "full" : "delta")}) - {ex.Message}");
            return false;
        }
        catch (Exception ex)
        {
            // anything else a decode throws stays this records problem. let it escape and the sync loop sticks on
            // this record every cycle
            // control messages, the join gate and pending-record ageing all stop and the whole bloody world never
            // moves again
            // it retries and ages out like any other -xlinka
            if (record.Attempts == 0)
                LumoraLogger.Warn($"[Sync] TryDecodePendingRecord: {record.TargetID} ({(isFull ? "full" : "delta")}) threw, keeping it pending - {ex.Message}");
            return false;
        }
        finally
        {
            batch.Dispose();
        }
    }

    private void DropPendingRecord(RefID targetId, bool isFull, string reason)
    {
        lock (_pendingLock)
        {
            bool removed = isFull ? _pendingFullRecords.Remove(targetId) : _pendingDeltaRecords.Remove(targetId);
            if (removed && !string.IsNullOrEmpty(reason))
            {
                // Debug not Warn, a joiner can pend+drop dozens of records like its own avatar echoed back before the
                // local copy exists, and a Warn each buries the console in shit -xlinka
                LumoraLogger.Debug($"[Sync] Pending record dropped for {targetId}: {reason}");
            }
        }
    }

    private sealed class PendingRecord
    {
        public RefID TargetID;
        public byte[] Data = null!;
        public IConnection Sender = null!;
        public User SenderUser = null!;
        public ulong SenderStateVersion;
        public ulong SenderSyncTick;
        public ulong FirstSeenTick;
        public int Attempts;
    }

    private void TrackFullBatchProgress(FullBatch fullBatch)
    {
        lock (_progressLock)
        {
            if (!_initialFullBatchReceived)
            {
                _initialFullBatchReceived = true;
                // ExpectedRecords on a slice is the whole world's record count
                _expectedComponents = fullBatch.ExpectedRecords > 0 ? fullBatch.ExpectedRecords : fullBatch.DataRecordCount;
                LumoraLogger.Debug($"[Sync] TrackFullBatchProgress: Expecting {_expectedComponents} components from initial FullBatch");
            }

            for (int i = 0; i < fullBatch.DataRecordCount; i++)
            {
                var record = fullBatch.GetDataRecord(i);
                if (!_receivedComponentIds.Contains(record.TargetID))
                {
                    _receivedComponentIds.Add(record.TargetID);
                    _receivedComponents++;
                }
            }

            LumoraLogger.Debug($"[Sync] TrackFullBatchProgress: Received {_receivedComponents}/{_expectedComponents} components ({(_receivedComponents * 100.0f / _expectedComponents):F1}%)");
        }
    }

    // Running comes from JoinStartDelta, not from this percentage

    public float GetInitializationProgress()
    {
        lock (_progressLock)
        {
            if (!_initialFullBatchReceived || _expectedComponents == 0)
                return 0f;

            return MathF.Min(1f, (float)_initializedComponents / _expectedComponents);
        }
    }

    public string GetInitializationStatus()
    {
        if (World.IsAuthority)
            return "Authority";

        if (World.InitState == World.InitializationState.Failed)
            return "Connection failed";

        if (World.InitState == World.InitializationState.WaitingForJoinGrant)
            return "Waiting for join approval...";

        if (World.InitState == World.InitializationState.InitializingNetwork)
            return "Connecting to session...";

        lock (_progressLock)
        {
            if (!_initialFullBatchReceived)
                return "Waiting for world data...";

            if (_expectedComponents == 0)
                return "Initializing...";

            var progress = (int)((float)_initializedComponents / _expectedComponents * 100f);
            return $"Loading world components... {_initializedComponents}/{_expectedComponents} ({progress}%)";
        }
    }

    // sync loop only, probe and reply stay on one thread and cadence rides the network tick not the render rate
    private void SendClockProbe()
    {
        if (World.IsAuthority || World.State != World.WorldState.Running)
            return;

        var host = Session.Connections.HostConnection;
        if (host == null || !World.SessionClock.TryTakeProbe(out var stamp))
            return;

        var probe = new ControlMessage(ControlMessage.Message.ClockRequest)
        {
            Payload = SessionClock.EncodeProbe(stamp)
        };
        probe.Targets.Add(host);
        EnqueueForTransmission(probe);
    }

    private void ProcessControlMessage(ControlMessage message)
    {
        switch (message.ControlMessageType)
        {
            case ControlMessage.Message.JoinRequest:
                if (World.IsAuthority)
                {
                    if (message.Payload == null || message.Payload.Length == 0)
                    {
                        LumoraLogger.Warn("[Sync] ProcessControlMessage: JoinRequest missing payload");
                        return;
                    }

                    var requestData = LegacyJoinRequestData.Decode(message.Payload);
                    LumoraLogger.Debug($"[Sync] ProcessControlMessage: JoinRequest from '{requestData.UserName}'");
                    Session.Connections.HandleJoinRequest(message.Sender, requestData);
                }
                break;

            case ControlMessage.Message.JoinChallenge:
                if (!World.IsAuthority)
                {
                    if (message.Payload == null || message.Payload.Length == 0)
                    {
                        LumoraLogger.Warn("[Sync] ProcessControlMessage: JoinChallenge missing payload");
                        return;
                    }
                    var challengeData = LegacyJoinChallengeData.Decode(message.Payload);
                    Session.Connections.HandleJoinChallenge(message.Sender, challengeData);
                }
                break;

            case ControlMessage.Message.JoinAuthenticate:
                if (World.IsAuthority)
                {
                    if (message.Payload == null || message.Payload.Length == 0)
                    {
                        LumoraLogger.Warn("[Sync] ProcessControlMessage: JoinAuthenticate missing payload");
                        return;
                    }
                    var authData = LegacyJoinAuthenticateData.Decode(message.Payload);
                    // fire and forget, account verification can hit the backend and the handler grants or rejects
                    // itself
                    // dont block the control-message loop on it -xlinka
                    _ = Session.Connections.HandleJoinAuthenticate(message.Sender, authData);
                }
                break;

            case ControlMessage.Message.JoinGrant:
                if (message.Payload == null || message.Payload.Length == 0)
                {
                    LumoraLogger.Warn("[Sync] ProcessControlMessage: JoinGrant missing payload");
                    return;
                }

                var grantData = LegacyJoinGrantData.Decode(message.Payload);
                LumoraLogger.Debug($"[Sync] ProcessControlMessage: JoinGrant UserID={grantData.AssignedUserID}");

                var assignedRefID = new RefID(grantData.AssignedUserID);

                // wait for the User to sync from the host, the one matching this RefID calls SetLocalUser(this)
                LocalUserRefIDToInit = assignedRefID;
                _pendingLocalUserName = Environment.MachineName;
                _pendingAllocationStart = grantData.AllocationIDStart;
                _pendingAllocationEnd = grantData.AllocationIDEnd;

                LumoraLogger.Debug($"[Sync] ProcessControlMessage: Stored pending local user RefID {assignedRefID} - waiting for User to sync from host");

                Session.World.SetStateVersion(grantData.StateVersion);

                // AllocationIDStart is packed so use its position and add reserved join headroom
                // allocate within the joining users byte rather than the host byte - xlinka
                var userByte = assignedRefID.GetUserByte();
                var grantedStart = new RefID(grantData.AllocationIDStart);
                var startPos = System.Math.Max(grantedStart.GetPosition(), 1UL) + RefIDConstants.USER_JOIN_HEADROOM;
                World.ReferenceController.SetAllocationContext(userByte, startPos);
                World.ReferenceController.SetOwnedStartPosition(userByte, startPos);
                // host mints this user's script ids from here, local allocation never reaches it
                World.ReferenceController.SetScriptFence(userByte, RefIDConstants.ScriptRangeStart(grantedStart.GetPosition()));
                LumoraLogger.Debug($"[Sync] Scoped allocation to user namespace: byte={userByte}, startPos={startPos}");

                Session.World.OnJoinGrantReceived();
                break;

            case ControlMessage.Message.JoinReject:
                var rejectData = message.Payload != null && message.Payload.Length > 0
                    ? LegacyJoinRejectData.Decode(message.Payload)
                    : new LegacyJoinRejectData { Reason = "Join rejected" };
                var reason = string.IsNullOrWhiteSpace(rejectData.Reason) ? "Join rejected" : rejectData.Reason;
                LumoraLogger.Warn($"[Sync] ProcessControlMessage: Join rejected - {reason}");

                if (!World.IsAuthority)
                {
                    World.InitializationFailed(reason);
                    Session.Connections.HostConnection?.Close();
                }
                break;

            case ControlMessage.Message.JoinStartDelta:
                {
                    // a SECOND JoinStartDelta means the host re-sent full state because it saw a hole in our deltas, not a join
                    bool isResync = _initialStateEndTick.HasValue && !World.IsAuthority;

                    LumoraLogger.Debug("[Sync] ProcessControlMessage: JoinStartDelta received - can now accept delta updates");
                    _acceptDeltas = true;
                    _initialStateEndTick ??= World.SyncTick;
                    // last slice is in. release loading on what the initial state created before the world runs a frame
                    // or its components first writes never replicate
                    World.SyncController.ReleaseHeldLoading(IsPendingTarget);
                    if (!World.IsAuthority && World.InitState == World.InitializationState.InitializingDataModel)
                    {
                        // host pushes deltas right after the full batch so staying out of Running can hit the byte
                        // ceiling
                        // and cost a second full-state round trip. undecoded records keep retrying in the background -xlinka
                        int stillPending;
                        lock (_pendingLock) { stillPending = _pendingFullRecords.Count; }
                        if (stillPending > 0)
                        {
                            LumoraLogger.Warn($"[Sync] Entering world with {stillPending} initial record(s) still pending - they'll keep retrying. If content is missing, look above for 'UNRESOLVED TYPE' / 'Unknown component type'.");
                        }
                        LumoraLogger.Log("[Sync] JoinStartDelta: transitioning client world to Running");
                        World.OnFullStateReceived();
                    }
                    if (isResync)
                    {
                        // host refuses deltas until this ack of the pushed state. outgoing counter runs through the repair, so the
                        // ack alone separates rebased from still sending pre-repair ops -xlinka
                        _desynced = false;
                        var host = Session.Connections.HostConnection;
                        if (host != null)
                        {
                            var ack = new ControlMessage(ControlMessage.Message.ResyncComplete);
                            ack.Targets.Add(host);
                            EnqueueForTransmission(ack);
                            LumoraLogger.Log("[Sync] Rebased on host full state - acknowledging resync");
                        }
                    }

                    FlushPendingMessages();
                    break;
                }

            case ControlMessage.Message.ResyncElements:
                HandleResyncElementsRequest(message);
                break;

            case ControlMessage.Message.ResyncComplete:
                if (World.IsAuthority && message.Sender != null)
                {
                    var ackState = GetLinkState(message.Sender);
                    // rebase dont just clear the flag. the peers counter never restarted so the cursor resets from
                    // its next batch
                    ackState?.Rebase();
                    LumoraLogger.Log($"[Sync] {LinkName(message.Sender)} acknowledged its resync - accepting its deltas again from its next batch");
                }
                break;

            case ControlMessage.Message.RequestFullState:
                LumoraLogger.Debug("[Sync] ProcessControlMessage: RequestFullState received from client");

                if (World.IsAuthority && Session.Connections.TryGetUser(message.Sender, out var requestingUser))
                {
                    LumoraLogger.Debug($"[Sync] ProcessControlMessage: Sending full world state to user {requestingUser.UserName.Value}");
                    SendFullWorldState(message.Sender, requestingUser, "peer requested full state");

                    // leave our cursor for ITS deltas alone. the peer lost OUR traffic, its own run never broke,
                    // rebasing would throw away the baseline that catches a real hole in its stream later
                }
                else if (!World.IsAuthority)
                {
                    LumoraLogger.Warn("[Sync] ProcessControlMessage: Non-authority received RequestFullState - ignoring");
                }
                break;

            case ControlMessage.Message.ClockRequest:
                // echo the probers stamp untouched, round trip gets measured on that side so no per-peer clock state here
                if (World.IsAuthority && SessionClock.TryDecodeProbe(message.Payload, out var probeStamp))
                {
                    var clockReply = new ControlMessage(ControlMessage.Message.ClockReply)
                    {
                        Payload = SessionClock.EncodeReply(probeStamp, World.SessionClock.SessionSeconds)
                    };
                    clockReply.Targets.Add(message.Sender);
                    EnqueueForTransmission(clockReply);
                }
                break;

            case ControlMessage.Message.ClockReply:
                if (!World.IsAuthority
                    && SessionClock.TryDecodeReply(message.Payload, out var replyStamp, out var authoritySeconds))
                {
                    World.SessionClock.ReceiveReply(replyStamp, authoritySeconds);
                }
                break;

            case ControlMessage.Message.AccountChange:
                if (World.IsAuthority)
                    Session.Connections.HandleAccountChange(message.Sender, message.Payload);
                break;

            case ControlMessage.Message.AccountChallenge:
                if (!World.IsAuthority)
                    Session.Connections.HandleAccountChallenge(message.Sender, message.Payload);
                break;

            case ControlMessage.Message.AccountProof:
                // off the message loop cos the check makes two accounts service calls
                if (World.IsAuthority)
                    _ = Session.Connections.HandleAccountProof(message.Sender, message.Payload);
                break;

            default:
                LumoraLogger.Log($"[Sync] ProcessControlMessage: {message.ControlMessageType}");
                break;
        }
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;
        _running = false;

        _decodeThreadEvent.Set();
        _encodeThreadEvent.Set();
        _bulkEncodeThreadEvent.Set();
        _syncThreadEvent.Set();
        _refreshFinished.Set();

        _decodeThread?.Join(1000);
        _encodeThread?.Join(1000);
        _bulkEncodeThread?.Join(1000);
        _syncThread?.Join(1000);

        _decodeThreadEvent.Dispose();
        _encodeThreadEvent.Dispose();
        _bulkEncodeThreadEvent.Dispose();
        _syncThreadEvent.Dispose();
        _syncThreadInitEvent.Dispose();
        _refreshFinished.Dispose();
        _lastProcessingStopped.Dispose();
        _changesToConfirm.Clear();
        lock (_pendingLock)
        {
            _pendingFullRecords.Clear();
            _pendingDeltaRecords.Clear();
        }
        while (_pendingDeltaBatches.Count > 0)
        {
            _pendingDeltaBatches.First!.Value.Dispose();
            _pendingDeltaBatches.RemoveFirst();
        }
        _pendingDeltaBytes = 0;
        lock (_linkLock)
        {
            _linkSequences.Clear();
        }
        _elementsAwaitingResync.Clear();
        _resyncRequestQueue.Clear();
        while (_pendingStreamMessages.Count > 0)
        {
            _pendingStreamMessages.Dequeue().Dispose();
        }

        DisposeStreamQueue();

        LumoraLogger.Debug("[Sync] SessionSyncManager disposed");
    }
}
