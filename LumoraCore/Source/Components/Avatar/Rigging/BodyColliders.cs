// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Core.Physics;

namespace Lumora.Core.Components.Avatar;

// the hitboxes on a body's bones, for grabbing and pointing. fitted again on every equip, so anything a person changed
// on one, its size, its type, its switch, has to survive that
internal static class BodyColliders
{
    private const string SlotName = "BodyCollider";
    // a save from before BodyColliderFit only counts as changed inside this range, anything further off is a bad old fit
    private const float WildestChange = 6f;

    private readonly record struct Shape(float Radius, float Height, float3 Position, floatQ Rotation);

    // radius in metres. false when it could not be made yet. without makeMissing a collider somebody deleted stays gone
    public static bool FitSphere(Slot? bone, float radius, bool makeMissing)
    {
        if (bone == null || bone.IsDestroyed)
            return true;
        Fit(bone, new Shape(radius / ScaleOf(bone), 0f, float3.Zero, floatQ.Identity), capsule: false, makeMissing);
        return true;
    }

    // on the first bone, its length running to the second. thickness = radius per length
    public static bool FitCapsule(Slot? from, Slot? to, float thickness, bool makeMissing)
    {
        if (from == null || from.IsDestroyed || to == null || to.IsDestroyed)
            return true;
        float3 start = from.GlobalPosition, end = to.GlobalPosition;
        float length = (end - start).Length;
        if (length < 1e-4f)
            return false;
        // in the bone's own units, physics multiplies its scale back in
        float scale = ScaleOf(from);
        Fit(from, new Shape(System.Math.Clamp(length * thickness, 0.02f, 0.12f) / scale, length / scale,
            from.GlobalPointToLocal((start + end) * 0.5f),
            from.GlobalRotationToLocal(TurnUpTo((end - start) / length))), capsule: true, makeMissing);
        return true;
    }

    private static float ScaleOf(Slot bone)
    {
        float scale = MathF.Abs(bone.GlobalScale.x);
        return scale < 1e-4f ? 1f : scale;
    }

    private static void Fit(Slot bone, in Shape shape, bool capsule, bool makeMissing)
    {
        Slot? slot = null;
        List<Slot>? extra = null;
        foreach (var child in bone.Children)
        {
            if (child.SlotName.Value != SlotName)
                continue;
            if (slot == null)
                slot = child;
            else if (child.GetComponent<BodyColliderFit>() is { } own && Matches(child, own))
                (extra ??= new List<Slot>()).Add(child);
        }
        if (extra != null)
        {
            foreach (var second in extra)
            {
                if (MayWrite(second))
                    second.Destroy();
            }
        }

        if (slot == null)
        {
            if (!makeMissing)
                return;
            slot = bone.AddSlot(SlotName);
            // trigger, so only rays find it. a solid one on a worn body pushes the wearer around
            if (capsule)
                slot.AttachComponent<CapsuleCollider>().Type.Value = ColliderType.Trigger;
            else
                slot.AttachComponent<SphereCollider>().Type.Value = ColliderType.Trigger;
            Write(slot, slot.AttachComponent<BodyColliderFit>(), shape);
            return;
        }

        // another shape in its place was put there by a person
        if (!MayWrite(slot) || (capsule ? slot.GetComponent<CapsuleCollider>() == null : slot.GetComponent<SphereCollider>() == null))
            return;
        if (slot.GetComponent<BodyColliderFit>() is { } fit)
        {
            if (Matches(slot, fit))
                Write(slot, fit, shape);
            return;
        }
        fit = slot.AttachComponent<BodyColliderFit>();
        if (ChangedByHand(slot, shape))
            Note(fit, shape);
        else
            Write(slot, fit, shape);
    }

    private static Shape ShapeOf(Slot slot)
    {
        float radius = 0f, height = 0f;
        if (slot.GetComponent<CapsuleCollider>() is { } capsule)
            (radius, height) = (capsule.Radius.Value, capsule.Height.Value);
        else if (slot.GetComponent<SphereCollider>() is { } sphere)
            radius = sphere.Radius.Value;
        return new Shape(radius, height, slot.LocalPosition.Value, slot.LocalRotation.Value);
    }

    private static bool Matches(Slot slot, BodyColliderFit fit)
    {
        var now = ShapeOf(slot);
        float reach = MathF.Max(fit.Height.Value, fit.Radius.Value);
        return Near(now.Radius, fit.Radius.Value, 1e-3f) && Near(now.Height, fit.Height.Value, 1e-3f)
            && (now.Position - fit.Position.Value).Length <= reach * 1e-3f
            && MathF.Abs(floatQ.Dot(now.Rotation, fit.Rotation.Value)) > 0.99999f
            && (slot.LocalScale.Value - float3.One).Length < 1e-3f;
    }

    private static bool ChangedByHand(Slot slot, in Shape shape)
    {
        var now = ShapeOf(slot);
        if (Wild(now.Radius, shape.Radius) || shape.Height > 0f && Wild(now.Height, shape.Height))
            return false;
        return !Near(now.Radius, shape.Radius, 0.02f) || !Near(now.Height, shape.Height, 0.02f)
            || (now.Position - shape.Position).Length > MathF.Max(shape.Height, shape.Radius) * 0.02f
            || (slot.LocalScale.Value - float3.One).Length > 1e-3f;
    }

    private static bool Near(float a, float b, float share) => MathF.Abs(a - b) <= MathF.Max(MathF.Abs(b), 1e-6f) * share;

    private static bool Wild(float now, float fitted) => !(now > fitted / WildestChange && now < fitted * WildestChange);

    private static void Write(Slot slot, BodyColliderFit fit, in Shape shape)
    {
        slot.LocalPosition.Value = shape.Position;
        slot.LocalRotation.Value = shape.Rotation;
        if (slot.GetComponent<CapsuleCollider>() is { } capsule)
        {
            capsule.Radius.Value = shape.Radius;
            capsule.Height.Value = shape.Height;
        }
        else if (slot.GetComponent<SphereCollider>() is { } sphere)
        {
            sphere.Radius.Value = shape.Radius;
        }
        Note(fit, shape);
    }

    private static void Note(BodyColliderFit fit, in Shape shape)
    {
        fit.Radius.Value = shape.Radius;
        fit.Height.Value = shape.Height;
        fit.Position.Value = shape.Position;
        fit.Rotation.Value = shape.Rotation;
    }

    private static bool MayWrite(Slot slot) => slot.World == null || slot.HostSetsUp || slot.IsMintedHere;

    private static floatQ TurnUpTo(float3 to)
    {
        float along = float3.Dot(float3.Up, to);
        if (along >= 0.99999f)
            return floatQ.Identity;
        if (along <= -0.99999f)
            return floatQ.AxisAngle(float3.Right, MathF.PI);
        return floatQ.AxisAngleRad(float3.Cross(float3.Up, to).Normalized, MathF.Acos(System.Math.Clamp(along, -1f, 1f)));
    }
}
