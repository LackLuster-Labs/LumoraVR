// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core;

namespace Lumora.Fluids;

// GPU side posts from the render thread, FluidPeopleLink takes on the world thread. touches no scene objects -xlinka
public sealed class FluidSkinWet
{
    // max samples kept between two takes so a stalled world can't grow it without bound
    public const int MaxQueued = 4096;

    private static readonly ConditionalWeakTable<World, FluidSkinWet> ByWorld = new();

    private readonly ConcurrentQueue<FluidWetSample> _queue = new();

    public long Posted { get; private set; }

    public long Dropped { get; private set; }

    public static FluidSkinWet For(World world) => ByWorld.GetValue(world, _ => new FluidSkinWet());

    public static FluidSkinWet? Find(World? world) => world != null && ByWorld.TryGetValue(world, out var wet) ? wet : null;

    public void Post(IReadOnlyList<FluidWetSample> samples)
    {
        foreach (var s in samples)
        {
            if (_queue.Count >= MaxQueued)
            {
                Dropped++;
                continue;
            }
            _queue.Enqueue(s);
            Posted++;
        }
    }

    public int TakeAll(List<FluidWetSample> into)
    {
        int n = 0;
        while (_queue.TryDequeue(out var s))
        {
            into.Add(s);
            n++;
        }
        return n;
    }
}
