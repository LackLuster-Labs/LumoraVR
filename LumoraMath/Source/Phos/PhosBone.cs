// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Phos;

// per-vertex PhosBoneBinding indexes into the mesh's bone list, this table makes a skinned mesh self-describing as an asset - xlinka
public class PhosBone
{
    public string Name { get; set; }

    public float4x4 BindPose { get; set; }

    public PhosBone(string name)
    {
        Name = name;
        BindPose = float4x4.Identity;
    }
}
