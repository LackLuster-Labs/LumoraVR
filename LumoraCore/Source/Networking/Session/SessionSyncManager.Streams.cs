// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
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

    // the normal FIFO owns every block. this queue only lends live pose references to the same sync thread - xlinka
    private void EnqueueStream(SyncMessage message)
    {
        if (World.IsAuthority)
        {
            if (message is StreamBundle bundle)
            {
                foreach (var block in bundle.Blocks)
                {
                    block.Sender = bundle.Sender;
                    block.Arrived = bundle.Arrived;
                    block.SenderStateVersion = bundle.SenderStateVersion;
                    block.SenderSyncTick = bundle.SenderSyncTick;
                    _streamCandidates.Enqueue(block);
                }
            }
            else
                _streamCandidates.Enqueue((StreamMessage)message);
        }
        EnqueueForProcessing(message);
        _streamArrived.Set();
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
    }

    // a refresh timeout must not strand relays on a world update still holding the model lock - xlinka
    private bool TakeDataModelLock()
    {
        var hooks = World.HookManager;
        if (hooks == null)
            return true;
        if (!World.IsAuthority)
        {
            hooks.DataModelLock(Thread.CurrentThread);
            return true;
        }
        while (!_isDisposed)
        {
            if (hooks.TryDataModelLock(Thread.CurrentThread))
                return true;
            RelayAhead(stopOnRefresh: false);
            _streamArrived.WaitOne(1);
        }
        return false;
    }

    private bool WaitForRefresh()
    {
        if (!World.IsAuthority)
            return _refreshFinished.WaitOne(1000);
        var handles = _refreshOrStream ??= new WaitHandle[] { _refreshFinished, _streamArrived };
        long until = Environment.TickCount64 + 1000;
        while (!_isDisposed)
        {
            if (_refreshFinished.WaitOne(0))
                return true;
            RelayAhead();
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

    // the world may still be updating. only relay known live owners, using views captured under the model lock - xlinka
    private void RelayAhead(bool stopOnRefresh = true)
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
                    RelayAheadBlock(block);
                }
                catch (Exception ex)
                {
                    LumoraLogger.Warn($"[Sync] Could not relay stream group: {ex.Message}");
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
    }
}
