// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Lumora.Script;

// sampled inclusive host-call costs. direct imports and generated code are outside this measurement - xlinka
public sealed class NodeCosts
{
    public const int Every = 16;

    public sealed class Entry
    {
        public readonly string Node;
        internal int Countdown = 1;
        internal long Calls;
        internal long Timed;
        internal long TimedTicks;
        internal long TimedBytes;
        // calls between samples long enough to show on the millisecond clock, counted whole
        internal long SlowCalls;
        internal long SlowMs;

        internal Entry(string node) => Node = node;

        internal double EstimatedMs => SlowMs + (Timed == 0 ? 0.0 : TimedTicks * 1000.0 / Stopwatch.Frequency / Timed * (Calls - SlowCalls));

        internal long EstimatedBytes => Timed == 0 ? 0 : TimedBytes / Timed * Calls;
    }

    private readonly List<Entry> _entries = new();

    // link time, one per import
    public Entry For(string node)
    {
        foreach (var entry in _entries)
        {
            if (entry.Node == node)
                return entry;
        }
        var made = new Entry(node);
        _entries.Add(made);
        return made;
    }

    public bool Any
    {
        get
        {
            foreach (var entry in _entries)
            {
                if (entry.Calls > 0)
                    return true;
            }
            return false;
        }
    }

    public string Take(int shown = 3)
    {
        if (!Any)
            return string.Empty;
        var heavy = new List<Entry>();
        foreach (var entry in _entries)
        {
            if (entry.Calls == 0)
                continue;
            heavy.Add(entry);
        }
        heavy.Sort(static (a, b) => b.EstimatedMs.CompareTo(a.EstimatedMs));
        var text = new StringBuilder();
        for (int i = 0; i < heavy.Count && i < shown; i++)
        {
            var entry = heavy[i];
            text.Append(i == 0 ? "" : ", ");
            text.Append(CultureInfo.InvariantCulture, $"{entry.Node} ~{entry.EstimatedMs:0.#} ms in {entry.Calls:N0} calls");
            long bytes = entry.EstimatedBytes;
            if (bytes >= 1024)
                text.Append(CultureInfo.InvariantCulture, $" making ~{bytes / 1024:N0} KB");
        }
        Clear();
        return text.ToString();
    }

    public void Clear()
    {
        foreach (var entry in _entries)
        {
            entry.Calls = 0;
            entry.SlowCalls = 0;
            entry.SlowMs = 0;
            entry.Timed = 0;
            entry.TimedTicks = 0;
            entry.TimedBytes = 0;
        }
    }
}
