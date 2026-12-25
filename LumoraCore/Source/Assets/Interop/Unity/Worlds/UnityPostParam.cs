// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

// one parameter a profile overrides, as stored. Vector holds x y z w or r g b a, Texture the asset key, Raw anything
// read as more than numbers (curves). Min, Max and Default are the parameter's own range where it is known
internal sealed class UnityPostParam
{
    public string Name = "";
    public UnityPostValueKind Kind;
    public float Number;
    public float4 Vector;
    public string? Texture;
    public UnityNode? Raw;
    public float? Min;
    public float? Max;
    public float? Default;

    public override string ToString()
    {
        string value = Kind switch
        {
            UnityPostValueKind.Number => Number.ToString("0.#####", System.Globalization.CultureInfo.InvariantCulture),
            UnityPostValueKind.Vector or UnityPostValueKind.Color => Vector.ToString(),
            UnityPostValueKind.Texture => Texture ?? "none",
            _ => "curve",
        };
        string range = Min != null || Max != null ? $" [{Min?.ToString() ?? ""}..{Max?.ToString() ?? ""}]" : "";
        return $"{Name} = {value}{range}";
    }
}
