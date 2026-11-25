// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

// yaw delta goes through the controller's head-preserving rotation -xlinka
public sealed class TurnSubmodule
{
    public enum Mode { Snap, Smooth }

    private const float DegToRad = 3.14159265f / 180f;

    public Mode TurnMode => EngineSettings.TurnMode == EngineSettings.TurnStyle.Smooth ? Mode.Smooth : Mode.Snap;
    public float SnapAngle => EngineSettings.SnapTurnAngle * DegToRad;
    public float SmoothTurnSpeed => EngineSettings.SmoothTurnSpeed * DegToRad;

    public float SnapActivateThreshold { get; set; } = 0.8f;
    public float SnapResetThreshold { get; set; } = 0.5f;
    public float SmoothDeadzone { get; set; } = 0.15f;

    private LocomotionController _controller = null!;
    private bool _snapTriggered;

    public void Activate(LocomotionController controller)
    {
        _controller = controller;
        _snapTriggered = false;
    }

    public void Deactivate()
    {
        _controller = null!;
        _snapTriggered = false;
    }

    // axisValue -1..1, positive turns right
    public void Update(float axisValue, float delta)
    {
        if (_controller == null) return;

        switch (TurnMode)
        {
            case Mode.Snap:
                UpdateSnap(axisValue);
                break;
            case Mode.Smooth:
                UpdateSmooth(axisValue, delta);
                break;
        }
    }

    private void UpdateSnap(float axisValue)
    {
        float abs = axisValue < 0 ? -axisValue : axisValue;

        if (!_snapTriggered && abs > SnapActivateThreshold)
        {
            float dir = axisValue < 0 ? -1f : 1f;
            _controller.ApplySnapTurn(-dir * SnapAngle);
            _snapTriggered = true;
        }

        if (_snapTriggered && abs < SnapResetThreshold)
            _snapTriggered = false;
    }

    private void UpdateSmooth(float axisValue, float delta)
    {
        float abs = axisValue < 0 ? -axisValue : axisValue;
        if (abs < SmoothDeadzone) return;

        float magnitude = (abs - SmoothDeadzone) / (1f - SmoothDeadzone);
        if (magnitude > 1f) magnitude = 1f;

        float dir = axisValue < 0 ? -1f : 1f;
        _controller.ApplySnapTurn(-dir * magnitude * SmoothTurnSpeed * delta);
    }
}
