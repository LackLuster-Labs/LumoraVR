// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// a ColorLookup's table on the look and how much of it applies
public readonly struct PostLookTable
{
    public readonly VolumeTexels Texels;
    public readonly bool LookupInSRGB;
    public readonly bool CellCentred;
    public readonly float Contribution;
    // the asset the texels came from, an item's pass reads the renderer's copy of it
    public readonly VolumeTextureAsset? Source;

    public PostLookTable(VolumeTexels texels, bool lookupInSRGB, bool cellCentred, float contribution, VolumeTextureAsset? source = null)
    {
        Texels = texels;
        LookupInSRGB = lookupInSRGB;
        CellCentred = cellCentred;
        Contribution = contribution;
        Source = source;
    }

    public PostLookTable WithContribution(float contribution) => new(Texels, LookupInSRGB, CellCentred, contribution, Source);

    public bool SameAs(in PostLookTable other)
        => ReferenceEquals(Texels, other.Texels) && LookupInSRGB == other.LookupInSRGB && CellCentred == other.CellCentred
            && Contribution == other.Contribution;
}
