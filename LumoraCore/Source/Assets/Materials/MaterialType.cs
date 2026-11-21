// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

public enum MaterialType
{
    PBS_Metallic,

    Unlit,

    OverlayUnlit,

    UI_Unlit,

    UI_DualColor,

    // UI mask writer, writes the stencil ref where its usually invisible geometry rasterizes
    // so stencil-tested content clips to the masks exact shape. godot 4.5+ stencil_mode shader
    UI_StencilWrite,

    // like UI_Unlit but only draws where stencil == mask ref, written first by UI_StencilWrite
    // drawn after the writer through render priority
    UI_StencilTest,

    UI_Text,

    // like UI_Text but only draws where stencil == mask ref, so text in a circle/rounded mask clips to the shape, not
    // the AABB
    UI_TextStencil,

    // depth tested so world text hides behind geometry
    Text,

    Custom,

    Metaball,

    GridSpaceGround,

    LocalHomeRising,

    Blur,

    UI_ColorGradient,

    // append only below this, serialized by ordinal so reordering or inserting repoints every saved fucking material
    // at another shader -xlinka

    // needs barycentrics baked into the mesh vertex colours
    Wireframe,

    Matcap,

    // outline is an inverted hull on the material's next pass
    FlatToon,

    PBS_Triplanar,

    PBS_DualSided,

    PBS_VertexColor,

    FresnelLerp,

    // fresnel outline in the same late additive band as OverlayUnlit
    // picks its colour set from a depth buffer occlusion test, not the depth test
    OverlayFresnel,

    // ramp toon. culling is a compile-time render_mode, cheers, so the hook swaps between 3 shader variants
    // outline hull rides on the materials next pass
    Toon,

    // portal face, picture in an ellipse with a crystal rim, Mat_Portal.gdshader
    Portal,

    // toon model from Xiexe's Unity Shaders (MIT, (c) 2019 Xiexe). separate from Toon on purpose: that one is our
    // simpler model and content depends on it
    XiexeToon,

    // specular-workflow PBS. metallic cant stand in, a specular map is a reflectance COLOUR not metalness and reading
    // one as the other inverts the surface
    // Ported from Unity's built-in Standard (Specular setup), MIT, (c) 2016 Unity Technologies.
    PBS_Specular,

    // albedo and emission each picked from FOUR colours by the masks RGBA, normalised by the channel total
    // metallic map packs metalness in red and smoothness in ALPHA unlike every other PBS here, why not
    PBS_ColorMask,

    // colour matrix over whats BEHIND the surface, tinted visors, night vision lenses
    // unlit and screen-reading so it goes late in the transparent band
    ChannelMatrix,

    // appended never inserted, these values are fucking positional -xlinka
    Fresnel,

    // planar reflection in screen projection, the texture is the world rendered from the eye mirrored across the
    // plane
    // so a fragment samples it at its own screen position not by UV. unlit cos the reflected world is already lit
    // -xlinka
    Reflection,

    // native Poiyomi port. append only, material kinds are serialized by ordinal
    Poiyomi,

    // panorama or cubemap projected around the viewer or onto the surface, 360 photos, skies on a sphere
    Projection360,

    // screen-reading filters over whats behind the surface. Refract bends it by a normal map, HSV shifts it
    // LUT grades it through a lookup texture, Threshold cuts it to two colours
    Refract,
    HSV,
    LUT,
    Threshold,

    // box fog, thickest where the view ray crosses the most of it
    FogBoxVolume,

    // PBS plus an effect. Slice cuts past slicing planes, Stencil masks, Displace moves by maps
    // DistanceLerp blends two looks by distance to a point
    PBS_Slice,
    PBS_Stencil,
    PBS_Displace,
    PBS_DistanceLerp,

    // shell fur
    Fur,

    // on a Skybox it's the world background, on a mesh the same sky seen through it
    GradientSky,

    AvatarArrival,

    NamedShader,

    // specular dual sided, PBS_DualSided above is the metallic one
    PBS_DualSidedSpecular,
}

public enum AlphaMode
{
    Opaque,

    Cutout,

    Blend
}

public enum BlendMode
{
    Opaque,

    Cutout,

    Alpha,

    Transparent,

    Additive,

    Multiply
}

public enum Culling
{
    Back,

    Front,

    None,

    // back culled on opaque or cutout, both sides on anything blended
    Auto
}

public enum ZWrite
{
    Auto,
    Off,
    On
}

public enum ZTest
{
    Disabled = 0,
    Never = 1,
    Less = 2,
    Equal = 3,
    LessOrEqual = 4,
    Greater = 5,
    NotEqual = 6,
    GreaterOrEqual = 7,
    Always = 8
}

[System.Flags]
public enum ColorMask
{
    None = 0,
    R = 1,
    G = 2,
    B = 4,
    A = 8,
    RGB = R | G | B,
    RGBA = R | G | B | A
}

public enum StencilComparison
{
    Disabled = 0,
    Never = 1,
    Less = 2,
    Equal = 3,
    LessOrEqual = 4,
    Greater = 5,
    NotEqual = 6,
    GreaterOrEqual = 7,
    Always = 8
}

public enum StencilOperation
{
    Keep = 0,
    Zero = 1,
    Replace = 2,
    IncrementSaturate = 3,
    DecrementSaturate = 4,
    Invert = 5,
    IncrementWrap = 6,
    DecrementWrap = 7,

}
