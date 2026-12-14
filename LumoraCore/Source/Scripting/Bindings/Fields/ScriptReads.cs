// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Lumora.Core.Components;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Scripting;

// what a script can see. slots or users from another world, destroyed ones, and local-only slots outside the script's
// own object read as nothing -xlinka
internal static class ScriptReads
{
    public static bool Visible(ScriptContext ctx, Slot? slot)
        => slot != null && !slot.IsDestroyed && ReferenceEquals(slot.World, ctx.World)
            && (!slot.IsLocalElement || (ctx.Self != null && (ReferenceEquals(slot, ctx.Self) || slot.IsDescendantOf(ctx.Self))));

    // the call's Cause user still reads as visible after leaving, On User Left is about them
    public static bool Visible(ScriptContext ctx, User? user)
        => user != null && (user.IsDestroyed ? ReferenceEquals(user, ctx.Cause) : ReferenceEquals(user.World, ctx.World));

    public static bool Visible(ScriptContext ctx, Component? component)
        => component != null && !component.IsDestroyed && Visible(ctx, component.Slot);

    public static bool VisibleElement(ScriptContext ctx, IWorldElement? element)
    {
        for (int depth = 0; element != null && depth < 16; depth++)
        {
            switch (element)
            {
                case Slot slot:
                    return Visible(ctx, slot);
                case User user:
                    return Visible(ctx, user);
                case Component component:
                    return Visible(ctx, component);
                case SyncElement member:
                    if (member.IsDestroyed || !ReferenceEquals(member.World, ctx.World))
                        return false;
                    element = member.Parent;
                    break;
                default:
                    return false;
            }
        }
        return false;
    }

    public static bool Reached(ScriptContext ctx, [NotNullWhen(true)] Slot? slot, string what = "slot")
    {
        if (Visible(ctx, slot))
            return true;
        ctx.Fail(slot == null ? $"no {what}"
            : slot.IsDestroyed ? $"the {what} is gone"
            : !ReferenceEquals(slot.World, ctx.World) ? $"the {what} is in another world"
            : $"{Named(slot)} is only on one machine");
        return false;
    }

    public static bool Reached(ScriptContext ctx, [NotNullWhen(true)] User? user, string what = "user")
    {
        if (Visible(ctx, user))
            return true;
        ctx.Fail(user == null ? $"no {what}" : user.IsDestroyed ? $"the {what} has left" : $"the {what} is in another world");
        return false;
    }

    public static bool Reached(ScriptContext ctx, [NotNullWhen(true)] Component? component, string what = "component")
    {
        if (component != null && !component.IsDestroyed)
            return Reached(ctx, component.Slot, what + "'s slot");
        ctx.Fail(component == null ? $"no {what}" : $"the {what} is gone");
        return false;
    }

    public static bool ReachedElement(ScriptContext ctx, [NotNullWhen(true)] IWorldElement? element, string what)
    {
        if (VisibleElement(ctx, element))
            return true;
        ctx.Fail(element == null ? $"no {what}"
            : element.IsDestroyed ? $"the {what} is gone"
            : !ReferenceEquals(element.World, ctx.World) ? $"the {what} is in another world"
            : $"the {what} is out of this script's reach");
        return false;
    }

    // for nodes that only move the local user
    public static bool HereFor(ScriptContext ctx, [NotNullWhen(true)] User? user)
    {
        if (ctx.IsMachineUser(user))
            return true;
        if (Reached(ctx, user))
            ctx.Fail($"{Named(user)} is not the user at this machine");
        return false;
    }

    // name for error messages, the elements slot name or a users
    public static string Named(IWorldElement? element)
    {
        for (int depth = 0; element != null && depth < 16; depth++)
        {
            switch (element)
            {
                case Slot slot:
                    return string.IsNullOrEmpty(slot.Name.Value) ? "a slot with no name" : $"'{slot.Name.Value}'";
                case User user:
                    return string.IsNullOrEmpty(user.UserName.Value) ? "a user with no name" : $"'{user.UserName.Value}'";
                case Component component:
                    element = component.Slot;
                    break;
                case SyncElement member:
                    element = member.Parent;
                    break;
                default:
                    return "it";
            }
        }
        return "it";
    }

    // visible and not host-only
    public static bool Readable(ScriptContext ctx, ISyncRef? reference)
        => reference is SyncElement member && VisibleElement(ctx, member)
            && member is not ConflictingSyncElement { IsHostOnly: true };

    public static bool IsWornPart(Slot slot)
    {
        var root = slot.ActiveUserRoot?.Slot;
        if (root == null)
            return false;
        for (var current = slot; current != null && !ReferenceEquals(current, root); current = current.Parent)
        {
            if (current.GetComponent<Grabbable>() is { IsGrabbed: true })
                return false;
        }
        return true;
    }

    // works on any machine. User.Root is only set on the host and for the local user ffs, the replicated ref is set everywhere
    public static UserRoot? RootOf(User? user)
    {
        if (user == null || user.IsDestroyed)
            return null;
        var root = user.Root ?? user.UserRootRef.Target;
        return root is { IsDestroyed: false } ? root : null;
    }

    // user whose root slot this is, null otherwise
    public static User? BodyOf(Slot? slot)
        => slot?.ActiveUserRoot is { } root && ReferenceEquals(root.Slot, slot) && root.ActiveUser is { IsDestroyed: false } user ? user : null;

    // session users, host included
    public static List<User> Users(ScriptContext ctx)
    {
        var users = ctx.UserScratch;
        ctx.World.GetAllUsers(users);
        users.RemoveAll(user => user.IsDestroyed);
        return users;
    }
}
