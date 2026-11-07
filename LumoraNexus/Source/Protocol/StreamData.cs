// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Math;

namespace Lumora.Nexus.Protocol;

public enum StreamType : int
{
    HeadTransform = 0,
    LeftHandTransform = 1,
    RightHandTransform = 2,
    Audio = 3,
    EyeTracking = 4,
    FaceTracking = 5
}

public struct TransformStreamData
{
    public float3 Position;
    public floatQ Rotation;
    public float3 Scale;

    public byte[] Encode()
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        writer.Write(Position.x);
        writer.Write(Position.y);
        writer.Write(Position.z);

        writer.Write(Rotation.x);
        writer.Write(Rotation.y);
        writer.Write(Rotation.z);
        writer.Write(Rotation.w);

        writer.Write(Scale.x);
        writer.Write(Scale.y);
        writer.Write(Scale.z);

        return ms.ToArray();
    }

    public static TransformStreamData Decode(byte[] data)
    {
        using var ms = new MemoryStream(data);
        using var reader = new BinaryReader(ms);

        return new TransformStreamData
        {
            Position = new float3(
                reader.ReadSingle(),
                reader.ReadSingle(),
                reader.ReadSingle()
            ),
            Rotation = new floatQ(
                reader.ReadSingle(),
                reader.ReadSingle(),
                reader.ReadSingle(),
                reader.ReadSingle()
            ),
            Scale = new float3(
                reader.ReadSingle(),
                reader.ReadSingle(),
                reader.ReadSingle()
            )
        };
    }
}

