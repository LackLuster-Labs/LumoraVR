// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Godot;
using Lumora.Core;
using Lumora.Core.Math;

namespace Lumora.Godot.Hooks;

// bones are posed from the slots and never the nodes, so a view override for every view would move the rigid parts
// under its slot and leave the skin behind. this is the bone with the overridden poses in place of the slots own - xlinka
internal static class DrawnBones
{
    internal readonly record struct Local(float3 Position, floatQ Rotation, float3 Scale)
    {
        public float4x4 Matrix => float4x4.TRS(Position, Rotation, Scale);
    }

    private static Local Of(Slot slot, Func<Slot, Local?> overridden, ref bool any)
    {
        if (overridden(slot) is { } drawn)
        {
            any = true;
            return drawn;
        }
        return new Local(slot.LocalPosition.Value, slot.LocalRotation.Value, slot.LocalScale.Value);
    }

    // false when no slot between the two is overridden, the slot poses are enough then
    internal static bool TryRelative(Slot frame, Slot bone, Func<Slot, Local?> overridden,
        out Vector3 position, out Quaternion rotation, out Vector3 scale)
    {
        position = default;
        rotation = Quaternion.Identity;
        scale = Vector3.One;
        bool any = false;
        if (ReferenceEquals(bone.Parent, frame))
        {
            var local = Of(bone, overridden, ref any);
            if (!any)
                return false;
            position = new Vector3(local.Position.x, local.Position.y, local.Position.z);
            rotation = ToGodot(local.Rotation);
            scale = new Vector3(local.Scale.x, local.Scale.y, local.Scale.z);
            return true;
        }

        var meet = frame;
        while (meet != null && !ReferenceEquals(meet, bone) && !bone.IsDescendantOf(meet))
            meet = meet.Parent;
        if (meet == null)
            return false;
        Down(meet, bone, overridden, ref any, out var toBone, out var boneTurn);
        Down(meet, frame, overridden, ref any, out var toFrame, out var frameTurn);
        if (!any)
            return false;
        Split(ReferenceEquals(meet, frame) ? toBone : toFrame.Inverse * toBone, frameTurn.Inverse * boneTurn,
            out position, out rotation, out scale);
        return true;
    }

    private static void Down(Slot top, Slot slot, Func<Slot, Local?> overridden, ref bool any, out float4x4 matrix, out floatQ turn)
    {
        matrix = float4x4.Identity;
        turn = floatQ.Identity;
        for (var at = slot; at != null && !ReferenceEquals(at, top); at = at.Parent)
        {
            var local = Of(at, overridden, ref any);
            matrix = local.Matrix * matrix;
            turn = local.Rotation * turn;
        }
    }

    // a collapsed axis leaves no rotation to recover from the matrix so the slots quaternion chain gives it and the
    // column lengths keep the collapse -xlinka
    internal static void Split(in float4x4 m, in floatQ turn, out Vector3 position, out Quaternion rotation, out Vector3 scale)
    {
        position = new Vector3(m.c3.x, m.c3.y, m.c3.z);
        var basis = new Basis(
            new Vector3(m.c0.x, m.c0.y, m.c0.z),
            new Vector3(m.c1.x, m.c1.y, m.c1.z),
            new Vector3(m.c2.x, m.c2.y, m.c2.z));

        float l0 = basis.Column0.Length(), l1 = basis.Column1.Length(), l2 = basis.Column2.Length();
        float det = basis.Determinant();
        if (l0 > 1e-6f && l1 > 1e-6f && l2 > 1e-6f && float.IsFinite(det) && Mathf.Abs(det) > 1e-6f * l0 * l1 * l2)
        {
            rotation = basis.GetRotationQuaternion().Normalized();
            scale = basis.Scale;
        }
        else
        {
            rotation = ToGodot(turn);
            scale = new Vector3(l0, l1, l2);
        }
    }

    internal static Quaternion ToGodot(floatQ q)
    {
        float lengthSquared = q.LengthSquared;
        if (!(lengthSquared > 1e-12f))
            return Quaternion.Identity;
        float inv = 1f / Mathf.Sqrt(lengthSquared);
        return new Quaternion(q.x * inv, q.y * inv, q.z * inv, q.w * inv);
    }
}
