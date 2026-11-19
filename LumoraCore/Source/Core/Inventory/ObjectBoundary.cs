// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Reflection;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core;

internal static class ObjectBoundary
{
    private const string BodyColliderSlot = "BodyCollider";

    private static readonly ConcurrentDictionary<Type, bool> UsersFamily = new();

    public static Slot? SlotOf(IWorldElement? element)
    {
        IWorldElement? node = element;
        for (int depth = 0; node != null && node is not Slot && depth < 8; depth++)
            node = (node as Component)?.Slot ?? (node as SyncElement)?.Parent ?? (node as Worker)?.Parent;
        return node as Slot;
    }

    public static bool IsObjectRoot(Slot slot)
        => slot.GetComponent<AvatarForm>() != null || slot.GetComponent<ObjectRoot>() != null || slot.GetComponent<Grabbable>() != null;

    // IK-fitted bone hitbox, counts as the bone it hangs off
    public static bool IsBodyHitbox(Slot slot) => slot.SlotName.Value == BodyColliderSlot;

    public static Slot? SharedRoot(IWorldElement a, IWorldElement? b)
    {
        var from = SlotOf(a);
        var other = SlotOf(b);
        if (from == null || other == null)
            return null;
        for (var at = from; at != null && !at.IsRootSlot; at = at.Parent)
        {
            if (at.GetComponent<UserRoot>() != null)
                return null;
            if (IsObjectRoot(at) && OwnParts.IsUnder(other, at))
                return at;
        }
        return null;
    }

    // user and avatar family components, anything else on a slot carrying one except an object root since its content
    // sits beside its avatar form, plus IK hitboxes
    public static bool IsWearerMachinery(IWorldElement element)
    {
        var component = OwningComponent(element);
        if (component != null && InUsersFamily(component.GetType()))
            return true;
        var slot = component?.Slot ?? SlotOf(element);
        if (slot == null)
            return false;
        if (slot.SlotName.Value == BodyColliderSlot)
            return true;
        if (IsObjectRoot(slot))
            return false;
        foreach (var other in slot.Components)
        {
            if (InUsersFamily(other.GetType()))
                return true;
        }
        return false;
    }

    private static Component? OwningComponent(IWorldElement element)
    {
        IWorldElement? node = element;
        for (int depth = 0; node != null && depth < 8; depth++)
        {
            switch (node)
            {
                case Component component:
                    return component;
                case Slot:
                    return null;
                case SyncElement member:
                    node = member.Parent;
                    break;
                case Worker worker:
                    node = worker.Parent;
                    break;
                default:
                    return null;
            }
        }
        return null;
    }

    private static bool InUsersFamily(Type type) => UsersFamily.GetOrAdd(type, static t =>
        t.GetCustomAttribute<ComponentCategoryAttribute>()?.Category is { } category
        && (category == "Users" || category.StartsWith("Users/", StringComparison.Ordinal)));
}
