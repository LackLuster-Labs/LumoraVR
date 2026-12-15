// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

// read sprite borders and texel density while the package is open and retain each sheet entry by file id - xlinka
internal sealed class UnityUiSprites
{
    // uv in our top down picture space, share = the border as parts of the region, left bottom right top. opaque = the
    // texture keeps no alpha of its own
    public sealed record Entry(Rect Uv, float4 Share, float2 Texels, float PixelsPerUnit, bool Opaque);

    private const long FirstSpriteId = 21300000;

    // brightness masks need white RGB and luminance in alpha
    // keep the converted copy under a distinct texture key - xlinka
    public const string BrightSuffix = "~bright";
    private const int BrightCap = 1024;

    private readonly Dictionary<(string Guid, long FileId), Entry> _entries = new();
    private readonly HashSet<string> _bright = new(StringComparer.OrdinalIgnoreCase);

    public bool Bright(string? guid) => guid != null && _bright.Contains(guid);

    public int Count => _entries.Count;

    public Entry? Find(UnityRef sprite)
        => sprite.Guid != null && _entries.TryGetValue((sprite.Guid, sprite.FileId), out var entry) ? entry : null;

    public static UnityUiSprites Read(UnityPackageArchive archive, IEnumerable<UnityWorldNode> nodes)
    {
        var sprites = new UnityUiSprites();
        var wanted = new HashSet<(string, long)>();
        var ownMaterial = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in nodes)
            if (node.InUi && node.Components != null)
                foreach (var d in node.Components)
                    if (UnityWorldUiControls.IsDropdown(d))
                        foreach (var option in UnityWorldDropdowns.Pictures(d))
                            wanted.Add((option.Guid!, option.FileId));
                    else if (UnityWorldUi.IsImage(d) && d["m_Sprite"]?.Ref is { Guid.Length: > 0 } sprite && sprite.Guid != UnityWorldUi.BuiltinGuid)
                    {
                        wanted.Add((sprite.Guid!, sprite.FileId));
                        if (d["m_Material"]?.Ref is { FileId: not 0 } own && !string.Equals(own.Guid, UnityWorldUi.BuiltinGuid, StringComparison.OrdinalIgnoreCase))
                            ownMaterial.Add(sprite.Guid!);
                    }
        var metas = new Dictionary<string, (UnityNode? Importer, int Width, int Height)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (guid, fileId) in wanted)
        {
            if (!metas.TryGetValue(guid, out var meta))
                metas[guid] = meta = ReadMeta(archive, guid);
            if (meta.Importer != null && meta.Width > 0 && meta.Height > 0 && Region(meta.Importer, fileId, meta.Width, meta.Height) is { } entry)
            {
                sprites._entries[(guid, fileId)] = entry;
                if (entry.Opaque && ownMaterial.Contains(guid))
                    sprites._bright.Add(guid);
            }
        }
        return sprites;
    }

    // the white copies, each texture's brightness as its alpha, stored beside the texture it was made from
    public async Task BrightenAsync(UnityPackageArchive archive, LocalDB? localDB, IDictionary<string, UnityTextureRef> textures)
    {
        if (localDB == null)
        {
            _bright.Clear();
            return;
        }
        foreach (var guid in new List<string>(_bright))
        {
            Uri? made = null;
            try
            {
                if (archive.Find(guid)?.File is { } file && textures.TryGetValue(guid, out var source))
                {
                    var bytes = await File.ReadAllBytesAsync(file).ConfigureAwait(false);
                    var rgba = CappedImageDecoder.DecodeRgba(bytes, BrightCap, out int width, out int height, out _, out _);
                    if (rgba != null && width > 0 && height > 0)
                    {
                        for (int i = 0; i < rgba.Length; i += 4)
                        {
                            byte bright = System.Math.Max(rgba[i], System.Math.Max(rgba[i + 1], rgba[i + 2]));
                            rgba[i] = rgba[i + 1] = rgba[i + 2] = 255;
                            rgba[i + 3] = bright;
                        }
                        var local = await localDB.SaveAssetAsync(Lumora.Core.Photos.PhotoEncoder.Png(rgba, width, height), ".png").ConfigureAwait(false);
                        if (!string.IsNullOrEmpty(local))
                        {
                            made = new Uri(local);
                            lock (textures)
                                textures[guid + BrightSuffix] = source with { Uri = made };
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                made = null;
            }
            if (made == null)
                _bright.Remove(guid);
        }
    }

    private static (UnityNode? Importer, int Width, int Height) ReadMeta(UnityPackageArchive archive, string guid)
    {
        var asset = archive.Find(guid);
        if (asset?.Meta is not { Length: > 0 } text || asset.File == null)
            return (null, 0, 0);
        try
        {
            var importer = UnityYaml.ParseMapping(text)["TextureImporter"];
            if (importer == null)
                return (null, 0, 0);
            // the header is near the start, a jpeg can keep its size further in
            using var stream = File.OpenRead(asset.File);
            var head = new byte[(int)System.Math.Min(stream.Length, 1 << 20)];
            stream.ReadExactly(head);
            return ImageHeader.TryProbe(head, out _, out int width, out int height) ? (importer, width, height) : (importer, 0, 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            return (null, 0, 0);
        }
    }

    // a single picture is the whole texture, a sheet names its parts by id, by name through the old id table, or in
    // order two ids apart
    private static Entry? Region(UnityNode importer, long fileId, int width, int height)
    {
        float ppu = importer["spritePixelsToUnits"]?.Float(100f) ?? 100f;
        float4 border;
        float x = 0f, y = 0f, w = width, h = height;
        if ((importer["spriteMode"]?.Int(1) ?? 1) == 2)
        {
            if (Part(importer, fileId) is not { } part)
                return null;
            var r = part["rect"];
            x = r?["x"]?.Float() ?? 0f;
            y = r?["y"]?.Float() ?? 0f;
            w = r?["width"]?.Float(width) ?? width;
            h = r?["height"]?.Float(height) ?? height;
            border = Border(part["border"]);
        }
        else
        {
            border = Border(importer["spriteBorder"]);
        }
        if (w <= 0f || h <= 0f)
            return null;
        var share = new float4(Share(border.x, w), Share(border.y, h), Share(border.z, w), Share(border.w, h));
        // the sheet counts up from the bottom row, our pictures down from the top
        var uv = new Rect(x / width, 1f - (y + h) / height, w / width, h / height);
        return new Entry(uv, share, new float2(w, h), ppu > 0f ? ppu : 100f, (importer["alphaUsage"]?.Int(1) ?? 1) == 0);
    }

    private static UnityNode? Part(UnityNode importer, long fileId)
    {
        if (importer["spriteSheet"]?["sprites"] is not UnitySeq parts || parts.Items.Count == 0)
            return null;
        foreach (var part in parts.Items)
            if (part["internalID"]?.Long() is { } id && id != 0 && id == fileId)
                return part;
        string? name = null;
        if (importer["fileIDToRecycleName"]?[fileId.ToString(System.Globalization.CultureInfo.InvariantCulture)]?.Text is { } recycled)
            name = recycled;
        else if (importer["internalIDToNameTable"] is UnitySeq table)
            foreach (var pair in table.Items)
                if (pair["first"] is { } first && first["213"]?.Long() == fileId)
                    name = pair["second"]?.Text;
        if (name != null)
            foreach (var part in parts.Items)
                if (part["name"]?.Text == name)
                    return part;
        long index = (fileId - FirstSpriteId) / 2;
        return fileId >= FirstSpriteId && (fileId - FirstSpriteId) % 2 == 0 && index < parts.Items.Count ? parts.Items[(int)index] : null;
    }

    private static float4 Border(UnityNode? b)
        => b == null ? float4.Zero : new float4(b["x"]?.Float() ?? 0f, b["y"]?.Float() ?? 0f, b["z"]?.Float() ?? 0f, b["w"]?.Float() ?? 0f);

    private static float Share(float border, float size) => System.Math.Clamp(border / size, 0f, 1f);
}
