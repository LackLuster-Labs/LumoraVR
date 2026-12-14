// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Rig;

// Restore rest poses before solving. Writes are silent because every peer solves its own copy.
[DefaultUpdateOrder(RigSchedule.Order)]
public abstract class ChainSolver : Component, IRigStep
{
    public readonly SyncList<ChainBone> Bones = new();

    // the goal follows this, with none it stays where it was when the solver started or where a ground fit puts it
    public readonly SyncRef<Slot> Target = new();

    public readonly Sync<float> Weight = new(1f);

    public readonly Sync<bool> RestEachFrame = new(true);

    internal readonly List<SolveOrder> Holders = new();
    internal readonly List<IChainCompanion> Companions = new();

    internal float3 Goal;
    internal float GoalWeight;

    private bool _primed;
    private readonly Dictionary<Slot, (float3 Position, floatQ Rotation)> _ownRest = new();

    public ChainBone AddBone(Slot bone, float weight = 1f)
    {
        var entry = Bones.Add();
        entry.Bone.Target = bone;
        entry.Weight.Value = weight;
        entry.TakeRest();
        return entry;
    }

    public override void OnStart()
    {
        base.OnStart();
        for (int i = 0; i < Bones.Count; i++)
        {
            var entry = Bones[i];
            if (entry?.Bone.Target is { IsDestroyed: false } bone && entry.RestRotation.Value.LengthSquared < 0.5f)
                _ownRest[bone] = (bone.LocalPosition.Value, bone.LocalRotation.Value);
        }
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

    protected override void OnSyncMemberChanged(IChangeable member)
    {
        base.OnSyncMemberChanged(member);
        if (World != null && IsStarted && member is ISyncRef or ISyncList)
            RigSchedule.For(World).Touch(this);
    }

    public virtual bool RigLive
    {
        get
        {
            if (Holders.Count == 0)
                return ShouldRunUpdate;
            for (int i = 0; i < Holders.Count; i++)
                if (Holders[i] is { IsDestroyed: false } holder && holder.ShouldRunUpdate)
                    return true;
            return false;
        }
    }

    public void RigLinks(RigLinks links)
    {
        links.Read(Target.Target);
        for (int i = 0; i < Bones.Count; i++)
            links.WriteRotation(Bones[i]?.Bone.Target);
        links.Read(BoneAt(0));
        MoreLinks(links);
        for (int i = 0; i < Companions.Count; i++)
            Companions[i].CompanionLinks(links);
    }

    protected virtual void MoreLinks(RigLinks links) { }

    public virtual void RigRest()
    {
        if (RestEachFrame.Value)
            RestBones();
    }

    internal void RestBones()
    {
        for (int i = 0; i < Bones.Count; i++)
            Rest(Bones[i]);
    }

    protected void Rest(ChainBone? entry)
    {
        if (entry?.Bone.Target is not { IsDestroyed: false } bone)
            return;
        var rotation = entry.RestRotation.Value;
        if (rotation.LengthSquared >= 0.5f)
        {
            bone.LocalPosition.SetValueSilently(entry.RestPosition.Value, change: true);
            bone.LocalRotation.SetValueSilently(rotation, change: true);
        }
        else if (_ownRest.TryGetValue(bone, out var own))
        {
            bone.LocalPosition.SetValueSilently(own.Position, change: true);
            bone.LocalRotation.SetValueSilently(own.Rotation, change: true);
        }
    }

    // a hub solving this chain primes it before the chains own first step
    internal bool EnsurePrimed()
    {
        if (_primed)
            return true;
        if (!Ready())
            return false;
        _primed = true;
        Prime();
        return true;
    }

    public void RigStep(float delta)
    {
        if (!EnsurePrimed())
            return;
        GoalWeight = Weight.Value;
        for (int i = 0; i < Companions.Count; i++)
            Companions[i].BeforeSolve(this);
        Solve(delta);
        for (int i = 0; i < Companions.Count; i++)
            Companions[i].AfterSolve(this);
    }

    // every bone it needs is there
    protected virtual bool Ready()
    {
        if (Bones.Count == 0)
            return false;
        for (int i = 0; i < Bones.Count; i++)
            if (Bones[i]?.Bone.Target is not { IsDestroyed: false })
                return false;
        return true;
    }

    // first frame, after the rest pose went on
    protected abstract void Prime();

    protected abstract void Solve(float delta);

    internal bool Primed => _primed;

    internal Slot? BoneAt(int index) => index >= 0 && index < Bones.Count && Bones[index]?.Bone.Target is { IsDestroyed: false } bone ? bone : null;

    internal float WeightAt(int index) => index >= 0 && index < Bones.Count ? Bones[index].Weight.Value : 0f;

    // the bone a ground fit puts on the floor
    internal virtual Slot? Foot => BoneAt(Bones.Count - 1);

    internal static JointLimit? LimitOf(Slot bone)
    {
        foreach (var component in bone.Components)
            if (component is JointLimit { IsDestroyed: false } limit)
                return limit;
        return null;
    }

    internal static void Turn(Slot bone, floatQ by) => bone.SetGlobalRotationSilently((by * bone.GlobalRotation).Normalized);
}
