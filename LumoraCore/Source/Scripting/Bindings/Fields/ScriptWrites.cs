// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Core.Components;
using Lumora.Core.Components.Audio;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// refusals get counted. shared writes precheck host only and config locks, loading, driven fields and cross
// world access, body and held item writes go through the graph permission gate and the host
// destroying the running graphs own slot or an ancestor waits till the call returns - xlinka
internal static class ScriptWrites
{
    public static void Write<T>(ScriptContext ctx, IField<T>? field, T value)
    {
        if (field == null || field.IsDestroyed)
        {
            ctx.Fail(field == null ? "no field" : "the field is gone");
            return;
        }
        if (Member(field) is { } element)
        {
            if (!ReferenceEquals(element.World, ctx.World))
                throw new UnauthorizedAccessException("scripts write only their own world");
            if (Refusal(element, ctx) is { } why)
            {
                if (ReferenceEquals(why, LeftToWearer))
                    return;
                throw new UnauthorizedAccessException(why);
            }
        }
        else if (!ReferenceEquals(field.World, ctx.World))
            throw new UnauthorizedAccessException("scripts write only their own world");
        field.Value = value;
    }

    // Write refusal checks without the write, for nodes that change something through a method not a field
    public static void Check(ScriptContext ctx, SyncElement element)
    {
        if (!ReferenceEquals(element.World, ctx.World))
            throw new UnauthorizedAccessException("scripts write only their own world");
        if (Refusal(element) is { } why)
            throw new UnauthorizedAccessException(why);
    }

    internal static string? RefusalFor(ScriptContext ctx, SyncElement element)
        => !ReferenceEquals(element.World, ctx.World) ? "scripts write only their own world" : Refusal(element);

    // for components writing outside a graph flow, checked as a graph on home would be
    // refusal returns false quietly, a value arriving every frame mustnt log every frame
    internal static bool WriteFrom<T>(Slot home, IField<T>? field, T value)
    {
        if (!ReadableFrom(home.World, field))
            return false;
        if (Member(field) is { } element)
        {
            using (home.World.DataModelPermissions?.EnterActor(ScriptPrincipal.At(home)))
            {
                if (Refusal(element, quiet: true) != null)
                    return false;
                if (!EqualityComparer<T>.Default.Equals(field!.Value, value))
                    field.Value = value;
                return true;
            }
        }
        if (!EqualityComparer<T>.Default.Equals(field!.Value, value))
            field.Value = value;
        return true;
    }

    // same world, not host-only, not a local element
    internal static bool ReadableFrom<T>(World? world, IField<T>? field)
        => field != null && !field.IsDestroyed && world != null && ReferenceEquals(field.World, world)
            && field is not ConflictingSyncElement { IsHostOnly: true } && Member(field) is not { IsLocalElement: true };

    // a marker compared by identity, never shown. the write is left to the wearer's machine, see Leaves
    private static readonly string LeftToWearer = new("left to the wearer's machine".AsSpan());

    // the wearer's own graph changing the wearer's own things from a flow every machine runs, on someone else's machine.
    // the wearer's makes the same write so here it counts as done and the flow carries on like it does there. a flow
    // this machine's person set off by hand is that person's and still gets refused -xlinka
    private static bool Leaves(ScriptContext ctx, SyncElement element)
    {
        if (!Lumora.Warden.PermissionEngine.OwnContent || ctx.MachineUser is not { } here || ReferenceEquals(ctx.Cause, here)
            || ScriptEventRules.WearerOf(ctx.Group) is not { } wearer || ReferenceEquals(wearer, here)
            || !ReferenceEquals(ObjectBoundary.SlotOf(element)?.ActiveUser, wearer))
            return false;
        return !element.IsWriteAllowedQuietly();
    }

    // leaveTo is the writing flow's context. a write only the wearer's machine can make comes back as LeftToWearer
    private static string? Refusal(SyncElement element, ScriptContext? leaveTo = null, bool quiet = false)
    {
        if (element.IsLocalElement)
            return element.IsHeldAgainstWrites ? "the member is driven by something else" : null;
        if (element is ConflictingSyncElement { IsHostOnly: true } || element.IsConfigLocked)
            return "scripts cannot write host-only or config-locked members";
        if (element.Parent is Lumora.Core.Components.AvatarProtection)
            return "scripts cannot write Avatar Protection";
        // no lock on these two, by hand they stay writable. Set Name and Set Tag ask ScriptSlotWrites.Editable, a field on a card is the same write
        if (element.Parent is Slot named && (ReferenceEquals(element, named.Name) || ReferenceEquals(element, named.Tag))
            && (named.IsRootSlot || named.IsProtected || ReferenceEquals(named.ActiveUserRoot?.Slot, named)))
            return "scripts cannot name the world root, a protected slot or a person's own root";
        if (element.IsLoading || element.IsInInitPhase)
            return "scripts cannot write a member that is still loading";
        if (element.IsHeldAgainstWrites)
            return "the member is driven by something else";
        if (leaveTo != null && Leaves(leaveTo, element))
            return LeftToWearer;
        if (quiet ? !element.IsWriteAllowedQuietly() : !element.IsWriteAllowed())
            return $"the permission gate refused the write to {ScriptReads.Named(element)}";
        return null;
    }

    // for a node whose write is its last act. a refusal rejects the call, no throw, a throw costs every bloody frame
    // its refused
    // invoker handles it the same, outputs at defaults, failed exit taken -xlinka
    public static void Set<T>(ScriptContext ctx, IField<T>? field, T value)
    {
        if (field == null || Member(field) is not { } element || field.IsDestroyed)
        {
            Write(ctx, field, value);
            return;
        }
        if (!ReferenceEquals(element.World, ctx.World))
        {
            ctx.TurnDown("scripts write only their own world");
            return;
        }
        if (Refusal(element, ctx) is { } why)
        {
            if (!ReferenceEquals(why, LeftToWearer))
                ctx.TurnDown(why);
            return;
        }
        field.Value = value;
    }

    // the field itself, or the member a field view lives in. writes are checked on this
    public static SyncElement? Member(IField? field) => field as SyncElement ?? (field as IFieldView)?.Member;

    public static bool Readable<T>(ScriptContext ctx, IField<T>? field)
        => field != null && !field.IsDestroyed && ReferenceEquals(field.World, ctx.World)
            && field is not ConflictingSyncElement { IsHostOnly: true };

    // own-rule references like drive, hook, equip slot, slot parent get refused, rules judge remote sets not host
    // sets
    // action bindings too, moving one changes what runs on another users press -xlinka
    internal static bool HasOwnRules(ISyncRef? reference)
        => reference is ISyncDelegate or SyncElement { HasInboundRules: true };

    public static void WriteReference(ScriptContext ctx, ISyncRef? reference, IWorldElement? target)
    {
        if (reference is not SyncElement element || element.IsDestroyed)
        {
            ctx.Fail(reference == null ? "no reference" : reference is SyncElement ? "the reference is gone" : "scripts cannot write that reference");
            return;
        }
        if (!ReferenceEquals(element.World, ctx.World))
            throw new UnauthorizedAccessException("scripts write only their own world");
        if (Refusal(element, ctx) is { } why)
        {
            if (ReferenceEquals(why, LeftToWearer))
                return;
            throw new UnauthorizedAccessException(why);
        }
        if (HasOwnRules(reference))
            throw new UnauthorizedAccessException("scripts do not move a drive, a hook, an action or a reference with rules of its own");
        if (target == null)
        {
            reference.Target = null!;
            if (reference.Target != null)
                throw new UnauthorizedAccessException("the reference refused the change");
            return;
        }
        if (!ReferenceEquals(target.World, ctx.World))
            throw new UnauthorizedAccessException("scripts write only their own world");
        if (target.IsLocalElement && !element.IsLocalElement)
            throw new UnauthorizedAccessException("a reference in the world cannot point at something on one machine");
        if (!reference.TargetType.IsInstanceOfType(target))
            throw new InvalidOperationException($"the reference holds a {Named(reference.TargetType)}, not a {Named(target.GetType())}");
        if (!reference.TrySet(target) || !ReferenceEquals(reference.Target, target))
            throw new UnauthorizedAccessException("the reference refused the target");

        static string Named(Type type) => ScriptTypes.TryGet(type, out var named) ? named.Name : type.Name;
    }

    public static void Destroy(ScriptContext ctx, Slot? slot)
    {
        if (!ScriptReads.Reached(ctx, slot))
            return;
        if (HoldsSelf(ctx, slot!))
        {
            CheckDestroy(ctx, slot!, own: true);
            ctx.DestroyOwn(slot!, keepAssets: false);
            return;
        }
        CheckDestroy(ctx, slot!);
        slot!.Destroy();
    }

    // Destroy refusal checks without the destroy. own lets the scripts own slot and its parents through, for a
    // destroy deferred till the call returns
    public static void CheckDestroy(ScriptContext ctx, Slot slot, bool own = false)
    {
        Restructurable(ctx, slot, "destroy");
        if (!own && HoldsSelf(ctx, slot))
            throw new UnauthorizedAccessException("a script cannot destroy the slot it runs on");
        if (slot.IsLocalElement)
            return;

        var world = ctx.World;
        var request = new DataModelPermissionRequest(world, null, slot, null, slot,
            DataModelPermissionSurface.Slot, DataModelPermissionAction.Destroy, isNetwork: false);
        if (world.DataModelPermissions is { } permissions && !permissions.Authorize(request, out var reason))
            throw new UnauthorizedAccessException(reason ?? "the permission gate refused the destroy");
        if (world.SlotRegistry is { } registry && !registry.MayRemove(slot.ReferenceID))
            throw new UnauthorizedAccessException("the permission gate refused the destroy");
    }

    internal static bool HoldsSelf(ScriptContext ctx, Slot slot)
        => ctx.Self is { } self && (ReferenceEquals(self, slot) || self.IsDescendantOf(slot));

    // null parent = world root. keeping the world transform writes the local one too, so those get checked before anything moves
    public static void Reparent(ScriptContext ctx, Slot? slot, Slot? parent, bool keepWorldTransform)
    {
        if (!ScriptReads.Reached(ctx, slot))
            return;
        parent ??= ctx.World.RootSlot;
        if (!ScriptReads.Reached(ctx, parent, "parent"))
            return;
        if (ReferenceEquals(slot!.Parent, parent))
            return;
        if (ReferenceEquals(parent, slot) || parent!.IsDescendantOf(slot))
            throw new UnauthorizedAccessException("a slot cannot go under itself or its own child");
        User? wearer = null;
        if (ScriptReads.BodyOf(slot) is { } person && ctx.IsMachineUser(person))
        {
            if (!MovesOwnRoot(ctx, person))
                Restructurable(ctx, slot, "move");
        }
        else if (slot.ActiveUserRoot is { } wornOn && !slot.IsRootSlot && !slot.IsProtected && Carries(ctx, slot))
        {
            wearer = wornOn.ActiveUser;
            if (!ctx.IsMachineUser(wearer))
                throw new UnauthorizedAccessException("scripts cannot move anything in someone else's body or hands");
        }
        else
        {
            Restructurable(ctx, slot, "move");
        }
        if (parent!.ActiveUserRoot is { } body)
        {
            // a graph riding in this same body (a held tool, a worn avatar) may arrange things in it too, a tool moving a
            // module under its own mover or its point markers under its own holder. still only on that person's machine - xlinka
            if (!(Carries(ctx, slot) || RidesIn(ctx, body)) || !ctx.IsMachineUser(body.ActiveUser))
                throw new UnauthorizedAccessException("scripts do not put things in someone else's body or hands");
            wearer = body.ActiveUser;
        }
        if (!ReparentGuard.CanReparent(slot, parent))
            throw new UnauthorizedAccessException("the slot or its new parent refuses the move");

        using (wearer != null ? ctx.AsSelf(wearer) : null)
        {
            Check(ctx, slot.ParentSlotRef);
            if (keepWorldTransform)
            {
                // a driven one keeps what its driver gives it and the move still goes ahead, a marker that follows its
                // point by a transform copy is moved in beside the others - xlinka
                if (!slot.LocalPosition.IsHeldAgainstWrites)
                    Check(ctx, slot.LocalPosition);
                if (!slot.LocalRotation.IsHeldAgainstWrites)
                    Check(ctx, slot.LocalRotation);
                if (!slot.LocalScale.IsHeldAgainstWrites)
                    Check(ctx, slot.LocalScale);
            }
            if (!slot.TrySetParent(parent, keepWorldTransform) || !ReferenceEquals(slot.Parent, parent))
                throw new UnauthorizedAccessException("the move was refused");
        }
    }

    public static Slot? CreateChild(ScriptContext ctx, Slot? parent, string? name)
    {
        if (!ScriptReads.Reached(ctx, parent, "parent"))
            return null;
        string slotName = string.IsNullOrEmpty(name) ? "Slot" : name;
        return MakeUnder(ctx, parent, 1, () => parent.IsLocalElement ? parent.AddLocalSlot(slotName) : parent.AddSlot(slotName));
    }

    // a sealed object gets refused no matter whose flow it is. never throws, every failure returns null with the
    // reason, refusals included, so the flow leaves by failed the same way
    public static Slot? Duplicate(ScriptContext ctx, Slot? slot, Slot? parent = null)
    {
        if (!ScriptReads.Reached(ctx, slot))
            return null;
        if (parent != null && !ScriptReads.Reached(ctx, parent, "parent"))
            return null;
        if ((RestructureRefusal(slot, "copy") ?? CopyRefusal(ctx, slot, parent)) is { } refused)
        {
            ctx.TurnDown(refused);
            return null;
        }
        if (!ctx.World.IsLocalAllocationReady)
        {
            ctx.Fail(NotJoined);
            return null;
        }
        parent ??= slot.Parent ?? ctx.World.RootSlot;
        if (ReferenceEquals(parent, slot) || parent.IsDescendantOf(slot))
        {
            ctx.Fail("a copy cannot go under the slot it copies");
            return null;
        }
        int count = SlotsIn(slot);
        ctx.ReserveMade(count);
        // a template wired into the very graph copying it stays wired to it. taking that graph along would hand every
        // copy its own spawner, events and all, and each press makes twice as many as the last -xlinka
        var copy = slot.Duplicate(parent, bringGraph: !WiredInto(slot, ctx.Group));
        if (copy == null)
        {
            ctx.Fail("the copy was not made");
            return null;
        }
        ctx.Made(count);
        return copy;
    }

    private static bool WiredInto(Slot slot, ScriptNodeGroup? running)
    {
        if (running is not { IsDestroyed: false })
            return false;
        foreach (var node in slot.GetComponentsInChildren<ScriptGraphNode>())
        {
            if (ReferenceEquals(node.Group, running))
                return true;
        }
        return false;
    }

    private static string? CopyRefusal(ScriptContext ctx, Slot slot, Slot? parent)
    {
        if (AnotherPersons(ctx, slot))
            return "scripts cannot copy anything in someone else's body or hands";
        if (parent != null && AnotherPersons(ctx, parent))
            return "scripts do not put things in someone else's body or hands";
        if (PublishedWorldCopies.RefusesObject(slot, ctx.MachineUser, out var refused))
            return refused ?? PublishedWorldCopies.RefusedObject.Resolve();
        return null;
    }

    private const string NotJoined = "this machine has not finished joining";

    // a machine still joining has no allocation range yet to make things with
    private static void MachineMayMint(ScriptContext ctx)
    {
        if (!ctx.World.IsLocalAllocationReady)
            throw new InvalidOperationException(NotJoined);
    }

    private static int SlotsIn(Slot slot)
    {
        int count = 1;
        foreach (var child in slot.Children)
        {
            if (!child.IsLocalElement)
                count += SlotsIn(child);
        }
        return count;
    }

    private static bool Carries(ScriptContext ctx, Slot slot)
        => ctx.Self is { } self && (ReferenceEquals(self, slot) || self.IsDescendantOf(slot));

    private static bool RidesIn(ScriptContext ctx, UserRoot body)
        => ctx.Self?.ActiveUserRoot is { } own && ReferenceEquals(own, body);

    // moving the local user root requires the world graph, their own graph or a creator with edit consent.
    // every peer runs graphs locally, so unrestricted foreign items could move every visitor - xlinka
    private static bool MovesOwnRoot(ScriptContext ctx, User person)
        => ctx.Group?.AllMadeBy(made => made == RefIDConstants.AUTHORITY_BYTE || person.HoldsByte(made)
            || (ctx.World.UserHoldingByte(made) is { } maker && Networking.Session.SessionEditConsent.Allows(person, maker))) == true;

    // under a user root that isn't the local user's
    internal static bool AnotherPersons(ScriptContext ctx, Slot slot)
        => slot.ActiveUserRoot is { } root && !ReferenceEquals(root, ctx.MachineUser?.Root);

    private static void Restructurable(ScriptContext ctx, Slot slot, string what)
    {
        if (RestructureRefusal(slot, what) is { } why)
            throw new UnauthorizedAccessException(why);
    }

    private static string? RestructureRefusal(Slot slot, string what)
    {
        if (slot.IsRootSlot || slot.IsProtected)
            return $"scripts cannot {what} the world root or a protected slot";
        if (slot.ActiveUserRoot is { } root && ReferenceEquals(root.Slot, slot))
            return $"scripts cannot {what} a person's own root";
        return null;
    }

    // rejects non-finite values, no field should hold one
    public static float3 Finite(float3 value, string name)
    {
        if (!float.IsFinite(value.x) || !float.IsFinite(value.y) || !float.IsFinite(value.z))
            throw new ArgumentException($"{name} is not a finite number");
        return value;
    }

    public static floatQ Unit(floatQ rotation)
    {
        float lengthSquared = rotation.x * rotation.x + rotation.y * rotation.y + rotation.z * rotation.z + rotation.w * rotation.w;
        if (!float.IsFinite(lengthSquared) || lengthSquared < 1e-12f)
            throw new ArgumentException("rotation is not a usable quaternion");
        float scale = 1f / MathF.Sqrt(lengthSquared);
        return new floatQ(rotation.x * scale, rotation.y * scale, rotation.z * scale, rotation.w * scale);
    }

    public static float3 Scale(float3 scale)
    {
        Finite(scale, "scale");
        if (scale.x == 0f || scale.y == 0f || scale.z == 0f)
            throw new ArgumentException("scale has a zero axis");
        return scale;
    }

    public static void CheckPark(ScriptContext ctx, Slot slot, bool own = false) => CheckDestroy(ctx, slot, own);

    public static Slot MakeUnder(ScriptContext ctx, Slot parent, int count, Func<Slot> make)
    {
        if (AnotherPersons(ctx, parent))
            throw new UnauthorizedAccessException("scripts do not put things in someone else's body or hands");
        MachineMayMint(ctx);
        ctx.ReserveMade(count);
        var made = make();
        ctx.Made(count);
        return made;
    }
}
