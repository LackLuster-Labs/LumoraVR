// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;

namespace Lumora.Godot.Hooks;

public abstract partial class MeshRendererHookBase<T, U>
{
    private Slot? _transparencySortRoot;
    private Action<Slot>? _onTransparencyRootMoved;
    private Action<Slot>? _onTransparencyRootRemoved;
    private bool _hasTransparencySortGroup;

    private void ApplyTransparencySortGroup()
    {
        var root = Owner.HasOverlayOrder ? null : Owner.TransparencySortRoot;
        if (root is { IsDestroyed: true } or { IsRemoved: true }
            || root != null && !ReferenceEquals(root.World, Owner.World))
            root = null;
        WatchTransparencySortRoot(root);
        _hasTransparencySortGroup = TransparencySortGroups.Apply(meshInstance, root, Owner.SortingOrder.Value, Owner.TransparencySortFirst,
            Owner.TransparencySortSlack);
    }

    private void WatchTransparencySortRoot(Slot? root)
    {
        if (ReferenceEquals(root, _transparencySortRoot))
            return;
        if (_transparencySortRoot != null)
        {
            _transparencySortRoot.WorldTransformChanged -= _onTransparencyRootMoved;
            _transparencySortRoot.OnPrepareDestroy -= _onTransparencyRootRemoved;
        }
        _transparencySortRoot = root;
        if (root == null)
            return;
        _onTransparencyRootMoved ??= _ => ApplyTransparencySortGroup();
        _onTransparencyRootRemoved ??= _ => Owner.MarkChangeDirty();
        root.WorldTransformChanged += _onTransparencyRootMoved;
        root.OnPrepareDestroy += _onTransparencyRootRemoved;
    }
}
