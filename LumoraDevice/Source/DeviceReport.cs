// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Device;

public readonly record struct DeviceTrait(string Kind, string Hash);

// hashes only. a raw value goes through Add and is dropped there, it never sits in here
public sealed class DeviceReport
{
    public const int MaxTraits = 48;
    public const int MaxPerKind = 8;

    private readonly List<DeviceTrait> _traits = new();
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _perKind = new(StringComparer.Ordinal);

    public DeviceReport(string platform) => Platform = platform;

    public string Platform { get; }
    public IReadOnlyList<DeviceTrait> Traits => _traits;
    public List<string> Hints { get; } = new();
    public Dictionary<string, double> Timings { get; } = new(StringComparer.Ordinal);
    public double TotalMs { get; set; }

    public bool Add(string kind, string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || _traits.Count >= MaxTraits)
            return false;
        var normalised = DeviceHash.Normalise(kind, raw);
        if (DeviceJunk.IsJunk(normalised))
            return false;
        _perKind.TryGetValue(kind, out int count);
        if (count >= MaxPerKind)
            return false;
        var hash = DeviceHash.Of(kind, normalised);
        if (!_seen.Add(kind + "\n" + hash))
            return false;
        _perKind[kind] = count + 1;
        _traits.Add(new DeviceTrait(kind, hash));
        return true;
    }

    public void Hint(string hint)
    {
        if (!Hints.Contains(hint))
            Hints.Add(hint);
    }

    public int Count(string kind)
        => _perKind.TryGetValue(kind, out int count) ? count : 0;
}
