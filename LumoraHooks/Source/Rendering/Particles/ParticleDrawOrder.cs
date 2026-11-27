// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components;
using Lumora.Core.Math;

namespace Lumora.Godot.Hooks.Particles;

// order a blended draw goes down in, farthest first or by age. shared by every packer so a quad cloud and a point
// cloud of one system agree on it
public sealed class ParticleDrawOrder
{
    private double[] _keys = Array.Empty<double>();
    private int[] _order = Array.Empty<int>();

    // valid for the count of the last Sort that returned true
    public int[] Order => _order;

    public bool Sort(in ParticleRenderSource source, ParticleSortMode mode, in ParticleDrawSpace space, in ParticleView view, int capacityHint)
    {
        int count = source.Count;
        if (mode == ParticleSortMode.None || count < 2)
            return false;
        if (mode == ParticleSortMode.ByDistance && !view.Valid)
            return false;
        bool ages = mode != ParticleSortMode.ByDistance;
        if (ages && (source.Lifetimes.Length < count || source.LifeLeft.Length < count))
            return false;

        if (_keys.Length < count)
        {
            int size = System.Math.Max(count, capacityHint);
            _keys = new double[size];
            _order = new int[size];
        }

        // same-frame births share an age, the index tiebreak keeps them from trading places every frame
        for (int i = 0; i < count; i++)
        {
            double key;
            if (ages)
            {
                double age = source.Lifetimes[i] - source.LifeLeft[i];
                key = (mode == ParticleSortMode.NewestOnTop ? -age : age) + i * 1e-9;
            }
            else
            {
                var world = space.Point(source.Positions[i]);
                key = -(world - view.Position).LengthSquared;
            }
            _keys[i] = key;
            _order[i] = i;
        }
        Array.Sort(_keys, _order, 0, count);
        return true;
    }
}
