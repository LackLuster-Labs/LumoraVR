// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using Lumora.Core.Components;
using Lumora.Core.Math;
using Lumora.Core.Photos;

namespace Lumora.Core.Assets.Interop.Unity;

internal sealed class UnityWorldSky
{
    private const string Builtin = "0000000000000000f000000000000000";
    private const int SixSided = 104;
    private const int RenderSettingsClass = 104;
    private const int PanoramaWidth = 2048;

    public Uri? Panorama;
    public float Exposure = 1f;
    public float Rotation;
    public string Name = "";

    public static async Task<UnityWorldSky?> ReadAsync(UnityPackageArchive archive, UnityPackageAsset file, LocalDB localDB, List<string> notes)
    {
        string? chosen = null;
        if (file.Extension == ".unity")
        {
            foreach (var doc in UnityYaml.Parse(archive.ReadText(file) ?? ""))
            {
                if (doc.ClassId == RenderSettingsClass)
                {
                    chosen = doc["m_SkyboxMaterial"]?.Ref.Guid;
                    break;
                }
            }
        }
        if (chosen == null || archive.Find(chosen) is not { File: not null })
            return null;
        return await FromMaterialAsync(archive, chosen, localDB, notes).ConfigureAwait(false);
    }

    // both imported fog density curves map to the same supported curve - xlinka
    public readonly record struct SceneFog(color Colour, bool ByDistance, float Density, float Start, float End);

    public static SceneFog? ReadFog(UnityPackageArchive archive, UnityPackageAsset file)
    {
        if (file.Extension != ".unity")
            return null;
        foreach (var doc in UnityYaml.Parse(archive.ReadText(file) ?? ""))
        {
            if (doc.ClassId != RenderSettingsClass)
                continue;
            if ((doc["m_Fog"]?.Int() ?? 0) == 0)
                return null;
            var c = doc["m_FogColor"];
            return new SceneFog(new color(c?["r"]?.Float(0.5f) ?? 0.5f, c?["g"]?.Float(0.5f) ?? 0.5f, c?["b"]?.Float(0.5f) ?? 0.5f, 1f),
                (doc["m_FogMode"]?.Int(3) ?? 3) == 1, MathF.Max(0f, doc["m_FogDensity"]?.Float(0.01f) ?? 0.01f),
                MathF.Max(0f, doc["m_LinearFogStart"]?.Float() ?? 0f), MathF.Max(0f, doc["m_LinearFogEnd"]?.Float(300f) ?? 300f));
        }
        return null;
    }

    // the scene's ambient. sky mode keeps the sky's own light at the author's intensity, flat and gradient become one colour
    // since a gradient has nothing to draw it here, its sky, horizon and ground averaged the way they cover the sphere - xlinka
    public readonly record struct SceneAmbient(bool FromSky, color Colour, float Energy);

    public static SceneAmbient? ReadAmbient(UnityPackageArchive archive, UnityPackageAsset file)
    {
        if (file.Extension != ".unity")
            return null;
        foreach (var doc in UnityYaml.Parse(archive.ReadText(file) ?? ""))
        {
            if (doc.ClassId != RenderSettingsClass)
                continue;
            // 0 skybox, 1 gradient, 3 flat, 4 a probe set from a script, nearest to the sky we have - xlinka
            int mode = doc["m_AmbientMode"]?.Int() ?? 0;
            if (mode is 0 or 4)
                return new SceneAmbient(true, color.White, MathF.Max(0f, doc["m_AmbientIntensity"]?.Float(1f) ?? 1f));
            float3 Read(string name, float3 fallback)
            {
                var c = doc[name];
                return c == null ? fallback : new float3(c["r"]?.Float(fallback.x) ?? fallback.x, c["g"]?.Float(fallback.y) ?? fallback.y, c["b"]?.Float(fallback.z) ?? fallback.z);
            }
            var sky = Read("m_AmbientSkyColor", new float3(0.212f, 0.227f, 0.259f));
            var flat = mode == 1
                ? (sky + Read("m_AmbientEquatorColor", new float3(0.114f, 0.125f, 0.133f)) * 2f + Read("m_AmbientGroundColor", new float3(0.047f, 0.043f, 0.035f))) * 0.25f
                : sky;
            float peak = MathF.Max(1f, MathF.Max(flat.x, MathF.Max(flat.y, flat.z)));
            return new SceneAmbient(false, new color(MathF.Max(0f, flat.x / peak), MathF.Max(0f, flat.y / peak), MathF.Max(0f, flat.z / peak), 1f), peak);
        }
        return null;
    }

    public static void ApplyAmbient(Slot root, SceneAmbient ambient)
    {
        foreach (var sky in root.GetComponentsInChildren<Skybox>())
        {
            sky.AmbientFromSky.Value = ambient.FromSky;
            if (!ambient.FromSky)
                sky.AmbientColor.Value = ambient.Colour;
            sky.AmbientEnergy.Value = ambient.Energy;
        }
    }

    public static void ApplyFog(Slot root, SceneFog fog)
    {
        foreach (var sky in root.GetComponentsInChildren<Skybox>())
        {
            sky.Fog.Value = true;
            sky.FogColor.Value = fog.Colour;
            sky.FogByDistance.Value = fog.ByDistance;
            sky.FogDensity.Value = fog.Density;
            sky.FogStart.Value = fog.Start;
            sky.FogEnd.Value = MathF.Max(fog.Start + 0.01f, fog.End);
        }
    }

    // a sky material file: six faces, or a cubemap or panorama picture
    public static bool IsSkyMaterial(UnityMaterialData mat)
        => mat.Shader.FileId == SixSided && mat.Shader.Guid == Builtin || mat.Texture("_FrontTex") != null
            || mat.Shader.Guid == Builtin && mat.Texture("_Tex") != null;

    // the sky a material draws, the scene's own or one a script swaps in, from its own file or from inside an asset file
    public static async Task<UnityWorldSky?> FromMaterialAsync(UnityPackageArchive archive, string key, LocalDB localDB, List<string> notes)
    {
        var mat = UnityMaterialData.Parse(archive.ObjectText(key));
        if (mat == null)
            return null;
        var sky = new UnityWorldSky
        {
            Name = mat.Name,
            Exposure = mat.Float("_Exposure", 1f),
            Rotation = mat.Float("_Rotation", 0f),
        };
        try
        {
            if (mat.Shader.FileId == SixSided && mat.Shader.Guid == Builtin)
                sky.Panorama = await SixSidedAsync(archive, mat, localDB, notes).ConfigureAwait(false);
            else if (mat.Texture("_MainTex", "_Tex") is { Guid: { } picture } && archive.Find(picture) is { } image)
                sky.Panorama = await UnityCubemapSource.ImportAsync(archive, image, localDB, notes, picture).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            notes.Add($"{mat.Name}: the sky could not be made ({ex.Message}).");
        }
        return sky.Panorama == null ? null : sky;
    }

    // under the world's own sun, used when the file names no sky
    public static void BuildDaylight(Slot root, Light sun, List<string> notes)
    {
        var slot = root.AddSlot("Sky");
        var material = slot.AttachComponent<SkyAtmosphereMaterial>();
        material.SunLight.Target = sun;
        var sky = slot.AttachComponent<Skybox>();
        sky.Material.Target = material;
        sky.Priority.Value = 10;
        sky.AmbientFromSky.Value = true;
        sky.ReflectionsFromSky.Value = true;
        notes.Add("This file names no sky of its own; drawn under a clear sky lit by its sun.");
    }

    // as a sky material on its own slot, for a sky a script puts up in place of the one there
    public PanoramaMaterial BuildMaterial(Slot holder)
    {
        var slot = holder.AddSlot(Name.Length > 0 ? Name : "Sky");
        var cubemap = slot.AttachComponent<StaticCubemap>();
        if (Panorama != null)
            cubemap.URL.Value = Panorama;
        UnityCubemapSource.Apply(cubemap, Panorama);
        var material = slot.AttachComponent<PanoramaMaterial>();
        material.Cubemap.Target = cubemap;
        material.Exposure.Value = Exposure;
        return material;
    }

    public void Build(Slot root)
    {
        var slot = root.AddSlot("Sky");
        var cubemap = slot.AttachComponent<StaticCubemap>();
        cubemap.URL.Value = Panorama;
        UnityCubemapSource.Apply(cubemap, Panorama);
        var sky = slot.AttachComponent<Skybox>();
        sky.Cubemap.Target = cubemap;
        sky.Exposure.Value = Exposure;
        sky.Rotation.Value = Rotation;
        sky.Priority.Value = 10;
        sky.AmbientFromSky.Value = true;
        sky.ReflectionsFromSky.Value = true;
    }

    // 8 bit faces keep their stored values, high dynamic range ones their linear light
    private sealed class Face
    {
        public byte[] Rgb = Array.Empty<byte>();
        public float[]? Light;
        public int Width, Height;

        public (byte R, byte G, byte B) At(float u, float v)
        {
            int at = Texel(u, v);
            return (Rgb[at], Rgb[at + 1], Rgb[at + 2]);
        }

        // an 8 bit face among high dynamic range ones is taken as sRGB and turned into light
        public float3 LightAt(float u, float v)
        {
            int at = Texel(u, v);
            if (Light != null)
                return new float3(Light[at], Light[at + 1], Light[at + 2]);
            return new float3(ToLinear(Rgb[at]), ToLinear(Rgb[at + 1]), ToLinear(Rgb[at + 2]));
        }

        private int Texel(float u, float v)
        {
            int x = System.Math.Clamp((int)(u * Width), 0, Width - 1);
            int y = System.Math.Clamp((int)((1f - v) * Height), 0, Height - 1);
            return (y * Width + x) * 3;
        }

        private static float ToLinear(byte b)
        {
            float c = b / 255f;
            return c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
        }
    }

    private static Face? LoadFace(UnityPackageArchive archive, UnityTextureSlot? slot)
    {
        if (slot?.Guid is not { } guid || archive.Find(guid) is not { File: { } path } asset)
            return null;
        if (UnityPackageArchive.IsSavedAsset(asset))
            return SavedFace(archive, guid);
        var bytes = File.ReadAllBytes(path);
        if (TextureMetadata.DetectHdr(bytes))
        {
            byte[]? half;
            int hw, hh;
            try
            {
                half = TextureVariantStore.DecodeRgbaHalf(bytes, out hw, out hh);
            }
            catch (InvalidDataException)
            {
                return null;
            }
            if (half == null)
                return null;
            var light = new float[hw * hh * 3];
            for (int i = 0; i < hw * hh; i++)
                for (int c = 0; c < 3; c++)
                    light[i * 3 + c] = (float)System.Buffers.Binary.BinaryPrimitives.ReadHalfLittleEndian(half.AsSpan(i * 8 + c * 2, 2));
            return new Face { Light = light, Width = hw, Height = hh };
        }
        var rgba = TextureVariantStore.DecodeRgba(bytes, out int w, out int h);
        if (rgba == null)
            return null;
        var trimmed = new byte[w * h * 3];
        for (int i = 0; i < w * h; i++)
        {
            trimmed[i * 3] = rgba[i * 4];
            trimmed[i * 3 + 1] = rgba[i * 4 + 1];
            trimmed[i * 3 + 2] = rgba[i * 4 + 2];
        }
        return new Face { Rgb = trimmed, Width = w, Height = h };
    }

    // a face kept as a texture inside an asset file
    private static Face? SavedFace(UnityPackageArchive archive, string key)
    {
        if (archive.ObjectDocument(key, UnityTexturePixels.TextureClass) is not { ClassId: UnityTexturePixels.TextureClass } doc
            || UnityTexturePixels.Decode(doc.Body, out _) is not { } saved)
            return null;
        int count = saved.Width * saved.Height;
        if (saved.Hdr)
        {
            var light = new float[count * 3];
            for (int i = 0; i < count; i++)
                for (int c = 0; c < 3; c++)
                    light[i * 3 + c] = (float)System.Buffers.Binary.BinaryPrimitives.ReadHalfLittleEndian(saved.Pixels.AsSpan(i * 8 + c * 2, 2));
            return new Face { Light = light, Width = saved.Width, Height = saved.Height };
        }
        var rgb = new byte[count * 3];
        for (int i = 0; i < count; i++)
        {
            rgb[i * 3] = saved.Pixels[i * 4];
            rgb[i * 3 + 1] = saved.Pixels[i * 4 + 1];
            rgb[i * 3 + 2] = saved.Pixels[i * 4 + 2];
        }
        return new Face { Rgb = rgb, Width = saved.Width, Height = saved.Height };
    }

    private static async Task<Uri?> SixSidedAsync(UnityPackageArchive archive, UnityMaterialData mat, LocalDB localDB, List<string> notes)
    {
        Face? front = null, back = null, left = null, right = null, up = null, down = null;
        await Task.Run(() =>
        {
            Parallel.Invoke(
                () => front = LoadFace(archive, mat.Texture("_FrontTex")),
                () => back = LoadFace(archive, mat.Texture("_BackTex")),
                () => left = LoadFace(archive, mat.Texture("_LeftTex")),
                () => right = LoadFace(archive, mat.Texture("_RightTex")),
                () => up = LoadFace(archive, mat.Texture("_UpTex")),
                () => down = LoadFace(archive, mat.Texture("_DownTex")));
        }).ConfigureAwait(false);
        if (front == null || back == null || left == null || right == null || up == null || down == null)
        {
            notes.Add($"{mat.Name}: a face of the sky could not be read.");
            return null;
        }
        const int width = PanoramaWidth, height = PanoramaWidth / 2;
        // any high dynamic range face makes the whole sky half float so its range survives
        bool hdr = front.Light != null || back.Light != null || left.Light != null || right.Light != null || up.Light != null || down.Light != null;
        var panorama = new byte[width * height * (hdr ? 8 : 4)];
        await Task.Run(() => Parallel.For(0, height, y =>
        {
            float v = (y + 0.5f) / height;
            for (int x = 0; x < width; x++)
            {
                var ours = CubemapProjector.PanoramaUvToDirection((x + 0.5f) / width, v);
                var d = new float3(-ours.x, ours.y, ours.z);
                float ax = MathF.Abs(d.x), ay = MathF.Abs(d.y), az = MathF.Abs(d.z);
                Face face;
                float fu, fv;
                if (az >= ax && az >= ay)
                    (face, fu, fv) = d.z > 0f
                        ? (front, (d.x / az + 1f) * 0.5f, (d.y / az + 1f) * 0.5f)
                        : (back, (-d.x / az + 1f) * 0.5f, (d.y / az + 1f) * 0.5f);
                else if (ax >= ay)
                    (face, fu, fv) = d.x > 0f
                        ? (left, (-d.z / ax + 1f) * 0.5f, (d.y / ax + 1f) * 0.5f)
                        : (right, (d.z / ax + 1f) * 0.5f, (d.y / ax + 1f) * 0.5f);
                else
                    (face, fu, fv) = d.y > 0f
                        ? (up, (d.x / ay + 1f) * 0.5f, (-d.z / ay + 1f) * 0.5f)
                        : (down, (d.x / ay + 1f) * 0.5f, (d.z / ay + 1f) * 0.5f);
                int at = y * width + x;
                if (hdr)
                {
                    var light = face.LightAt(fu, fv);
                    var target = panorama.AsSpan(at * 8, 8);
                    System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(target, ExrDecoder.HalfBits(light.x));
                    System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(target.Slice(2), ExrDecoder.HalfBits(light.y));
                    System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(target.Slice(4), ExrDecoder.HalfBits(light.z));
                    System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(target.Slice(6), 0x3C00);
                    continue;
                }
                var c = face.At(fu, fv);
                panorama[at * 4] = c.R;
                panorama[at * 4 + 1] = c.G;
                panorama[at * 4 + 2] = c.B;
                panorama[at * 4 + 3] = 255;
            }
        })).ConfigureAwait(false);
        var file = await Task.Run(() => hdr ? ExrWriter.WriteHalfRgb(panorama, width, height) : PhotoEncoder.Png(panorama, width, height)).ConfigureAwait(false);
        var local = await localDB.SaveAssetAsync(file, hdr ? ".exr" : ".png").ConfigureAwait(false);
        return string.IsNullOrEmpty(local) ? null : new Uri(local);
    }
}
