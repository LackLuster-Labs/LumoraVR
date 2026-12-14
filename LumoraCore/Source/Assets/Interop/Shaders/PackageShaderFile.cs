// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Shaders;

internal enum PackagePropertyKind
{
    Float,
    Range,
    Int,
    Color,
    Vector,
    Texture2D,
    Texture3D,
    Cube,
    TextureArray,
}

internal sealed class PackageShaderProperty
{
    public string Name = "";
    public string Display = "";
    public PackagePropertyKind Kind;
    public float Min, Max;
    public float[] Default = { 0f, 0f, 0f, 0f };
    public string TextureDefault = "";
    public readonly List<string> Attributes = new();

    public bool Has(string attribute)
    {
        foreach (var a in Attributes)
            if (a.Equals(attribute, StringComparison.OrdinalIgnoreCase) || a.StartsWith(attribute + "(", StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    public bool IsTexture => Kind is PackagePropertyKind.Texture2D or PackagePropertyKind.Texture3D or PackagePropertyKind.Cube or PackagePropertyKind.TextureArray;
}

// render commands as written, a value can be a literal or [_Property]
internal sealed class PackageShaderState
{
    public readonly Dictionary<string, List<string>> Commands = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, string> Stencil = new(StringComparer.OrdinalIgnoreCase);

    public void Merge(PackageShaderState inner)
    {
        foreach (var (k, v) in inner.Commands)
            Commands[k] = v;
        foreach (var (k, v) in inner.Stencil)
            Stencil[k] = v;
    }

    public PackageShaderState Copy()
    {
        var c = new PackageShaderState();
        c.Merge(this);
        return c;
    }
}

internal enum ProgramLanguage
{
    Cg,
    Hlsl,
    Glsl,
}

internal sealed class PackageShaderProgram
{
    public ProgramLanguage Language;
    public string Text = "";
    public int Line;
    // a sub shader level program, the sub shaders state as it stood when the program came, later commands miss it
    public PackageShaderState? State;
}

internal sealed class PackageShaderPass
{
    public string Name = "";
    public readonly Dictionary<string, string> Tags = new(StringComparer.OrdinalIgnoreCase);
    public readonly PackageShaderState State = new();
    public PackageShaderProgram? Program;
    public string? UsePass;
    public bool Grab;
    public string GrabTexture = "_GrabTexture";
    // a fixed-function pass, texture combiner commands and no program
    public bool FixedFunction;

    public string LightMode => Tags.TryGetValue("LightMode", out var m) ? m : "";
}

internal sealed class PackageSubShader
{
    public readonly Dictionary<string, string> Tags = new(StringComparer.OrdinalIgnoreCase);
    public readonly PackageShaderState State = new();
    public readonly List<PackageShaderPass> Passes = new();
    public readonly List<PackageShaderProgram> Programs = new();
    public readonly List<PackageShaderProgram> Includes = new();
    public int Lod;
}

internal sealed class PackageShaderFile
{
    public string Name = "";
    public readonly List<PackageShaderProperty> Properties = new();
    public readonly List<PackageSubShader> SubShaders = new();
    public readonly List<PackageShaderProgram> Includes = new();
    public string? Fallback;

    public PackageShaderProperty? Property(string name)
    {
        foreach (var p in Properties)
            if (p.Name == name)
                return p;
        return null;
    }
}
