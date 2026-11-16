// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// scripts may read and write homogeneous value or reference lists; composite, drive and action lists expose counts only
// apply Set Field checks and validate the exact structural mutation before changing the list - xlinka
internal static class ScriptSyncLists
{
    // past this a write warns and still goes through, every entry is its own synced member and every machine gets it
    public const int WarnEntries = 65_536;

    public static readonly LocaleText Closed = "Loom.Lists.Closed".AsLocale("{0} holds entries a graph can count but not write: several fields each, drives or actions");
    public static readonly LocaleText WrongType = "Loom.Lists.Holds".AsLocale("the list holds {0}, not {1}");
    public static readonly LocaleText OutOfRange = "Loom.Lists.Outside".AsLocale("index {0} is outside the list of {1}");
    public static readonly LocaleText NoItems = "Loom.Lists.NoItems".AsLocale("no items to write");
    public static readonly LocaleText Driven = "Loom.Lists.Driven".AsLocale("entry {0} is driven by something else");
    public static readonly LocaleText OwnRules = "Loom.Lists.OwnRules".AsLocale("entry {0} is a reference with rules of its own");
    public static readonly LocaleText Refused = "Loom.Lists.Refused".AsLocale("the permission gate refused the change to {0}");
    public static readonly LocaleText PartRefused = "Loom.Lists.PartRefused".AsLocale("{0} of the entries did not take the write");
    public static readonly LocaleText OneMachine = "Loom.Lists.OneMachine".AsLocale("a list in the world cannot point at something on one machine");
    public static readonly LocaleText NotJoined = "Loom.Lists.NotJoined".AsLocale("this machine has not finished joining");
    public static readonly LocaleText Long = "Loom.Lists.Long".AsLocale("one list write of {0} entries, every entry goes to every machine");
    public static readonly LocaleText TheList = "Loom.Lists.TheList".AsLocale("the list");

    private readonly record struct Shape(Type Held, bool IsReference);

    private static readonly ConcurrentDictionary<Type, Shape?> Shapes = new();

    private static Shape? ShapeOf(ISyncList list) => Shapes.GetOrAdd(list.GetType(), Find);

    private static Shape? Find(Type listType)
    {
        for (var type = listType; type != null; type = type.BaseType)
        {
            if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(SyncElementList<>))
                continue;
            var entry = type.GetGenericArguments()[0];
            if (typeof(ISyncDelegate).IsAssignableFrom(entry) || typeof(ILinkRef).IsAssignableFrom(entry))
                return null;
            foreach (var face in entry.GetInterfaces())
            {
                if (face.IsGenericType && face.GetGenericTypeDefinition() == typeof(ISyncRef<>))
                    return new Shape(face.GetGenericArguments()[0], true);
            }
            if (typeof(ISyncRef).IsAssignableFrom(entry))
                return null;
            foreach (var face in entry.GetInterfaces())
            {
                if (face.IsGenericType && face.GetGenericTypeDefinition() == typeof(IField<>))
                    return new Shape(face.GetGenericArguments()[0], false);
            }
            return null;
        }
        return null;
    }

    // entries hold plain values or references, so a graph may change the list
    public static bool Takes(ISyncList list) => ShapeOf(list) != null;

    // what one entry holds as a script type, for a node's overload. null when a graph has no type for it
    public static ScriptType? ItemType(ISyncList list)
    {
        if (ShapeOf(list) is not { } shape)
            return null;
        if (shape.IsReference)
            return ScriptFieldNodes.HandleFor(shape.Held);
        return ScriptTypes.TryGet(shape.Held, out var type) ? type : null;
    }

    // a value list takes its own type exactly, a reference list anything the entries could point at
    private static bool Fits<T>(Shape shape)
        => shape.IsReference
            ? !typeof(T).IsValueType && (shape.Held.IsAssignableFrom(typeof(T)) || typeof(T).IsAssignableFrom(shape.Held))
            : shape.Held == typeof(T);

    public static bool Holds<T>(ISyncList list) => ShapeOf(list) is { } shape && Fits<T>(shape);

    // seen here and not host only, the same as Get Field
    public static bool Readable(ScriptContext ctx, ISyncList? list)
        => list is SyncElement element && ScriptReads.VisibleElement(ctx, element) && element is not ConflictingSyncElement { IsHostOnly: true };

    // a reference to something the script cant see reads as nothing, like Reference Target
    public static T Get<T>(ScriptContext ctx, ISyncList list, int index)
    {
        var entry = list.GetElement(index);
        if (entry is ISyncRef reference)
            return reference.Target is T target && ScriptReads.VisibleElement(ctx, reference.Target) ? target : default!;
        return entry is IField<T> field ? field.Value : default!;
    }

    // equal like the Loom list nodes take it, the same value or the same thing
    public static int IndexOf<T>(ISyncList list, T item, int from = 0)
    {
        var same = EqualityComparer<T>.Default;
        for (int i = from, count = list.Count; i < count; i++)
        {
            var entry = list.GetElement(i);
            if (entry is ISyncRef reference ? ReferenceEquals(reference.Target, item) : entry is IField<T> field && same.Equals(field.Value, item))
                return i;
        }
        return -1;
    }

    // CHANGES

    public static bool Changes(ScriptContext ctx, ISyncList? list)
    {
        if (!ScriptReads.ReachedElement(ctx, list as IWorldElement, "list"))
            return false;
        if (ShapeOf(list!) != null)
            return true;
        ctx.Fail(Closed.WithArgs(Named(list!)).Resolve());
        return false;
    }

    public static bool Changes<T>(ScriptContext ctx, ISyncList? list)
    {
        if (!Changes(ctx, list))
            return false;
        var shape = ShapeOf(list!)!.Value;
        if (Fits<T>(shape))
            return true;
        ctx.Fail(WrongType.WithArgs(TypeName(shape.Held), TypeName(typeof(T))).Resolve());
        return false;
    }

    public static bool Insert<T>(ScriptContext ctx, ISyncList? list, int index, bool atEnd, T item)
    {
        if (!Changes<T>(ctx, list))
            return false;
        int count = list!.Count;
        if (atEnd)
            index = count;
        else if ((uint)index > (uint)count)
            return Outside(ctx, index, count);
        var target = Admit(ctx, list, item, out var bad);
        if (bad != null)
        {
            ctx.Fail(bad);
            return false;
        }
        var change = DataModelPermissionAction.Write | DataModelPermissionAction.Create
            | (index == count ? DataModelPermissionAction.CollectionAdd : DataModelPermissionAction.CollectionInsert);
        if (Refusal(ctx, list, change, index) is { } why)
            return TurnDown(ctx, why);
        if (!Minting(ctx, list))
            return false;
        var entry = index == count ? list.AddElement() : list.InsertElement(index);
        if (entry == null)
            return TurnDown(ctx, Refused.WithArgs(Named(list)).Resolve());
        if (entry is ISyncRef reference)
        {
            // a refused target takes the new entry back out, a refused add leaves the list as it was
            try
            {
                ScriptWrites.WriteReference(ctx, reference, target);
            }
            catch
            {
                list.RemoveElement(index);
                throw;
            }
        }
        else if (entry is IField<T> field)
        {
            field.Value = item;
        }
        if (count + 1 > WarnEntries)
            ctx.Warn(ScriptWarning.SyncedLists, Long.WithArgs((count + 1).ToString("N0")).Resolve());
        return true;
    }

    public static bool SetAt<T>(ScriptContext ctx, ISyncList? list, int index, T item)
    {
        if (!Changes<T>(ctx, list))
            return false;
        int count = list!.Count;
        if ((uint)index >= (uint)count)
            return Outside(ctx, index, count);
        if (ScriptWrites.RefusalFor(ctx, (SyncElement)list) is { } why)
            return TurnDown(ctx, why);
        var entry = list.GetElement(index);
        if (entry is ISyncRef reference)
        {
            var target = Admit(ctx, list, item, out var bad);
            if (bad != null)
            {
                ctx.Fail(bad);
                return false;
            }
            ScriptWrites.WriteReference(ctx, reference, target);
            return true;
        }
        ScriptWrites.Set(ctx, (IField<T>)entry, item);
        return true;
    }

    public static bool RemoveAt(ScriptContext ctx, ISyncList? list, int index)
    {
        if (!Changes(ctx, list))
            return false;
        int count = list!.Count;
        if ((uint)index >= (uint)count)
            return Outside(ctx, index, count);
        return Take(ctx, list, index);
    }

    // nothing equal there is no failure, removed just reads false
    public static bool Remove<T>(ScriptContext ctx, ISyncList? list, T item)
    {
        if (!Changes<T>(ctx, list))
            return false;
        int index = IndexOf(list!, item);
        return index >= 0 && Take(ctx, list!, index);
    }

    // all or none, one driven match keeps every one of them
    public static int RemoveAll<T>(ScriptContext ctx, ISyncList? list, T item)
    {
        if (!Changes<T>(ctx, list))
            return 0;
        var found = new List<int>();
        for (int at = IndexOf(list!, item); at >= 0; at = IndexOf(list!, item, at + 1))
        {
            if (DrivenIn(list!, at, 1) is { } driven)
            {
                TurnDown(ctx, driven);
                return 0;
            }
            found.Add(at);
        }
        if (found.Count == 0)
            return 0;
        if (Refusal(ctx, list!, Removal, found[^1], list!.GetElement(found[^1]).ReferenceID) is { } why)
        {
            TurnDown(ctx, why);
            return 0;
        }
        for (int i = found.Count - 1; i >= 0; i--)
            list.RemoveElement(found[i]);
        return found.Count;
    }

    public static bool Clear(ScriptContext ctx, ISyncList? list)
    {
        if (!Changes(ctx, list))
            return false;
        if (DrivenIn(list!, 0, list!.Count) is { } driven)
            return TurnDown(ctx, driven);
        if (Refusal(ctx, list, Clearing) is { } why)
            return TurnDown(ctx, why);
        list.Clear();
        return true;
    }

    // the list ends up holding exactly items in order. entries already equal are left alone so nothing goes out for
    // them, the rest are set in place, new ones go on the end and spare ones come off it. an entry that stays keeps
    // whatever points at it. a driven entry anywhere refuses the lot -xlinka
    public static bool Write<T>(ScriptContext ctx, ISyncList? list, ScriptList<T>? items)
    {
        if (!Changes<T>(ctx, list))
            return false;
        if (items == null)
        {
            ctx.Fail(NoItems.Resolve());
            return false;
        }
        int count = list!.Count, wanted = items.Count, kept = System.Math.Min(count, wanted);
        var given = items.Items;
        IWorldElement?[]? targets = null;
        if (ShapeOf(list)!.Value.IsReference)
        {
            targets = new IWorldElement?[wanted];
            for (int i = 0; i < wanted; i++)
            {
                targets[i] = Admit(ctx, list, given[i], out var bad);
                if (bad != null)
                {
                    ctx.Fail(bad);
                    return false;
                }
            }
            for (int i = 0; i < kept; i++)
            {
                if (list.GetElement(i) is ISyncRef entry && ScriptWrites.HasOwnRules(entry))
                    return TurnDown(ctx, OwnRules.WithArgs(i).Resolve());
            }
        }
        if (DrivenIn(list, 0, count) is { } driven)
            return TurnDown(ctx, driven);
        if (ScriptWrites.RefusalFor(ctx, (SyncElement)list) is { } why)
            return TurnDown(ctx, why);
        if (wanted > count && Refusal(ctx, list, Adding, count) is { } grow)
            return TurnDown(ctx, grow);
        if (wanted < count && (wanted == 0 ? Refusal(ctx, list, Clearing) : Refusal(ctx, list, Removal, count - 1, list.GetElement(count - 1).ReferenceID)) is { } shrink)
            return TurnDown(ctx, shrink);
        if (wanted > count && !Minting(ctx, list))
            return false;
        if (wanted > WarnEntries)
            ctx.Warn(ScriptWarning.SyncedLists, Long.WithArgs(wanted.ToString("N0")).Resolve());

        int missed = 0;
        for (int i = 0; i < kept; i++)
        {
            if (!Rewrite(list.GetElement(i), given[i], targets?[i]))
                missed++;
        }
        if (wanted == 0 && count > 0)
        {
            list.Clear();
        }
        else
        {
            for (int i = count - 1; i >= wanted; i--)
                list.RemoveElement(i);
        }
        for (int i = count; i < wanted; i++)
        {
            if (list.AddElement() is not { } entry)
            {
                missed += wanted - i;
                break;
            }
            if (!Rewrite(entry, given[i], targets?[i]))
                missed++;
        }
        return missed == 0 || TurnDown(ctx, PartRefused.WithArgs(missed).Resolve());
    }

    private const DataModelPermissionAction Adding = DataModelPermissionAction.Write | DataModelPermissionAction.Create | DataModelPermissionAction.CollectionAdd;
    private const DataModelPermissionAction Removal = DataModelPermissionAction.Write | DataModelPermissionAction.Destroy | DataModelPermissionAction.CollectionRemove;
    private const DataModelPermissionAction Clearing = DataModelPermissionAction.Write | DataModelPermissionAction.Destroy | DataModelPermissionAction.CollectionClear;

    private static bool Take(ScriptContext ctx, ISyncList list, int index)
    {
        if (DrivenIn(list, index, 1) is { } driven)
            return TurnDown(ctx, driven);
        if (Refusal(ctx, list, Removal, index, list.GetElement(index).ReferenceID) is { } why)
            return TurnDown(ctx, why);
        list.RemoveElement(index);
        return true;
    }

    // true when the entry holds item afterwards. a refused write lands nowhere and leaves its version where it was
    private static bool Rewrite<T>(ISyncMember entry, T item, IWorldElement? target)
    {
        if (entry is ISyncRef reference)
        {
            if (ReferenceEquals(reference.Target, target))
                return true;
            if (target == null)
                reference.Target = null!;
            else
                reference.TrySet(target);
            return ReferenceEquals(reference.Target, target);
        }
        if (entry is not IField<T> field)
            return false;
        if (Same(field.Value, item))
            return true;
        ulong before = entry.Version;
        field.Value = item;
        return entry.Version != before;
    }

    // same bits for plain values, a NaN point that stays NaN is not a change and doesnt go out again
    private static bool Same<T>(T a, T b)
    {
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
            return EqualityComparer<T>.Default.Equals(a, b);
        int size = Unsafe.SizeOf<T>();
        return MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<T, byte>(ref a), size)
            .SequenceEqual(MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<T, byte>(ref b), size));
    }

    // what Set Field refuses on the list itself, then the gate on the very change the list is about to ask for
    private static string? Refusal(ScriptContext ctx, ISyncList list, DataModelPermissionAction change, int? index = null, object? key = null)
    {
        var element = (SyncElement)list;
        if (ScriptWrites.RefusalFor(ctx, element) is { } why)
            return why;
        if (element.IsLocalElement || ctx.World.DataModelPermissions is not { } permissions)
            return null;
        var request = new DataModelPermissionRequest(ctx.World, null, element, element.Parent, element, DataModelPermissionSurface.List,
            change, isNetwork: false, index: index, key: key);
        return permissions.Authorize(request, out var reason) ? null : reason ?? Refused.WithArgs(Named(list)).Resolve();
    }

    // a drive holds its entry, a write would go nowhere and a removal would leave it driving nothing
    private static string? DrivenIn(ISyncList list, int from, int count)
    {
        for (int i = from; i < from + count; i++)
        {
            if (list.GetElement(i) is SyncElement { IsHeldAgainstWrites: true })
                return Driven.WithArgs(i).Resolve();
        }
        return null;
    }

    // what a reference entry gets: what the script can see, nothing for the rest, never a one machine thing in the world
    private static IWorldElement? Admit<T>(ScriptContext ctx, ISyncList list, T item, out string? refused)
    {
        refused = null;
        if (ShapeOf(list) is not { IsReference: true } shape || item is not IWorldElement target || !ScriptReads.VisibleElement(ctx, target))
            return null;
        if (!shape.Held.IsInstanceOfType(target))
        {
            refused = WrongType.WithArgs(TypeName(shape.Held), TypeName(target.GetType())).Resolve();
            return null;
        }
        if (target.IsLocalElement && !((SyncElement)list).IsLocalElement)
        {
            refused = OneMachine.Resolve();
            return null;
        }
        return target;
    }

    // a machine still joining has no range to mint new entries in
    private static bool Minting(ScriptContext ctx, ISyncList list)
    {
        if (((SyncElement)list).IsLocalElement || ctx.World.IsLocalAllocationReady)
            return true;
        ctx.Fail(NotJoined.Resolve());
        return false;
    }

    private static bool Outside(ScriptContext ctx, int index, int count)
    {
        ctx.Fail(OutOfRange.WithArgs(index, count).Resolve());
        return false;
    }

    private static bool TurnDown(ScriptContext ctx, string why)
    {
        ctx.TurnDown(why);
        return false;
    }

    private static string Named(ISyncList list) => list.Name is { Length: > 0 } name ? name : TheList.Resolve();

    private static string TypeName(Type type) => ScriptTypes.TryGet(type, out var named) ? named.Name : type.Name;
}
