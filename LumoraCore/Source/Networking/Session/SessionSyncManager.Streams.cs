// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Lumora.Core.Networking.Streams;
using Lumora.Core.Networking.Sync;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Networking.Session;

public partial class SessionSyncManager
{
    private readonly ConcurrentQueue<StreamMessage> _streamCandidates = new();
    private readonly AutoResetEvent _streamArrived = new(false);
    private WaitHandle[]? _refreshOrStream;
    private readonly Dictionary<ulong, IStream> _streamOwners = new();
    private readonly List<ulong> _deadStreamOwners = new();
    private int _streamOwnersSweep;

    public long StreamGroupsRelayedAhead { get; private set; }

    // AUDIO DOESNT WAIT FOR THE WORLD
    // the sync thread only got to audio between world frames, so a half second frame was half a second of nothing and
    // then a lump, on the host relaying and on every listener. while it waits for the world now it plays and relays
    // everyone elses audio. only streams the model lock vouched for and only the next block of a users group, so nothing
    // goes out of order
    // this machines own audio never goes early. muted means nothing is sent, and a mute or push to talk only counts once
    // a frame has run, so own audio waits for the locked gather after a frame that saw the state, see
    // EncodedAudioStream.GateAt -xlinka

    // decode thread only, blocks counted per user and group as they land. never trimmed, one entry per group anyone had
    private readonly Dictionary<(ulong User, ushort Group), long> _blocksLanded = new();
    // sync thread only, the newest block per user and group that went in, early or under the lock
    private readonly Dictionary<(ulong User, ushort Group), long> _blocksTaken = new();
    // sync thread only, other peoples audio streams learned under the lock and the setup each group was learned at
    private readonly Dictionary<ulong, EncodedAudioStream> _aheadAudio = new();
    private readonly Dictionary<(ulong User, ushort Group), uint> _learnedGroups = new();
    // past this the marks go whole, a live group then waits one locked block before it goes early again
    private const int MostGroupMarks = 4096;

    // the normal FIFO owns every block. this queue only lends live references to the same sync thread - xlinka
    private void EnqueueStream(SyncMessage message)
    {
        if (message is StreamBundle bundle)
        {
            foreach (var block in bundle.Blocks)
            {
                block.Sender = bundle.Sender;
                block.Arrived = bundle.Arrived;
                block.SenderStateVersion = bundle.SenderStateVersion;
                block.SenderSyncTick = bundle.SenderSyncTick;
                Number(block);
                _streamCandidates.Enqueue(block);
            }
        }
        else if (message is StreamMessage single)
        {
            Number(single);
            _streamCandidates.Enqueue(single);
        }
        EnqueueForProcessing(message);
        _streamArrived.Set();
    }

    private void Number(StreamMessage block)
    {
        ref long landed = ref CollectionsMarshal.GetValueRefOrAddDefault(_blocksLanded, (block.UserID, block.StreamGroup), out _);
        block.Order = ++landed;
    }

    private static void MarkStreamConsumed(SyncMessage message)
    {
        if (message is StreamMessage stream)
            stream.Consumed = true;
        else if (message is StreamBundle bundle)
        {
            foreach (var block in bundle.Blocks)
                block.Consumed = true;
        }
    }

    private void PruneStreamCandidates()
    {
        while (_streamCandidates.TryPeek(out var block) && block.Consumed)
            _streamCandidates.TryDequeue(out _);
    }

    private void SweepStreamOwners()
    {
        if (++_streamOwnersSweep < 600)
            return;
        _streamOwnersSweep = 0;
        foreach (var (id, stream) in _streamOwners)
        {
            if (stream.IsDestroyed || stream.Owner == null || stream.Owner.IsDisposed)
                _deadStreamOwners.Add(id);
        }
        foreach (ulong id in _deadStreamOwners)
            _streamOwners.Remove(id);
        _deadStreamOwners.Clear();
        foreach (var (id, audio) in _aheadAudio)
        {
            if (audio.IsDestroyed || audio.Owner == null || audio.Owner.IsDisposed)
                _deadStreamOwners.Add(id);
        }
        foreach (ulong id in _deadStreamOwners)
            _aheadAudio.Remove(id);
        _deadStreamOwners.Clear();
        if (_blocksTaken.Count > MostGroupMarks)
            _blocksTaken.Clear();
        if (_learnedGroups.Count > MostGroupMarks)
            _learnedGroups.Clear();
    }

    // LUMORA_AUDIO_AHEAD=0 puts audio back on the locked path only, as it was before -xlinka
    private static readonly bool AudioAheadOn = Environment.GetEnvironmentVariable("LUMORA_AUDIO_AHEAD") != "0";

    private bool AheadWanted => AudioAheadOn && _aheadAudio.Count > 0;

    // a refresh timeout must not strand relays on a world update still holding the model lock - xlinka
    // a guest with audio to play waits the same way, a blocking wait there was the world's stall in silence
    private bool TakeDataModelLock()
    {
        var hooks = World.HookManager;
        if (hooks == null)
            return true;
        if (!World.IsAuthority && !AheadWanted)
        {
            hooks.DataModelLock(Thread.CurrentThread);
            return true;
        }
        // the turn is a host's, a guest with audio ahead polls as it did -xlinka
        if (!HookManager.SyncTurn || !World.IsAuthority)
        {
            while (!_isDisposed)
            {
                if (hooks.TryDataModelLock(Thread.CurrentThread))
                    return true;
                RunAhead(stopOnRefresh: false);
                _streamArrived.WaitOne(1);
            }
            return false;
        }
        var wakes = _lockOrStream ??= new WaitHandle[] { _streamArrived, hooks.LetGo };
        hooks.SyncWaiting = true;
        try
        {
            while (!_isDisposed)
            {
                if (hooks.TryDataModelLock(Thread.CurrentThread))
                    return true;
                RunAhead(stopOnRefresh: false);
                WaitHandle.WaitAny(wakes, 1);
            }
            return false;
        }
        finally
        {
            hooks.SyncWaiting = false;
        }
    }

    private WaitHandle[]? _lockOrStream;

    private bool WaitForRefresh()
    {
        if (!World.IsAuthority && !AheadWanted)
            return _refreshFinished.WaitOne(1000);
        var handles = _refreshOrStream ??= new WaitHandle[] { _refreshFinished, _streamArrived };
        long until = Environment.TickCount64 + 1000;
        while (!_isDisposed)
        {
            if (_refreshFinished.WaitOne(0))
                return true;
            RunAhead();
            long left = until - Environment.TickCount64;
            if (left <= 0)
                break;
            if (!_streamCandidates.IsEmpty)
                continue;
            if (WaitHandle.WaitAny(handles, (int)left) == 0)
                return true;
        }
        return _refreshFinished.WaitOne(0);
    }

    // the world may still be updating. relay and play only what views and streams captured under the model lock vouch
    // for - xlinka
    private void RunAhead(bool stopOnRefresh = true)
    {
        if (_streamCandidates.IsEmpty)
            return;
        var interest = Interest;
        interest.HoldViews = true;
        long until = Stopwatch.GetTimestamp() + ApplySliceTicks;
        try
        {
            while (!_isDisposed && (!stopOnRefresh || !_refreshFinished.WaitOne(0)) && _streamCandidates.TryDequeue(out var block))
            {
                try
                {
                    if (!AudioAhead(block) && World.IsAuthority)
                        RelayAheadBlock(block);
                }
                catch (Exception ex)
                {
                    LumoraLogger.Warn($"[Sync] Could not take a stream group early: {ex.Message}");
                    block.RelayRejected = true;
                }
                if (Stopwatch.GetTimestamp() >= until)
                    break;
            }
            FlushRelay();
        }
        finally
        {
            interest.HoldViews = false;
        }
    }

    private void RelayAheadBlock(StreamMessage block)
    {
        if (block.Consumed)
            return;
        if (World.State == World.WorldState.Running && block.Sender != null
            && Session.Connections.TryGetUser(block.Sender, out var owner) && owner != null && !owner.IsDisposed
            && (ulong)owner.ReferenceID == block.UserID && block.StreamStateVersion == owner.StreamConfigurationVersion
            && OwnersKnown(block, owner) && Interest.CanRelayAhead(owner, block.StreamGroup))
        {
            if (!StreamBudgetAllows(owner, block))
            {
                block.RelayRejected = true;
                return;
            }
            AddStreamTargets(block, excludeSender: true);
            Interest.ThinTargets(block, owner, Session.Connections, LinkBehindTest);
            QueueRelay(block);
            block.RelayedAhead = true;
            StreamGroupsRelayedAhead++;
        }
    }

    // false leaves the block whole to the locked path. the host relays it first like the locked path would, then
    // plays it here too, its Heard was set by the relay's listener pick
    private bool AudioAhead(StreamMessage block)
    {
        if (!AudioAheadOn || block.Consumed || block.RelayRejected || block.Order <= 0 || _aheadAudio.Count == 0
            || block.IsOutdated || World.State != World.WorldState.Running)
            return false;
        var key = (block.UserID, block.StreamGroup);
        _blocksTaken.TryGetValue(key, out long taken);
        if (block.Order != taken + 1 || !AllAheadAudio(block))
            return false;
        if (World.IsAuthority)
        {
            if (block.Sender == null || !Session.Connections.TryGetUser(block.Sender, out var owner) || owner == null
                || owner.IsDisposed || (ulong)owner.ReferenceID != block.UserID
                || block.StreamStateVersion != owner.StreamConfigurationVersion
                || !OwnersKnown(block, owner) || !Interest.CanRelayAudioAhead(owner, block.StreamGroup))
                return false;
            _blocksTaken[key] = block.Order;
            if (!StreamBudgetAllows(owner, block))
            {
                block.RelayRejected = true;
                return true;
            }
            AddStreamTargets(block, excludeSender: true);
            Interest.ThinTargets(block, owner, Session.Connections, LinkBehindTest);
            QueueRelay(block);
            block.RelayedAhead = true;
            StreamGroupsRelayedAhead++;
        }
        _blocksTaken[key] = block.Order;
        if (Stopwatch.GetTimestamp() - _lockedGatherAt >= _lateTicks)
            _latePlayed++;
        PlayAhead(block);
        return true;
    }

    // every entry a learned audio stream of the block's user that would play under the lock too
    private bool AllAheadAudio(StreamMessage block)
    {
        var data = block.GetData();
        if (!data.TryGetBuffer(out var buffer))
            return false;
        var bytes = buffer.AsSpan(0, (int)data.Length);
        ulong previous = block.UserID;
        int position = 0;
        bool any = false;
        while (position < bytes.Length)
        {
            if (!StreamEntryCodec.Next(bytes, ref position, ref previous, out ulong id, out int length)
                || !_aheadAudio.TryGetValue(id, out var stream) || !Playable(stream, block))
                return false;
            position += length;
            any = true;
        }
        return any;
    }

    // the checks ApplyStreams makes, on fields that are plain reads from here
    private static bool Playable(EncodedAudioStream stream, StreamMessage block)
    {
        if (stream.IsDestroyed)
            return false;
        var owner = stream.Owner;
        return owner != null && !owner.IsDisposed && (ulong)owner.ReferenceID == block.UserID && !owner.IsLocal
            && block.StreamStateVersion >= owner.StreamConfigurationVersion && stream.Active;
    }

    private void PlayAhead(StreamMessage block)
    {
        block.DecodedAhead = true;
        var data = block.GetData();
        // left open, a host relay copied the bytes already and the locked pass still disposes the block
        using var reader = new BinaryReader(data, System.Text.Encoding.UTF8, leaveOpen: true);
        ulong previous = block.UserID;
        try
        {
            while (data.Position < data.Length)
            {
                if (!StreamEntryCodec.Next(reader, ref previous, out ulong id, out int length))
                    break;
                long next = data.Position + length;
                if (_aheadAudio.TryGetValue(id, out var stream))
                {
                    block.EntryLength = length;
                    stream.Decode(reader, block);
                }
                data.Position = next;
            }
        }
        catch (EndOfStreamException)
        {
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"[Sync] An audio group played early would not decode, the rest of it is dropped: {ex.Message}");
        }
    }

    // the locked path took this one, early ones of its group may follow on
    private void NoteTaken(StreamMessage block)
    {
        if (block.Order <= 0)
            return;
        var key = (block.UserID, block.StreamGroup);
        if (!_blocksTaken.TryGetValue(key, out long taken) || block.Order > taken)
            _blocksTaken[key] = block.Order;
    }

    // under the model lock, the audio streams a block names. once per group and setup, a stream not here yet gets looked
    // for again on the next block
    private void LearnAheadAudio(StreamMessage block)
    {
        var key = (block.UserID, block.StreamGroup);
        if (_learnedGroups.TryGetValue(key, out uint version) && version == block.StreamStateVersion)
            return;
        var references = World.ReferenceController;
        var data = block.GetData();
        if (references == null || !data.TryGetBuffer(out var buffer))
            return;
        var bytes = buffer.AsSpan(0, (int)data.Length);
        ulong previous = block.UserID;
        int position = 0;
        bool whole = true;
        while (position < bytes.Length)
        {
            if (!StreamEntryCodec.Next(bytes, ref position, ref previous, out ulong id, out int length))
                return;
            var stream = references.GetObjectOrNull(new RefID(id)) as IStream;
            if (stream == null)
                whole = false;
            else if (stream is EncodedAudioStream audio && !audio.IsDestroyed && audio.Owner is { } owner
                && (ulong)owner.ReferenceID == block.UserID && !owner.IsLocal)
                _aheadAudio[id] = audio;
            position += length;
        }
        if (whole)
            _learnedGroups[key] = block.StreamStateVersion;
    }

    // HOW LATE THE WORLD IS
    // two usual cycles since the last locked gather, 25 to 60 ms. a group from someone else that plays past that counts
    // toward the line below, so a live log shows the early path working -xlinka
    private const double LeastLate = 0.025;
    private const double MostLate = 0.060;
    private const double LongestUsualCycle = 0.1;
    private double _usualCycle = 1.0 / 60;
    private long _lateTicks = (long)(2.0 / 60 * Stopwatch.Frequency);
    private long _lockedGatherAt = long.MaxValue / 2;

    // what went early while the world was late, a line per half minute when it was about a second of voice or more, so
    // a live log shows it working and a stray slow frame says nothing
    private const int LateWorthALine = 50;
    private long _latePlayed;
    private long _lateReportedAt;

    // under the model lock after the gather
    private void NoteLockedGather()
    {
        long now = Stopwatch.GetTimestamp();
        if (now > _lockedGatherAt)
        {
            double cycle = System.Math.Min((now - _lockedGatherAt) / (double)Stopwatch.Frequency, LongestUsualCycle);
            _usualCycle += (cycle - _usualCycle) * 0.05;
            _lateTicks = (long)(System.Math.Clamp(2 * _usualCycle, LeastLate, MostLate) * Stopwatch.Frequency);
        }
        _lockedGatherAt = now;
        ReportLate();
    }

    private void ReportLate()
    {
        long now = Stopwatch.GetTimestamp();
        if (now - _lateReportedAt < 30 * Stopwatch.Frequency)
            return;
        _lateReportedAt = now;
        if (_latePlayed >= LateWorthALine)
            LumoraLogger.Log($"[Sync] Audio kept moving while the world was late: {_latePlayed} group(s) from others played or relayed, last 30 s");
        _latePlayed = 0;
    }

    // ownership is learned under the lock, after the full check. retain the stream so disposal invalidates it - xlinka
    private void RememberOwners(StreamMessage message, User owner)
    {
        var data = message.GetData();
        if (!data.TryGetBuffer(out var buffer))
            return;
        var bytes = buffer.AsSpan(0, (int)data.Length);
        ulong previous = message.UserID;
        int position = 0;
        while (position < bytes.Length)
        {
            if (!StreamEntryCodec.Next(bytes, ref position, ref previous, out ulong id, out int length))
                return;
            if (World.ReferenceController?.GetObjectOrNull(new RefID(id)) is IStream stream
                && !stream.IsDestroyed && ReferenceEquals(stream.Owner, owner))
                _streamOwners[id] = stream;
            position += length;
        }
    }

    private bool OwnersKnown(StreamMessage message, User owner)
    {
        var data = message.GetData();
        if (!data.TryGetBuffer(out var buffer))
            return false;
        var bytes = buffer.AsSpan(0, (int)data.Length);
        ulong previous = message.UserID;
        int position = 0;
        while (position < bytes.Length)
        {
            if (!StreamEntryCodec.Next(bytes, ref position, ref previous, out ulong id, out int length))
                return false;
            if (!_streamOwners.TryGetValue(id, out var stream) || stream.IsDestroyed
                || !ReferenceEquals(stream.Owner, owner))
                return false;
            position += length;
        }
        return true;
    }

    private void DisposeStreamQueue()
    {
        while (_streamCandidates.TryDequeue(out _)) { }
        _streamArrived.Dispose();
        _streamOwners.Clear();
        _deadStreamOwners.Clear();
        _aheadAudio.Clear();
    }
}
