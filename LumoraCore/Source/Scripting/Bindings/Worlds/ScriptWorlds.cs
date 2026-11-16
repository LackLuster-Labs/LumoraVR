// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Localization;
using Lumora.Core.Management;

namespace Lumora.Core.Scripting;

// executing on a peer does not grant permission to open or close that users worlds - xlinka
internal static class ScriptWorlds
{
    public static readonly LocaleText NotTheirs = "Loom.Worlds.NotTheirs".AsLocale(
        "only the person at this machine moves themselves between worlds, by their own press, touch or grab or from a graph wholly theirs");
    public static readonly LocaleText NobodyHere = "Loom.Worlds.NobodyHere".AsLocale("nobody is at this machine");
    public static readonly LocaleText NotReady = "Loom.Worlds.NotReady".AsLocale("worlds aren't ready on this machine yet");
    public static readonly LocaleText NoWorld = "Loom.Worlds.NoWorld".AsLocale("no world");
    public static readonly LocaleText NotOpenHere = "Loom.Worlds.NotOpenHere".AsLocale("that world isn't open on this machine");
    public static readonly LocaleText HomeStays = "Loom.Worlds.HomeStays".AsLocale("the local home stays open");
    public static readonly LocaleText OthersIn = "Loom.Worlds.OthersIn".AsLocale(
        "other people are in a session hosted here, close it from the dash so they get told");

    public static WorldManager? Manager(ScriptContext ctx) => ctx.World.WorldManager ?? Engine.Current?.WorldManager;

    // what the dash lists, never userspace or an overlay
    public static bool Listed(WorldManager manager, World? world)
    {
        if (world == null || world.IsDestroyed || ReferenceEquals(world, manager.UserspaceWorld)
            || world.Focus is World.WorldFocus.Overlay or World.WorldFocus.PrivateOverlay)
            return false;
        foreach (var open in manager.Worlds)
        {
            if (ReferenceEquals(open, world))
                return true;
        }
        return false;
    }

    public static void Collect(WorldManager manager, List<World> into)
    {
        into.Clear();
        foreach (var world in manager.Worlds)
        {
            if (Listed(manager, world))
                into.Add(world);
        }
    }

    // their own press, touch or grab in this flow, carried over a Delay or an await, or a graph wholly theirs that
    // nobody else set off. a trigger, a timer or someone elses press on a world thing is none of those
    public static bool Chose(ScriptContext ctx, out string refusal)
    {
        refusal = string.Empty;
        if (ctx.MachineUser is not { } here)
        {
            refusal = NobodyHere.Resolve();
            return false;
        }
        if (ctx.ActedByThisPerson)
            return true;
        if (ctx.CausedHere && ctx.Group?.IsOwnGraphOf(here, worn: false) == true)
            return true;
        refusal = NotTheirs.Resolve();
        return false;
    }

    // what else someone has open is their business. a world graph runs on every visitors machine and could write the
    // names straight back into the world, so other worlds only show to a graph wholly theirs or a flow off their own hands
    public static bool SeesOthers(ScriptContext ctx)
        => ctx.MachineUser is { } here && (ctx.ActedByThisPerson || ctx.Group?.IsOwnGraphOf(here, worn: false) == true);

    // same for an event, which has no flow yet so only the graph counts
    public static bool SeesOthers(ScriptNodeGroup? group, World world)
        => world.LocalUser is { IsDestroyed: false } here && group?.IsOwnGraphOf(here, worn: false) == true;

    // the world behind a handle, on this machine and listed, else why not
    public static World? Reach(ScriptContext ctx, ScriptWorld? handle, out WorldManager? manager, out string refusal)
    {
        refusal = string.Empty;
        manager = Manager(ctx);
        if (manager == null)
        {
            refusal = NotReady.Resolve();
            return null;
        }
        if (handle == null)
        {
            refusal = NoWorld.Resolve();
            return null;
        }
        var world = handle.World;
        if (world == null || !Listed(manager, world))
        {
            refusal = NotOpenHere.Resolve();
            return null;
        }
        return world;
    }

    // closing a world hosted here ends it for everyone in it, a graph doesnt get to do that behind their backs
    public static bool HasOthers(World world)
    {
        if (!world.IsAuthority)
            return false;
        foreach (var user in world.GetAllUsers())
        {
            if (!user.IsDestroyed && !ReferenceEquals(user, world.LocalUser))
                return true;
        }
        return false;
    }

    // IsPresent replicates from each owner while localOnly restricts events to this machines focus - xlinka
    public static void HearFocus<T>(EventHearing<T> hearing, bool focused, bool localOnly, Func<World, User, T> make) where T : struct
    {
        if (hearing.Home?.World is not { IsDestroyed: false } world)
            return;
        var hooked = new Dictionary<User, Action<bool>>();
        void Hook(User user)
        {
            if (user == null || user.IsDestroyed || hooked.ContainsKey(user))
                return;
            bool last = user.IsPresent.Value;
            Action<bool> changed = now =>
            {
                if (now == last)
                    return;
                last = now;
                if (now != focused || user.IsDestroyed || (localOnly && !ReferenceEquals(user, world.LocalUser)))
                    return;
                hearing.Raise(make(world, user));
            };
            user.IsPresent.OnChanged += changed;
            hooked[user] = changed;
        }
        void Unhook(User user)
        {
            if (user != null && hooked.Remove(user, out var changed))
                user.IsPresent.OnChanged -= changed;
        }
        foreach (var user in world.GetAllUsers())
            Hook(user);
        Action<User> added = Hook;
        Action<User> removed = Unhook;
        world.UserAdded += added;
        world.UserRemoved += removed;
        hearing.Until(() =>
        {
            world.UserAdded -= added;
            world.UserRemoved -= removed;
            foreach (var (user, changed) in hooked)
                user.IsPresent.OnChanged -= changed;
            hooked.Clear();
        });
    }
}
