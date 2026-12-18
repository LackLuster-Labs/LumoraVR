// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Session;

namespace Lumora.Core.Components.Interaction;

// what a delete says when it is refused, here before anything goes or by the host after it went here and came back.
// the gate decides, this only names which wall it was - xlinka
public static class DeleteRefusal
{
    public static readonly LocaleText Title = "Delete.Refused.Title".AsLocale("Not deleted");
    public static readonly LocaleText NotYours = "Delete.Refused.Text".AsLocale("This isn't yours to delete here.");

    public static LocaleText Locked(string mode)
        => "Delete.Refused.Locked".AsLocale("A {0} world stays as it was built, for everyone, the host included.", mode);

    // a refusal comes back within a round trip, this is plenty - xlinka
    private const double WatchSeconds = 30.0;

    private sealed class Watching
    {
        public readonly Dictionary<RefID, double> Taken = new();
        public readonly Queue<(RefID Id, double At)> Order = new();
        public Action<Slot>? Back;
    }

    private static readonly ConditionalWeakTable<World, Watching> Watches = new();

    // world thread, before the delete. the gate here is the one the host judges with, so a refusal is told now and
    // nothing goes on this machine only - xlinka
    public static bool Refuses(Slot slot, bool tell = true)
    {
        if (slot.IsDestroyed || slot.MayDestroy())
            return false;
        if (tell)
            Tell(slot);
        return true;
    }

    // world thread. someone's body or hands names them, the world lock or anything else says so plainly - xlinka
    public static void Tell(Slot slot)
    {
        var world = slot.World;
        var local = world?.LocalUser;
        if (world == null || local == null || world.IsDestroyed)
            return;
        if (slot.ActiveUser is { IsDestroyed: false } person && !ReferenceEquals(person, local)
            && !SessionEditConsent.Allows(person, local))
        {
            string name = SessionPermissionsPanel.DisplayName(person);
            ToolNotice.Say(world, EditConsentLocale.RefusedTitle(name).Resolve(), EditConsentLocale.RefusedText(name).Resolve());
            return;
        }
        bool worlds = !RefIDConstants.IsValidUserByte(slot.ReferenceID.GetUserByte());
        var text = !world.AllowsWorldEditing && worlds ? Locked(DashTheme.ModeLabel(world.Mode)) : NotYours;
        ToolNotice.Say(world, Title.Resolve(), text.Resolve());
    }

    // world thread, right before a guest's own delete. it goes here at once and the host judges it on what it has by
    // then, someone may have taken hold first. a refusal comes back whole, see SessionSyncManager.ReturnKept, and this
    // says why when it does - xlinka
    public static void Watch(Slot slot)
    {
        var world = slot.World;
        if (world == null || world.IsAuthority || slot.IsDestroyed || slot.IsLocalElement)
            return;
        var watch = Watches.GetValue(world, _ => new Watching());
        double now = world.TotalTime;
        lock (watch)
        {
            watch.Taken[slot.ReferenceID] = now;
            watch.Order.Enqueue((slot.ReferenceID, now));
            Prune(world, watch, now);
            if (watch.Back == null)
            {
                watch.Back = back => CameBack(world, watch, back);
                world.OnSlotAdded += watch.Back;
            }
        }
    }

    // sync thread, as the host's correction puts the slot back. told once the rest of it has landed, and only while the
    // gate still says no. one that only came back with another in the same send names nobody wrongly - xlinka
    private static void CameBack(World world, Watching watch, Slot back)
    {
        lock (watch)
        {
            if (!watch.Taken.Remove(back.ReferenceID))
                return;
            Prune(world, watch, world.TotalTime);
        }
        world.RunSynchronously(() => back.RunInUpdates(2, () => Refuses(back)));
    }

    private static void Prune(World world, Watching watch, double now)
    {
        while (watch.Order.Count > 0 && now - watch.Order.Peek().At > WatchSeconds)
        {
            var (id, at) = watch.Order.Dequeue();
            if (watch.Taken.TryGetValue(id, out double noted) && noted <= at)
                watch.Taken.Remove(id);
        }
        if (watch.Taken.Count == 0 && watch.Back != null)
        {
            world.OnSlotAdded -= watch.Back;
            watch.Back = null;
        }
    }
}
