// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Math;

namespace Lumora.Fluids;

// host fills ledger cells on the CPU so a headless host spawns puddles too
// Spawned is saved so a saved world never doubles it and a Clear stays clear
[ComponentCategory("Physics/Fluids")]
public sealed class FluidSpawnVolume : Component
{
    public readonly SyncRef<FluidSystem> System = new();
    public readonly SyncRef<FluidSubstance> Substance = new();
    public readonly Sync<FluidShape> Shape = new(FluidShape.Box);
    // m
    public readonly Sync<float3> Size = new(new float3(0.35f, 0.03f, 0.35f));
    // L, 0 = fill the shape
    public readonly Sync<float> Litres = new(0f);
    public readonly Sync<bool> SpawnOnStart = new(true);
    public readonly Sync<bool> StartSettled = new(true);
    public readonly Sync<colorHDR> Tint = new(new colorHDR(1f, 1f, 1f, 0f));
    // set by the host once filled
    public readonly Sync<bool> Spawned = new(false);

    private bool _requested;

    // litres the last fill proposed to the ledger, host only
    public double LastFillLitres { get; private set; }

    public override void OnStart()
    {
        base.OnStart();
        FluidSpace.Ensure(World)?.Add(this);
    }

    public override void OnDestroy()
    {
        FluidSpace.Find(World)?.Remove(this);
        base.OnDestroy();
    }

    // host only, fills again on top of what's there. Call Method and the inspector use it for volumes that don't
    // spawn on start
    public void SpawnNow()
    {
        if (World?.IsAuthority != true)
            return;
        _requested = true;
        using (World.DataModelPermissions?.EnterSystemBypass())
            Spawned.Value = false;
    }

    // once, on the host, on the first update with the world loaded and the system present
    internal void FillOnHost(FluidSpace space)
    {
        if (IsDestroyed || Spawned.Value || !Enabled.Value || !(SpawnOnStart.Value || _requested))
            return;
        var system = System.Target ?? (space.Systems.Count > 0 ? space.Systems[0] : null);
        if (system == null || system.IsDestroyed || space.SystemIndex(system) < 0)
            return;
        var ledger = space.LedgerOf(system);
        if (ledger == null)
            return;
        LastFillLitres = FluidSpawnFill.Fill(this, ledger);
        _requested = false;
    }
}
