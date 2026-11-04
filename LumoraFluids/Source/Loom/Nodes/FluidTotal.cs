// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Scripting;
using Lumora.Script;

namespace Lumora.Fluids;

[Node("Physics/Fluids/Fluid Total", Capability.Physics, Description = "Reads a system's recorded litres and fluid coating carried by people. The localParticles output currently remains zero.")]
public sealed class FluidTotal : ReadNode
{
    [return: Port("litres")]
    public static float Run(ScriptContext ctx, Slot? system, out float onPeople, out int localParticles)
    {
        onPeople = 0f;
        localParticles = 0;
        var one = FluidScriptReach.System(ctx, system, fail: false);
        if (one == null)
            return 0f;
        ulong id = one.ReferenceID.RawValue;
        foreach (var user in ctx.World.GetAllUsers())
        {
            var person = FluidScriptReach.PersonOf(user);
            if (person == null)
                continue;
            for (int i = 0; i < FluidPerson.SpotCount; i++)
            {
                var spot = FluidSpot.Read(person.Spots[i], person.SpotMeta[i]);
                if (spot.BirthMillilitres <= 0f || (uint)spot.Touched >= FluidPerson.TouchedCount)
                    continue;
                var touched = person.Touched[spot.Touched];
                if (FluidScriptReach.PackedId(touched.x, touched.y) == id)
                    onPeople += spot.BirthMillilitres * 0.001f;
            }
        }
        return one.Litres.Value;
    }
}
