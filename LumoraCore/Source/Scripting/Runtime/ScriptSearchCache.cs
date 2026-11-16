// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Scripting;

internal sealed class ScriptSearchCache
{
    private const int Most = 256;

    private readonly Dictionary<Key, Slot?> _found = new();
    private int _structure = -1;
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
        int structure = Slot.StructureEpoch;
        int labels = Slot.LabelEpoch;
        if (structure != _structure || labels != _labels)
        {
            _found.Clear();
            _structure = structure;
            _labels = labels;
            found = null;
            Walks++;
            return false;
        }
        if (_found.TryGetValue(key, out found))
        {
            Hits++;
            return true;
        }
        Walks++;
        return false;
    }

    // only cached if the tree didn't change since TryGet
    public void Keep(in Key key, Slot? found)
    {
        if (Slot.StructureEpoch != _structure || Slot.LabelEpoch != _labels)
            return;
        if (_found.Count >= Most)
            _found.Clear();
        _found[key] = found;
    }
}
