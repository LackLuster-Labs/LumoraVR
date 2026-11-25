// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Lumora.Core.Components;

public interface IUndoRetarget
{
    void Retarget(UndoForward forward);
}

// One map per world retains every rebuild so references resolve regardless of rebuild order. Retarget only writable world references and this peer undo history.
public sealed class UndoForward
{
    // past this many ids the oldest rebuilds are forgotten, a step that old has nothing left to point at
    private const int MaxIds = 4_000_000;

    private sealed class Map
    {
        public readonly Dictionary<RefID, RefID> Next = new();
        public readonly Queue<RefID[]> Order = new();
    }

    private static readonly ConditionalWeakTable<World, Map> Maps = new();

    private readonly World _world;
    private readonly Map _map;

    private UndoForward(World world, Map map)
    {
        _world = world;
        _map = map;
    }

    public RefID Follow(RefID id)
    {
        for (int hops = 0; hops < 32 && _map.Next.TryGetValue(id, out var next); hops++)
            id = next;
        return id;
    }

    // the live element standing in for a destroyed one, or the element itself
    public T? Live<T>(T? element) where T : class, IWorldElement
    {
        if (element == null || !element.IsDestroyed)
            return element;
        var id = Follow(element.ReferenceID);
        if (id == element.ReferenceID)
            return element;
        return _world.ReferenceController?.GetObjectOrNull(in id) is T live && !live.IsDestroyed ? live : element;
    }

    // a boxed RefID, as a reference edit records its before and after
    public object? Value(object? boxed)
        => boxed is RefID id && !id.IsNull && Follow(id) is var to && to != id ? to : boxed;

    internal static void Rebuilt(World world, Dictionary<RefID, RefID> rebuilt)
    {
        if (world == null || world.IsDisposed || rebuilt.Count == 0)
            return;
        var map = Maps.GetValue(world, _ => new Map());
        var ids = new RefID[rebuilt.Count];
        int i = 0;
        foreach (var (from, to) in rebuilt)
        {
            if (from == to)
                continue;
            map.Next[from] = to;
            ids[i++] = from;
        }
        map.Order.Enqueue(ids);
        while (map.Next.Count > MaxIds && map.Order.Count > 1)
        {
            foreach (var old in map.Order.Dequeue())
                map.Next.Remove(old);
        }

        var forward = new UndoForward(world, map);
        forward.AimReferences();
        UndoManager.ForLocalUser(world)?.Retarget(forward);
    }

    // a reference this machine may not write keeps its old id, and that peer's own rebuild aims it later
    private void AimReferences()
    {
        var controller = _world.ReferenceController;
        if (controller == null)
            return;
        var stale = new List<ISyncRef>();
        foreach (var (_, element) in controller.AllObjects)
        {
            if (element is ISyncRef reference && !element.IsDestroyed && !reference.Value.IsNull
                && _map.Next.ContainsKey(reference.Value))
                stale.Add(reference);
        }
        int aimed = 0, refused = 0;
        foreach (var reference in stale)
        {
            if (reference is not Networking.Sync.SyncElement element || element.IsDestroyed)
                continue;
            if (!element.IsWriteAllowedQuietly())
            {
                refused++;
                continue;
            }
            try
            {
                reference.Value = Follow(reference.Value);
                aimed++;
            }
            catch (UnauthorizedAccessException)
            {
                refused++;
            }
            catch (Exception ex)
            {
                refused++;
                Logging.Logger.Warn($"Undo: aiming a reference at a rebuilt object failed: {ex.Message}");
            }
        }
        if (aimed + refused > 0)
            Logging.Logger.Log($"Undo: {aimed} reference(s) aimed at rebuilt objects, {refused} left (not this machine's to write)");
    }
}
