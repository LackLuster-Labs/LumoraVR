// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Magnets;

// no reparent, no occupant. sockets win when both apply -xlinka
public abstract class MagnetGuide : Component
{
    // take the guide's rotation too, not just position
    public readonly Sync<bool> AlignRotation;

    // capture distance for a released item, guide's local scale
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Range;

    // glide seconds, 0 places instantly
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> SettleTime;

    // empty leaves parentage alone
    public readonly SyncRef<Slot> AttachUnder;

    private MagnetRegistry? _registry;

    protected MagnetGuide()
    {
        AlignRotation = new Sync<bool>(this, true);
        Range = new Sync<float>(this, 0.5f);
        SettleTime = new Sync<float>(this, 0.1f);
        AttachUnder = new SyncRef<Slot>(this);
    }

    // Range in world units
    public float WorldRange => Slot != null ? Slot.LocalScaleToGlobal(System.Math.Max(0f, Range.Value)) : 0f;

    public bool IsUsable => !IsDestroyed && Enabled.Value && Slot != null && !Slot.IsDestroyed && Slot.IsActive;

    // false when the shape is degenerate, zero-length rail or point dead on a rings axis
    public abstract bool Constrain(in float3 worldPosition, in floatQ worldRotation, out float3 position, out floatQ rotation);

    public override void OnStart()
    {
        base.OnStart();
        _registry = MagnetRegistry.For(World);
        _registry?.Register(this);
    }

    public override void OnDestroy()
    {
        _registry?.Unregister(this);
        _registry = null;
        base.OnDestroy();
    }
}
