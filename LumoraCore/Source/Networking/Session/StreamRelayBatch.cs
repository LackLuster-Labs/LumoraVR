// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using Lumora.Core.Networking.Sync;
using Lumora.Nexus.Transport;

namespace Lumora.Core.Networking.Session;

// copy each group once under the model lock then build per-receiver bundles on the encode thread - xlinka
internal sealed class StreamRelayBatch : SyncMessage
{
    // past this a batch is let go after it is sent instead of kept for the next cycle
    private const int MaxKeptBytes = 256 * 1024;

    private readonly MemoryStream _blocks = new();
    private readonly BinaryWriter _writer;
    private readonly List<(int Offset, int Length, int TargetStart, int TargetCount)> _groups = new();
    private readonly List<IConnection> _targets = new();
    private readonly Dictionary<IConnection, List<int>> _byReceiver = new();
    private readonly Stack<List<int>> _spareLists = new();

    public override MessageType MessageType => MessageType.StreamBundle;
    public override bool Reliable => false;

    public int Count => _groups.Count;

    public bool Keep => _blocks.Capacity <= MaxKeptBytes;

    public StreamRelayBatch()
        : base(0, 0)
    {
        _writer = new BinaryWriter(_blocks);
    }

    public void Begin(ulong stateVersion, ulong syncTick)
    {
        SenderStateVersion = stateVersion;
        SenderSyncTick = syncTick;
        _blocks.SetLength(0);
        _groups.Clear();
        _targets.Clear();
    }

    // takes the group and its targets, the group's target list is left empty
    public void Add(StreamMessage group)
    {
        var targets = group.Targets;
        if (targets.Count == 0)
            return;
        int offset = (int)_blocks.Length;
        group.WriteBlock(_writer);
        _writer.Flush();
        _groups.Add((offset, (int)_blocks.Length - offset, _targets.Count, targets.Count));
        _targets.AddRange(targets);
        targets.Clear();
    }

    public int Send(MemoryStream output, BinaryWriter writer, Action<IConnection, byte[], int> send)
    {
        for (int g = 0; g < _groups.Count; g++)
        {
            var (_, _, start, count) = _groups[g];
            for (int t = start; t < start + count; t++)
            {
                var receiver = _targets[t];
                if (!_byReceiver.TryGetValue(receiver, out var list))
                {
                    list = _spareLists.Count > 0 ? _spareLists.Pop() : new List<int>();
                    _byReceiver[receiver] = list;
                }
                list.Add(g);
            }
        }

        var blocks = _blocks.GetBuffer();
        int sent = 0;
        foreach (var (receiver, list) in _byReceiver)
        {
            int first = 0;
            while (first < list.Count)
            {
                // as many as fit, always at least one, a lone group bigger than a bundle goes alone
                int bytes = _groups[list[first]].Length;
                int end = first + 1;
                while (end < list.Count && end - first < StreamBundle.MaxBlocks
                       && bytes + _groups[list[end]].Length <= StreamBundle.MaxBytes)
                {
                    bytes += _groups[list[end]].Length;
                    end++;
                }

                output.SetLength(0);
                StreamBundle.WriteHeader(writer, SenderStateVersion, SenderSyncTick, end - first);
                for (int i = first; i < end; i++)
                {
                    var group = _groups[list[i]];
                    writer.Write(blocks, group.Offset, group.Length);
                }
                writer.Flush();
                send(receiver, output.GetBuffer(), (int)output.Length);
                sent++;
                first = end;
            }
        }

        // a kept batch holds no links
        foreach (var list in _byReceiver.Values)
        {
            list.Clear();
            _spareLists.Push(list);
        }
        _byReceiver.Clear();
        _targets.Clear();
        return sent;
    }

    // never framed whole, Send frames the bundles its sorted into
    public override byte[] Encode() => throw new NotSupportedException("a relay batch is sent as bundles");

    public override void Dispose()
    {
        base.Dispose();
        _writer.Dispose();
        _blocks.Dispose();
    }
}
