// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Users/Body/Tracked Slot", Capability.UsersRead, Description = "The slot tracking moves for a body node: Head, LeftController and RightController, LeftHand and RightHand (where held things sit), feet where something tracks them, and Root for the whole rig. For a hand or controller, grabber is the slot of that hand's grabber, the one held things go under, empty for any other node.",
    Keywords = "body tracking, tracked point, tracker, hand grabber, grab point")]
public sealed class UserTrackedSlot : ReadNode
{
    [return: Port("slot")]
    public static Slot? Run(ScriptContext ctx, User? user, out Slot? grabber, BodyNode node = BodyNode.Head)
    {
        grabber = null;
        if (!ScriptReads.Visible(ctx, user) || ScriptReads.RootOf(user) is not { } root || !ScriptReads.Visible(ctx, root.Slot))
            return null;
        var side = node switch
        {
            BodyNode.LeftHand or BodyNode.LeftController => Chirality.Left,
            BodyNode.RightHand or BodyNode.RightController => Chirality.Right,
            _ => Chirality.None,
        };
        if (side != Chirality.None && ScriptHands.GrabberOf(ScriptHands.Hand(root, side))?.Slot is { } held && ScriptReads.Visible(ctx, held))
            grabber = held;
        var slot = ScriptBodyReads.Tracked(root, node);
        return ScriptReads.Visible(ctx, slot) ? slot : null;
    }
}
