// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Components.Sockets;

// buzzes the wearers own controllers while something is in, harder the faster it moves. only ever on the machine of
// whoever wears it, nobody else gets a say over your hands - xlinka
internal static class SocketHaptics
{
    private const float PulseSeconds = 0.05f;

    public static void Feel(Component owner, User? wearer, float depth, ref float lastDepth, ref double nextPulse, float strength, float delta)
    {
        float was = lastDepth;
        lastDepth = depth;
        var world = owner.World;
        if (depth <= 0f || wearer == null || world == null || !ReferenceEquals(wearer, world.LocalUser))
            return;
        var input = Engine.Current?.InputInterface;
        if (input == null || !input.IsVRActive)
            return;
        double now = world.Time.TotalTime;
        if (now < nextPulse)
            return;
        float speed = delta > 1e-5f ? MathF.Abs(depth - was) / delta : 0f;
        float amount = System.Math.Clamp(strength, 0f, 1f) * System.Math.Clamp(0.25f + speed * 4f, 0f, 1f);
        if (amount < 0.01f)
            return;
        nextPulse = now + PulseSeconds;
        input.LeftController?.TriggerHaptic(amount, PulseSeconds * 1.2f);
        input.RightController?.TriggerHaptic(amount, PulseSeconds * 1.2f);
    }
}
