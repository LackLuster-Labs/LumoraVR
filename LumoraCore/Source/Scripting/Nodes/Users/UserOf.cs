// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Interaction;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Users/Searching/User Of", Capability.UsersRead, Description = "The user whose body or hands a slot is in: themselves for their user root, and anything they wear or hold; nobody otherwise. With wornOnly, only their body counts: the user root, which is what a ray for people strikes and a trigger names, and what they wear, not what they hold. Found says whether there was anyone.",
    Keywords = "owner, who is holding, holder, wearer, user from slot, whose body, user from collider, user hit, who is this")]
[FormerName("BodyOwner", Signature = "slot,bool", Values = "wornOnly=true", Ports = "body=found")]
public sealed class UserOf : ReadNode
{
    [return: Port("user")]
    public static User? Run(ScriptContext ctx, Slot? slot)
    {
        if (!ScriptReads.Visible(ctx, slot))
            return null;
        User? user = slot!.ActiveUser ?? PhysicsGrab.HolderOf(slot);
        return ScriptReads.Visible(ctx, user) ? user : null;
    }

    [return: Port("user")]
    public static User? Run(ScriptContext ctx, Component? component)
        => ScriptReads.Visible(ctx, component) ? Run(ctx, component!.Slot) : null;

    [return: Port("user")]
    public static User? Run(ScriptContext ctx, Slot? slot, bool wornOnly, out bool found)
    {
        found = false;
        if (!ScriptReads.Visible(ctx, slot))
            return null;
        var user = !wornOnly || ScriptReads.IsWornPart(slot!) ? slot!.ActiveUser : null;
        if (user == null && !wornOnly)
            user = PhysicsGrab.HolderOf(slot);
        if (!ScriptReads.Visible(ctx, user))
            return null;
        found = true;
        return user;
    }
}
