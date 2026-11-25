// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Import;

// Lit first cos its the default. Lit and Unlit numbers stay fixed
// other kinds start as the PBS build and take the look across in ModelImporter.ConvertMaterial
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
    Horizontal_LR,
    Vertical_LR,
    Horizontal_RL,
    Vertical_RL,
    Custom,
}

// surface the frame maps onto. Flat is a screen, the two spheres are equirectangular, full or front half
public enum VideoProjection
{
    Flat,
    Sphere360,
    Sphere180,
}

// Stream sources remain URLs; the decoder reads them without a preliminary download.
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
