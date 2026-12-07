// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Users")]
public class SpawnZone : Component
{
    private const int MaxCollisionRetries = 20;

    [OldName("SpawnPointGenerator")]
    public readonly SyncRef<IPointSource> Points;

    // radius around a candidate point that must be free of other users, 0 disables
    [Quantity(typeof(DistanceKind))]
    [OldName("OtherUserCheckRadius")]
    public readonly Sync<float> Clearance;

    [OldName("OrientUser")]
    public readonly Sync<bool> TurnUser;

    // negative = unlimited
    public readonly Sync<int> Capacity;

    public SpawnZone()
    {
        Points = new SyncRef<IPointSource>(this);
        Clearance = new Sync<float>(this, 0.5f);
        TurnUser = new Sync<bool>(this, true);
        Capacity = new Sync<int>(this, -1);
    }

    public bool CanSpawnUser()
    {
        if (!Enabled)
            return false;
        if (Capacity.Value >= 0 && World.GetAllUsers().Count > Capacity.Value)
            return false;
        return true;
    }

    public float3 PickSpawnPoint()
    {
        float checkRadius = Clearance.Value;
        float3 point = GeneratePoint();
        if (checkRadius <= 0f)
            return point;

        var hits = new List<Slot>();
        for (int attempt = 0; attempt < MaxCollisionRetries; attempt++)
        {
            hits.Clear();
            World.Physics.OverlapSphere(point + new float3(0f, checkRadius, 0f), checkRadius, hits);
            if (!AnyUserIn(hits))
                return point;
            point = GeneratePoint();
        }
        return point;
    }

    public floatQ SpawnRotation => Slot.GlobalRotation;

    private float3 GeneratePoint()
        => Points.Target?.GeneratePoint() ?? Slot.GlobalPosition;

    private static bool AnyUserIn(List<Slot> slots)
    {
        for (int i = 0; i < slots.Count; i++)
        {
            for (var s = slots[i]; s != null; s = s.Parent)
            {
                if (s.GetComponent<UserRoot>() != null)
                    return true;
            }
        }
        return false;
    }
}
