// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Networking.Dmx;

// open universes on this machine. the slot also identifies a receiver in a poll reply, replies from one IP are split by it
internal static class DmxUniverses
{
    private static readonly bool[] Taken = new bool[DmxRules.MaxUniverses];

    public static string TooMany => $"Too many DMX universes are open on this machine (limit {DmxRules.MaxUniverses})";

    internal static int OpenCount
    {
        get
        {
            lock (Taken)
                return Array.FindAll(Taken, taken => taken).Length;
        }
    }

    public static bool TryTake(out int slot)
    {
        lock (Taken)
        {
            slot = Array.IndexOf(Taken, false);
            if (slot < 0)
                return false;
            Taken[slot] = true;
            return true;
        }
    }

    public static void Release(int slot)
    {
        if (slot < 0)
            return;
        lock (Taken)
            Taken[slot] = false;
    }
}
