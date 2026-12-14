// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;

namespace Lumora.Audio;

// box swapped by reference so the audio thread never waits or sees half a change
// one writer at a time. pushing an equal value is free
internal sealed class StagedSettings<T> where T : struct, IEquatable<T>
{
    private sealed class Box
    {
        public readonly T Value;

        public Box(in T value) => Value = value;
    }

    private Box _staged;
    private Box _taken;

    public StagedSettings(in T initial)
    {
        _staged = new Box(initial);
        _taken = _staged;
    }

    // any thread, last written value
    public T Value => Volatile.Read(ref _staged).Value;

    // audio thread, what the last Take picked up
    public ref readonly T Current => ref _taken.Value;

    public void Write(in T value)
    {
        if (Volatile.Read(ref _staged).Value.Equals(value))
            return;
        Volatile.Write(ref _staged, new Box(value));
    }

    // audio thread. true if something written since the last call became Current
    public bool Take()
    {
        var box = Volatile.Read(ref _staged);
        if (ReferenceEquals(box, _taken))
            return false;
        _taken = box;
        return true;
    }
}
