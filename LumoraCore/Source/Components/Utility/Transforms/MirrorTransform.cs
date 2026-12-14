// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Transforms")]
public class MirrorTransform : Component
{
    public readonly SyncRef<Slot> Source;

    public readonly SyncRef<Slot> MirrorPlane;

    // a point on the plane, plane slot's space
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> PlaneOffset;

    // plane slot's space
    public readonly Sync<float3> PlaneNormal;

    public readonly Sync<bool> MirrorPosition;

    public readonly Sync<bool> MirrorRotation;

    protected readonly FieldDrive<float3> _position;

    protected readonly FieldDrive<floatQ> _rotation;

    public MirrorTransform()
    {
        Source = new SyncRef<Slot>(this);
        MirrorPlane = new SyncRef<Slot>(this);
        PlaneOffset = new Sync<float3>(this, float3.Zero);
        PlaneNormal = new Sync<float3>(this, float3.Forward);
        MirrorPosition = new Sync<bool>(this, true);
        MirrorRotation = new Sync<bool>(this, true);
        _position = new FieldDrive<float3>(this) { LocalValueOnly = true };
        _rotation = new FieldDrive<floatQ>(this) { LocalValueOnly = true };
    }

    public float3 PlanePoint
    {
        get
        {
            var plane = MirrorPlane.Target;
            return plane != null && !plane.IsDestroyed
                ? plane.LocalPointToGlobal(PlaneOffset.Value)
                : PlaneOffset.Value;
        }
    }

    public float3 PlaneDirection
    {
        get
        {
            var plane = MirrorPlane.Target;
            var normal = plane != null && !plane.IsDestroyed
                ? plane.LocalDirectionToGlobal(PlaneNormal.Value)
                : PlaneNormal.Value;
            return normal.LengthSquared > 0f ? normal.Normalized : float3.Forward;
        }
    }

    public override void OnStart()
    {
        base.OnStart();
        ApplyChannels();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        ApplyChannels();
    }

    private void ApplyChannels()
    {
        var slot = Slot;
        if (slot == null || slot.IsDestroyed)
            return;

        if (MirrorPosition.Value)
        {
            if (!ReferenceEquals(_position.Target, slot.LocalPosition))
                _position.DriveTarget(slot.LocalPosition);
        }
        else if (_position.HasTarget)
        {
            _position.ReleaseLink();
        }

        if (MirrorRotation.Value)
        {
            if (!ReferenceEquals(_rotation.Target, slot.LocalRotation))
                _rotation.DriveTarget(slot.LocalRotation);
        }
        else if (_rotation.HasTarget)
        {
            _rotation.ReleaseLink();
        }
    }

    public override void OnUpdate(float delta)
    {
        var source = Source.Target;
        var slot = Slot;
        if (source == null || source.IsDestroyed || slot == null)
            return;

        var normal = PlaneDirection;
        var parent = slot.Parent;

        if (_position.IsLinkValid)
        {
            var reflected = ReflectPoint(source.GlobalPosition, normal, PlanePoint);
            _position.SetValue(parent != null ? parent.GlobalPointToLocal(reflected) : reflected);
        }

        if (_rotation.IsLinkValid)
        {
            var reflected = ReflectRotation(source.GlobalRotation, normal);
            _rotation.SetValue(parent != null ? parent.GlobalRotationToLocal(reflected) : reflected);
        }
    }

    public static float3 ReflectPoint(float3 point, float3 normal, float3 planePoint)
        => point - normal * (2f * float3.Dot(point - planePoint, normal));

    // mirrored rotation, keep w, reflect the vector part and negate it. reflected forward + up needs a look rotation
    // and ours returns the bloody inverse -xlinka
    public static floatQ ReflectRotation(floatQ rotation, float3 normal)
    {
        var vector = new float3(rotation.x, rotation.y, rotation.z);
        var mirrored = normal * (2f * float3.Dot(vector, normal)) - vector;
        return new floatQ(mirrored.x, mirrored.y, mirrored.z, rotation.w);
    }
}
