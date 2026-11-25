// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components;

[ComponentCategory("Users/Locomotion")]
public class NoclipLocomotion : SmoothLocomotionBase
{
    protected override string StockName => "Noclip";
    public override LocomotionKind Kind => LocomotionKind.Noclip;
    public override bool CanActivate() => true;

    public float SprintMultiplier { get; set; } = 3f;

    protected override void OnActivated()
    {
        base.OnActivated();
        // noclip moves the rig directly, gravity/collision stepping would pull it back down and cancel flight
        Owner?.CharacterController?.SetSimulationEnabled(false);
        // desktop look needs mouse capture, VR uses the headset
        if (!IsVRActive())
            Owner?.InputState?.SetMouseCaptureRequested(true);
    }

    protected override void OnDeactivated()
    {
        Owner?.ResumeCharacter();
        base.OnDeactivated();
    }

    public override void OnModuleUpdate(float delta)
    {
        var userRoot = Owner?.UserRoot;
        if (Owner == null || userRoot == null)
            return;

        if (InputBlocked)
            return;

        if (MovementBlocked)
        {
            Turn.Update(LocomotionInputHelper.ReadTurnAxis(InputInterface), delta);
            return;
        }

        var rawAxis = LocomotionInputHelper.ReadMovementAxis(InputInterface);
        var axis = LocomotionInputHelper.ShapeMovement(rawAxis, MovementDeadzone, MovementExponent);
        float vertical = LocomotionInputHelper.ReadVerticalAxis(InputInterface);

        // full view direction with pitch, looking up flies up
        float3 headForward = userRoot.HeadFacingRotation * float3.Backward;
        if (headForward.LengthSquared < 1e-6f)
            headForward = float3.Backward;
        headForward = headForward.Normalized;

        // hand-follow, the move sticks hand aims the flight pitch included. strafe stays on the head either way
        float3 forward = Owner.TryGetHandMoveDirection(out var handForward) ? handForward : headForward;

        float3 up = userRoot.PersonUp;
        float3 right = float3.Cross(headForward, up);
        if (right.LengthSquared < 1e-4f)
            right = float3.Right;
        right = right.Normalized;

        // third axis along the user's up (VR right stick Y, desktop Space/C)
        float3 move = forward * axis.y + right * axis.x + up * vertical;

        if (move.LengthSquared < 1e-5f)
        {
            // turn still runs with no translation
            Turn.Update(LocomotionInputHelper.ReadTurnAxis(InputInterface), delta);
            return;
        }
        if (move.LengthSquared > 1f)
            move = move.Normalized;

        float speed = EngineSettings.NoclipSpeed;
        if (LocomotionInputHelper.ReadSprint(InputInterface))
            speed *= SprintMultiplier;
        else if (Owner.SlowWalk)
            speed *= LocomotionController.SlowWalkPace;

        // speed scales with the user
        float scaledSpeed = speed * (userRoot.GlobalScale <= 0f ? 1f : userRoot.GlobalScale);
        userRoot.Slot.GlobalPosition += move * scaledSpeed * delta;

        // turn still applies (VR right stick X, desktop yaw is mouse look)
        Turn.Update(LocomotionInputHelper.ReadTurnAxis(InputInterface), delta);
    }

    private bool IsVRActive()
    {
        var input = InputInterface ?? Engine.Current?.InputInterface;
        return input?.VR_Active == true;
    }
}
