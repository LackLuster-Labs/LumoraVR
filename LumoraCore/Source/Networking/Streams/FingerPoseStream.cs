// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Networking.Streams;

// flags identify tracked hands and metacarpals then each joint uses X/Y/Z bytes at 1/256 turn
// quantise against the decoded parent so rounding error does not accumulate down fingers - xlinka
public class FingerPoseStream : FloatQArrayValueStream
{
    private const byte LeftBit = 1;
    private const byte RightBit = 2;
    private const byte MetacarpalBit = 4;
    // a count this does not know goes as the plain array behind this flag
    private const byte PlainFlag = 0x80;

    private const float Step = MathF.PI * 2f / 256f;

    // owner only, set before each send. which hands are live and whether their metacarpals are
    public bool LeftTracked { get; set; }
    public bool RightTracked { get; set; }
    public bool Metacarpals { get; set; }

    public override void Encode(BinaryWriter writer)
    {
        int count = _count.Value;
        if (count != HandPoseHelper.NodesPerHand * 2 || _values.Length != count)
        {
            writer.Write(PlainFlag);
            base.Encode(writer);
            return;
        }
        byte flags = (byte)((LeftTracked ? LeftBit : 0) | (RightTracked ? RightBit : 0) | (Metacarpals ? MetacarpalBit : 0));
        writer.Write(flags);
        if (LeftTracked)
            WriteHand(writer, _values, 0, Metacarpals);
        if (RightTracked)
            WriteHand(writer, _values, HandPoseHelper.NodesPerHand, Metacarpals);
    }

    public override void Decode(BinaryReader reader, StreamMessage message)
    {
        byte flags = reader.ReadByte();
        if (flags == PlainFlag)
        {
            base.Decode(reader, message);
            return;
        }
        int count = _count.Value;
        if (count != HandPoseHelper.NodesPerHand * 2)
            return;
        var sample = TakeSample(count);
        Array.Fill(sample, floatQ.Identity);
        bool metacarpals = (flags & MetacarpalBit) != 0;
        if ((flags & LeftBit) != 0)
            ReadHand(reader, sample, 0, metacarpals);
        if ((flags & RightBit) != 0)
            ReadHand(reader, sample, HandPoseHelper.NodesPerHand, metacarpals);
        Publish(sample, message);
    }

    private static void WriteHand(BinaryWriter writer, floatQ[] values, int start, bool metacarpals)
    {
        foreach (var finger in HandPoseHelper.Fingers)
        {
            var parent = floatQ.Identity;
            for (var segment = FingerSegmentType.Metacarpal; segment <= FingerSegmentType.Tip; segment++)
            {
                if (!finger.IsValidFinger(segment) || Skipped(finger, segment, metacarpals))
                    continue;
                int index = start + HandPoseHelper.IndexOf(finger, segment);
                var local = parent.Inverse * values[index];
                Angles(local, out float curl, out float splay, out float twist);
                byte x = ToByte(curl), y = ToByte(splay), z = ToByte(twist);
                writer.Write(x);
                writer.Write(y);
                writer.Write(z);
                parent = (parent * Compose(x, y, z)).Normalized;
            }
        }
    }

    private static void ReadHand(BinaryReader reader, floatQ[] sample, int start, bool metacarpals)
    {
        foreach (var finger in HandPoseHelper.Fingers)
        {
            var parent = floatQ.Identity;
            for (var segment = FingerSegmentType.Metacarpal; segment <= FingerSegmentType.Tip; segment++)
            {
                if (!finger.IsValidFinger(segment) || Skipped(finger, segment, metacarpals))
                    continue;
                byte x = reader.ReadByte(), y = reader.ReadByte(), z = reader.ReadByte();
                parent = (parent * Compose(x, y, z)).Normalized;
                sample[start + HandPoseHelper.IndexOf(finger, segment)] = parent;
            }
        }
    }

    // readers leave out a finger metacarpal that isnt tracked, the thumbs is always there
    private static bool Skipped(FingerType finger, FingerSegmentType segment, bool metacarpals)
        => segment == FingerSegmentType.Metacarpal && finger != FingerType.Thumb && !metacarpals;

    // q = turn about X, then that frame's Y, then its Z
    private static void Angles(floatQ q, out float x, out float y, out float z)
    {
        var right = q * float3.Right;
        var up = q * float3.Up;
        var forward = q * float3.Forward;
        y = MathF.Asin(System.Math.Clamp(forward.x, -1f, 1f));
        x = MathF.Atan2(-forward.y, forward.z);
        z = MathF.Atan2(-up.x, right.x);
    }

    private static floatQ Compose(byte x, byte y, byte z)
        => floatQ.AxisAngle(float3.Right, (sbyte)x * Step) * floatQ.AxisAngle(float3.Up, (sbyte)y * Step) * floatQ.AxisAngle(float3.Forward, (sbyte)z * Step);

    private static byte ToByte(float angle)
    {
        if (!float.IsFinite(angle))
            return 0;
        return (byte)((int)MathF.Round(angle / Step) & 0xFF);
    }
}
