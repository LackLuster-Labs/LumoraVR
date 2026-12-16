// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Boards;

// a line of Text that starts with [ ] or [x] is a tick box
public abstract class WrittenEntry : BoardEntry
{
    public readonly Sync<string> Text = new(string.Empty);
    // yyyy-MM-dd with no time zone so its the same day everywhere, empty = none
    public readonly Sync<string> Day = new(string.Empty);
    public readonly Sync<BoardColour> Colour = new();

    [NonPersistent]
    [DontCopy]
    public readonly SyncRef<User> HeldBy = new();
    [NonPersistent]
    [DontCopy]
    public readonly Sync<float2> HeldAt = new();
    [NonPersistent]
    [DontCopy]
    public readonly SyncRef<User> WritingBy = new();

    internal override Sync<string> Words => Text;

    internal override int Look() => HashCode.Combine(base.Look(), Text.Value, Day.Value, Colour.Value, HeldBy.Target, WritingBy.Target);

    internal override IEnumerable<IField> Fields()
    {
        yield return Title;
        yield return Text;
        yield return Day;
        yield return Colour;
    }
}
