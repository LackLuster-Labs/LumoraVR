// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Utility;

// field writes replicate so only one peer rolls, authority on start and whoever made a copy for that copy -xlinka
[ComponentCategory("Utility/Values")]
[ComponentGenericTypes(GenericTypeGroup.Values)]
public class RandomValueInitializer<T> : Component
{
    public readonly SyncRef<IField<T>> Target;

    public readonly Sync<T> Min;

    public readonly Sync<T> Max;

    // 0 = machine random. anything else is deterministic, same seed in the same component gives the same number on
    // every peer and after every load
    public readonly Sync<int> Seed;

    public readonly Sync<bool> RandomizeOnStart;

    public readonly Sync<bool> RandomizeOnDuplicate;

    public static bool IsValidGenericType => RandomValue<T>.CanRange;

    public RandomValueInitializer()
    {
        Target = new SyncRef<IField<T>>(this);
        Min = new Sync<T>(this, SyncCoder.GetDefault<T>());
        Max = new Sync<T>(this, RandomValue<T>.DefaultMax);
        Seed = new Sync<int>(this, 0);
        RandomizeOnStart = new Sync<bool>(this, true);
        RandomizeOnDuplicate = new Sync<bool>(this, true);
    }

    public override void OnStart()
    {
        base.OnStart();
        if (RandomizeOnStart.Value && World?.IsAuthority == true)
            Randomize();
    }

    public override void OnDuplicate()
    {
        base.OnDuplicate();
        if (RandomizeOnDuplicate.Value)
            Randomize();
    }

    [SyncMethod]
    public void Randomize()
    {
        var target = Target.Target;
        var draw = RandomValue<T>.Range;
        if (target == null || draw == null || !target.CanWrite)
            return;

        int seed = Seed.Value;
        var random = seed != 0 ? new SeededRandom(seed) : new SeededRandom();
        target.Value = draw(random, Min.Value, Max.Value);
    }
}
