// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering")]
public class MeshRendererMaterialRelay : Component
{
    public readonly SyncRef<SkinnedMeshRenderer> Renderer = null!;
    public readonly SyncRefList<AssetRef<MaterialAsset>> Surfaces = null!;

    public bool StandsForAnything
    {
        get
        {
            if (Renderer.Target is { IsDestroyed: false })
                return true;
            for (int i = 0; i < Surfaces.Count; i++)
            {
                if (Surfaces[i] is { IsDestroyed: false })
                    return true;
            }
            return false;
        }
    }

    // material on the first surface this relay covers
    public IAssetProvider<MaterialAsset>? FirstMaterial
    {
        get
        {
            for (int i = 0; i < Surfaces.Count; i++)
            {
                if (Surfaces[i] is { IsDestroyed: false } surface && surface.Target != null)
                    return surface.Target;
            }
            return Renderer.Target is { IsDestroyed: false } skinned ? skinned.MaterialFor(0) : null;
        }
    }
}
