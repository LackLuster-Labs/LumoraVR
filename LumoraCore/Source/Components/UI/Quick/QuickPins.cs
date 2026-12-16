// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Components.UI;

public static class QuickPins
{
    public enum Kind
    {
        World,
        Avatar,
        Friend,
    }

    public sealed record Pin(Kind Kind, string Id, string Name, string? Picture);

    // raised on the main thread, also when only the menus own buttons moved
    public static event Action? Changed
    {
        add => QuickLayout.Changed += value;
        remove => QuickLayout.Changed -= value;
    }

    public static IReadOnlyList<Pin> All => QuickLayout.Pins;

    public static bool Has(Kind kind, string id) => QuickLayout.PinOf(QuickLayout.IdOf(kind, id)) != null;

    // false when its on already or the stored layout is full
    public static bool Add(Kind kind, string id, string name, string? picture)
        => QuickLayout.AddPin(new Pin(kind, id, name, picture));

    public static void Remove(Kind kind, string id) => QuickLayout.Remove(QuickLayout.IdOf(kind, id));
}
