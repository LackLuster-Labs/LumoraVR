// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Audio;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// where someones voice comes from, the head or the free camera once its flown far enough off the body. every machine
// works it out the same from the same data, host cut included -xlinka
internal sealed class VoicePresence
{
    // metres off the head times their size, back under the lower one so a camera hovering on the line doesnt flick
    public const float CameraVoiceFrom = 4f;
    public const float CameraVoiceBack = 3.5f;

    private readonly FreeCameraFeed _feed = new();
    private readonly WhisperRing _ring = new();
    private readonly FreeCameraMarker _marker = new();

    // free camera out and allowed in this world, the marker shows while this holds
    public bool CameraOut { get; private set; }
    public float3 CameraPoint { get; private set; }
    public floatQ CameraTurn { get; private set; } = floatQ.Identity;

    // the voice comes from the camera, not the head
    public bool AtCamera { get; private set; }

    public float3 Point(UserRoot root)
    {
        if (AtCamera)
            return CameraPoint;
        var head = root.HeadSlot;
        return head != null && !head.IsDestroyed ? head.GlobalPosition : root.Slot.GlobalPosition;
    }

    public void Tick(UserRoot root)
    {
        var world = root.World;
        var user = root.ActiveUser;
        if (world == null || world.IsUserspace || user == null || user.IsDestroyed || root.Slot == null)
        {
            Clear();
            return;
        }

        if (root.IsLocalUserRoot)
            SendOwn(root, user, world);

        var head = root.HeadSlot;
        if (head != null && head.IsDestroyed)
            head = null;
        if (_feed.TryRead(user, root.Slot, out var point, out var turn) && WorldCameraRules.AllowsFreeCamera(world))
        {
            CameraOut = true;
            CameraPoint = point;
            CameraTurn = turn;
            if (head == null)
            {
                AtCamera = false;
            }
            else
            {
                float away = (point - head.GlobalPosition).Length / Size(root);
                AtCamera = away > (AtCamera ? CameraVoiceBack : CameraVoiceFrom);
            }
        }
        else
        {
            CameraOut = false;
            AtCamera = false;
        }

        ShowMarks(root, user, world, head);
    }

    private static float Size(UserRoot root)
    {
        float size = System.MathF.Abs(root.Slot.GlobalScale.x);
        return float.IsFinite(size) && size >= 0.01f ? size : 1f;
    }

    // ring on the floor under the voice. at the camera that floor sits as far under the lens as their floor is under
    // their head. nobody sees their own marker, they are the camera -xlinka
    private void ShowMarks(UserRoot root, User user, World world, Slot? head)
    {
        if (head != null && user.ActiveVoiceMode == VoiceMode.Whisper)
        {
            var eyes = head.GlobalPosition;
            float drop = eyes.y - root.Slot.GlobalPosition.y;
            var over = AtCamera ? CameraPoint : eyes;
            _ring.Show(root.Slot, new float3(over.x, over.y - drop, over.z));
        }
        else
        {
            _ring.Hide();
        }

        if (CameraOut && !root.IsLocalUserRoot)
            _marker.Show(root, user, CameraPoint, AtCamera, world.Time.TotalTime);
        else
            _marker.Hide();
    }

    // the camera only counts in the world on screen, and never while the world says no
    private void SendOwn(UserRoot root, User user, World world)
    {
        var engine = Engine.Current;
        var input = engine?.InputInterface;
        bool flying = input != null && !input.IsVRActive && input.DesktopFreeCamera && input.DesktopCameraPoseValid
                      && ReferenceEquals(engine!.WorldManager?.FocusedWorld, world)
                      && WorldCameraRules.AllowsFreeCamera(world);
        _feed.Send(user, root.Slot, flying, flying ? input!.DesktopCameraPosition : float3.Zero,
            flying ? input!.DesktopCameraRotation : floatQ.Identity);
    }

    public void Clear()
    {
        CameraOut = false;
        AtCamera = false;
        _ring.Hide();
        _marker.Hide();
    }
}
