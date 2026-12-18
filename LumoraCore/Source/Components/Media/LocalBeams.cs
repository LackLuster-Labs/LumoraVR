// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Components.Interaction;

namespace Lumora.Core.Components.Media;

// the local users beams in a world. the mouse and a tap on a phone are the right hands beam
// cached per world so ten players dont walk the rig ten times
internal static class LocalBeams
{
    private sealed class Found
    {
        public readonly List<InteractionBeam> Beams = new();
        public Slot? Root;
        public int Structure;
        public double LookAt;
    }

    private static readonly ConditionalWeakTable<World, Found> Worlds = new();

    public static List<InteractionBeam> In(World world)
    {
        var found = Worlds.GetOrCreateValue(world);
        var root = world.LocalUser?.Root?.Slot;
        if (root is not { IsDestroyed: false })
        {
            found.Beams.Clear();
            found.Root = null;
            return found.Beams;
        }
        double now = world.Time.TotalTime;
        if (ReferenceEquals(root, found.Root) && now < found.LookAt && now > found.LookAt - 2.0)
            return found.Beams;
        found.LookAt = now + 1.0;
        int structure = Slot.StructureEpoch;
        if (ReferenceEquals(root, found.Root) && structure == found.Structure)
            return found.Beams;
        found.Root = root;
        found.Structure = structure;
        found.Beams.Clear();
        OwnParts.Components(root, found.Beams);
        return found.Beams;
    }
}
