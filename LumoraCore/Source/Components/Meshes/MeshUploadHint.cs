// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Phos;

namespace Lumora.Core.Components.Meshes;

public struct MeshUploadHint
{
    [Flags]
    public enum Flag
    {
        Geometry = 1 << 0,

        Normals = 1 << 1,

        Tangents = 1 << 2,

        Colors = 1 << 3,

        UV0 = 1 << 4,

        UV1 = 1 << 5,

        UV2 = 1 << 6,

        UV3 = 1 << 7,

        BoneBindings = 1 << 8,

        Dynamic = 1 << 9,

        Readable = 1 << 10,

        // positions move every frame like a soft body so hashing for a shared copy gains nothing
        // outside SetAll only explicit meshes set it
        Deforming = 1 << 16
    }

    private Flag flags;

    public bool this[Flag flag]
    {
        get => (flags & flag) != 0;
        set
        {
            if (value)
                flags |= flag;
            else
                flags &= ~flag;
        }
    }

    public void SetAll()
    {
        flags = (Flag)0xFFFF;
    }

    public void Clear()
    {
        flags = 0;
    }

    public void ResetUnusedChannels(PhosMesh mesh)
    {
        if (!mesh.HasNormals)
            this[Flag.Normals] = false;

        if (!mesh.HasTangents)
            this[Flag.Tangents] = false;

        if (!mesh.HasColors)
            this[Flag.Colors] = false;

        if (!mesh.HasUV0s)
            this[Flag.UV0] = false;

        if (mesh.UVChannelCount < 2)
            this[Flag.UV1] = false;

        if (mesh.UVChannelCount < 3)
            this[Flag.UV2] = false;

        if (mesh.UVChannelCount < 4)
            this[Flag.UV3] = false;

        if (!mesh.HasBoneBindings)
            this[Flag.BoneBindings] = false;
    }

    public bool HasAnyFlag()
    {
        return flags != 0;
    }

    public Flag GetFlags()
    {
        return flags;
    }
}
