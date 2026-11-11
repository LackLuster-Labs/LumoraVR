// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles;

// in the SOURCE simulation's space
public struct SubEmissionParticle
{
    public float3 Position;
    public floatQ Rotation;
    public float3 Size;
    public colorHDR Color;
    public float3 Direction;
    public float Lifetime;
}

public sealed class SubEmissionBatch
{
    private SubEmissionParticle[] _particles = new SubEmissionParticle[64];

    public float4x4 SourceTransform = float4x4.Identity;

    // when set the receiver rotates and scales these into its own space, otherwise they're placeholders and left alone
    public bool RotationInherited;
    public bool SizeInherited;

    public int Count { get; private set; }

    public ReadOnlySpan<SubEmissionParticle> Particles => _particles.AsSpan(0, Count);

    public void Add(in SubEmissionParticle particle)
    {
        if (Count == _particles.Length)
            System.Array.Resize(ref _particles, _particles.Length * 2);
        _particles[Count++] = particle;
    }

    public void Clear()
    {
        Count = 0;
        SourceTransform = float4x4.Identity;
        RotationInherited = false;
        SizeInherited = false;
    }
}

// batches reach targets at end of step, never mid-step, a target that already emitted takes it next frame
public sealed class SubEmissionManager
{
    private readonly Dictionary<ParticleSimulation, List<SubEmissionBatch>> _pending = new();
    private readonly Stack<SubEmissionBatch> _pool = new();

    public ParticleSimulation Owner { get; }

    public SubEmissionManager(ParticleSimulation owner) => Owner = owner;

    // targets not listed here are dropped
    public void SetTargets(List<ParticleSimulation> targets)
    {
        foreach (var target in targets)
        {
            if (!_pending.ContainsKey(target))
                _pending.Add(target, new List<SubEmissionBatch>());
        }
        if (_pending.Count == targets.Count)
            return;

        List<ParticleSimulation>? stale = null;
        foreach (var pair in _pending)
        {
            if (!targets.Contains(pair.Key))
                (stale ??= new List<ParticleSimulation>()).Add(pair.Key);
        }
        if (stale == null)
            return;
        foreach (var key in stale)
        {
            foreach (var batch in _pending[key])
                Return(batch);
            _pending.Remove(key);
        }
    }

    // pool lock, owner borrows in its step and target returns in its own, different threads when stepped side by side -xlinka
    public SubEmissionBatch? BorrowBatch(ParticleSimulation target)
    {
        if (!_pending.TryGetValue(target, out var list))
            return null;
        SubEmissionBatch? batch = null;
        lock (_pool)
        {
            if (_pool.Count > 0)
                batch = _pool.Pop();
        }
        batch ??= new SubEmissionBatch();
        batch.Clear();
        list.Add(batch);
        return batch;
    }

    public void SubmitAll()
    {
        foreach (var pair in _pending)
        {
            var list = pair.Value;
            for (int i = 0; i < list.Count; i++)
            {
                var batch = list[i];
                if (batch.Count == 0)
                {
                    Return(batch);
                    continue;
                }
                batch.SourceTransform = Owner.GlobalTransform;
                pair.Key.SubmitSubEmission(batch, this);
            }
            list.Clear();
        }
    }

    internal void Return(SubEmissionBatch batch)
    {
        batch.Clear();
        lock (_pool)
        {
            if (_pool.Count < 32)
                _pool.Push(batch);
        }
    }
}
