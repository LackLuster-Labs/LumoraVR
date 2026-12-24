// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components;

namespace Lumora.Core;

// stop at nested user roots and assign ownership to the nearest root so seated users stay separate - xlinka
public static class OwnParts
{
    // the slot a person's whole body hangs from
    public static bool IsBody(Slot? slot) => slot != null && slot.GetComponent<UserRoot>() != null;

    // a body of its own, met on the way down from start
    public static bool IsOtherBody(Slot slot, Slot start) => !ReferenceEquals(slot, start) && IsBody(slot);

    // slot is root, or below it with no other body in between
    public static bool IsUnder(Slot? slot, Slot? root)
    {
        if (slot == null || root == null)
            return false;
        for (var at = slot; at != null; at = at.Parent)
        {
            if (ReferenceEquals(at, root))
                return true;
            if (IsBody(at))
                return false;
        }
        return false;
    }

    // the nearest one at or above slot, no further up than the body slot belongs to
    public static T? Above<T>(Slot? slot, bool includeSelf = true) where T : Component
    {
        for (var at = includeSelf ? slot : slot?.Parent; at != null; at = at.Parent)
        {
            if (First<T>(at, null) is { } found)
                return found;
            if (IsBody(at))
                return null;
        }
        return null;
    }

    // each slot's own components are walked right here. a nested iterator per slot made ~175 MB of garbage a run from the
    // face drivers and badge walks over a whole body -xlinka
    public static IEnumerable<T> Components<T>(Slot? start, bool includeSelf = true) where T : Component
    {
        if (start == null)
            yield break;
        if (includeSelf)
        {
            var own = start.Components;
            for (int i = 0; i < own.Count; i++)
                if (own[i] is T match)
                    yield return match;
        }
        var pending = new Stack<Slot>();
        Push(pending, start, start);
        while (pending.Count > 0)
        {
            var slot = pending.Pop();
            var components = slot.Components;
            for (int i = 0; i < components.Count; i++)
                if (components[i] is T match)
                    yield return match;
            Push(pending, slot, start);
        }
    }

    public static void Components<T>(Slot? start, List<T> results, bool includeSelf = true) where T : Component
    {
        if (start == null)
            return;
        if (includeSelf)
            Add(start, results);
        Walk(start, start, results);
    }

    public static T? Component<T>(Slot? start, bool includeSelf = true) where T : Component
        => Component<T>(start, null, includeSelf);

    public static T? Component<T>(Slot? start, Predicate<T>? filter, bool includeSelf = true) where T : Component
    {
        if (start == null)
            return null;
        if (includeSelf && First(start, filter) is { } own)
            return own;
        return Find(start, start, filter);
    }

    public static IEnumerable<Slot> Descendants(Slot? start, bool includeSelf = false)
    {
        if (start == null)
            yield break;
        if (includeSelf)
            yield return start;
        var pending = new Stack<Slot>();
        Push(pending, start, start);
        while (pending.Count > 0)
        {
            var slot = pending.Pop();
            yield return slot;
            Push(pending, slot, start);
        }
    }

    private static void Add<T>(Slot slot, List<T> results) where T : Component
    {
        var components = slot.Components;
        for (int i = 0; i < components.Count; i++)
            if (components[i] is T match)
                results.Add(match);
    }

    private static T? First<T>(Slot slot, Predicate<T>? filter) where T : Component
    {
        var components = slot.Components;
        for (int i = 0; i < components.Count; i++)
            if (components[i] is T match && (filter == null || filter(match)))
                return match;
        return null;
    }

    private static void Walk<T>(Slot slot, Slot start, List<T> results) where T : Component
    {
        var children = slot.Children;
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (IsOtherBody(child, start))
                continue;
            Add(child, results);
            Walk(child, start, results);
        }
        var local = slot.LocalChildren;
        for (int i = 0; i < local.Count; i++)
        {
            var child = local[i];
            if (IsOtherBody(child, start))
                continue;
            Add(child, results);
            Walk(child, start, results);
        }
    }

    private static T? Find<T>(Slot slot, Slot start, Predicate<T>? filter) where T : Component
    {
        var children = slot.Children;
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (IsOtherBody(child, start))
                continue;
            if ((First(child, filter) ?? Find(child, start, filter)) is { } found)
                return found;
        }
        var local = slot.LocalChildren;
        for (int i = 0; i < local.Count; i++)
        {
            var child = local[i];
            if (IsOtherBody(child, start))
                continue;
            if ((First(child, filter) ?? Find(child, start, filter)) is { } found)
                return found;
        }
        return null;
    }

    private static void Push(Stack<Slot> pending, Slot slot, Slot start)
    {
        var local = slot.LocalChildren;
        for (int i = local.Count - 1; i >= 0; i--)
            if (!IsOtherBody(local[i], start))
                pending.Push(local[i]);
        var children = slot.Children;
        for (int i = children.Count - 1; i >= 0; i--)
            if (!IsOtherBody(children[i], start))
                pending.Push(children[i]);
    }
}
