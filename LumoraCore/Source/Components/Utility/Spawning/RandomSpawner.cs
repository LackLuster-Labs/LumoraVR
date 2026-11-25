// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;
using Lumora.Script;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Spawning")]
public class RandomSpawner : Component
{
    public readonly SyncList<SpawnEntry> Templates;

    // empty = this slot's parent
    public readonly SyncRef<Slot> SpawnParent;

    // scatters the spawn point around this slot, empty = exactly on this slot
    public readonly SyncRef<Component> PointGenerator;

    public readonly Sync<bool> Repeat;

    // seconds
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> MinInterval;

    // seconds
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> MaxInterval;

    // max clones alive at once, 0 = unlimited
    public readonly Sync<int> MaxAlive;

    // clones still owned, oldest first. entries whose slot died some other way read null and get swept on the next spawn
    public readonly SyncRefList<Slot> Spawned;

    private double _nextSpawn;
    private readonly Random _random = new();

    public RandomSpawner()
    {
        Templates = new SyncList<SpawnEntry>();
        SpawnParent = new SyncRef<Slot>(this);
        PointGenerator = new SyncRef<Component>(this);
        Repeat = new Sync<bool>(this, false);
        MinInterval = new Sync<float>(this, 1f);
        MaxInterval = new Sync<float>(this, 5f);
        MaxAlive = new Sync<int>(this, 0);
        Spawned = new SyncRefList<Slot>(this);
    }

    public SpawnEntry AddTemplate(Slot? template, float weight = 1f)
    {
        var entry = Templates.Add();
        entry.Template.Target = template!;
        entry.Weight.Value = weight;
        return entry;
    }

    [SyncMethod]
    public void Spawn()
    {
        SpawnAt(NextPoint());
    }

    public Slot? SpawnAt(float3 point)
    {
        if (World?.IsAuthority != true)
            return null;

        var template = PickTemplate();
        if (template == null || template.IsDestroyed)
            return null;

        var parent = SpawnParent.Target ?? Slot?.Parent ?? World.RootSlot;

        // trim BEFORE duplicating so the cap limits what exists now, and a cap of one never briefly holds two
        EnforceCap();

        var clone = template.Duplicate(parent);
        if (clone == null)
            return null;

        clone.GlobalPosition = point;
        clone.ActiveSelf.Value = true;
        Spawned.Add(clone);
        return clone;
    }

    // tracked slot is the destroy root, no DestroyRootMarker.FindRoot here, walking up from a clone escalates past it
    // into the scene slot it was spawned under -xlinka
    private void EnforceCap()
    {
        // clones die by any route, delete tool or parent destroyed, and the ref reads null after. sweep those first
        // or
        // the cap counts ghosts and spawning stops
        Spawned.RemoveAll(reference => reference.Target == null);

        int cap = MaxAlive.Value;
        if (cap <= 0)
            return;

        while (Spawned.Count >= cap)
        {
            var oldest = Spawned[0];
            Spawned.RemoveAt(0);
            if (oldest != null && !oldest.IsDestroyed && !oldest.IsRootSlot)
                oldest.Destroy();
        }
    }

    public override void OnUpdate(float delta)
    {
        if (World?.IsAuthority != true || !Repeat.Value)
            return;

        double now = UtilityClock.Seconds(World);
        if (_nextSpawn <= 0d)
        {
            ScheduleNext(now);
            return;
        }
        if (now < _nextSpawn)
            return;

        ScheduleNext(now);
        Spawn();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        // re-arm on interval edits so a long gap typed by mistake doesn't keep the spawner silent until it elapses
        if (World?.IsAuthority == true && Repeat.Value)
            ScheduleNext(UtilityClock.Seconds(World));
    }

    private void ScheduleNext(double now)
    {
        float min = System.Math.Max(0f, MinInterval.Value);
        float max = System.Math.Max(min, MaxInterval.Value);
        _nextSpawn = now + min + _random.NextDouble() * (max - min);
    }

    private float3 NextPoint()
    {
        var slot = Slot;
        if (slot == null)
            return float3.Zero;
        if (PointGenerator.Target is IPointGenerator generator)
            return slot.LocalPointToGlobal(generator.GeneratePoint(slot));
        return slot.GlobalPosition;
    }

    // one-pass weighted pick, subtract weights from a roll in [0, total). a cumulative table would allocate every
    // spawn for a list thats usually 3 entries
    private Slot? PickTemplate()
    {
        float total = 0f;
        foreach (var entry in Templates.Elements)
        {
            if (entry.Template.Target != null && entry.Weight.Value > 0f)
                total += entry.Weight.Value;
        }
        if (total <= 0f)
            return null;

        float roll = (float)(_random.NextDouble() * total);
        foreach (var entry in Templates.Elements)
        {
            var template = entry.Template.Target;
            float weight = entry.Weight.Value;
            if (template == null || weight <= 0f)
                continue;
            roll -= weight;
            if (roll <= 0f)
                return template;
        }
        return null;
    }
}
