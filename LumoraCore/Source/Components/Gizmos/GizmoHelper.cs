// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Logging;

namespace Lumora.Core.Components.Gizmos;

public static class GizmoHelper
{
    private static bool _loggedLocalTarget;

    // gizmos and their handles replicate and a replicated ref cant name a local-only slot, aim the hand tool at
    // a script nodes card and it throws every fucking frame
    // a local slot stands for the nearest replicated slot above it, for a card thats the node itself -xlinka
    public static Slot? ReplicatedOwner(Slot? slot)
    {
        var owner = slot;
        while (owner != null && owner.IsLocalElement)
            owner = owner.Parent;
        if (owner != slot && !_loggedLocalTarget)
        {
            _loggedLocalTarget = true;
            Logger.Log($"GizmoHelper: '{slot!.Name.Value}' is local to this machine, using '{owner?.Name.Value ?? "nothing"}' above it");
        }
        return owner;
    }

    public static bool InAnotherPerson(Slot? slot)
        => slot?.ActiveUserRoot is { } root && !root.IsLocalUserRoot
            && (root.ActiveUser is not { } person
                || !Networking.Session.SessionEditConsent.Allows(person, slot.World?.LocalUser));

    public static SlotGizmo SpawnGizmoFor(Slot targetSlot)
    {
        targetSlot = ReplicatedOwner(targetSlot)!;
        if (targetSlot == null)
        {
            Logger.Warn("GizmoHelper.SpawnGizmoFor: Target slot is null");
            return null!;
        }

        if (targetSlot.IsRootSlot)
        {
            Logger.Warn("GizmoHelper.SpawnGizmoFor: Cannot create gizmo for root slot");
            return null!;
        }

        var world = targetSlot.World;
        var registry = WorldGizmos.For(world);

        var existing = registry?.Get(targetSlot, world?.LocalUser);
        if (existing != null)
        {
            existing.Active.Value = true;
            return existing;
        }

        var pooled = registry?.Rent();
        if (pooled != null)
        {
            pooled.Retarget(targetSlot, world?.LocalUser);
            return pooled;
        }

        var parent = registry?.Root(world) ?? world?.RootSlot;
        var gizmoSlot = parent?.AddSlot($"Gizmo_{targetSlot.Name.Value}");
        if (gizmoSlot == null)
        {
            Logger.Warn("GizmoHelper.SpawnGizmoFor: Failed to create gizmo slot");
            return null!;
        }

        // editor chrome, never serialize into world saves
        gizmoSlot.Persistent.Value = false;

        var gizmo = gizmoSlot.AttachComponent<SlotGizmo>();
        gizmo.Setup(targetSlot, world?.LocalUser);
        return gizmo;
    }

    public static void DestroyGizmo(Slot targetSlot)
    {
        targetSlot = ReplicatedOwner(targetSlot)!;
        if (targetSlot == null) return;

        var gizmo = WorldGizmos.For(targetSlot.World)?.Get(targetSlot, targetSlot.World?.LocalUser);
        if (gizmo != null)
            Dismiss(gizmo, targetSlot.World);
    }

    // only the local users own rig on it counts, another users rig on the same thing never does
    public static bool HasGizmo(Slot targetSlot)
        => ReplicatedOwner(targetSlot) is { } owner && WorldGizmos.For(owner.World)?.Has(owner, owner.World?.LocalUser) == true;

    public static SlotGizmo GetGizmo(Slot targetSlot)
    {
        targetSlot = ReplicatedOwner(targetSlot)!;
        if (targetSlot == null)
            return null!;
        return WorldGizmos.For(targetSlot.World)?.Get(targetSlot, targetSlot.World?.LocalUser) ?? null!;
    }

    public static SlotGizmo ToggleGizmo(Slot targetSlot)
    {
        if (HasGizmo(targetSlot))
        {
            DestroyGizmo(targetSlot);
            return null!;
        }
        return SpawnGizmoFor(targetSlot);
    }

    // anything of the local users, stray and parked rigs too
    public static bool HasLocalGizmos(World? world)
    {
        var registry = WorldGizmos.For(world);
        var localUser = world?.LocalUser;
        if (registry == null || localUser == null)
            return false;
        return registry.HasAnyOwnedBy(localUser) || registry.HasAnyComponentGizmoOwnedBy(localUser)
            || registry.HasAnyRigOf(world!, localUser);
    }

    // CLEAR ALL takes every rig the local user has, whatever state its in, and never anyone elses. a live rig is
    // only ever its owners to take down, host included. a leavers rigs go when they do, see SlotGizmo.OnUserLeft -xlinka
    public static int DeselectAll(World? world)
    {
        var registry = WorldGizmos.For(world);
        var localUser = world?.LocalUser;
        if (world == null || registry == null || localUser == null)
            return 0;

        int removed = 0;
        foreach (var gizmo in registry.EveryRigOf(world, localUser))
        {
            if (TakeDown(gizmo))
                removed++;
        }
        foreach (var leftover in Leftovers(world, localUser))
        {
            if (TakeDown(leftover))
                removed++;
        }
        return removed;
    }

    // each machine drops only its own rigs, other machines run this as well -xlinka
    public static int DismissWithin(Slot? root)
    {
        var world = root?.World;
        var registry = WorldGizmos.For(world);
        var localUser = world?.LocalUser;
        if (root == null || root.IsDestroyed || registry == null || localUser == null)
            return 0;

        int removed = 0;
        foreach (var gizmo in registry.OwnedBy(localUser))
        {
            if (!Within(gizmo.TargetSlot, root))
                continue;
            Dismiss(gizmo, world);
            removed++;
        }
        foreach (var gizmo in registry.ComponentGizmosOwnedBy(localUser))
        {
            if (!Within(gizmo.TargetComponent?.Slot, root))
                continue;
            gizmo.DestroySelf();
            removed++;
        }
        return removed;
    }

    private static bool Within(Slot? slot, Slot root)
        => slot != null && !slot.IsDestroyed && (ReferenceEquals(slot, root) || slot.IsDescendantOf(root));

    // PER-COMPONENT GIZMOS -xlinka

    public static bool CanGizmo(Component? component)
        => component != null && !component.IsDestroyed
        && GizmoRegistry.HasComponentGizmo(component.GetType());

    public static ComponentGizmo? SpawnComponentGizmo(Component? component)
    {
        if (component == null || component.IsDestroyed || component.Slot == null || component.IsLocalElement)
            return null;

        var gizmoType = GizmoRegistry.GetComponentGizmoType(component.GetType());
        if (gizmoType == null)
            return null;

        var world = component.World;
        var registry = WorldGizmos.For(world);

        var existing = registry?.GetComponentGizmo(component, world?.LocalUser);
        if (existing != null)
        {
            existing.Active.Value = true;
            return existing;
        }

        var parent = registry?.Root(world) ?? world?.RootSlot;
        var gizmoSlot = parent?.AddSlot($"Gizmo_{component.GetType().Name}");
        if (gizmoSlot == null)
        {
            Logger.Warn("GizmoHelper.SpawnComponentGizmo: Failed to create gizmo slot");
            return null;
        }

        // editor chrome, never serialize into world saves
        gizmoSlot.Persistent.Value = false;

        if (gizmoSlot.AttachComponent(gizmoType) is not ComponentGizmo gizmo)
        {
            gizmoSlot.Destroy();
            Logger.Warn($"GizmoHelper.SpawnComponentGizmo: {gizmoType.Name} is not a ComponentGizmo");
            return null;
        }

        gizmo.Setup(component, world?.LocalUser);
        return gizmo;
    }

    public static void DestroyComponentGizmo(Component? component)
    {
        if (component == null)
            return;
        var gizmo = WorldGizmos.For(component.World)?.GetComponentGizmo(component, component.World?.LocalUser);
        if (gizmo != null)
            gizmo.DestroySelf();
    }

    public static bool HasComponentGizmo(Component? component)
        => component != null && WorldGizmos.For(component.World)?.HasComponentGizmo(component, component.World?.LocalUser) == true;

    public static ComponentGizmo? GetComponentGizmo(Component? component)
        => component == null ? null : WorldGizmos.For(component.World)?.GetComponentGizmo(component, component.World?.LocalUser);

    public static ComponentGizmo? ToggleComponentGizmo(Component? component)
    {
        if (HasComponentGizmo(component))
        {
            DestroyComponentGizmo(component);
            return null;
        }
        return SpawnComponentGizmo(component);
    }

    // park our own rig for the next selection to reuse, another users live rig is left alone, host included
    private static void Dismiss(SlotGizmo gizmo, World? world)
    {
        if (gizmo == null || gizmo.IsDestroyed || world?.LocalUser is not { } local || !WorldGizmos.IsUsers(gizmo, world, local))
            return;

        var registry = WorldGizmos.For(world);
        if (ReferenceEquals(gizmo.Owner?.Target, local) && gizmo.Slot.MayDestroy() && !HasForeignParts(gizmo.Slot))
        {
            gizmo.Park();
            if (registry != null && registry.Park(gizmo))
                return;
        }
        TakeDown(gizmo);
    }

    // one of the local users rigs or what is left of one, gone on every machine. older builds let another machine
    // build parts into your rig in its own byte, and a plain destroy of those is refused or leaves them at the world
    // root for good with live handles on them. its yours so it goes as the system -xlinka
    private static bool TakeDown(Component gizmo)
    {
        var slot = gizmo?.Slot;
        if (gizmo == null || gizmo.IsDestroyed || slot == null || slot.IsDestroyed)
            return false;
        bool plain = slot.MayDestroy() && !HasForeignParts(slot);
        using (plain ? null : slot.World?.DataModelPermissions?.EnterSystemBypass())
        {
            if (gizmo is SlotGizmo rig)
                rig.DestroySelf();
            else if (gizmo is ComponentGizmo component)
                component.DestroySelf();
            else
                slot.Destroy();
        }
        return true;
    }

    private static bool TakeDown(Slot slot)
    {
        if (slot == null || slot.IsDestroyed)
            return false;
        bool plain = slot.MayDestroy() && !HasForeignParts(slot);
        using (plain ? null : slot.World?.DataModelPermissions?.EnterSystemBypass())
            slot.Destroy();
        return true;
    }

    private static bool HasForeignParts(Slot slot)
    {
        foreach (var child in slot.Children)
        {
            if (!child.IsLocalElement && (!child.MayDestroy() || HasForeignParts(child)))
                return true;
        }
        return false;
    }

    // RIG PART NAMES, what a rig builds under itself, also what a refused destroy leaves at the world root
    private static readonly string[] RigParts = { "Handles", "Bounds", "Label", "Shape", "Translate", "Rotate", "Scale" };

    // what is left of the local users rigs with no rig component to find it by, a gizmo slot whose component never
    // arrived or rig parts a refused destroy put out at the world root
    private static List<Slot> Leftovers(World world, User user)
    {
        var found = new List<Slot>();
        var root = world.RootSlot;
        if (root == null)
            return found;
        foreach (var top in new List<Slot>(root.Children))
        {
            if (top.IsDestroyed || top.IsLocalElement)
                continue;
            if (top.Name.Value == "Gizmos")
            {
                foreach (var slot in new List<Slot>(top.Children))
                {
                    if (IsLeftover(slot, inContainer: true, world, user))
                        found.Add(slot);
                }
            }
            else if (IsLeftover(top, inContainer: false, world, user))
            {
                found.Add(top);
            }
        }
        return found;
    }

    private static bool IsLeftover(Slot slot, bool inContainer, World world, User user)
    {
        if (slot.IsDestroyed || slot.IsLocalElement || slot.GetComponent<SlotGizmo>() != null
            || slot.GetComponent<ComponentGizmo>() != null || !WorldGizmos.MadeBy(slot, world, user))
            return false;
        string name = slot.Name.Value ?? "";
        bool rigSlot = name.StartsWith("Gizmo_", System.StringComparison.Ordinal);
        if (inContainer)
            return rigSlot;
        return (rigSlot || System.Array.IndexOf(RigParts, name) >= 0) && slot.GetComponentInChildren<UserRoot>() == null
            && slot.GetComponentInChildren<TransformHandle>() != null;
    }
}
