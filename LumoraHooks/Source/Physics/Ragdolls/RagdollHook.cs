// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Components;
using LumoraRigidBody = Lumora.Core.Components.RigidBody;

namespace Lumora.Godot.Hooks;

// only lets neighbouring parts pass through each other while its down. the joints do that for the two they link,
// this does the ones a joint further on. a box round the whole model is in there with the parts, so they
// ignore that too - xlinka
[ImplementableHook(typeof(Ragdoll))]
public sealed class RagdollHook : ComponentHook<Ragdoll>
{
    protected override bool ReadsNodePose => false;

    private readonly List<(LumoraRigidBody A, LumoraRigidBody B)> _pairs = new();
    private readonly List<(Rid A, Rid B)> _apart = new();
    private readonly List<(Rid Part, PhysicsColliderHook Round, Rid Body)> _inside = new();

    public override void ApplyChanges()
    {
        var doll = Owner;
        if (doll == null || doll.IsDestroyed)
            return;
        doll.PairsWaiting = false;
        LetMeet();
        if (!doll.Down.Value || !doll.Enabled.Value)
            return;
        doll.PartsApart(_pairs);
        foreach (var (a, b) in _pairs)
        {
            var first = (a.Hook as RigidBodyHook)?.BodyRid ?? default;
            var second = (b.Hook as RigidBodyHook)?.BodyRid ?? default;
            if (first.IsValid && second.IsValid)
                continue;
            // a part only gets its engine body once its been switched on
            doll.PairsWaiting = true;
            return;
        }
        foreach (var (a, b) in _pairs)
        {
            var first = ((RigidBodyHook)a.Hook!).BodyRid;
            var second = ((RigidBodyHook)b.Hook!).BodyRid;
            JointLinks.KeepApart(first, second);
            _apart.Add((first, second));
        }
        if (doll.Model.Target is not { IsDestroyed: false } model)
            return;
        foreach (var collider in model.GetComponentsInChildren<Collider>())
        {
            if (collider.IsDestroyed || !collider.IsSolid || collider.Body != null || collider.Slot.IsDescendantOf(doll.Slot)
                || collider.Hook is not PhysicsColliderHook { SpaceRid.IsValid: true } round || !(round.IsStaticBody || round.IsMovingBody))
                continue;
            foreach (var part in doll.Parts)
            {
                if ((part?.Hook as RigidBodyHook)?.BodyRid is not { IsValid: true } body)
                    continue;
                JointLinks.KeepApart(body, round.SpaceRid);
                _inside.Add((body, round, round.SpaceRid));
            }
        }
    }

    private void LetMeet()
    {
        foreach (var (a, b) in _apart)
            JointLinks.LetMeet(a, b);
        _apart.Clear();
        foreach (var (part, round, body) in _inside)
            JointLinks.LetMeet(part, body, stillThere: round.SpaceRid == body);
        _inside.Clear();
    }

    public override void Destroy(bool destroyingWorld)
    {
        LetMeet();
        base.Destroy(destroyingWorld);
    }
}
