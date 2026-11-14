// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// each point keeps its own ask kind, older builds still send and hear PlaceHead and PlaceHips -xlinka
[Node("Users/Movement/Place User", Capability.UsersAffect, Description = "Moves a user so a point of their body is at a position, carrying the whole body along: the floor point between their feet, their head or their hips. With the feet, a rotation wired in or typed on the card turns them about their feet first; with no rotation they keep facing the way they were. From the host this reaches anyone, on their own machine.",
    Keywords = "teleport, move user, set user position, set user rotation, warp, respawn, floor, stand, face, view, eyes, head, hips, feet")]
[FormerName("PlaceHead", Values = "point=\"Head\"")]
[FormerName("PlaceHips", Values = "point=\"Hips\"")]
public sealed class PlaceFeet : ActionNode
{
    public static void Run(ScriptContext ctx, User? user, float3 position, [TellsUnwired("keeps facing")] [Default(0, 0, 0, 1)] floatQ rotation,
        UserPoint point = UserPoint.Feet)
    {
        bool given = !ctx.IsUnwired(nameof(rotation));
        bool away = ScriptUserAsks.Away(ctx, user);
        if (!away && !ScriptReads.HereFor(ctx, user))
            return;
        if (user!.Root is not { IsDestroyed: false } root)
        {
            ctx.Fail("the user has no body here");
            return;
        }
        if (!float.IsFinite(position.x) || !float.IsFinite(position.y) || !float.IsFinite(position.z))
        {
            ctx.Fail("the position is not a finite number");
            return;
        }
        switch (point)
        {
            case UserPoint.Feet:
                break;
            case UserPoint.Head:
            case UserPoint.Hips:
                if (given)
                {
                    ctx.Fail("only the feet take a rotation");
                    return;
                }
                var kind = point == UserPoint.Head ? ScriptUserAskKind.PlaceHead : ScriptUserAskKind.PlaceHips;
                if (away)
                    ScriptUserAsks.Send(ctx, user, new ScriptUserAsks.Request(kind) { Vector = position });
                else if (point == UserPoint.Head)
                    ScriptUserActions.Place(ctx.World, user, root, UserRoot.UserNode.Head, position);
                else
                    ScriptUserActions.PlaceHips(ctx.World, user, root, position);
                return;
            default:
                ctx.Fail("no such point on a body");
                return;
        }
        float length = rotation.x * rotation.x + rotation.y * rotation.y + rotation.z * rotation.z + rotation.w * rotation.w;
        if (given && !float.IsFinite(length))
        {
            ctx.Fail("the rotation is not a finite number");
            return;
        }
        // an all-zero rotation from a wire means no facing, the machine an ask goes to drops it the same way
        bool turn = given && length >= ScriptUserActions.SmallestTurn;
        if (away)
            ScriptUserAsks.Send(ctx, user, new ScriptUserAsks.Request(ScriptUserAskKind.PlaceFeet)
            {
                Vector = position,
                Rotation = turn ? rotation : floatQ.Identity,
                Flag = turn,
            });
        else
            ScriptUserActions.PlaceFeet(ctx.World, user, root, position, turn ? rotation : null);
    }
}
