// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

// a lookup table a profile names, read raw with no mips: red across, green up y, blue the slices, texel i at i/(n-1).
// picture strips store green bottom to top, theyre turned over on the way in
internal sealed class UnityPostTable
{
    public string Key = "";
    public string Path = "";
    public VolumeTexels Texels = null!;
}
