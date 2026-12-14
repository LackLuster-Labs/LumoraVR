// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Collision;

namespace Lumora.Core.Components;

// Prepare is the sole writer and runs on the world thread. Step-time rays read only that snapshot.
internal sealed class ParticleWorldRaycaster : IParticleWorldRaycaster
{
    // the ignored subtree is walked again this often even when nothing came or went, for a collider moved in or out
    private const int ExcludeRefreshFrames = 30;

    private ParticleColliderSet? _set;
    private byte[] _excluded = Array.Empty<byte>();
    private bool _anyExcluded;
    private Slot? _excludedUnder;
    private int _excludedGeneration = -1;
    private int _excludedAge;

    public bool HitTriggers;

    public void Prepare(World world, Slot? ignore)
    {
        var set = ParticleColliderSnapshot.For(world).Take();
        _set = set;
        if (ignore == null || ignore.IsDestroyed)
        {
            _anyExcluded = false;
            _excludedUnder = null;
            return;
        }
        if (ReferenceEquals(ignore, _excludedUnder) && set.Generation == _excludedGeneration && ++_excludedAge < ExcludeRefreshFrames)
            return;
        _excludedUnder = ignore;
        _excludedGeneration = set.Generation;
        _excludedAge = 0;
        int count = set.Count;
        if (_excluded.Length < count)
            _excluded = new byte[System.Math.Max(count, _excluded.Length * 2)];
        bool any = false;
        for (int i = 0; i < count; i++)
        {
            bool under = set.OwnerOf(i) is Collider collider && IsUnder(collider.Slot, ignore);
            _excluded[i] = under ? (byte)1 : (byte)0;
            any |= under;
        }
        _anyExcluded = any;
    }

    public void Clear()
    {
        _set = null;
        _anyExcluded = false;
        _excludedUnder = null;
    }

    public ParticleRayHit RaycastWorld(in float3 origin, in float3 direction, float distance)
    {
        var set = _set;
        if (set == null)
            return ParticleRayHit.NoHit;
        return set.Raycast(origin, direction, distance, HitTriggers, _anyExcluded ? _excluded : null, out var hit) ? hit : ParticleRayHit.NoHit;
    }

    private static bool IsUnder(Slot? slot, Slot root)
    {
        for (var s = slot; s != null; s = s.Parent)
        {
            if (ReferenceEquals(s, root))
                return true;
        }
        return false;
    }
}
