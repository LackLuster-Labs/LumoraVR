// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

internal static class UnityLightProbes
{
    public static byte[]? Read(UnityNode body)
    {
        var positions = (body["m_Data"]?["m_Positions"] ?? body["m_Positions"]) as UnitySeq;
        var coefficients = body["m_BakedCoefficients"] as UnitySeq;
        if (positions?.Items.Count == 0 && coefficients?.Items.Count == 0) return null;
        if (positions == null || coefficients == null || positions.Items.Count != coefficients.Items.Count
            || positions.Items.Count < 4 || positions.Items.Count > LightProbeAsset.MaxProbes)
            throw new InvalidDataException("Missing or mismatched baked light probe positions and coefficients");
        var points = new List<float3>(); var harmonics = new List<float3>();
        var seen = new HashSet<float3>();
        for (int i = 0; i < positions.Items.Count; i++)
        {
            var p = positions.Items[i];
            var point = new float3(-Number(p["x"], $"probe {i} X"), Number(p["y"], $"probe {i} Y"), Number(p["z"], $"probe {i} Z"));
            var sh = coefficients.Items[i];
            var values = new float[27];
            for (int j = 0; j < 27; j++)
                values[j] = Number(sh[$"sh[{j}]"] ?? sh[$"sh[{j,2}]"] ?? (sh["sh"] is UnitySeq list && list.Items.Count > j ? list.Items[j] : null), $"probe {i} coefficient {j}");
            // coincident probe sets in a package can hold the same point more than once
            if (!seen.Add(point)) continue;
            points.Add(point);
            for (int c = 0; c < 9; c++) harmonics.Add(ConvertCoefficient(c, new float3(values[c], values[c + 9], values[c + 18])));
        }
        return LightProbeAsset.Encode(points.ToArray(), harmonics.ToArray());
    }

    private static float Number(UnityNode? value, string field)
    {
        float f = value?.Float(float.NaN) ?? float.NaN;
        if (!float.IsFinite(f)) throw new InvalidDataException("Invalid light probe number: " + field);
        return f;
    }

    // serialized SH includes diffuse normalization and convolution factors which Godot applies during shading
    // coefficients use Y Z X order and mirroring X negates X XY and XZ without clamping - xlinka
    internal static float3 ConvertCoefficient(int index, float3 value)
    {
        float factor = index switch { 0 => .886227f, <= 3 => 1.023327f, 6 => .247708f, 8 => .429043f, _ => .858086f };
        return value * ((index is 3 or 4 or 7 ? -1f : 1f) / factor);
    }
}
