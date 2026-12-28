// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Localization;
using Lumora.Warden;

namespace Lumora.Core;

// keyed on WorldSettings.PublishedFrom and the content service, never a file hash
// checked at every exit a copy can take. a modified game can still keep what it received -xlinka
public static class PublishedWorldCopies
{
    public const string RefusedCode = "copy-refused";

    public enum State { Allowed, Checking, Refused }

    public static readonly LocaleText Refused = "Worlds.Copy.Refused".AsLocale("The owner of this world doesn't allow copies of it, so it can't be saved.");
    public static readonly LocaleText RefusedShort = "Worlds.Copy.RefusedShort".AsLocale("Not allowed");
    public static readonly LocaleText RefusedObject = "Worlds.Copy.RefusedObject".AsLocale("This is part of a world whose owner doesn't allow copies.");
    public static readonly LocaleText Checking = "Worlds.Copy.Checking".AsLocale("Still checking whether this world can be copied. Try again in a moment.");
    public static readonly LocaleText CheckingShort = "Worlds.Copy.CheckingShort".AsLocale("Checking…");

    private static readonly TimeSpan RuleAge = TimeSpan.FromMinutes(1);

    private static string? RuleOf(World? world)
    {
        if (world == null || world.IsDestroyed)
            return null;
        // never World.Configuration, a guests world mustnt grow a settings component from a read
        var id = world.RootSlot?.GetComponent<WorldSettings>()?.PublishedFrom.Value;
        return string.IsNullOrEmpty(id) ? null : id;
    }

    // no response yet refuses, a save can always be pressed again
    public static bool Refuses(World? world, out string? reason)
    {
        reason = null;
        if (RuleOf(world) is not { } id)
            return false;
        var answer = PublishedWorldLookup.Read(id, RuleAge);
        if (answer == null)
        {
            reason = Checking.Resolve();
            return true;
        }
        if (answer.World?.CanCopy == true)
            return false;
        if (answer.Gone && world!.IsAuthority && string.IsNullOrEmpty(world.PublishedWorldId))
            return false;
        reason = Refused.Resolve();
        return true;
    }

    public static State StateOf(World? world)
    {
        if (!Refuses(world, out var reason))
            return State.Allowed;
        return reason == Checking.Resolve() ? State.Checking : State.Refused;
    }

    public static bool RefusesObject(Slot? slot, User? actor, out string? reason)
    {
        reason = null;
        if (slot == null || slot.IsDestroyed || RuleOf(slot.World) == null)
            return false;
        if (!IsWorldContent(slot, actor ?? slot.World.LocalUser))
            return false;
        if (!Refuses(slot.World, out var why))
            return false;
        reason = why == Refused.Resolve() ? RefusedObject.Resolve() : why;
        return true;
    }

    private static bool IsWorldContent(Slot slot, User? actor)
    {
        var root = actor?.Root?.Slot;
        if (actor != null && root != null && OwnParts.IsUnder(slot, root)
            && !((IPermissionTarget)slot).IsCarriedBy(actor))
            return false;
        return HoldsWorldContent(slot);
    }

    private static bool HoldsWorldContent(Slot start)
    {
        var walk = new Stack<Slot>();
        walk.Push(start);
        while (walk.Count > 0)
        {
            var slot = walk.Pop();
            if (slot.IsLocalElement)
                continue;
            if (slot.ReferenceID.IsAuthorityID && !Photos.PhotoPrint.PrintedHere(slot))
                return true;
            foreach (var child in slot.Children)
                walk.Push(child);
        }
        return false;
    }
}
