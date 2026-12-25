// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using Lumora.Core.Logging;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

// reads a world package's post volumes, the profile each one uses and the view camera's layer mask while the scene
// still holds its files. both profile formats keep the same volume fields, the older lists "settings" with
// overrideState/value pairs, the newer lists "components" with m_OverrideState/m_Value. only overridden parameters
// count -xlinka
internal static class UnityWorldPost
{
    private const int BoxColliderClass = 65;
    private const int SphereColliderClass = 135;
    private const int CapsuleColliderClass = 136;
    private const int MeshColliderClass = 64;

    private sealed record Profile(string Path, bool VolumeProfile, List<UnityPostEffect> Effects);

    // the volume docs that get a slot, asked while the scene marks what it keeps
    private static readonly ConditionalWeakTable<UnityDocument, UnityPostVolume> Carried = new();

    public static bool IsVolume(UnityDocument d) => d.ClassId == UnityWorldObjects.MonoBehaviourClass && !d.Stripped
        && d["sharedProfile"] != null && d["isGlobal"] != null && d["blendDistance"] != null && d["weight"] != null && d["priority"] != null;

    public static bool IsCameraLayer(UnityDocument d) => d.ClassId == UnityWorldObjects.MonoBehaviourClass && !d.Stripped
        && (d["volumeLayer"] != null && d["volumeTrigger"] != null || d["m_VolumeLayerMask"] != null);

    // never fails an import, a package that trips the reader comes in as it did before
    public static UnityPostImport Read(UnityPackageArchive archive, UnityWorldScene scene)
    {
        try
        {
            return ReadAll(archive, scene);
        }
        catch (Exception ex)
        {
            Logger.Warn($"UnityWorld: post processing did not read, the world comes in without it: {ex}");
            return new UnityPostImport();
        }
    }

    private static UnityPostImport ReadAll(UnityPackageArchive archive, UnityWorldScene scene)
    {
        var import = new UnityPostImport();
        var nodes = UnityWorldScene.All(scene.Roots).ToList();
        FindCamera(scene, nodes, import);

        var profiles = new Dictionary<string, Profile?>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in nodes)
        {
            if (node.Components == null)
                continue;
            foreach (var d in node.Components)
                if (IsVolume(d))
                    import.Volumes.Add(ReadVolume(archive, node, d, import, profiles));
        }
        if (import.Volumes.Count == 0)
            return import;

        Settle(archive, import);
        int seen = import.Volumes.Count(v => v.SeenByCamera);
        Logger.Log($"UnityWorld: post processing, {import.Volumes.Count} volume(s), {seen} seen by the view camera "
                   + $"'{import.CameraName ?? "none"}', {import.Tables.Count} lookup table(s)");
        return import;
    }

    // a world with a descriptor takes volumes only through the camera that descriptor names, none named = none apply.
    // without a descriptor the first camera with a volume layer decides, and with no such camera every volume counts
    private static void FindCamera(UnityWorldScene scene, List<UnityWorldNode> nodes, UnityPostImport import)
    {
        var descriptor = nodes.Where(n => n.Components != null).SelectMany(n => n.Components!).FirstOrDefault(UnityWorldObjects.IsDescriptor);
        if (descriptor != null)
        {
            import.CameraMask = 0;
            if (descriptor["ReferenceCamera"]?.Ref.FileId is long id and not 0 && scene.NodeOfReference(id) is { Components: not null } camera)
                TakeLayer(camera, import);
            return;
        }
        foreach (var node in nodes)
            if (node.Components != null && TakeLayer(node, import))
                return;
    }

    private static bool TakeLayer(UnityWorldNode node, UnityPostImport import)
    {
        var layer = node.Components!.FirstOrDefault(IsCameraLayer);
        if (layer == null)
            return false;
        var bits = (layer["volumeLayer"] ?? layer["m_VolumeLayerMask"])?["m_Bits"];
        import.CameraMask = bits?.Long() ?? 0;
        import.CameraName = node.Name;
        return true;
    }

    private static UnityPostVolume ReadVolume(UnityPackageArchive archive, UnityWorldNode node, UnityDocument d, UnityPostImport import,
        Dictionary<string, Profile?> profiles)
    {
        var volume = new UnityPostVolume
        {
            Node = node,
            Doc = d,
            Global = (d["isGlobal"]?.Int() ?? 0) != 0,
            Enabled = (d["m_Enabled"]?.Int(1) ?? 1) != 0 && node.ActiveInTree,
            Layer = node.Layer,
            BlendDistance = MathF.Max(0f, d["blendDistance"]?.Float() ?? 0f),
            Weight = System.Math.Clamp(d["weight"]?.Float(1f) ?? 1f, 0f, 1f),
            Priority = d["priority"]?.Float() ?? 0f,
        };
        volume.SeenByCamera = import.CameraMask is not { } mask || node.Layer is >= 0 and < 64 && (mask & (1L << node.Layer)) != 0;

        foreach (var c in node.Components!)
        {
            if ((c["m_Enabled"]?.Int(1) ?? 1) == 0)
                continue;
            var center = Mirror(c["m_Center"]);
            switch (c.ClassId)
            {
                case BoxColliderClass:
                {
                    var size = c["m_Size"];
                    volume.Shapes.Add(new UnityPostShape(UnityPostShapeKind.Box, center,
                        new float3(size?["x"]?.Float(1f) ?? 1f, size?["y"]?.Float(1f) ?? 1f, size?["z"]?.Float(1f) ?? 1f), 0f, 0f, 1));
                    break;
                }
                case SphereColliderClass:
                    volume.Shapes.Add(new UnityPostShape(UnityPostShapeKind.Sphere, center, float3.Zero, c["m_Radius"]?.Float(0.5f) ?? 0.5f, 0f, 1));
                    break;
                case CapsuleColliderClass:
                    volume.Shapes.Add(new UnityPostShape(UnityPostShapeKind.Capsule, center, float3.Zero, c["m_Radius"]?.Float(0.5f) ?? 0.5f,
                        c["m_Height"]?.Float(2f) ?? 2f, c["m_Direction"]?.Int(1) ?? 1));
                    break;
                case MeshColliderClass:
                    volume.Shapes.Add(new UnityPostShape(UnityPostShapeKind.Mesh, float3.Zero, float3.Zero, 0f, 0f, 1));
                    break;
            }
        }

        var key = d["sharedProfile"]?.Ref.Guid;
        if (key != null)
        {
            if (!profiles.TryGetValue(key, out var profile))
                profiles[key] = profile = ReadProfile(archive, key);
            if (profile != null)
            {
                volume.ProfilePath = profile.Path;
                volume.VolumeProfile = profile.VolumeProfile;
                volume.Effects.AddRange(profile.Effects);
            }
        }
        return volume;
    }

    private static float3 Mirror(UnityNode? v) => v == null ? float3.Zero : new float3(-(v["x"]?.Float() ?? 0f), v["y"]?.Float() ?? 0f, v["z"]?.Float() ?? 0f);

    // binary saved profiles carry no field names and are left out
    private static Profile? ReadProfile(UnityPackageArchive archive, string key)
    {
        var asset = archive.Find(key);
        var text = archive.ReadText(asset);
        if (asset == null || text == null || !text.StartsWith("%YAML", StringComparison.Ordinal))
        {
            Logger.Warn($"UnityWorld: post profile {asset?.Path ?? key} is not a text asset, its volume comes in empty");
            return null;
        }
        List<UnityDocument> docs;
        try
        {
            docs = UnityYaml.Parse(text);
        }
        catch (Exception ex)
        {
            Logger.Warn($"UnityWorld: post profile {asset.Path} did not read: {ex.Message}");
            return null;
        }
        var byId = new Dictionary<long, UnityDocument>();
        foreach (var doc in docs)
            byId.TryAdd(doc.FileId, doc);
        foreach (var root in docs)
        {
            bool volumeProfile = root["components"] is UnitySeq;
            if ((root["settings"] ?? root["components"]) is not UnitySeq list)
                continue;
            var effects = new List<UnityPostEffect>();
            foreach (var item in list.Items)
                if (byId.TryGetValue(item.Ref.FileId, out var doc) && doc != root)
                    effects.Add(ReadEffect(doc, volumeProfile));
            return new Profile(asset.Path, volumeProfile, effects);
        }
        return null;
    }

    private static UnityPostEffect ReadEffect(UnityDocument d, bool volumeProfile)
    {
        var name = d["m_Name"]?.Text;
        if (string.IsNullOrEmpty(name))
        {
            var identifier = d["m_EditorClassIdentifier"]?.Text ?? "";
            name = identifier[(identifier.LastIndexOfAny(new[] { ':', '.' }) + 1)..];
        }
        var effect = new UnityPostEffect { Name = name, Active = (d["active"]?.Int(1) ?? 1) != 0 };
        string stateKey = volumeProfile ? "m_OverrideState" : "overrideState";
        string valueKey = volumeProfile ? "m_Value" : "value";
        foreach (var (key, node) in d.Body.Entries)
        {
            if (node is not UnityMap map || map[stateKey] is not { } state || map[valueKey] is not { } value || state.Int() == 0)
                continue;
            var param = ToParam(key, value);
            UnityPostRanges.Fill(param, effect.Name, volumeProfile);
            effect.Overridden.Add(param);
        }
        return effect;
    }

    private static UnityPostParam ToParam(string name, UnityNode value)
    {
        var param = new UnityPostParam { Name = name };
        if (value is UnityScalar scalar)
        {
            if (float.TryParse(scalar.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float number))
            {
                param.Kind = UnityPostValueKind.Number;
                param.Number = number;
            }
            else
            {
                param.Kind = UnityPostValueKind.Curve;
                param.Raw = value;
            }
        }
        else if (value["fileID"] != null)
        {
            param.Kind = UnityPostValueKind.Texture;
            var reference = value.Ref;
            param.Texture = reference.IsNull ? null : reference.Guid;
        }
        else if (value["r"] != null)
        {
            param.Kind = UnityPostValueKind.Color;
            param.Vector = new float4(value["r"]?.Float() ?? 0f, value["g"]?.Float() ?? 0f, value["b"]?.Float() ?? 0f, value["a"]?.Float(1f) ?? 1f);
        }
        else if (value["x"] != null)
        {
            param.Kind = UnityPostValueKind.Vector;
            param.Vector = new float4(value["x"]?.Float() ?? 0f, value["y"]?.Float() ?? 0f, value["z"]?.Float() ?? 0f, value["w"]?.Float() ?? 0f);
        }
        else
        {
            param.Kind = UnityPostValueKind.Curve;
            param.Raw = value;
        }
        return param;
    }

    // the grade under every volume is the global ones the camera sees, lowest priority first. a local volume's own
    // grade is that with itself on top at full influence, how far its influence reaches is the volume's own business
    private static void Settle(UnityPackageArchive archive, UnityPostImport import)
    {
        var globals = import.Volumes.Where(v => v.Global && v.Enabled && v.SeenByCamera && v.Weight > 0f).OrderBy(v => v.Priority).ToList();
        UnityPostTable? Table(string key) => ReadTable(archive, import, key);

        import.GlobalLook = UnityPostGrade.Bake(UnityPostGrade.Settle(Layers(globals, null)), Table);
        import.GlobalBloom = UnityPostBloom.Settle(Layers(globals, null));
        import.GlobalOcclusion = UnityPostOcclusion.Settle(Layers(globals, null));
        import.GlobalScreen = UnityPostScreen.Settle(Layers(globals, null));
        foreach (var volume in import.Volumes)
        {
            if (!volume.Enabled || !volume.SeenByCamera)
                continue;
            if (volume.Global)
            {
                volume.Look = import.GlobalLook;
                volume.Bloom = import.GlobalBloom;
                volume.Occlusion = import.GlobalOcclusion;
                volume.Screen = import.GlobalScreen;
                continue;
            }
            var stack = globals.Where(g => g.Priority <= volume.Priority).Append(volume).Concat(globals.Where(g => g.Priority > volume.Priority)).ToList();
            volume.Look = UnityPostGrade.Bake(UnityPostGrade.Settle(Layers(stack, volume)), Table);
            volume.Bloom = UnityPostBloom.Settle(Layers(stack, volume));
            volume.Occlusion = UnityPostOcclusion.Settle(Layers(stack, volume));
            volume.Screen = UnityPostScreen.Settle(Layers(stack, volume));
        }
        Decide(import, globals);
        ReadMasks(archive, import);
    }

    // the global volumes the camera sees become one world look on the highest priority one that has a profile, the
    // rest fold into it. a local one comes in where its grade differs from the world's, as a box or a sphere
    private static void Decide(UnityPostImport import, List<UnityPostVolume> globals)
    {
        var world = import.GlobalLook;
        bool worldCarries = world != null && HasAnything(world) || import.GlobalBloom != null || import.GlobalOcclusion != null
            || import.GlobalScreen is { } screen && (screen.Vignette || screen.Grain || screen.Fringe || screen.Depth);
        var host = worldCarries ? globals.LastOrDefault(v => v.Effects.Count > 0) ?? globals.LastOrDefault() : null;
        foreach (var volume in import.Volumes)
        {
            volume.LeftOut = !volume.Enabled ? UnityPostLeftOut.Off
                : !volume.SeenByCamera ? UnityPostLeftOut.Unseen
                : volume.Global ? volume == host ? UnityPostLeftOut.None : worldCarries ? UnityPostLeftOut.Merged : UnityPostLeftOut.Nothing
                : !volume.Shapes.Any(s => s.Kind != UnityPostShapeKind.Mesh) ? UnityPostLeftOut.MeshShape
                : volume.Look != null && Differs(volume.Look, world) || BloomDiffers(volume, import) || OcclusionDiffers(volume, import)
                  || ScreenDiffers(volume.Screen, import.GlobalScreen)
                    ? UnityPostLeftOut.None
                : UnityPostLeftOut.Nothing;
            volume.Carry = volume.LeftOut == UnityPostLeftOut.None;
            if (volume.Carry)
                Carried.AddOrUpdate(volume.Doc, volume);
        }
    }

    public static bool Carries(UnityDocument d) => Carried.TryGetValue(d, out _);

    // a zone turning bloom or occlusion off where the world has it differs too
    public static bool BloomDiffers(UnityPostVolume volume, UnityPostImport import)
        => volume.Bloom == null ? import.GlobalBloom != null : !volume.Bloom.SameAs(import.GlobalBloom);

    public static bool OcclusionDiffers(UnityPostVolume volume, UnityPostImport import)
        => volume.Occlusion == null ? import.GlobalOcclusion != null : !volume.Occlusion.SameAs(import.GlobalOcclusion);

    public static bool ScreenDiffers(UnityPostScreen? screen, UnityPostScreen? world)
        => VignetteDiffers(screen, world) || GrainDiffers(screen, world) || FringeDiffers(screen, world) || DepthDiffers(screen, world);

    public static bool VignetteDiffers(UnityPostScreen? a, UnityPostScreen? b)
    {
        bool on = a?.Vignette == true, under = b?.Vignette == true;
        if (on != under)
            return true;
        return on && (a!.VignetteIntensity != b!.VignetteIntensity || a.VignetteSmoothness != b.VignetteSmoothness
            || a.VignetteRoundness != b.VignetteRoundness || a.VignetteRounded != b.VignetteRounded || a.VignetteCenter != b.VignetteCenter
            || a.VignetteColor != b.VignetteColor || a.VignetteMask != b.VignetteMask || a.VignetteOpacity != b.VignetteOpacity);
    }

    public static bool GrainDiffers(UnityPostScreen? a, UnityPostScreen? b)
    {
        bool on = a?.Grain == true, under = b?.Grain == true;
        return on != under || on && (a!.GrainIntensity != b!.GrainIntensity || a.GrainSize != b.GrainSize || a.GrainColored != b.GrainColored);
    }

    public static bool FringeDiffers(UnityPostScreen? a, UnityPostScreen? b)
    {
        bool on = a?.Fringe == true, under = b?.Fringe == true;
        return on != under || on && a!.FringeIntensity != b!.FringeIntensity;
    }

    public static bool DepthDiffers(UnityPostScreen? a, UnityPostScreen? b)
    {
        bool on = a?.Depth == true, under = b?.Depth == true;
        return on != under || on && (a!.FocusDistance != b!.FocusDistance || a.FocusRange != b.FocusRange || a.Falloff != b.Falloff
            || a.Amount != b.Amount || a.NearBlur != b.NearBlur || a.FarBlur != b.FarBlur);
    }

    // a vignette mask as the package reads it: its alpha, which a single channel picture can take from the mean of its
    // colours, and a red-only one has none of. written white with that alpha, so red times alpha gives the alpha back
    private static void ReadMasks(UnityPackageArchive archive, UnityPostImport import)
    {
        foreach (var key in import.Volumes.Where(v => v.Carry).Select(v => v.Screen?.VignetteMask).Where(k => k != null).Select(k => k!).Distinct())
        {
            var asset = archive.Find(key);
            if (asset?.File == null || !System.IO.File.Exists(asset.File))
                continue;
            try
            {
                var rgba = TextureVariantStore.DecodeRgba(System.IO.File.ReadAllBytes(asset.File), out int width, out int height);
                if (rgba == null)
                    continue;
                var meta = asset.Meta ?? "";
                int alphaFrom = MetaInt(meta, "alphaUsage", 1);
                bool redOnly = MetaInt(meta, "textureType", 0) == 10 && MetaInt(meta, "singleChannelComponent", 0) == 1;
                for (int i = 0; i < rgba.Length; i += 4)
                {
                    int alpha = redOnly || alphaFrom == 0 ? 255 : alphaFrom == 2 ? (rgba[i] + rgba[i + 1] + rgba[i + 2]) / 3 : rgba[i + 3];
                    rgba[i] = rgba[i + 1] = rgba[i + 2] = 255;
                    rgba[i + 3] = (byte)alpha;
                }
                import.Masks[key] = Photos.PhotoEncoder.Png(rgba, width, height);
            }
            catch (Exception ex)
            {
                Logger.Warn($"UnityWorld: vignette mask {asset.Path} did not read: {ex.Message}");
            }
        }
    }

    private static int MetaInt(string meta, string key, int fallback)
    {
        var match = System.Text.RegularExpressions.Regex.Match(meta, @"^\s*" + key + @": (-?\d+)", System.Text.RegularExpressions.RegexOptions.Multiline);
        return match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : fallback;
    }

    // pictures the profiles name that the build has to have loaded, bloom dirt
    public static IEnumerable<string> Pictures(UnityPostImport import)
        => import.Volumes.Where(v => v.Carry).Select(v => v.Bloom?.Dirt).Where(d => !string.IsNullOrEmpty(d)).Select(d => d!).Distinct();

    private static bool HasAnything(UnityPostLook look) => look.Table != null || look.ExposureEV != 0f || look.FullRange && look.Curve != UnityPostCurve.None;

    private static bool Differs(UnityPostLook look, UnityPostLook? world)
        => world == null ? HasAnything(look) : look.ExposureEV != world.ExposureEV || TableDiffers(look, world);

    // a zone with the world's own table on it would only hand the world its table back
    public static bool TableDiffers(UnityPostLook look, UnityPostLook? world)
    {
        if (look.Table == null || world?.Table == null)
            return look.Table != null;
        return !look.Table.LevelBytes(0).SequenceEqual(world.Table.LevelBytes(0));
    }

    private static IEnumerable<(UnityPostEffect, float, bool)> Layers(IEnumerable<UnityPostVolume> stack, UnityPostVolume? full)
    {
        foreach (var volume in stack)
            foreach (var effect in volume.Effects)
                yield return (effect, volume == full ? 1f : volume.Weight, volume.VolumeProfile);
    }

    // a lookup strip from a picture file: slices of n by n side by side, red across, blue picks the slice, green runs
    // bottom to top of the file. turned over here so row 0 is green 0. a picture marked sRGB reads decoded where it
    // was authored, so the table keeps decoded values
    private static UnityPostTable? ReadTable(UnityPackageArchive archive, UnityPostImport import, string key)
    {
        if (import.Tables.TryGetValue(key, out var known))
            return known;
        var asset = archive.Find(key);
        UnityPostTable? made = null;
        try
        {
            if (asset?.File != null && System.IO.File.Exists(asset.File))
                made = StripTable(System.IO.File.ReadAllBytes(asset.File), asset);
        }
        catch (Exception ex)
        {
            Logger.Warn($"UnityWorld: lookup texture {asset?.Path ?? key} did not read: {ex.Message}");
        }
        if (made == null)
            return null;
        made.Key = key;
        import.Tables[key] = made;
        return made;
    }

    private static UnityPostTable? StripTable(byte[] file, UnityPackageAsset asset)
    {
        bool half = false;
        var pixels = TextureVariantStore.DecodeRgba(file, out int width, out int height);
        if (pixels == null)
        {
            pixels = TextureVariantStore.DecodeRgbaHalf(file, out width, out height);
            half = pixels != null;
        }
        int n = height;
        if (pixels == null || n < 2 || width != n * n || !VolumeTexels.Fits(n, n, n))
        {
            Logger.Warn($"UnityWorld: lookup texture {asset.Path} is {width}x{height}, not a strip of square slices");
            return null;
        }
        bool decode = asset.Meta != null && asset.Meta.Contains("sRGBTexture: 1", StringComparison.Ordinal);
        var format = half || decode ? VolumeTexelFormat.RgbaHalf : VolumeTexelFormat.Rgba8;
        var level = new byte[(long)n * n * n * VolumeTexels.BytesPer(format)];
        for (int z = 0; z < n; z++)
        {
            for (int y = 0; y < n; y++)
            {
                int row = n - 1 - y;
                for (int x = 0; x < n; x++)
                {
                    int at = row * width + z * n + x;
                    var c = half
                        ? new colorHDR((float)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(pixels, at * 8)),
                            (float)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(pixels, at * 8 + 2)),
                            (float)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(pixels, at * 8 + 4)), 1f)
                        : new colorHDR(pixels[at * 4] / 255f, pixels[at * 4 + 1] / 255f, pixels[at * 4 + 2] / 255f, 1f);
                    if (decode)
                        c = new colorHDR(UnityPostGrade.SrgbToLinear(c.r), UnityPostGrade.SrgbToLinear(c.g), UnityPostGrade.SrgbToLinear(c.b), 1f);
                    VolumeTexels.Write(level, format, (z * n + y) * n + x, c);
                }
            }
        }
        return new UnityPostTable { Path = asset.Path, Texels = VolumeTexels.Create(n, n, n, format, level) };
    }
}
