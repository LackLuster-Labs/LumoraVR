// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Scripting;

// a search by name or tag only reads slots, their children and their labels, so only a slot coming, going or moving
// or a label changing throws the results away. a component made anywhere no longer does - xlinka
internal sealed class ScriptSearchCache
{
    private const int Most = 256;

    private readonly Dictionary<Key, Slot?> _found = new();
    private int _children = -1;
    private int _labels = -1;

    internal readonly record struct Key(Slot From, string Text, byte Kind, int Depth);

    public const byte ByName = 0;
    public const byte ByNamePartial = 1;
    public const byte ByNameAnyCase = 2;
    public const byte ByTag = 4;

    public static long Hits;
    public static long Walks;

    public bool TryGet(in Key key, out Slot? found)
    {
        int children = Slot.ChildrenEpoch;
        int labels = Slot.LabelEpoch;
        if (children != _children || labels != _labels)
        {
            _found.Clear();
            _children = children;
            _labels = labels;
            found = null;
            Walks++;
            return false;
        }
        // a walk never hands back a destroyed slot, nor does the cache
        if (_found.TryGetValue(key, out found) && found is not { IsDestroyed: true })
        {
            Hits++;
            return true;
        }
        found = null;
        Walks++;
        return false;
    }

    // only cached if the tree didn't change since TryGet
    public void Keep(in Key key, Slot? found)
    {
        if (Slot.ChildrenEpoch != _children || Slot.LabelEpoch != _labels)
            return;
        if (_found.Count >= Most)
            _found.Clear();
        _found[key] = found;
    }
}
