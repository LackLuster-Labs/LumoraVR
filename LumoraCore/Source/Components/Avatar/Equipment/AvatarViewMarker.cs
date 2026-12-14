// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Assets;
using Lumora.Core.Components.Gizmos;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Hidden")]
public sealed class AvatarViewMarker : FreeTranslateHandle
{
    private static readonly LocaleText Label = LocaleText.Keyed("Avatar.ViewMarker", "Eyes");

    private const float InsideReach = 0.3f;
    private const float AheadOfEyes = 0.4f;
    private const float EyeSpacing = 0.032f;
    private const float EyeRadius = 0.016f;

    private static readonly float3 PickBox = new(0.13f, 0.06f, 0.09f);

    private float3 _restPoint;
    private float3 _viewAtRest;

    public static void Keep(Slot view, ref AvatarViewMarker? marker)
    {
        if (marker is { IsDestroyed: false })
            return;
        marker = null;
        if (!Wanted(view))
            return;
        var slot = view.AddLocalSlot(Label.Resolve());
        slot.Persistent.Value = false;
        marker = slot.AttachComponent<AvatarViewMarker>();
        marker.Setup(view);
    }

    private static bool Wanted(Slot view)
        => view is { IsDestroyed: false, IsActive: true } && view.World is { AllowsWorldEditing: true }
           && view.GetComponent<AvatarReferencePoint>() is { ShowEyes.Value: true, Kind.Value: AvatarReferenceKind.View }
           && !GizmoHelper.InAnotherPerson(view)
           && !Security.ItemSeals.RefusesHere(view, Security.SealRule.Inspect, inside: true);

    private void Setup(Slot view)
    {
        TargetSlot.Target = view;
        AxisReference.Target = Slot;
        SetPickBox(float3.Backward * 0.01f, PickBox);
        Build();
        Place(view);
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        var view = TargetSlot.Target;
        if (view == null || !Wanted(view))
        {
            if (!IsDragging)
                Slot.Destroy();
            return;
        }
        Place(view);
    }

    private void Place(Slot view)
    {
        var root = World?.LocalUser?.Root;
        float userScale = MathF.Max(MathF.Abs(root?.Slot?.GlobalScale.x ?? 1f), 1e-4f);
        float viewScale = MathF.Max(MathF.Abs(view.GlobalScale.x), 1e-6f);

        // while dragging follow the reference only, the head moves under it as the eyes shift and a jump into or out
        // of the head throws the beam off
        if (!IsDragging)
        {
            float3 eyes = EyePoint(view);
            bool inside = root != null && float3.Distance(ViewerPosition(root), eyes) < InsideReach * userScale;
            _restPoint = inside ? eyes + view.GlobalRotation * float3.Backward * (AheadOfEyes * userScale) : eyes;
            _viewAtRest = view.GlobalPosition;
        }
        Slot.GlobalPosition = _restPoint + (view.GlobalPosition - _viewAtRest);

        float scale = userScale / viewScale;
        if (MathF.Abs(Slot.LocalScale.Value.x - scale) > scale * 1e-3f)
            Slot.LocalScale.Value = float3.One * scale;
    }

    // the reference stays in the avatar root frame while IK moves the body to the wearer, on a package with its root
    // away from the body that's metres off
    // worn, use the eye point on the head -xlinka
    private static float3 EyePoint(Slot view)
    {
        if (OwnParts.Above<AvatarIK>(view) is { } ik && ik.TryGetEyePoint(out var biped))
            return biped;
        if (OwnParts.Above<QuadrupedIK>(view) is { } quadruped && quadruped.TryGetEyePoint(out var fourLegs))
            return fourLegs;
        return view.GlobalPosition;
    }

    private static float3 ViewerPosition(UserRoot root)
    {
        var input = Engine.Current?.InputInterface;
        if (input != null && !input.IsVRActive && input.DesktopCameraPoseValid)
            return input.DesktopCameraPosition;
        return root.HeadSlot?.GlobalPosition ?? root.Slot.GlobalPosition;
    }

    private void Build()
    {
        var material = Slot.AttachComponent<UnlitFresnelOverlayMaterial>();
        material.FresnelExponent.Value = 1f;
        material.FacingColor.Value = new colorHDR(0.1f, 0.2f, 0.3f, 0.25f);
        material.EdgeColor.Value = new colorHDR(0.45f, 0.75f, 1f, 0.9f);
        material.HiddenFacingColor.Value = new colorHDR(0.1f, 0.2f, 0.3f, 0.1f);
        material.HiddenEdgeColor.Value = new colorHDR(0.45f, 0.75f, 1f, 0.35f);

        foreach (float side in new[] { -1f, 1f })
        {
            var eye = Slot.AddLocalSlot("Eye");
            eye.LocalPosition.Value = float3.Right * (side * EyeSpacing);
            var ball = eye.AttachComponent<SphereMesh>();
            ball.Radius.Value = EyeRadius;
            ball.Segments.Value = 16;
            ball.Rings.Value = 12;
            Draw(eye, ball, material);
        }

        var bridge = Slot.AddLocalSlot("Bridge");
        var bar = bridge.AttachComponent<BevelBoxMesh>();
        bar.Size.Value = new float3(EyeSpacing * 2f, 0.006f, 0.006f);
        bar.Bevel.Value = 0.002f;
        Draw(bridge, bar, material);

        var aim = Slot.AddLocalSlot("Aim");
        aim.LocalPosition.Value = float3.Backward * 0.04f;
        aim.LocalRotation.Value = floatQ.AxisAngle(float3.Right, -MathF.PI * 0.5f);
        var cone = aim.AttachComponent<ConeMesh>();
        cone.BottomRadius.Value = 0.008f;
        cone.TopRadius.Value = 0.0015f;
        cone.Height.Value = 0.03f;
        cone.Segments.Value = 12;
        Draw(aim, cone, material);
    }

    private static void Draw(Slot part, ProceduralMesh mesh, UnlitFresnelOverlayMaterial material)
    {
        var renderer = part.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        renderer.Material.Target = material;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
    }
}
