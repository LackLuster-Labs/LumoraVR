// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Transforms")]
public class Rotator : Component
{
    // parent space
    public readonly Sync<float3> Axis;

    // degrees per second, negative spins the other way
    public readonly Sync<float> Speed;

    public readonly Sync<floatQ> BaseRotation;

    // defaults to this slot's local rotation
    public readonly FieldDrive<floatQ> Rotation;

    public Rotator()
    {
        Axis = new Sync<float3>(this, float3.Up);
        Speed = new Sync<float>(this, 45f);
        BaseRotation = new Sync<floatQ>(this, floatQ.Identity);
        Rotation = new FieldDrive<floatQ>(this) { LocalValueOnly = true };
    }

    public override void OnAttach()
    {
        base.OnAttach();
        // spin from the current rotation so attaching never snaps to identity
        BaseRotation.Value = Slot.LocalRotation.Value;
    }

    public override void OnStart()
    {
        base.OnStart();
        // the maker wires the default and it replicates, see PlaceAtUser - xlinka
        if (IsMintedHere && Rotation.ShouldApplyDefault)
            Rotation.DriveTarget(Slot.LocalRotation);
    }

    public override void OnUpdate(float delta)
    {
        if (!Rotation.IsLinkValid)
            return;

        var axis = Axis.Value;
        if (axis.LengthSquared < 1e-8f)
            return;

        // wrap before converting, the raw product outgrows float precision within a day of wall clock and the spin visibly steps
        double degrees = UtilityClock.Seconds(World) * Speed.Value % 360.0;
        float radians = (float)(degrees * System.Math.PI / 180.0);
        Rotation.SetValue(BaseRotation.Value * floatQ.AxisAngle(axis, radians));
    }
}
