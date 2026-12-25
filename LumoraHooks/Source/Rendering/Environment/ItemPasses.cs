// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Components;

namespace Lumora.Godot.Hooks;

// the renderers' side of ItemPostProcessing, see ItemPassBook for the rules. a covered renderer wears the item's pass in
// its overlay slot, drawn over every surface after the surfaces and any extra passes the renderer has. a renderer
// drawing only shadows, an overlay drawn over everything and the shadow copy of a worn body get nothing - xlinka
internal static class ItemPasses
{
    public static readonly ItemPassBook<Material> Book = new(Covering, Skips);

    private static readonly HashSet<ItemPostProcessingHook> _items = new();
    private static readonly List<ItemPostProcessingHook> _scratch = new();

    public static void Add(ItemPostProcessingHook item) => _items.Add(item);

    public static void Remove(ItemPostProcessingHook item) => _items.Remove(item);

    public static bool Covers(Component renderer) => Book.Covers(renderer);

    // own is the renderer's lone extra pass, which keeps the slot when it has one
    public static Material? Overlay(Component renderer, Material? own) => Book.Overlay(renderer, own);

    public static void Forget(Component renderer) => Book.Forget(renderer);

    // a renderer only applies its materials again when told they moved
    public static void Reapply(object renderer)
    {
        switch (renderer)
        {
            case MeshRenderer { IsDestroyed: false } mesh:
                mesh.MaterialsChanged = true;
                mesh.MarkChangeDirty();
                break;
            case SkinnedMeshRenderer { IsDestroyed: false } skinned:
                skinned.MaterialsChanged = true;
                skinned.MarkChangeDirty();
                break;
        }
    }

    // the world switch or the viewer's World Post Processing moved, every item looks again
    public static void Flipped()
    {
        _scratch.Clear();
        _scratch.AddRange(_items);
        foreach (var item in _scratch)
            item.Recheck();
    }

    // once a frame from WorldLook's ticker, a colour table an item waits on may have reached the renderer
    public static void Tick()
    {
        if (_items.Count == 0)
            return;
        _scratch.Clear();
        _scratch.AddRange(_items);
        foreach (var item in _scratch)
            item.CheckTable();
    }

    // every renderer asks as it applies its materials, with no item anywhere that is all it costs
    private static ItemPassBook<Material>.Item? Covering(object renderer)
        => _items.Count > 0 && renderer is Component { IsDestroyed: false } component
            && ItemPostProcessing.Covering(component.Slot)?.Hook is ItemPostProcessingHook item ? item.Entry : null;

    private static bool Skips(object renderer) => renderer switch
    {
        MeshRenderer mesh => mesh.IsDestroyed || mesh.HasOverlayOrder || mesh.ShadowCastMode.Value == ShadowCastMode.ShadowsOnly,
        SkinnedMeshRenderer skinned => skinned.IsDestroyed || skinned.ShadowCastMode.Value == ShadowCastMode.ShadowsOnly,
        _ => true,
    };
}
