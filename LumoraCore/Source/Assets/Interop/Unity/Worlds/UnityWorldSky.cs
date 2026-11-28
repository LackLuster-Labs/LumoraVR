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
using StbImageSharp;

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
        if (chosen == null || archive.Find(chosen) is not { File: not null } material)
            return null;
        return await FromMaterialAsync(archive, material, localDB, notes).ConfigureAwait(false);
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

    // the sky a material file draws, the scene's own or one a script swaps in
    public static async Task<UnityWorldSky?> FromMaterialAsync(UnityPackageArchive archive, UnityPackageAsset material, LocalDB localDB, List<string> notes)
    {
        var mat = UnityMaterialData.Parse(archive.ReadText(material));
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
                sky.Panorama = await UnityCubemapSource.ImportAsync(archive, image, localDB, notes).ConfigureAwait(false);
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
        var material = slot.AttachComponent<AtmosphereSkyMaterial>();
        material.Sun.Target = sun;
        var sky = slot.AttachComponent<Skybox>();
        sky.Material.Target = material;
        sky.Priority.Value = 10;
        sky.AmbientFromSky.Value = true;
        sky.ReflectionsFromSky.Value = true;
        notes.Add("This file names no sky of its own; drawn under a clear sky lit by its sun.");
    }

    // as a sky material on its own slot, for a sky a script puts up in place of the one there
    public Projection360Material BuildMaterial(Slot holder)
    {
        var slot = holder.AddSlot(Name.Length > 0 ? Name : "Sky");
        var cubemap = slot.AttachComponent<StaticCubemap>();
        if (Panorama != null)
            cubemap.URL.Value = Panorama;
        var material = slot.AttachComponent<Projection360Material>();
        material.Cubemap.Target = cubemap;
        material.Exposure.Value = Exposure;
        return material;
    }

    public void Build(Slot root)
    {
        var slot = root.AddSlot("Sky");
        var cubemap = slot.AttachComponent<StaticCubemap>();
        cubemap.URL.Value = Panorama;
        var sky = slot.AttachComponent<Skybox>();
        sky.Cubemap.Target = cubemap;
        sky.Exposure.Value = Exposure;
        sky.Rotation.Value = Rotation;
        sky.Priority.Value = 10;
        sky.AmbientFromSky.Value = true;
        sky.ReflectionsFromSky.Value = true;
    }

    private sealed class Face
    {
        public byte[] Rgb = Array.Empty<byte>();
        public int Width, Height;

        public (byte R, byte G, byte B) At(float u, float v)
        {
            int x = System.Math.Clamp((int)(u * Width), 0, Width - 1);
            int y = System.Math.Clamp((int)((1f - v) * Height), 0, Height - 1);
            int at = (y * Width + x) * 3;
            return (Rgb[at], Rgb[at + 1], Rgb[at + 2]);
        }
    }

    private static Face? LoadFace(UnityPackageArchive archive, UnityTextureSlot? slot)
    {
        if (slot?.Guid is not { } guid || archive.Find(guid)?.File is not { } path)
            return null;
        var bytes = File.ReadAllBytes(path);
        if (TextureMetadata.DetectHdr(bytes))
        {
            var image = ImageResultFloat.FromMemory(bytes, ColorComponents.RedGreenBlue);
            var rgb = new byte[image.Width * image.Height * 3];
            for (int i = 0; i < rgb.Length; i++)
                rgb[i] = (byte)(255f * MathF.Pow(System.Math.Clamp(image.Data[i], 0f, 1f), 1f / 2.2f) + 0.5f);
            return new Face { Rgb = rgb, Width = image.Width, Height = image.Height };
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
        var panorama = new byte[width * height * 4];
        await Task.Run(() => Parallel.For(0, height, y =>
        {
            float v = (y + 0.5f) / height;
            for (int x = 0; x < width; x++)
            {
                var ours = CubemapProjector.PanoramaUvToDirection((x + 0.5f) / width, v);
                var d = new float3(-ours.x, ours.y, ours.z);
                float ax = MathF.Abs(d.x), ay = MathF.Abs(d.y), az = MathF.Abs(d.z);
                (byte R, byte G, byte B) c;
                if (az >= ax && az >= ay)
                    c = d.z > 0f
                        ? front.At((d.x / az + 1f) * 0.5f, (d.y / az + 1f) * 0.5f)
                        : back.At((-d.x / az + 1f) * 0.5f, (d.y / az + 1f) * 0.5f);
                else if (ax >= ay)
                    c = d.x > 0f
                        ? left.At((-d.z / ax + 1f) * 0.5f, (d.y / ax + 1f) * 0.5f)
                        : right.At((d.z / ax + 1f) * 0.5f, (d.y / ax + 1f) * 0.5f);
                else
                    c = d.y > 0f
                        ? up.At((d.x / ay + 1f) * 0.5f, (-d.z / ay + 1f) * 0.5f)
                        : down.At((d.x / ay + 1f) * 0.5f, (d.z / ay + 1f) * 0.5f);
                int at = (y * width + x) * 4;
                panorama[at] = c.R;
                panorama[at + 1] = c.G;
                panorama[at + 2] = c.B;
                panorama[at + 3] = 255;
            }
        })).ConfigureAwait(false);
        var png = await Task.Run(() => PhotoEncoder.Png(panorama, width, height)).ConfigureAwait(false);
        var local = await localDB.SaveAssetAsync(png, ".png").ConfigureAwait(false);
        return string.IsNullOrEmpty(local) ? null : new Uri(local);
    }
}
