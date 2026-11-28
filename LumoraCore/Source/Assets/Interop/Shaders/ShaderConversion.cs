// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Shaders;

public sealed record ShaderTextureInput(bool Bound, bool Linear, bool Normal, int Filter, bool Mipmaps, bool ClampU, bool ClampV, float2 Scale, float2 Offset);

public sealed class ShaderMaterialInput
{
    public readonly HashSet<string> Keywords = new();
    public readonly Dictionary<string, float> Floats = new();
    public readonly Dictionary<string, color> Colors = new();
    public readonly Dictionary<string, ShaderTextureInput> Textures = new();
    public int RenderQueue = -1;
}

public sealed class ConvertedUniform
{
    public string Uniform = "";
    public string Property = "";
    // the uniform holds a texture slot's tiling and offset, Property names the texture
    public bool TilingOf;
    public bool Sampler;
}

// additional passes share uniform names with the main pass - xlinka
public sealed class ConvertedPass
{
    public string Source = "";
    public readonly List<ConvertedUniform> Uniforms = new();
}

public sealed class ShaderConversion
{
    public bool Converted;
    public string Reason = "";
    public string Source = "";
    public string ShaderName = "";
    public int RenderQueue = -1;
    public readonly List<string> Notes = new();
    public readonly List<ConvertedUniform> Uniforms = new();
    // drawn after Source in this order
    public readonly List<ConvertedPass> Passes = new();

    public static ShaderConversion Failed(string shader, string reason) => new() { ShaderName = shader, Reason = reason };
}
