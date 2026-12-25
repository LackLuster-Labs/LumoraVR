// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace Lumora.Core.Assets.Interop;

// retain the slice strip for colour grading and create StoredVolumeTexture only when referenced - xlinka
public static partial class PackageObjectImporter
{
    private const string VolumeKey = "volume:";

    private sealed class VolumeTwin
    {
        public Uri File = null!;
        public StoredVolumeTexture? Made;
    }

    private static readonly ConditionalWeakTable<ImageProvider, VolumeTwin> VolumeTwins = new();

    // asset converters run in parallel, locking the map is on them
    private static async Task KeepVolumeFileAsync(byte[] payload, string signature, LocalDB db, Dictionary<string, Uri> map)
    {
        if (!PackageRawBitmap.IsVolumeBitmap(payload))
            return;
        if (!PackageRawBitmap.TryReadVolume(payload, out var texels, out bool srgb, out var problem) || texels == null)
        {
            Logging.Logger.Warn($"Package import: a volume bitmap stays a strip only: {problem}");
            return;
        }
        var bytes = await Task.Run(() => VolumeTextureFile.Encode(texels, srgb)).ConfigureAwait(false);
        var address = await db.SaveAssetAsync(bytes, VolumeTextureFile.Extension, writeIndex: false).ConfigureAwait(false);
        if (string.IsNullOrEmpty(address))
            return;
        lock (map)
            map[VolumeKey + signature] = new Uri(address);
    }

    private static void RememberVolumeTwin(Component component, string packageType, Dictionary<string, Uri> assetUrls)
    {
        if (packageType != "StaticTexture3D" || component is not ImageProvider strip)
            return;
        // lookups read texels by position and compression stretches the strip to whole 4x4 blocks (1089x33 to 1092x36)
        // so the slices stop lining up. mips just smear neighbouring slices together
        strip.AllowCompression.Value = false;
        strip.GenerateMipmaps.Value = false;
        if (strip.URL.Value is not { } url)
            return;
        foreach (var (key, value) in assetUrls)
        {
            if (value == url && !key.StartsWith(VolumeKey, StringComparison.Ordinal)
                && assetUrls.TryGetValue(VolumeKey + key, out var volume))
            {
                VolumeTwins.AddOrUpdate(strip, new VolumeTwin { File = volume });
                return;
            }
        }
    }

    // the strip, unless the caller wants a volume texture and the strip has a file for one
    // world thread, same as the refs and script nodes
    internal static IWorldElement VolumeTwinFor(IWorldElement target, Type wanted)
    {
        if (target is not ImageProvider strip || wanted.IsInstanceOfType(strip) || !wanted.IsAssignableFrom(typeof(StoredVolumeTexture))
            || !VolumeTwins.TryGetValue(strip, out var twin) || strip.IsDestroyed)
            return target;
        if (twin.Made == null || twin.Made.IsDestroyed)
        {
            twin.Made = strip.Slot.AttachComponent<StoredVolumeTexture>();
            twin.Made.URL.Value = twin.File;
        }
        return twin.Made;
    }
}
