// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Assets;

namespace Lumora.Core.Components;

// lays a material over the whole view of everyone in this world, a screen filter material or a custom shader that
// reads hint_screen_texture. it takes the solid scene and the sky, see-through things and panels draw over it as they
// are. several stack lowest Order first, and as each reads the scene from before any of them a solid one hides the
// ones under it. the effect material should not write depth. a viewer can turn world post processing off in their
// graphics settings - xlinka
[ComponentCategory("Rendering/Post Processing")]
public class PostProcessingEffect : ImplementableComponent, ICustomInspectorUI
{
    public readonly AssetRef<MaterialAsset> Material;
    public readonly Sync<int> Order;

    public PostProcessingEffect()
    {
        Material = new AssetRef<MaterialAsset>(this);
        Order = new Sync<int>(this, 0);
    }

    public void BuildInspectorBody(UIBuilder ui)
    {
        InspectorStats.AddRow(ui, RenderingLocale.PostDraws, Material.Target == null ? RenderingLocale.PostNoMaterial
            : EngineSettings.WorldPostProcessing ? RenderingLocale.Yes : RenderingLocale.PostOffInSettings);
    }
}
