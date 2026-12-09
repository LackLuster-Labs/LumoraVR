// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Variables;

public enum ZoneValueMode
{
    // highest priority wins, deeper one breaks a tie
    [OldName("HighestPriority")]
    TopPriority,
    // each zone weighted by depth inside it, fading to the default near the edges
    WeightedAverage,
    // lowest priority first, each blended over the last by its weight
    [OldName("PrioritySortedBlend")]
    BlendByPriority,
    // each zone's value times its weight, added to the default
    Additive,
}

public enum ZoneBlendMode
{
    // fraction of the zone's own size
    Ratio,
    // metres in the zone's space
    Absolute,
}

public enum ZoneDistanceMode
{
    // fraction of the radius
    Normalized,
    // metres in the zone's space
    Absolute,
}

public interface IValueZone
{
    string? ZoneName { get; }
    int Priority { get; }
    RefID ReferenceID { get; }
}

public interface IValueZone<T> : IValueZone
{
    // false when outside or the zone is off. weight is 0 at the edge, 1 once a blend distance inside
    bool TrySample(in float3 globalPoint, out T value, out float weight);
}

// per name lists get changed in place, drivers hold on to those lists while zones come and go
public static class ValueZoneRegistry
{
    private sealed class Table
    {
        public readonly Dictionary<string, List<IValueZone>> ByName = new(System.StringComparer.Ordinal);
    }

    private static readonly ConditionalWeakTable<World, Table> Tables = new();

    public static List<IValueZone> ListFor(World world, string name)
    {
        var table = Tables.GetValue(world, static _ => new Table());
        if (!table.ByName.TryGetValue(name, out var list))
            table.ByName[name] = list = new List<IValueZone>();
        return list;
    }

    // null for a name nothing registered, doesn't create a list
    public static List<IValueZone>? Find(World world, string name)
        => Tables.TryGetValue(world, out var table) && table.ByName.TryGetValue(name, out var list) ? list : null;

    public static void Add(World world, string name, IValueZone zone)
    {
        var list = ListFor(world, name);
        if (!list.Contains(zone))
            list.Add(zone);
    }

    public static void Remove(World world, string name, IValueZone zone)
    {
        if (Tables.TryGetValue(world, out var table) && table.ByName.TryGetValue(name, out var list))
            list.Remove(zone);
    }

    // null when the name isn't worth registering
    public static string? Filter(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        return name.Trim();
    }
}
