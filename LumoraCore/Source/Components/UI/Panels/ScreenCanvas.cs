// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// position per-view canvases with local drives so view-specific layout never replicates - xlinka
[ComponentCategory("UI")]
public sealed class ScreenCanvas : Component
{
    // per metre of user scale, well past the near clip and in front of anything a beam could want
    private const float ScreenDistance = 0.1f;
    // the headset panel rides the head like a dash panel does, only catching up once the head turns or walks far
    // enough, then easing back in front
    private const float PanelDistance = 0.8f;
    private const float PanelDrop = 0.1f;
    private const float PanelWidth = 0.7f;
    private const float PanelHeight = 0.45f;
    private const float FollowAngle = 50f;
    private const float FollowDistance = 0.5f;
    private const float SettleAngle = 4f;
    private const float SettleDistance = 0.05f;
    private const float FollowSpeed = 4f;
    // window height a pixel canvas lays out for before the window reports, and in a headset
    private const float NominalPixelsHigh = 1080f;

    public readonly Sync<ScreenCanvasFit> Fit = new();
    // canvas units the layout was made for, every fit but Pixels reads it
    public readonly Sync<float2> ReferenceSize = new(new float2(800f, 600f));
    // 0 keeps the reference width, 1 its height, between blends the two
    public readonly Sync<float> MatchHeight = new();
    // window pixels per canvas unit for Pixels
    public readonly Sync<float> PixelScale = new(1f);
    // off means a headset shows nothing, its a flat screen thing
    public readonly Sync<bool> ShowInHeadset = new();

    // all local, each machine writes its own view into them
    public readonly FieldDrive<float3> Position = new() { LocalValueOnly = true };
    public readonly FieldDrive<floatQ> Rotation = new() { LocalValueOnly = true };
    public readonly FieldDrive<float3> Scale = new() { LocalValueOnly = true };
    public readonly FieldDrive<float2> Size = new() { LocalValueOnly = true };
    public readonly FieldDrive<int> Layer = new() { LocalValueOnly = true };

    private bool _anchored;
    private bool _following;
    private float3 _anchorPosition;
    private floatQ _anchorYaw = floatQ.Identity;

    public override void OnStart()
    {
        base.OnStart();
        if (Position.ShouldApplyDefault)
            Position.DriveTarget(Slot.LocalPosition);
        if (Rotation.ShouldApplyDefault)
            Rotation.DriveTarget(Slot.LocalRotation);
        if (Scale.ShouldApplyDefault)
            Scale.DriveTarget(Slot.LocalScale);
        if (Size.ShouldApplyDefault && Slot.GetComponent<Helio.UI.Canvas>() is { } canvas)
            Size.DriveTarget(canvas.Size);
        if (Layer.ShouldApplyDefault)
        {
            var layer = Slot.GetComponent<RenderLayerOverride>() ?? Slot.AttachComponent<RenderLayerOverride>();
            Layer.DriveTarget(layer.Layer);
        }
    }

    public override void OnDisabled()
    {
        base.OnDisabled();
        LetPointersIn();
    }

    public override void OnDestroy()
    {
        LetPointersIn();
        base.OnDestroy();
    }

    private void LetPointersIn()
    {
        if (Slot?.GetComponent<Helio.UI.Canvas>() is { IsDestroyed: false } canvas)
            canvas.IgnoresPointers = false;
    }

    public override void OnLateUpdate(float delta)
    {
        base.OnLateUpdate(delta);
        var world = World;
        var parent = Slot?.Parent;
        var root = world?.LocalUser?.Root;
        var head = root?.HeadSlot;
        if (world == null || parent == null || root == null || root.IsDestroyed || head == null || head.IsDestroyed)
            return;
        var input = Engine.Current?.InputInterface;
        bool headset = input?.IsVRActive == true;
        bool shown = !headset || ShowInHeadset.Value;
        if (Slot!.GetComponent<Helio.UI.Canvas>() is { } canvas)
        {
            // not drawn here means not pointed at here either, its graphics would still catch beams otherwise
            canvas.IgnoresPointers = !shown;
            canvas.TakesBeamFirst = shown;
        }
        Layer.SetValue(shown ? RenderLayerOverride.EyesOnlyLayer : RenderLayerOverride.HiddenLayer);
        if (!shown)
        {
            _anchored = false;
            return;
        }

        float scale = MathF.Max(MathF.Abs(root.GlobalScale), 1e-4f);
        float2 units;
        float3 position;
        floatQ rotation;
        float metres;
        if (headset)
        {
            var reference = ReferenceSize.Value;
            units = Units(reference.x > 0f && reference.y > 0f ? reference.x / reference.y : 16f / 9f, NominalPixelsHigh);
            Follow(root, head, delta, scale, out position, out rotation);
            metres = MathF.Min(PanelWidth / units.x, PanelHeight / units.y) * scale;
        }
        else
        {
            _anchored = false;
            var display = input?.Display;
            units = Units(input?.DesktopViewportAspect ?? 16f / 9f, display is { Known: true } ? display.Window.y : NominalPixelsHigh);
            View(world, input, head, out var eye, out rotation);
            float distance = ScreenDistance * scale;
            position = eye + rotation * float3.Backward * distance;
            float fov = input?.DesktopCameraFovY ?? 70f;
            metres = 2f * distance * MathF.Tan(fov * 0.5f * (MathF.PI / 180f)) / units.y;
        }
        Size.SetValue(units);
        Position.SetValue(parent.GlobalPointToLocal(position));
        Rotation.SetValue(parent.GlobalRotationToLocal(rotation));
        Scale.SetValue(parent.GlobalScaleToLocal(float3.One * metres));
    }

    // the canvas in units for a view of this aspect, laid out the way its scaler would
    private float2 Units(float aspect, float pixelsHigh)
    {
        aspect = MathF.Max(aspect, 0.1f);
        var reference = ReferenceSize.Value;
        float high;
        if (Fit.Value == ScreenCanvasFit.Pixels || !(reference.x > 0f) || !(reference.y > 0f))
        {
            high = MathF.Max(pixelsHigh, 1f) / MathF.Max(PixelScale.Value, 0.01f);
        }
        else
        {
            float byWidth = reference.x / aspect;
            float match = System.Math.Clamp(MatchHeight.Value, 0f, 1f);
            high = Fit.Value switch
            {
                ScreenCanvasFit.Expand => MathF.Max(reference.y, byWidth),
                ScreenCanvasFit.Shrink => MathF.Min(reference.y, byWidth),
                // blended in log space, half way between 600 and 800 high is about 693 not 700
                _ => MathF.Pow(reference.y, match) * MathF.Pow(byWidth, 1f - match),
            };
        }
        return new float2(high * aspect, high);
    }

    // a monitor sees from the camera once it has left the head, third person or a free camera, else from the head
    private static void View(World world, InputInterface? input, Slot head, out float3 eye, out floatQ rotation)
    {
        if (input != null && world.Focus == World.WorldFocus.Focused && input.DesktopCameraPoseValid
            && (input.DesktopExternalCameraAim || UserInputState.FocusedFreeCamActive))
        {
            eye = input.DesktopCameraPosition;
            rotation = input.DesktopCameraRotation;
            return;
        }
        eye = head.GlobalPosition;
        rotation = head.GlobalRotation;
    }

    private void Follow(UserRoot root, Slot head, float delta, float scale, out float3 position, out floatQ rotation)
    {
        var eye = head.GlobalPosition;
        var yaw = Yaw(root.Slot.GlobalRotation, head.GlobalRotation);
        if (!_anchored)
        {
            _anchorPosition = eye;
            _anchorYaw = yaw;
            _anchored = true;
            _following = false;
        }
        if ((eye - _anchorPosition).Length >= FollowDistance * scale || Degrees(yaw, _anchorYaw) >= FollowAngle)
            _following = true;
        if (_following)
        {
            float k = MathF.Min(1f, delta * FollowSpeed);
            _anchorPosition = float3.Lerp(_anchorPosition, eye, k);
            _anchorYaw = floatQ.Slerp(_anchorYaw, yaw, k);
            if ((eye - _anchorPosition).Length <= SettleDistance * scale && Degrees(yaw, _anchorYaw) <= SettleAngle)
                _following = false;
        }
        position = _anchorPosition + _anchorYaw * (float3.Backward * PanelDistance + float3.Down * PanelDrop) * scale;
        rotation = _anchorYaw;
    }

    // the turn about the persons own up, pitch and roll never reach the panel
    private static floatQ Yaw(in floatQ body, in floatQ head)
    {
        var forward = body.Inverse * (head * float3.Backward);
        forward.y = 0f;
        return forward.LengthSquared > 1e-6f
            ? (body * floatQ.AxisAngleRad(float3.Up, MathF.Atan2(-forward.x, -forward.z))).Normalized
            : body;
    }

    private static float Degrees(in floatQ a, in floatQ b)
        => 2f * MathF.Acos(MathF.Min(1f, MathF.Abs(floatQ.Dot(a, b)))) * (180f / MathF.PI);
}
