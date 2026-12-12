// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Variables;

// drives a ref to whatever the strongest zone of that name around this slot holds, DefaultReference outside them all.
// highest priority wins, the deeper zone breaks a tie, then the older one
[ComponentCategory("Data/Variables")]
[ComponentGenericTypes(GenericTypeGroup.WorldElements)]
public class ZoneReferenceDriver<T> : Component where T : class, IWorldElement
{
    public readonly DriveRef<T> Target;

    public readonly Sync<string> ZoneName;

    public readonly SyncRef<T> DefaultReference;

    private string? _name;
    private List<IValueZone>? _zones;

    public ZoneReferenceDriver()
    {
        Target = new DriveRef<T>(this) { LocalValueOnly = true };
        ZoneName = new Sync<string>(this, string.Empty);
        DefaultReference = new SyncRef<T>(this);
    }

    public override void OnUpdate(float delta)
    {
        if (!Target.IsLinkValid || Slot is not { } slot || World is not { } world)
            return;

        string? name = ValueZoneRegistry.Filter(ZoneName.Value);
        if (name != _name || (_zones == null && name != null))
        {
            _name = name;
            _zones = name == null ? null : ValueZoneRegistry.ListFor(world, name);
        }

        var picked = Pick(slot.GlobalPosition);
        if (picked is { IsDestroyed: true })
            picked = null;
        if (!ReferenceEquals(Target.Target?.Target, picked))
            Target.SetValue(picked);
    }

    private T? Pick(in float3 point)
    {
        var zones = _zones;
        if (zones == null || zones.Count == 0)
            return DefaultReference.Target;

        bool found = false;
        T? best = null;
        int bestPriority = 0;
        float bestWeight = 0f;
        RefID bestId = default;
        for (int i = 0; i < zones.Count; i++)
        {
            if (zones[i] is not IValueZone<T> zone || !zone.TrySample(in point, out var value, out float weight))
                continue;
            int priority = zone.Priority;
            var id = zone.ReferenceID;
            if (found)
            {
                int c = priority.CompareTo(bestPriority);
                if (c == 0)
                    c = weight.CompareTo(bestWeight);
                if (c == 0)
                    c = bestId.CompareTo(id);
                if (c <= 0)
                    continue;
            }
            found = true;
            best = value;
            bestPriority = priority;
            bestWeight = weight;
            bestId = id;
        }
        return found ? best : DefaultReference.Target;
    }
}
