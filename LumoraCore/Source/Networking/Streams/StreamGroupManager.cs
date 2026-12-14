// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Linq;

namespace Lumora.Core.Networking.Streams;

public class StreamGroupManager
{
    private readonly Dictionary<ushort, string> _indexToName = new();
    private readonly Dictionary<string, ushort> _nameToIndex = new();
    private readonly Dictionary<ushort, StreamGroup> _groups = new();

    public User User { get; }

    public IEnumerable<StreamGroup> Groups => _groups.Values;

    public StreamGroupManager(User user)
    {
        User = user;
    }

    public ushort GetGroupIndex(string groupName)
    {
        if (_nameToIndex.TryGetValue(groupName, out var index))
            return index;

        index = _nameToIndex.Count == 0
            ? (ushort)1
            : (ushort)(_nameToIndex.Values.Max() + 1);

        _nameToIndex[groupName] = index;
        _indexToName[index] = groupName;

        return index;
    }

    public string GetGroupName(ushort index)
    {
        return (_indexToName.TryGetValue(index, out var name) ? name : null) ?? null!;
    }

    public void AssignToGroup(IStream stream, ushort? oldGroupIndex)
    {
        if (oldGroupIndex.HasValue)
            RemoveFromGroup(stream, oldGroupIndex.Value);

        // only the group its index names. one left in another group too goes out in that groups message as well,
        // thats
        // how a body stream ends up riding with the voice and the body never gets thinned, sneaky shit -xlinka
        List<ushort>? stale = null;
        foreach (var (index, group) in _groups)
        {
            if (index != stream.GroupIndex && group.Contains(stream))
                (stale ??= new List<ushort>()).Add(index);
        }
        if (stale != null)
        {
            foreach (var index in stale)
                RemoveFromGroup(stream, index);
        }

        if (!_groups.TryGetValue(stream.GroupIndex, out var newGroup))
        {
            newGroup = new StreamGroup(this, stream.GroupIndex);
            _groups[stream.GroupIndex] = newGroup;
        }
        newGroup.AssignStream(stream);
    }

    public void RemoveStream(IStream stream) => RemoveFromGroup(stream, stream.GroupIndex);

    private void RemoveFromGroup(IStream stream, ushort groupIndex)
    {
        if (!_groups.TryGetValue(groupIndex, out var group))
            return;
        group.RemoveStream(stream);
        if (group.StreamCount != 0)
            return;
        _groups.Remove(groupIndex);
        if (User?.IsLocal == true && _indexToName.Remove(groupIndex, out var name))
            _nameToIndex.Remove(name);
    }

    public void StreamModified(IStream stream)
    {
        if (User?.IsLocal == true && _groups.TryGetValue(stream.GroupIndex, out var group))
        {
            group.GroupModified();
        }
    }

    public StreamGroup GetGroup(ushort index)
    {
        return (_groups.TryGetValue(index, out var group) ? group : null) ?? null!;
    }

    public bool ContainsStream(IStream stream)
    {
        if (_groups.TryGetValue(stream.GroupIndex, out var group))
        {
            return group.Streams.Contains(stream);
        }
        return false;
    }

    public void Clear()
    {
        _groups.Clear();
        _nameToIndex.Clear();
        _indexToName.Clear();
    }
}
