// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Rig;

// While this SolveOrder is enabled, listed solvers run in its exact order regardless of their own enable fields.
[ComponentCategory("Utility/Rig")]
[DefaultUpdateOrder(RigSchedule.Order)]
public class SolveOrder : Component, IRigStep
{
    public readonly SyncList<SyncRef<ChainSolver>> Solvers = new();

    public override void OnStart()
    {
        base.OnStart();
        if (World != null)
            RigSchedule.For(World).Add(this);
    }

    public override void OnUpdate(float delta)
    {
        if (World != null)
            RigSchedule.For(World).Pulse(this, UpdateOrder);
    }

    public override void OnDestroy()
    {
        if (World != null)
            RigSchedule.For(World).Remove(this);
        base.OnDestroy();
    }

    public bool RigLive => false;

    public void RigLinks(RigLinks links) { }

    public void RigRest() { }

    public void RigStep(float delta) { }
}
