// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Networking.Streams;

public class StreamGroup
{
    private readonly List<IStream> _streams = new();

    public ushort GroupIndex { get; }

    public StreamGroupManager Manager { get; }

    public uint LastConfigurationVersion { get; private set; }

    public int StreamCount => _streams.Count;

    public IReadOnlyList<IStream> Streams => _streams;

    public StreamGroup(StreamGroupManager manager, ushort index)
    {
        Manager = manager;
        GroupIndex = index;
    }

    // once, a stream listed twice gets encoded twice in every message of its group
    public void AssignStream(IStream stream)
    {
        if (_streams.Contains(stream))
            return;
        _streams.Add(stream);
        GroupModified();
    }

    public bool Contains(IStream stream) => _streams.Contains(stream);

    public void RemoveStream(IStream stream)
    {
        _streams.Remove(stream);
        GroupModified();
    }

    public void GroupModified()
    {
        if (Manager?.User?.IsLocal == true)
        {
            Manager.User.StreamConfigurationChanged();
            LastConfigurationVersion = Manager.User.StreamConfigurationVersion;
        }
    }
}
