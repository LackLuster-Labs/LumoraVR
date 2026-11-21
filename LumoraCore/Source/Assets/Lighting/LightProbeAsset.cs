// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Threading.Tasks;
using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// positions and nine RGB radiance coefficients per probe in Lumora coordinates - xlinka
public sealed class LightProbeAsset : LoadableAsset
{
    public const int MaxProbes = 65536;
    public float3[]? Positions { get; private set; }
    public float3[]? Coefficients { get; private set; }

    public static byte[] Encode(float3[] positions, float3[] coefficients)
    {
        Validate(positions, coefficients);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(0x3152504c); // LPR1
        writer.Write(positions.Length);
        foreach (var values in new[] { positions, coefficients })
            foreach (var v in values) { writer.Write(v.x); writer.Write(v.y); writer.Write(v.z); }
        return stream.ToArray();
    }

    public static (float3[] Positions, float3[] Coefficients) Decode(byte[] bytes)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes, false));
        if (bytes.Length < 8 || reader.ReadInt32() != 0x3152504c) throw new InvalidDataException("Unknown light probe format");
        int count = reader.ReadInt32();
        if (count < 4 || count > MaxProbes || bytes.Length != 8L + count * 120L) throw new InvalidDataException("Invalid light probe count");
        var points = new float3[count]; var sh = new float3[count * 9];
        foreach (var values in new[] { points, sh })
            for (int i = 0; i < values.Length; i++) values[i] = new float3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        Validate(points, sh);
        return (points, sh);
    }

    private static void Validate(float3[] points, float3[] sh)
    {
        if (points.Length < 4 || points.Length > MaxProbes || sh.Length != points.Length * 9) throw new InvalidDataException("Invalid light probe count");
        foreach (var values in new[] { points, sh })
            foreach (var v in values)
                if (!float.IsFinite(v.x) || !float.IsFinite(v.y) || !float.IsFinite(v.z)) throw new InvalidDataException("Non-finite light probe data");
    }

    protected override async Task LoadSelf()
    {
        var bytes = await AssetManager.RequestGather(AssetURL).ConfigureAwait(false);
        if (bytes == null || bytes.Length > 8 + MaxProbes * 120) { FailLoad("Missing or oversized light probes"); return; }
        try { (Positions, Coefficients) = Decode(bytes); Version++; }
        catch (InvalidDataException e) { FailLoad(e.Message); }
    }

    public override void Unload() { Positions = null; Coefficients = null; }
}
