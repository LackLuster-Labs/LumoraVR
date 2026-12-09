// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Import;

// Lit first cos its the default. Lit and Unlit numbers stay fixed
// other kinds start as the lit build and take the look across in ModelImporter.ConvertMaterial
public enum ModelMaterialType
{
    Lit,
    Unlit,
    Specular,
    DualSided,
    Triplanar,
    Toon,
    ToonOutline,
    Wireframe,
}

public enum StereoLayout
{
    None,
    [OldName("Horizontal_LR")]
    SideBySideLR,
    [OldName("Vertical_LR")]
    TopBottomLR,
    [OldName("Horizontal_RL")]
    SideBySideRL,
    [OldName("Vertical_RL")]
    TopBottomRL,
    Custom,
}

// surface the frame maps onto. Flat is a screen, the two spheres are equirectangular, full or front half
public enum VideoProjection
{
    Flat,
    Sphere360,
    Sphere180,
}

// stream sources stay URLs, the decoder reads them without downloading first
public sealed record VideoImportOptions(bool Stream, StereoLayout Layout, VideoProjection Projection);

public enum AudioImportForm
{
    Player,
    Orb,
}

public enum ModelAssetPlacement
{
    WithParts,
    UnderModel,
    World,
}

public enum ModelColliderMode
{
    None,
    Mesh,
    Shapes,
}
