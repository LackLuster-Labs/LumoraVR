// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Unity;

// everything post processing a world package carries, read once before the build. CameraMask = the layers the view
// camera takes volumes from, null when the package names no such camera
internal sealed class UnityPostImport
{
    public long? CameraMask;
    public string? CameraName;
    public readonly List<UnityPostVolume> Volumes = new();
    public readonly Dictionary<string, UnityPostTable> Tables = new(StringComparer.OrdinalIgnoreCase);
    public UnityPostLook? GlobalLook;
    public UnityPostBloom? GlobalBloom;
    public UnityPostOcclusion? GlobalOcclusion;
    public UnityPostScreen? GlobalScreen;

    // one stored table per address, shared by everything that grades with it
    public readonly Dictionary<Uri, StoredVolumeTexture> Stored = new();

    // vignette masks by picture key: made from the package's picture, then where they were stored, then the provider
    public readonly Dictionary<string, byte[]> Masks = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, Uri> MaskUris = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, ImageProvider> MaskPictures = new(StringComparer.OrdinalIgnoreCase);
}
