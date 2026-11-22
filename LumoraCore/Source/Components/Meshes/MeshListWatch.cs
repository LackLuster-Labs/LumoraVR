// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Components.Meshes;

// Lists report add/remove only; subscribe to each entry for in-place edits. Unsubscribe before rebinding restored entries.
internal sealed class MeshListWatch<T>
{
    private readonly SyncFieldList<T> _list;
    private readonly Action<T> _entryChanged;

    public MeshListWatch(SyncFieldList<T> list, Action changed)
    {
        _list = list;
        _entryChanged = _ => changed();
        list.ElementsAdded += (_, index, count) => Follow(index, count, true);
        list.ElementsRemoving += (_, index, count) => Follow(index, count, false);
        list.OnChanged += _ => changed();
        Follow(0, list.Count, true);
    }

    private void Follow(int index, int count, bool follow)
    {
        for (int i = index; i < index + count && i < _list.Count; i++)
        {
            var entry = _list.GetElement(i);
            if (entry == null)
                continue;
            entry.OnChanged -= _entryChanged;
            if (follow)
                entry.OnChanged += _entryChanged;
        }
    }

    // into a reused buffer grown as needed, so a rebuild off the pool reads no synced member
    public static int Copy(SyncFieldList<T> list, ref T[] buffer)
    {
        int count = list.Count;
        if (buffer.Length < count)
            buffer = new T[System.Math.Max(count, buffer.Length * 2)];
        for (int i = 0; i < count; i++)
            buffer[i] = list[i];
        return count;
    }
}
