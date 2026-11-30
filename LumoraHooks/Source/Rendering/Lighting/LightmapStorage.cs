// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Godot;
using Lumora.Core.Assets;
using GArray = Godot.Collections.Array;
using GDict = Godot.Collections.Dictionary;

namespace Lumora.Godot.Hooks;

// No ResourceLoader: world assets must never instantiate scripts or arbitrary Godot objects.
internal static class LightmapStorage
{
    public static byte[] Write(LightmapGIData data)
    {
        var doc = new GDict {
            ["version"] = 1, ["directional"] = data.IsUsingSphericalHarmonics(),
            ["light"] = Images(data.GetLightmapTextures()),
            ["mask"] = Images(data.GetShadowmaskTextures()),
            ["probes"] = data.Call("_get_probe_data")
        };
        byte[] raw = GD.VarToBytes(doc);
        if (raw.Length > LightmapAsset.MaxBytes) throw new InvalidDataException("Bake exceeds the lightmap asset limit");
        using var output = new MemoryStream();
        using (var writer = new BinaryWriter(output, System.Text.Encoding.UTF8, true))
        { writer.Write(0x314D4C4C); writer.Write(raw.Length); }
        using (var zip = new BrotliStream(output, CompressionLevel.Fastest, true)) zip.Write(raw);
        return output.ToArray();
    }

    private static GArray Images(global::Godot.Collections.Array<TextureLayered> textures)
    {
        var result = new GArray();
        foreach (var texture in textures)
            for (int i = 0; i < texture.GetLayers(); i++)
            {
                using var image = texture.GetLayerData(i);
                if (image.IsCompressed() && image.Decompress() != Error.Ok) throw new InvalidDataException("Compressed atlas could not be read");
                image.ClearMipmaps();
                image.Convert(Image.Format.Rgbah);
                result.Add(new GDict { ["w"] = image.GetWidth(), ["h"] = image.GetHeight(), ["pixels"] = image.GetData() });
            }
        return result;
    }

    public static LightmapGIData Read(byte[] bytes)
    {
        using var input = new MemoryStream(bytes, false);
        using var reader = new BinaryReader(input);
        if (reader.ReadInt32() != 0x314D4C4C) throw new InvalidDataException("Unknown lightmap format");
        int size = reader.ReadInt32();
        if (size <= 0 || size > LightmapAsset.MaxBytes) throw new InvalidDataException("Invalid lightmap size");
        byte[] raw = new byte[size];
        using (var zip = new BrotliStream(input, CompressionMode.Decompress))
        { zip.ReadExactly(raw); if (zip.ReadByte() != -1) throw new InvalidDataException("Lightmap exceeds declared size"); }
        var value = GD.BytesToVar(raw);
        if (value.VariantType != Variant.Type.Dictionary) throw new InvalidDataException("Invalid lightmap document");
        var doc = value.AsGodotDictionary();
        if (!doc.ContainsKey("version") || doc["version"].AsInt32() != 1) throw new InvalidDataException("Unsupported lightmap version");
        var light = doc["light"].AsGodotArray();
        bool directional = doc["directional"].AsBool();
        if (light.Count == 0 || (directional && light.Count % 4 != 0)) throw new InvalidDataException("Invalid directional atlas layers");
        var probe = doc["probes"].AsGodotDictionary();
        ValidateProbes(probe);
        var data = new LightmapGIData();
        try
        {
            data.SetUsesSphericalHarmonics(directional);
            data.Call("_set_uses_packed_directional", true);
            data.SetLightmapTextures(Textures(light));
            data.SetShadowmaskTextures(Textures(doc["mask"].AsGodotArray()));
            data.Call("_set_probe_data", probe);
            return data;
        }
        catch { data.Dispose(); throw; }
    }

    private static global::Godot.Collections.Array<TextureLayered> Textures(GArray layers)
    {
        var result = new global::Godot.Collections.Array<TextureLayered>();
        if (layers.Count == 0) return result;
        if (layers.Count > 256) throw new InvalidDataException("Too many lightmap layers");
        var images = new global::Godot.Collections.Array<Image>();
        int width = 0, height = 0;
        long total = 0;
        try
        {
            foreach (var item in layers)
            {
                var entry = item.AsGodotDictionary();
                int w = entry["w"].AsInt32(), h = entry["h"].AsInt32();
                byte[] pixels = entry["pixels"].AsByteArray();
                if (w < 1 || h < 1 || w > 8192 || h > 8192 || (long)w * h * 8 != pixels.Length
                    || (width != 0 && (w != width || h != height)) || (total += pixels.Length) > LightmapAsset.MaxBytes)
                    throw new InvalidDataException("Invalid lightmap image");
                width = w; height = h;
                images.Add(Image.CreateFromData(w, h, false, Image.Format.Rgbah, pixels));
            }
            var texture = new Texture2DArray();
            if (texture.CreateFromImages(images) != Error.Ok) { texture.Dispose(); throw new InvalidDataException("Could not upload lightmap"); }
            result.Add(texture);
            return result;
        }
        finally { foreach (var image in images) image.Dispose(); }
    }

    private static void ValidateProbes(GDict probe)
    {
        foreach (string key in new[] { "bounds", "points", "sh", "tetrahedra", "bsp", "interior", "baked_exposure" })
            if (!probe.ContainsKey(key)) throw new InvalidDataException("Incomplete probe data");
        var points = probe["points"].AsVector3Array();
        var sh = probe["sh"].AsColorArray();
        var tetra = probe["tetrahedra"].AsInt32Array();
        var bsp = probe["bsp"].AsInt32Array();
        var bounds = probe["bounds"].AsAabb();
        float exposure = probe["baked_exposure"].AsSingle();
        if (points.Length > 262144 || sh.Length != points.Length * 9 || tetra.Length % 4 != 0 || bsp.Length % 6 != 0
            || !bounds.Position.IsFinite() || !bounds.Size.IsFinite() || !float.IsFinite(exposure) || exposure <= 0f
            || points.Any(p => !p.IsFinite()) || sh.Any(c => !float.IsFinite(c.R) || !float.IsFinite(c.G) || !float.IsFinite(c.B))
            || tetra.Any(i => i < 0 || i >= points.Length)) throw new InvalidDataException("Invalid light probe data");
        // Each BSP record ends with two children. Negative children encode a tetrahedron (~index), INT_MIN is empty.
        for (int i = 0; i < bsp.Length; i += 6)
        {
            for (int j = 0; j < 4; j++)
                if (!float.IsFinite(BitConverter.Int32BitsToSingle(bsp[i + j]))) throw new InvalidDataException("Invalid probe plane");
            for (int j = 4; j < 6; j++)
            {
                int child = bsp[i + j];
                if (child == int.MinValue) continue;
                if (child >= 0 ? child <= i / 6 || child >= bsp.Length / 6 : ~child >= tetra.Length / 4)
                    throw new InvalidDataException("Invalid light probe tree");
            }
        }
    }
}
