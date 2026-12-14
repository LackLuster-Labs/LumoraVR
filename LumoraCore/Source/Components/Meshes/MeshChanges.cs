// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Phos;

namespace Lumora.Core.Components.Meshes;

public struct MeshChanges
{
    [Flags]
    public enum Part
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

    private Part parts;

    public bool this[Part part]
    {
        get => (parts & part) != 0;
        set
        {
            if (value)
                parts |= part;
            else
                parts &= ~part;
        }
    }

    public void SetAll()
    {
        parts = (Part)0xFFFF;
    }

    public void Clear()
    {
        parts = 0;
    }

    public void DropMissingChannels(PhosMesh mesh)
    {
        if (!mesh.HasNormals)
            this[Part.Normals] = false;

        if (!mesh.HasTangents)
            this[Part.Tangents] = false;

        if (!mesh.HasColors)
            this[Part.Colors] = false;

        if (!mesh.HasUV0s)
            this[Part.UV0] = false;

        if (mesh.UVChannelCount < 2)
            this[Part.UV1] = false;

        if (mesh.UVChannelCount < 3)
            this[Part.UV2] = false;

        if (mesh.UVChannelCount < 4)
            this[Part.UV3] = false;

        if (!mesh.HasBoneBindings)
            this[Part.BoneBindings] = false;
    }

    public bool Any()
    {
        return parts != 0;
    }

    public Part Parts()
    {
        return parts;
    }
}
