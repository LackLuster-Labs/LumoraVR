// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.Rig;

// Hub position is the pull-weighted mean of chain roots; RootPin=1 prevents hub movement.
[ComponentCategory("Utility/Rig")]
public class ReachHub : ChainSolver
{
    public readonly SyncList<ReachHubChain> Chains = new();

    public readonly Sync<int> Iterations = new(4);

    public readonly Sync<float> RootPin = new(0f);

    private float3 _restLocal;
    private bool _restTaken;

    public ReachHubChain AddChain(ReachChain chain, float pull = 1f, float pin = 1f)
    {
        var entry = Chains.Add();
        entry.Chain.Target = chain;
        entry.Pull.Value = pull;
        entry.Pin.Value = pin;
        return entry;
    }

    public override void OnStart()
    {
        base.OnStart();
        if (Slot != null)
        {
            _restLocal = Slot.LocalPosition.Value;
            _restTaken = true;
        }
        Claim();
    }

    protected override void OnSyncMemberChanged(IChangeable member)
    {
        base.OnSyncMemberChanged(member);
        if (IsStarted)
            Claim();
    }

    private void Claim()
    {
        for (int i = 0; i < Chains.Count; i++)
            if (Chains[i]?.Chain.Target is { IsDestroyed: false } chain)
                chain.Hub = this;
    }

    protected override bool Ready()
    {
        if (Slot == null || Chains.Count == 0)
            return false;
        for (int i = 0; i < Chains.Count; i++)
            if (Chains[i]?.Chain.Target is not { IsDestroyed: false } chain || !chain.EnsurePrimed())
                return false;
        return true;
    }

    protected override void MoreLinks(RigLinks links)
    {
        links.WritePosition(Slot);
        for (int i = 0; i < Chains.Count; i++)
        {
            if (Chains[i]?.Chain.Target is not { IsDestroyed: false } chain)
                continue;
            links.Read(chain.Target.Target);
            for (int b = 0; b < chain.Bones.Count; b++)
                links.WriteRotation(chain.Bones[b]?.Bone.Target);
            links.WritePosition(chain.BoneAt(0));
        }
    }

    public override void RigRest()
    {
        if (!RestEachFrame.Value)
            return;
        if (_restTaken && Slot != null)
            Slot.LocalPosition.SetValueSilently(_restLocal, change: true);
        for (int i = 0; i < Chains.Count; i++)
            Chains[i]?.Chain.Target?.RestBones();
    }

    protected override void Prime() { }

    protected override void Solve(float delta)
    {
        float weight = RigMath.Clamp01(GoalWeight);
        for (int i = 0; i < Chains.Count; i++)
            if (Chains[i]?.Chain.Target is { IsDestroyed: false } chain)
                chain.GoalWeight = weight;
        if (weight <= 0f)
            return;
        for (int round = 0; round < Iterations.Value; round++)
        {
            for (int i = 0; i < Chains.Count; i++)
            {
                if (Chains[i]?.Chain.Target is not { IsDestroyed: false } chain || chain.Bones.Count < 2)
                    continue;
                chain.Begin();
                chain.Forward(chain.GoalNow);
            }
            Slot.SetGlobalPositionSilently(Centroid());
            var root = Slot.GlobalPosition;
            for (int i = 0; i < Chains.Count; i++)
            {
                if (Chains[i]?.Chain.Target is not { IsDestroyed: false } chain || chain.Bones.Count < 2)
                    continue;
                chain.Backward(root);
                chain.Finish();
            }
        }
    }

    private float3 Centroid()
    {
        var root = Slot.GlobalPosition;
        float pin = RootPin.Value;
        if (pin >= 1f)
            return root;
        float pulls = 0f;
        for (int i = 0; i < Chains.Count; i++)
            if (Chains[i] != null)
                pulls += Chains[i].Pull.Value;
        if (pulls <= 0f)
            return root;
        if (pulls < 1f)
            pulls = 1f;
        var centroid = root;
        for (int i = 0; i < Chains.Count; i++)
        {
            var entry = Chains[i];
            if (entry?.Chain.Target is not { IsDestroyed: false } chain || entry.Pull.Value <= 0f)
                continue;
            centroid += (chain.RootPoint - root) * (entry.Pull.Value / pulls);
        }
        if (pin <= 0f)
            return centroid;
        return centroid + (root - centroid) * pin;
    }
}
