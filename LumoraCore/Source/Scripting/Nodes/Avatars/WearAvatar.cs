// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Avatar;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// equip needs the local users press, grab or touch, or a graph on their own worn content
// just running locally or getting a contact, trigger or collision event is no consent - xlinka
[Node("Avatars/Wear Avatar", Capability.UsersAffect, Description = "Puts an avatar on the person at this machine, at its own size, if they set this off with their own hands or it runs on something of theirs they wear. Walking into a trigger is not enough. A protected avatar only goes on its owner.",
    Keywords = "put on, change avatar, swap avatar, put on avatar, avatar pedestal")]
[FormerName("EquipAvatar", Ports = "destroyOld=replaceCurrent")]
public sealed class WearAvatar : ActionNode
{
    [return: Port("equipped")]
    public static bool Run(ScriptContext ctx, User? user, Slot? avatar, bool replaceCurrent = false)
    {
        if (!ScriptReads.HereFor(ctx, user))
            return false;
        if (!ScriptEventRules.PersonChose(ctx))
        {
            ctx.Fail("only the person can change their own avatar, by something they do themselves");
            return false;
        }
        if (!ScriptReads.Reached(ctx, avatar, "avatar"))
            return false;
        if (ScriptReads.RootOf(user)?.GetRegisteredComponent<AvatarEquipManager>() is not { IsDestroyed: false } manager)
        {
            ctx.Fail("the user has no body here");
            return false;
        }
        // not the by hand path, by hand the wearer gets resized to the size the avatar stands at and a pedestal copy is
        // often fucking tiny, this one goes on at the size it was set up for - xlinka
        bool on;
        using (ctx.World.DataModelPermissions?.EnterActor(user))
            on = manager.EquipAvatar(avatar!, replaceCurrent: replaceCurrent, byHand: false);
        if (on)
            return true;
        ctx.Fail($"{ScriptReads.Named(avatar)} did not go on");
        return false;
    }
}
