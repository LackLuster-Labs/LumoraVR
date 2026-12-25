// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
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

    // EVERY SPAWN ZONE A WORLD'S SLOTS HOLD, KEPT AS THEY TAKE AND DROP THEM
    // a join looked for one by walking the whole world from the root, 28 ms in a 40 avatar world to find none. with none
    // held there's no walk, with one under the root that one is what the walk finds, two or more walk as before.
    // LUMORA_SPAWN_ZONE_SET=0 always walks -xlinka
    private static readonly ConditionalWeakTable<World, HashSet<SpawnZone>> Held = new();
    private static readonly bool UseHeld = System.Environment.GetEnvironmentVariable("LUMORA_SPAWN_ZONE_SET") != "0";

    internal static void Note(World? world, SpawnZone zone, bool added)
    {
        if (world == null)
            return;
        var held = Held.GetValue(world, static _ => new HashSet<SpawnZone>());
        if (added)
            held.Add(zone);
        else
            held.Remove(zone);
    }

    // the same zone root.GetComponentInChildren<SpawnZone>() gives: the walk reaches the one held zone exactly when
    // every slot above it sits in its parent's child lists up to root
    public static SpawnZone? FirstUnder(Slot root)
    {
        var world = root.World;
        if (world == null || !UseHeld)
            return root.GetComponentInChildren<SpawnZone>();
        if (!Held.TryGetValue(world, out var held) || held.Count == 0)
            return null;
        if (held.Count > 1)
            return root.GetComponentInChildren<SpawnZone>();
        foreach (var only in held)
        {
            for (var at = only.Slot; at != null; at = at.Parent)
            {
                if (ReferenceEquals(at, root))
                    return only;
                var up = at.Parent;
                if (up == null || !(up.Children.Contains(at) || up.LocalChildren.Contains(at)))
                    return null;
            }
        }
        return null;
    }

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
