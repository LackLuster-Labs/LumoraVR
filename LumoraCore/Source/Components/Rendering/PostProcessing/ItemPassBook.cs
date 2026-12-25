// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Components;

// who wears which ItemPostProcessing's pass, kept apart from the renderers so it is plain to check. TPass is whatever a
// renderer draws with. the book hands out an item's own pass and nothing else: it never writes a renderer's material,
// and a renderer's own lone pass keeps the overlay slot over any item's - xlinka
public sealed class ItemPassBook<TPass> where TPass : class
{
    public sealed class Item
    {
        public bool Draws { get; set; }
        // made by the item for its renderers alone
        public TPass? Pass { get; set; }
        internal readonly HashSet<object> Wearing = new();

        public int WornBy => Wearing.Count;

        public bool IsWornBy(object renderer) => Wearing.Contains(renderer);
    }

    private readonly Dictionary<object, Item> _wearers = new();
    private readonly Func<object, Item?> _covering;
    private readonly Func<object, bool> _skips;

    // covering finds the nearest item reaching a renderer, skips the renderers that never take one
    public ItemPassBook(Func<object, Item?> covering, Func<object, bool> skips)
    {
        _covering = covering;
        _skips = skips;
    }

    public int Wearers => _wearers.Count;

    // someone's own item draws only while the world allows people's effects, nobody's while the viewer has World Post
    // Processing off, and none with nothing on its slot that works per item
    public static bool ItemDraws(bool grades, bool enabled, bool personal, bool worldAllowsPeoples, bool viewerAllows)
        => grades && enabled && (!personal || worldAllowsPeoples) && viewerAllows;

    // a lone extra pass on a one surface mesh sits in the overlay slot itself, unless an item's pass needs the slot,
    // then it rides the surface's copied chain
    public static bool LoneTakesOverlay(int passes, int surfaces, bool covered) => passes == 1 && surfaces == 1 && !covered;

    public Item? DrawingOver(object renderer)
        => _skips(renderer) ? null : _covering(renderer) is { Draws: true, Pass: not null } item ? item : null;

    public bool Covers(object renderer) => DrawingOver(renderer) != null;

    // what goes in the renderer's overlay slot: its own lone pass when it has one, else the covering item's pass
    public TPass? Overlay(object renderer, TPass? own)
    {
        var item = own == null ? DrawingOver(renderer) : null;
        if (item == null)
        {
            Forget(renderer);
            return own;
        }
        if (_wearers.TryGetValue(renderer, out var before) && !ReferenceEquals(before, item))
            before.Wearing.Remove(renderer);
        _wearers[renderer] = item;
        item.Wearing.Add(renderer);
        return item.Pass;
    }

    public void Forget(object renderer)
    {
        if (_wearers.Remove(renderer, out var item))
            item.Wearing.Remove(renderer);
    }

    // the renderers to apply again when an item starts or stops drawing or changes its reach: every one it is on and
    // every one it reaches now
    public void Moved(Item item, IEnumerable<object> reach, List<object> into)
    {
        into.AddRange(item.Wearing);
        foreach (var renderer in reach)
        {
            if (!item.Wearing.Contains(renderer))
                into.Add(renderer);
        }
    }

    // an item going: it stops drawing and every renderer it was on applies again without it
    public void Gone(Item item, List<object> into)
    {
        item.Draws = false;
        foreach (var renderer in item.Wearing)
        {
            if (_wearers.TryGetValue(renderer, out var held) && ReferenceEquals(held, item))
                _wearers.Remove(renderer);
            into.Add(renderer);
        }
        item.Wearing.Clear();
        item.Pass = null;
    }
}
