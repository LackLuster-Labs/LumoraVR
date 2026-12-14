// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Avatars/Nearest Body Part", Capability.UsersRead, Description = "Whose hand, foot or head is nearest a point: the user, that part's slot, which side and how far. Left and right say which hands or feet count, a head has no side. Leaves out the ignored user and, with presentOnly, anyone whose world is not in front of them or whose headset is off.",
    Keywords = "closest user, closest player, nearest player, nearest user, proximity, nearest hand, nearest foot, nearest head")]
[FormerName("NearestFoot", Values = "part=\"Foot\"")]
[FormerName("NearestHead", Values = "part=\"Head\"")]
public sealed class NearestHand : ReadNode
{
    [return: Port("user")]
    public static User? Run(ScriptContext ctx, float3 point, out Slot? slot, out Chirality side, out float distance, bool left = true,
        bool right = true, User? ignore = null, bool presentOnly = false, BodyPart part = BodyPart.Hand)
    {
        switch (part)
        {
            case BodyPart.Hand:
                return ScriptBodyReads.Nearest(ctx, point, ScriptBodyReads.Part.Hand, left, right, ignore, presentOnly, out slot, out distance, out side);
            case BodyPart.Foot:
                return ScriptBodyReads.Nearest(ctx, point, ScriptBodyReads.Part.Foot, left, right, ignore, presentOnly, out slot, out distance, out side);
            case BodyPart.Head:
                return ScriptBodyReads.Nearest(ctx, point, ScriptBodyReads.Part.Head, true, false, ignore, presentOnly, out slot, out distance, out side);
            default:
                slot = null;
                side = Chirality.None;
                distance = float.PositiveInfinity;
                return null;
        }
    }
}
