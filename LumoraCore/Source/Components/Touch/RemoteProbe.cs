// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Touch;

// uses the lasers resolved hit, no re-cast since a re-cast ignores the dash, carried object and dormant laser rules
// runs after the hand tool at order 0 to read this frames pose and press state -xlinka
[DefaultUpdateOrder(100)]
[ComponentCategory("Interaction/Touch")]
public class RemoteProbe : TouchProbe
{
    // searched on this slot and up when empty
    public readonly SyncRef<InteractionLaser> Laser;

    private InteractionLaser? _laserCache;
    private double _nextLaserSearch;
    private readonly List<InteractionLaser> _laserBuffer = new(2);

    // hand tool builds its beam lazily, a probe that starts first has to keep looking
    private const double LaserSearchInterval = 0.25;

    public RemoteProbe()
    {
        Laser = new SyncRef<InteractionLaser>(this);
    }

    public override TouchProbeKind Kind => TouchProbeKind.Remote;

    public override float3 TipPosition => ResolveLaser()?.CurrentHitPoint ?? float3.Zero;

    public override float3 TipDirection => ResolveLaser()?.RayDirection ?? float3.Forward;

    public InteractionLaser? ActiveLaser => ResolveLaser();

    public override void OnStart()
    {
        base.OnStart();
        BindOwnerFromHierarchy();
    }

    protected override bool Sample(out TouchSample sample)
    {
        sample = default;

        var laser = ResolveLaser();
        if (laser == null)
            return false;

        var hitSlot = laser.CurrentHitSlot;
        if (hitSlot == null || hitSlot.IsDestroyed || laser.CurrentTarget == null)
            return false;

        var target = ResolveTarget(hitSlot);
        if (target == null)
            return false;

        // beams have no depth, press is at the surface while held, one hover margin short while not
        // depth driven controls make the full stroke themselves -xlinka
        float penetration = laser.ToolPrimaryPressed ? 0f : -MathF.Max(HoverMargin.Value, 0.001f);
        float3 point = laser.CurrentHitPoint;
        float3 normal = -laser.RayDirection;

        sample = new TouchSample(target, in point, in normal, penetration);
        return true;
    }

    private InteractionLaser? ResolveLaser()
    {
        var explicitLaser = Laser.Target;
        if (explicitLaser != null && !explicitLaser.IsDestroyed)
            return explicitLaser;

        if (_laserCache != null && !_laserCache.IsDestroyed)
            return _laserCache;

        _laserCache = null;

        double now = World?.Time.TotalTime ?? 0.0;
        if (now < _nextLaserSearch)
            return null;
        _nextLaserSearch = now + LaserSearchInterval;

        var own = Slot?.GetComponent<InteractionLaser>();
        if (own != null && Matches(own))
        {
            _laserCache = own;
            return own;
        }

        var scope = Slot?.Parent ?? Slot;
        if (scope == null || scope.IsDestroyed)
            return null;

        _laserBuffer.Clear();
        scope.GetComponentsInChildren(_laserBuffer);
        for (int i = 0; i < _laserBuffer.Count; i++)
        {
            var candidate = _laserBuffer[i];
            if (candidate != null && Matches(candidate))
            {
                _laserCache = candidate;
                return candidate;
            }
        }
        return null;
    }

    private bool Matches(InteractionLaser laser)
    {
        if (laser.IsDestroyed)
            return false;
        if (Hand.Value == Chirality.None)
        {
            Hand.Value = laser.ControllerSide.Value;
            return true;
        }
        return laser.ControllerSide.Value == Hand.Value;
    }
}
