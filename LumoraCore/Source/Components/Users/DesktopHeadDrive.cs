// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components;

[ComponentCategory("Users")]
public class DesktopHeadDrive : UserRootPart
{
    // the wearer is on the free look key, every machine keeps the avatar's body on the root's heading while the head
    // turns on its own. the wearer writes it only when it changes -xlinka
    public readonly Sync<bool> FreeLook = new();

    private const float PositionThresholdSq = 0.0001f * 0.0001f;
    private const float RotationThreshold = 0.0000001f;

    public DesktopHeadSimulation Simulation { get; } = new();

    public DesktopViewMode Mode => Simulation.Mode;
    public float HeadYaw => Simulation.HeadYaw;
    public float HeadPitch => Simulation.HeadPitch;
    public float FaceYaw => Simulation.FaceYaw;
    public floatQ HeadRotation => Simulation.HeadRotation;
    public float Transition => Simulation.Transition;

    public static DesktopViewMode ResolveMode(UserInputState? state)
    {
        if (state == null)
            return DesktopViewMode.FirstPerson;
        if (state.FreeCamActive)
            return DesktopViewMode.FreeCam;
        if (state.ExternalCameraActive)
            return DesktopViewMode.ThirdPerson;
        return DesktopViewMode.FirstPerson;
    }

    public void Step(in DesktopHeadSimulation.Frame frame) => Simulation.Step(frame);

    private Slot? _streamCheckedFor;
    private bool _headStreamed;

    // the simulation works about world up, stand is how far gravity turned the body from it
    // streamed heads get silent writes, otherwise every frame of mouse look goes out twice, field and stream, and
    // watchers freeze the bloody stream on that field write -xlinka
    public void ApplyToHead(Slot head, in float3 localPosition, in floatQ stand)
    {
        if (head == null || head.IsDestroyed)
            return;

        if (!ReferenceEquals(_streamCheckedFor, head) || !_headStreamed)
        {
            _streamCheckedFor = head;
            _headStreamed = head.GetComponent<StreamedTransform>() is { IsDestroyed: false };
        }

        if ((localPosition - head.LocalPosition.Value).LengthSquared > PositionThresholdSq)
        {
            if (_headStreamed)
                head.LocalPosition.SetValueSilently(localPosition, change: true);
            else
                head.LocalPosition.Value = localPosition;
        }

        var parent = head.Parent;
        floatQ world = stand * Simulation.HeadRotation;
        floatQ local = parent != null && !parent.IsDestroyed ? parent.GlobalRotationToLocal(world) : world;
        floatQ current = head.LocalRotation.Value;
        float dot = floatQ.Dot(local, current);
        if (1f - (dot < 0f ? -dot : dot) > RotationThreshold)
        {
            if (_headStreamed)
                head.LocalRotation.SetValueSilently(local, change: true);
            else
                head.LocalRotation.Value = local;
        }
    }
}
