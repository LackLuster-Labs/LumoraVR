// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;

namespace Lumora.Core.Components;

// a colour table laid on the look last, after the rest of the grade. red across, green down, blue the slices, the way
// a .cube table or a converted strip comes in. a zone's table takes over from the world's by the zone's weight - xlinka
[ComponentCategory("Rendering/Post Processing")]
public class ColorLookup : PostLookEffect
{
    public readonly AssetRef<VolumeTextureAsset> Table;

    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Contribution;

    // looks up the picture as shown, off it looks up light and gives light back
    public readonly Sync<bool> LookupInSRGB;

    // off, texel i holds the colour for i / (size - 1) as authored tables do. on, for (i + 0.5) / size, a table baked
    // to be read straight at the colour
    public readonly Sync<bool> CellCentred;

    public ColorLookup()
    {
        Table = new AssetRef<VolumeTextureAsset>(this);
        Contribution = new Sync<float>(this, 1f);
        LookupInSRGB = new Sync<bool>(this, true);
        CellCentred = new Sync<bool>(this, false);
    }

    public override void Contribute(PostLookLayer layer)
    {
        if (Table.Asset is { Texels: { } texels } table)
            layer.Table = new PostLookTable(texels, LookupInSRGB.Value, CellCentred.Value, Contribution.Value, table);
    }
}
