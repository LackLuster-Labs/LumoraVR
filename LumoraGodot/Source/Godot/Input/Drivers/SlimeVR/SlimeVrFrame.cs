// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Source.Godot.Input.Drivers;

internal sealed class SlimeVrFrame
{
    public const long TimeoutMilliseconds = 1000;

    // a head turn arriving within this of the last one is a stream to follow, a lone one is an alignment to take
    // at once
    public const long TurnStreamMilliseconds = 300;

    public struct Pose
    {
        public float3 Position;
        public floatQ Rotation;
        public long PositionAt;
        public long RotationAt;
        public bool HasPosition;
        public bool HasRotation;

        public readonly bool Live(long now) => HasPosition && HasRotation
            && Fresh(PositionAt, now) && Fresh(RotationAt, now);

        public readonly bool PositionLive(long now) => HasPosition && Fresh(PositionAt, now);
    }

    // trackers 0 to 7, then the sender's own head
    public readonly Pose[] Poses = new Pose[SlimeVrProtocol.Head + 1];

    // counts head turns so the reader sees each one once, the gap says whether it came in a stream
    public int HeadTurns;
    public long HeadTurnGap = long.MaxValue;

    public ref Pose Head => ref Poses[SlimeVrProtocol.Head];

    public bool Receive(string address, ReadOnlySpan<float> values, long now)
    {
        if (values.Length != 3 || !SlimeVrProtocol.TryAddress(address, out int index, out bool rotation))
            return false;
        var value = new float3(values[0], values[1], values[2]);
        if (!SlimeVrProtocol.Finite(value))
            return false;
        ref var pose = ref Poses[index];
        if (rotation)
        {
            if (index == SlimeVrProtocol.Head)
            {
                HeadTurnGap = pose.HasRotation && now >= pose.RotationAt ? now - pose.RotationAt : long.MaxValue;
                HeadTurns++;
            }
            pose.Rotation = SlimeVrProtocol.Rotation(value);
            pose.RotationAt = now;
            pose.HasRotation = true;
        }
        else
        {
            pose.Position = SlimeVrProtocol.Position(value);
            pose.PositionAt = now;
            pose.HasPosition = true;
        }
        return true;
    }

    public void CopyTo(SlimeVrFrame other)
    {
        Array.Copy(Poses, other.Poses, Poses.Length);
        other.HeadTurns = HeadTurns;
        other.HeadTurnGap = HeadTurnGap;
    }

    public void Clear()
    {
        Array.Clear(Poses);
        HeadTurns = 0;
        HeadTurnGap = long.MaxValue;
    }

    private static bool Fresh(long stamp, long now) => now >= stamp && now - stamp <= TimeoutMilliseconds;
}
