// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Transforms")]
public class ScaleWithUser : Component
{
    public readonly Sync<FacingUserMode> Mode;

    // only used in SpecificUser mode
    public readonly SyncRef<User> User;

    // scale at user scale 1
    public readonly Sync<float3> BaseScale;

    // defaults to this slot's local scale
    public readonly FieldDrive<float3> Scale;

    private readonly NearestUserTracker _nearest = new();

    public ScaleWithUser()
    {
        Mode = new Sync<FacingUserMode>(this, FacingUserMode.LocalUser);
        User = new SyncRef<User>(this);
        BaseScale = new Sync<float3>(this, float3.One);
        Scale = new FieldDrive<float3>(this) { LocalValueOnly = true };
    }

    public override void OnAttach()
    {
        base.OnAttach();
        // take the current scale so attaching never resizes anything
        BaseScale.Value = Slot.LocalScale.Value;
    }

    public override void OnStart()
    {
        base.OnStart();
        // the maker wires the default and it replicates, see PlaceAtUser - xlinka
        if (IsMintedHere && Scale.ShouldApplyDefault)
            Scale.DriveTarget(Slot.LocalScale);
    }

    public override void OnUpdate(float delta)
    {
        if (!Scale.IsLinkValid)
            return;

        var from = Slot!.GlobalPosition;
        var root = _nearest.Resolve(World, in from, delta, Mode.Value, User.Target);
        if (root == null)
            return;

        Scale.SetValue(BaseScale.Value * root.GlobalScale);
    }
}
