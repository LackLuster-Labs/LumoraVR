// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Assets;

namespace Lumora.Core.Components.Meshes;

// providers only load their mesh when referenced, so a collider or hull reading undrawn geometry holds one of these
// or an undrawn floor mesh never loads and its collider solves to fuck all
// forwards the providers data-landed signal on the world thread -xlinka
public sealed class MeshSourceWatch : IAssetRef
{
    private readonly Action _updated;
    private IAssetProvider? _watched;

    public MeshSourceWatch(Action updated) => _updated = updated;

    public IAssetProvider Target { get; set; } = null!;

    public void AssetUpdated() => _updated();

    public void Watch(IAssetProvider? provider)
    {
        if (ReferenceEquals(provider, _watched))
            return;
        if (_watched != null && !_watched.IsDestroyed)
            _watched.ReferenceFreed(this);
        _watched = provider;
        Target = provider!;
        provider?.ReferenceSet(this);
    }
}
