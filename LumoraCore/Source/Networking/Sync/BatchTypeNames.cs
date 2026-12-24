// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;

namespace Lumora.Core.Networking.Sync;

// a component type the session table doesn't hold yet goes in a batch inline, its length then its full name. read
// straight off the payload, no record decoded and nothing applied, so the sync thread can ready those types before the
// apply takes the data-model lock. a name that isn't one is only a lookup that finds nothing -xlinka
internal static class BatchTypeNames
{
    private static ReadOnlySpan<byte> Lead => "Lumora."u8;
    private const int LongestName = 2048;
    private const int MostUnknown = 4096;
    // misses walk every loaded assembly, a batch stuffed with names that look right stops costing the sync thread here
    private const int MostMissesPerBatch = 128;

    // a miss walks every loaded assembly, so names that resolved to nothing are kept
    private static readonly HashSet<string> Unknown = new(StringComparer.Ordinal);

    // the concrete worker types the payload names, each once
    public static void Collect(ReadOnlySpan<byte> payload, HashSet<Type> into)
    {
        int from = 0;
        int misses = 0;
        while (from < payload.Length && misses < MostMissesPerBatch)
        {
            int found = payload[from..].IndexOf(Lead);
            if (found < 0)
                return;
            int at = from + found;
            from = at + Lead.Length;
            // the 7-bit length right before, one byte or two with the low seven bits first
            if (at < 1 || payload[at - 1] >= 0x80)
                continue;
            if (!Take(payload, at, payload[at - 1], into))
                misses++;
            if (at >= 2 && payload[at - 2] >= 0x80 && !Take(payload, at, (payload[at - 2] & 0x7F) | (payload[at - 1] << 7), into))
                misses++;
        }
    }

    // false only when a lookup ran and found no type at all
    private static bool Take(ReadOnlySpan<byte> payload, int at, int length, HashSet<Type> into)
    {
        if (length <= Lead.Length || length > LongestName || at + length > payload.Length)
            return true;
        var name = payload.Slice(at, length);
        if (!LooksLikeTypeName(name))
            return true;
        string typeName = Encoding.ASCII.GetString(name);
        lock (Unknown)
        {
            if (Unknown.Contains(typeName))
                return true;
        }
        bool found = WorkerManager.TryGetType(typeName, out var type) && type != null;
        if (found && typeof(Worker).IsAssignableFrom(type) && !type!.IsAbstract && !type.ContainsGenericParameters)
        {
            into.Add(type);
            return true;
        }
        lock (Unknown)
        {
            if (Unknown.Count < MostUnknown)
                Unknown.Add(typeName);
        }
        return found;
    }

    // a full type name: printable, generic arguments in balanced brackets, no comma or space outside them, so a name
    // that starts inside another one's argument list never gets looked up
    private static bool LooksLikeTypeName(ReadOnlySpan<byte> name)
    {
        int depth = 0;
        foreach (byte b in name)
        {
            if (b < 0x21 && b != 0x20 || b > 0x7E)
                return false;
            if (b == (byte)'[')
                depth++;
            else if (b == (byte)']' && --depth < 0)
                return false;
            else if (depth == 0 && (b == (byte)',' || b == (byte)' '))
                return false;
        }
        byte last = name[^1];
        return depth == 0 && (last == (byte)']' || last == (byte)'_' || char.IsAsciiLetterOrDigit((char)last));
    }
}
