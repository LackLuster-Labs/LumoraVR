// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Avatar.IK;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Localization;
using Lumora.Core.Components.UI;
using Lumora.Core.Components.Utility;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Core.Security;
using LumoraMeshes = Lumora.Core.Components.Meshes;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar")]
public sealed class AvatarStudio : Component
{
    public readonly Sync<bool> CalibrateFeet = new();

    public readonly Sync<bool> CalibratePelvis = new();

    public readonly Sync<bool> MirrorEditing = new(true);
    private Slot? _mirrorPlane;
    private float3 _mirrorPlanePosition;
    private floatQ _mirrorPlaneRotation;
    private readonly Dictionary<Slot, (float3 LeftPosition, floatQ LeftRotation, float3 RightPosition, floatQ RightRotation)> _mirrorPoses = new();

    public readonly Sync<bool> SetupEyes = new();

    public readonly Sync<bool> ShowDirections = new();

    public readonly Sync<bool> ShowToolAnchors = new();

    public readonly Sync<bool> QuadrupedMode = new();

    // Avatar Protection on what Create makes, for the signed-in account
    // on by default, without it another user could wear or save the avatar -xlinka
    public readonly Sync<bool> ProtectAvatar = new();

    // front and rear body anchors plus one marker per paw
    // a four-legged spine is supported at both ends, so two body markers here vs one on the biped set
    private readonly SyncRef<Slot> _chestProxy = new();
    private readonly SyncRef<Slot> _frontLeftPawProxy = new();
    private readonly SyncRef<Slot> _frontRightPawProxy = new();
    private readonly SyncRef<Slot> _rearLeftPawProxy = new();
    private readonly SyncRef<Slot> _rearRightPawProxy = new();

    // marker search radius for the model's colliders
    private const float HeadDetectionRadius = 0.2f;
    private const float LimbDetectionRadius = 0.15f;

    // 1 canvas unit ~= 1.1mm. core is a centre pip, the laser grabs by a fixed hover radius so ball size buys fuck all -xlinka
    private const float CoreRadius = 0.014f;
    private const float CanvasScale = 0.0011f;

    private const float AnchorCoreRadius = 0.009f;

    private static readonly colorHDR HeadFill = new(1f, 1f, 1f, 0.12f);
    private static readonly colorHDR LeftFill = new(0.2f, 0.7f, 1f, 0.15f);
    private static readonly colorHDR RightFill = new(1f, 0.3f, 0.3f, 0.15f);
    private static readonly colorHDR PelvisFill = new(0.7f, 0.4f, 1f, 0.12f);

    private readonly SyncRef<Slot> _controls = new();
    private readonly SyncRef<Text> _statusText = new();
    private readonly SyncRefList<Button> _needsHead = new();
    private readonly SyncRefList<Button> _needsRig = new();
    private readonly SyncRef<Button> _createButton = new();
    private readonly SyncRefList<Button> _togglePills = new();
    private UITheme? _panelTheme;
    private PanelShell? _wiredPanel;
    private float _statusPoll;
    private bool _lastReady;
    private bool _lastRigFound;
    private bool _lastRigless;
    private bool _stateKnown;

    private readonly SyncRef<Slot> _headProxy = new();
    private readonly SyncRef<Slot> _leftHandProxy = new();
    private readonly SyncRef<Slot> _rightHandProxy = new();
    private readonly SyncRef<Slot> _leftFootProxy = new();
    private readonly SyncRef<Slot> _rightFootProxy = new();
    private readonly SyncRef<Slot> _pelvisProxy = new();

    // children of the hand marker not siblings, offsets are from the grip and have to move with the hand -xlinka
    private readonly SyncRef<Slot> _leftToolAnchorProxy = new();
    private readonly SyncRef<Slot> _rightToolAnchorProxy = new();
    private readonly SyncRef<Slot> _leftGrabAnchorProxy = new();
    private readonly SyncRef<Slot> _rightGrabAnchorProxy = new();

    // biped head and hands on a four-legged body, biped head/hand markers plus quadruped front, rear and paws
    // exclusive with QuadrupedMode
    public readonly Sync<bool> TaurMode = new();
    private bool FourLegs => QuadrupedMode.Value || TaurMode.Value;

    // every machine starts a received component, so these get written by the machine that made it
    public override void OnInit()
    {
        base.OnInit();
        if (!IsMintedHere)
            return;
        CalibrateFeet.Value = false;
        CalibratePelvis.Value = false;
        SetupEyes.Value = true;
        ShowDirections.Value = true; // forward arrows on by default so orientation is visible while building
        ProtectAvatar.Value = true;
        // signed out, protection cant be added so warn now, not only when Create refuses
        if (World is { } world && !SignedInHere(world))
            ItemSeals.Tell(world, ProtectionLocale.StudioSignedOutTitle, ProtectionLocale.StudioSignedOutText);
    }

    // the same account test Avatar Protection makes before it is added
    private static bool SignedInHere(World world)
    {
        var account = ItemSeals.AccountOf(world.LocalUser);
        return !string.IsNullOrEmpty(account) && string.Equals(SealCloud.SignedInAccount, account, StringComparison.Ordinal);
    }

    public override void OnStart()
    {
        base.OnStart();

        CalibrateFeet.OnChanged += _ => React(RefreshOptionalMarkers);
        CalibratePelvis.OnChanged += _ => React(RefreshOptionalMarkers);
        SetupEyes.OnChanged += _ => React(null);
        MirrorEditing.OnChanged += _ => { _mirrorPoses.Clear(); React(null); };
        ProtectAvatar.OnChanged += _ => React(null);
        ShowDirections.OnChanged += _ => React(RefreshDirectionArrows);
        ShowToolAnchors.OnChanged += _ => React(RefreshOptionalMarkers);

        QuadrupedMode.OnChanged += _ => React(() => SwitchBody(QuadrupedMode, TaurMode));
        TaurMode.OnChanged += _ => React(() => SwitchBody(TaurMode, QuadrupedMode));

        if (!IsMintedHere)
            return;
        if (_headProxy.Target == null)
        {
            AnchorToUser();
            BuildMarkers();
        }
        if (_controls.Target == null || _togglePills.Count != ToggleRows.Length)
        {
            Slot.FindChild("Controls", recursive: false)?.Destroy();
            _togglePills.Clear();
            _needsHead.Clear();
            _needsRig.Clear();
            BuildControlPanel();
        }

        RefreshOptionalMarkers();
        RefreshDirectionArrows();
        PaintToggles();

        // opened for a specific model by the import that brought it in, stand at that model and use its rig, no guessing
        if (_openOver is { IsDestroyed: false } rig)
            StandOver(rig);
        _openOver = null;
    }

    // rig from OpenFor, for OnStart. local, only the opening machine acts on it
    private HumanoidRig? _openOver;

    public static AvatarStudio? OpenFor(Slot model)
    {
        var world = model?.World;
        if (model == null || model.IsDestroyed || world?.RootSlot == null)
            return null;
        var rig = OwnParts.Component<HumanoidRig>(model);
        if (rig == null && OwnParts.Component<SkeletonBuilder>(model) is { } skeleton)
            rig = EnsureRig(skeleton);
        if (rig == null || rig.IsDestroyed || rig.Bones.Count == 0)
            return null;
        var body = OwnParts.Component<AvatarForm>(model)?.BodyType.Value ?? AvatarBodyType.Unknown;
        bool taur = body == AvatarBodyType.Taur || (body == AvatarBodyType.Unknown && QuadrupedIK.ActiveOn(model) is TaurIK);
        bool quadruped = !taur && body switch
        {
            AvatarBodyType.Quadruped => true,
            AvatarBodyType.Biped => false,
            _ => QuadrupedIK.ActiveOn(model) != null,
        };
        if (!quadruped && !taur && !rig.IsHumanoid)
            return null;

        var existing = world.RootSlot.GetComponentInChildren<AvatarStudio>();
        if (existing is { IsDestroyed: false } && existing._headProxy.Target != null)
        {
            if (existing.QuadrupedMode.Value != quadruped)
                existing.QuadrupedMode.Value = quadruped;
            if (existing.TaurMode.Value != taur)
                existing.TaurMode.Value = taur;
            existing.StandOver(rig);
            return existing;
        }

        var slot = world.AddSpawnSlot(world.RootSlot, "Avatar Studio");
        slot.GlobalPosition = model.GlobalPosition;
        var studio = slot.AttachComponent<AvatarStudio>();
        studio.QuadrupedMode.Value = quadruped;
        studio.TaurMode.Value = taur;
        studio._openOver = rig;
        return studio;
    }

    private void StandOver(HumanoidRig rig)
    {
        var avatar = ResolveAvatarRoot(rig);
        if (avatar == null || avatar.IsDestroyed)
            return;
        AnchorAt(avatar.GlobalPosition);
        _cachedRig = rig;
        _stateKnown = false;
        AlignMarkersToComputedReferences(avatar, rig);
    }

    // at the model's feet, facing the user like AnchorToUser so the panel reads
    private void AnchorAt(float3 feet)
    {
        Slot.GlobalPosition = feet;
        var user = World?.LocalUser?.Root;
        if (user == null)
            return;
        var toModel = feet - user.FeetPosition;
        toModel.y = 0f;
        if (toModel.LengthSquared < 1e-5f)
            return;
        Slot.GlobalRotation = FabrikSolver.FromToRotation(float3.Backward, -toModel.Normalized, float3.Up);
    }

    private void React(Action? change)
    {
        if (World?.IsAuthority != true)
            return;
        change?.Invoke();
        PaintToggles();
    }

    private void AnchorToUser()
    {
        var user = World?.LocalUser?.Root;
        if (user == null)
            return;

        // view direction is the heads local -Z = float3.Backward, Godot camera. float3.Forward points behind the
        // user, cheers godot -xlinka
        var forward = user.HeadRotation * float3.Backward;
        forward.y = 0f;
        forward = forward.LengthSquared > 1e-5f ? forward.Normalized : float3.Backward;

        Slot.GlobalPosition = user.FeetPosition + forward * 1.2f;
        // figure forward is local -Z, float3.Backward, point that at the user. LookRotation returns the bloody
        // inverse
        // Up fallback required, a 180 on the 2-arg version picks a horizontal axis and spawns the tool upside down -xlinka
        Slot.GlobalRotation = FabrikSolver.FromToRotation(float3.Backward, -forward, float3.Up);
    }

    // MARKERS

    private void BuildMarkers()
    {
        if (QuadrupedMode.Value)
        {
            BuildQuadrupedMarkers();
            return;
        }
        if (TaurMode.Value)
        {
            BuildTaurMarkers();
            return;
        }

        if (_headProxy.Target != null)
            return;

        _headProxy.Target = AddMarker("Headset", new float3(0f, 1.8f, 0f), HeadDetectionRadius, HeadFill, float3.Backward);
        AddHeadsetShape(_headProxy.Target);
        AddEyeBalls(_headProxy.Target);
        _leftHandProxy.Target = AddMarker("LeftHand", new float3(-0.35f, 1.0f, 0f), LimbDetectionRadius, LeftFill, float3.Backward);
        AddHandShape(_leftHandProxy.Target, LeftFill, left: true);
        AddSideLabel(_leftHandProxy.Target, AvatarStudioLocale.SideLeft, LeftFill);
        _rightHandProxy.Target = AddMarker("RightHand", new float3(0.35f, 1.0f, 0f), LimbDetectionRadius, RightFill, float3.Backward);
        AddHandShape(_rightHandProxy.Target, RightFill, left: false);
        AddSideLabel(_rightHandProxy.Target, AvatarStudioLocale.SideRight, RightFill);
        _pelvisProxy.Target = AddMarker("Pelvis", new float3(0f, 1.0f, 0f), LimbDetectionRadius, PelvisFill, float3.Backward);
        AddPelvisShape(_pelvisProxy.Target, PelvisFill);
        _leftFootProxy.Target = AddMarker("LeftFoot", new float3(-0.12f, 0.1f, 0f), LimbDetectionRadius, LeftFill, float3.Backward);
        AddFootShape(_leftFootProxy.Target, LeftFill);
        AddSideLabel(_leftFootProxy.Target, AvatarStudioLocale.SideLeft, LeftFill);
        _rightFootProxy.Target = AddMarker("RightFoot", new float3(0.12f, 0.1f, 0f), LimbDetectionRadius, RightFill, float3.Backward);
        AddFootShape(_rightFootProxy.Target, RightFill);
        AddSideLabel(_rightFootProxy.Target, AvatarStudioLocale.SideRight, RightFill);

        BuildToolAnchorMarkers();
    }

    private void BuildToolAnchorMarkers()
    {
        _leftToolAnchorProxy.Target = AddToolAnchorMarker(_leftHandProxy.Target, "LeftHandToolAnchor",
            AvatarCalibration.ToolAnchorGripOffset, LeftFill, tool: true);
        _rightToolAnchorProxy.Target = AddToolAnchorMarker(_rightHandProxy.Target, "RightHandToolAnchor",
            AvatarCalibration.ToolAnchorGripOffset, RightFill, tool: true);
        _leftGrabAnchorProxy.Target = AddToolAnchorMarker(_leftHandProxy.Target, "LeftHandGrabAnchor",
            AvatarCalibration.GrabAnchorGripOffset, LeftFill, tool: false);
        _rightGrabAnchorProxy.Target = AddToolAnchorMarker(_rightHandProxy.Target, "RightHandGrabAnchor",
            AvatarCalibration.GrabAnchorGripOffset, RightFill, tool: false);
    }

    private void BuildQuadrupedMarkers()
    {
        _headProxy.Target = AddMarker("Head", new float3(0f, 0.62f, -0.42f), HeadDetectionRadius, HeadFill, float3.Backward);
        AddHeadsetShape(_headProxy.Target);
        AddEyeBalls(_headProxy.Target);

        // front anchor, shoulders/withers, where the forelegs hang
        _chestProxy.Target = AddMarker("Chest", new float3(0f, 0.55f, -0.18f), LimbDetectionRadius, PelvisFill, float3.Backward);
        AddPelvisShape(_chestProxy.Target, PelvisFill);
        AddSideLabel(_chestProxy.Target, AvatarStudioLocale.SideFront, PelvisFill);

        // rear anchor, the hips
        _pelvisProxy.Target = AddMarker("Pelvis", new float3(0f, 0.55f, 0.22f), LimbDetectionRadius, PelvisFill, float3.Backward);
        AddPelvisShape(_pelvisProxy.Target, PelvisFill);
        AddSideLabel(_pelvisProxy.Target, AvatarStudioLocale.SideRear, PelvisFill);

        _frontLeftPawProxy.Target = AddMarker("FrontLeftPaw", new float3(-0.11f, 0.06f, -0.20f), LimbDetectionRadius, LeftFill, float3.Backward);
        AddFootShape(_frontLeftPawProxy.Target, LeftFill);
        AddSideLabel(_frontLeftPawProxy.Target, AvatarStudioLocale.FrontLeft, LeftFill);

        _frontRightPawProxy.Target = AddMarker("FrontRightPaw", new float3(0.11f, 0.06f, -0.20f), LimbDetectionRadius, RightFill, float3.Backward);
        AddFootShape(_frontRightPawProxy.Target, RightFill);
        AddSideLabel(_frontRightPawProxy.Target, AvatarStudioLocale.FrontRight, RightFill);

        _rearLeftPawProxy.Target = AddMarker("RearLeftPaw", new float3(-0.11f, 0.06f, 0.24f), LimbDetectionRadius, LeftFill, float3.Backward);
        AddFootShape(_rearLeftPawProxy.Target, LeftFill);
        AddSideLabel(_rearLeftPawProxy.Target, AvatarStudioLocale.RearLeft, LeftFill);

        _rearRightPawProxy.Target = AddMarker("RearRightPaw", new float3(0.11f, 0.06f, 0.24f), LimbDetectionRadius, RightFill, float3.Backward);
        AddFootShape(_rearRightPawProxy.Target, RightFill);
        AddSideLabel(_rearRightPawProxy.Target, AvatarStudioLocale.RearRight, RightFill);
    }

    private void SwitchBody(Sync<bool> turned, Sync<bool> other)
    {
        if (turned.Value && other.Value)
            other.Value = false;
        RebuildMarkersForMode();
    }

    // biped head and hands up top, four-legged front, rear and paws below
    private void BuildTaurMarkers()
    {
        if (_headProxy.Target != null)
            return;
        _headProxy.Target = AddMarker("Headset", new float3(0f, 1.85f, -0.4f), HeadDetectionRadius, HeadFill, float3.Backward);
        AddHeadsetShape(_headProxy.Target);
        AddEyeBalls(_headProxy.Target);
        _leftHandProxy.Target = AddMarker("LeftHand", new float3(-0.35f, 1.25f, -0.4f), LimbDetectionRadius, LeftFill, float3.Backward);
        AddHandShape(_leftHandProxy.Target, LeftFill, left: true);
        AddSideLabel(_leftHandProxy.Target, AvatarStudioLocale.SideLeft, LeftFill);
        _rightHandProxy.Target = AddMarker("RightHand", new float3(0.35f, 1.25f, -0.4f), LimbDetectionRadius, RightFill, float3.Backward);
        AddHandShape(_rightHandProxy.Target, RightFill, left: false);
        AddSideLabel(_rightHandProxy.Target, AvatarStudioLocale.SideRight, RightFill);
        BuildToolAnchorMarkers();

        _chestProxy.Target = AddMarker("Chest", new float3(0f, 0.95f, -0.4f), LimbDetectionRadius, PelvisFill, float3.Backward);
        AddPelvisShape(_chestProxy.Target, PelvisFill);
        AddSideLabel(_chestProxy.Target, AvatarStudioLocale.SideFront, PelvisFill);
        _pelvisProxy.Target = AddMarker("Pelvis", new float3(0f, 0.95f, 0.45f), LimbDetectionRadius, PelvisFill, float3.Backward);
        AddPelvisShape(_pelvisProxy.Target, PelvisFill);
        AddSideLabel(_pelvisProxy.Target, AvatarStudioLocale.SideRear, PelvisFill);
        _frontLeftPawProxy.Target = AddMarker("FrontLeftPaw", new float3(-0.12f, 0.06f, -0.4f), LimbDetectionRadius, LeftFill, float3.Backward);
        AddFootShape(_frontLeftPawProxy.Target, LeftFill);
        AddSideLabel(_frontLeftPawProxy.Target, AvatarStudioLocale.FrontLeft, LeftFill);
        _frontRightPawProxy.Target = AddMarker("FrontRightPaw", new float3(0.12f, 0.06f, -0.4f), LimbDetectionRadius, RightFill, float3.Backward);
        AddFootShape(_frontRightPawProxy.Target, RightFill);
        AddSideLabel(_frontRightPawProxy.Target, AvatarStudioLocale.FrontRight, RightFill);
        _rearLeftPawProxy.Target = AddMarker("RearLeftPaw", new float3(-0.12f, 0.06f, 0.45f), LimbDetectionRadius, LeftFill, float3.Backward);
        AddFootShape(_rearLeftPawProxy.Target, LeftFill);
        AddSideLabel(_rearLeftPawProxy.Target, AvatarStudioLocale.RearLeft, LeftFill);
        _rearRightPawProxy.Target = AddMarker("RearRightPaw", new float3(0.12f, 0.06f, 0.45f), LimbDetectionRadius, RightFill, float3.Backward);
        AddFootShape(_rearRightPawProxy.Target, RightFill);
        AddSideLabel(_rearRightPawProxy.Target, AvatarStudioLocale.RearRight, RightFill);
    }

    private void RebuildMarkersForMode()
    {
        _mirrorPoses.Clear();
        foreach (var proxy in new[]
        {
            // anchor proxies first, destroying a hand takes its anchors with it and leaves refs to removed slots
            _leftToolAnchorProxy, _rightToolAnchorProxy, _leftGrabAnchorProxy, _rightGrabAnchorProxy,
            _headProxy, _leftHandProxy, _rightHandProxy, _leftFootProxy, _rightFootProxy, _pelvisProxy,
            _chestProxy, _frontLeftPawProxy, _frontRightPawProxy, _rearLeftPawProxy, _rearRightPawProxy,
        })
        {
            var slot = proxy.Target;
            if (slot != null && !slot.IsDestroyed)
                slot.Destroy();
            proxy.Target = null!;
        }

        BuildMarkers();
        RefreshOptionalMarkers();
        RefreshDirectionArrows();
        _stateKnown = false;
    }

    private Slot AddMarker(string name, float3 localPos, float detectionRadius, colorHDR fill, float3 arrowDir)
    {
        var slot = Slot.AddSlot(name);
        slot.LocalPosition.Value = localPos;

        // grab core, small solid ball that is the grab handle. NO collider, the laser grabs by its fixed hover radius
        // at the slot centre and a bigger collider blocks the ray first so the marker becomes ungrabbable, see
        // InteractionBeam hover/block
        var core = slot.AttachComponent<LumoraMeshes.SphereMesh>();
        core.Radius.Value = CoreRadius;
        core.Segments.Value = 16;
        core.Rings.Value = 12;
        var coreRenderer = slot.AttachComponent<MeshRenderer>();
        coreRenderer.Mesh.Target = core;
        var coreMaterial = slot.AttachComponent<UnlitMaterial>();
        coreMaterial.Color = new colorHDR(fill.r, fill.g, fill.b, 1f);
        coreRenderer.Material.Target = coreMaterial;

        var grab = slot.AttachComponent<Grabbable>();
        grab.Scalable.Value = true;
        grab.GrabPriority.Value = 20;        // beat the imported models per-bone pose grabs at priority 5
        grab.InteractionPriority.Value = 20;

        // detection halo, shows how far Create reaches from the marker centre. NO collider, it would block the grab ray
        var halo = slot.AddSlot("Detection");
        var haloMesh = halo.AttachComponent<LumoraMeshes.SphereMesh>();
        haloMesh.Radius.Value = detectionRadius;
        haloMesh.Segments.Value = 20;
        haloMesh.Rings.Value = 14;
        var haloRenderer = halo.AttachComponent<MeshRenderer>();
        haloRenderer.Mesh.Target = haloMesh;
        var haloMaterial = halo.AttachComponent<UnlitMaterial>();
        haloMaterial.Color = fill;
        haloMaterial.BlendMode.Value = BlendMode.Transparent;
        haloRenderer.Material.Target = haloMaterial;

        BuildAxisGizmo(slot, arrowDir);
        return slot;
    }

    // not AddMarker, no bone search here, Create bakes the anchor in place so no halo
    // no green arrow either, at 22cm it buries the hand
    private Slot AddToolAnchorMarker(Slot hand, string name, float3 localPos, colorHDR fill, bool tool)
    {
        if (hand == null || hand.IsDestroyed)
            return null!;

        var slot = hand.AddSlot(name);
        slot.LocalPosition.Value = localPos;

        var core = slot.AttachComponent<LumoraMeshes.SphereMesh>();
        core.Radius.Value = AnchorCoreRadius;
        core.Segments.Value = 12;
        core.Rings.Value = 10;
        var coreRenderer = slot.AttachComponent<MeshRenderer>();
        coreRenderer.Mesh.Target = core;
        coreRenderer.ShadowCastMode.Value = ShadowCastMode.Off;
        var coreMaterial = slot.AttachComponent<UnlitMaterial>();
        coreMaterial.Color = new colorHDR(fill.r, fill.g, fill.b, 1f);
        coreRenderer.Material.Target = coreMaterial;

        var grab = slot.AttachComponent<Grabbable>();
        // not scalable, an anchor is a point so scaling it only resizes the cue and does nothing to where the tool
        // lands. the parent hand marker still scales
        grab.Scalable.Value = false;
        // above the hand markers 20, these sit inside its reach and on a tie the laser takes the hand and the anchor
        // is unreachable -xlinka
        grab.GrabPriority.Value = 30;
        grab.InteractionPriority.Value = 30;

        if (tool)
            AddToolAnchorShape(slot, fill);
        else
            AddGrabAnchorShape(slot, fill);

        return slot;
    }

    // tool point, stubby cone along the anchors forward so the tool direction reads
    private static void AddToolAnchorShape(Slot marker, in colorHDR fill)
    {
        var model = ShapePart(marker, "Model", fill, 0.85f);
        model.LocalPosition.Value = float3.Backward * 0.05f;
        model.LocalRotation.Value = FabrikSolver.FromToRotation(float3.Up, float3.Backward);
        var cone = model.AttachComponent<LumoraMeshes.ConeMesh>();
        cone.BottomRadius.Value = 0.015f;
        cone.TopRadius.Value = 0.0025f;
        cone.Height.Value = 0.05f;
        Draw(model, cone);
    }

    // grab point, the grab sphere at 7cm radius drawn faint, solid it hides the hand shape and both anchor pips
    // size is a cue only, the real grab radius is the Grabbers -xlinka
    private static void AddGrabAnchorShape(Slot marker, in colorHDR fill)
    {
        var model = ShapePart(marker, "Model", fill, 0.16f);
        var sphere = model.AttachComponent<LumoraMeshes.SphereMesh>();
        sphere.Radius.Value = 0.07f;
        sphere.Segments.Value = 18;
        sphere.Rings.Value = 12;
        Draw(model, sphere);
    }

    private static void BuildAxisGizmo(Slot marker, float3 dir)
    {
        var axes = marker.AddSlot("Axes");

        var green = new colorHDR(0.15f, 1f, 0.25f, 1f);
        var mat = axes.AttachComponent<UnlitMaterial>();
        mat.Color = green;

        const float len = 0.22f;
        const float shaftLen = len * 0.74f;
        const float headLen = len - shaftLen;
        const float r = 0.01f;
        dir = dir.LengthSquared > 1e-6f ? dir.Normalized : float3.Backward;

        var shaft = axes.AddSlot("Shaft");
        shaft.LocalRotation.Value = FabrikSolver.FromToRotation(float3.Up, dir);
        shaft.LocalPosition.Value = dir * (shaftLen * 0.5f);
        var cyl = shaft.AttachComponent<LumoraMeshes.CylinderMesh>();
        cyl.Radius.Value = r;
        cyl.Height.Value = shaftLen;
        var sr = shaft.AttachComponent<MeshRenderer>();
        sr.Mesh.Target = cyl;
        sr.Material.Target = mat;

        var head = axes.AddSlot("Head");
        head.LocalRotation.Value = FabrikSolver.FromToRotation(float3.Up, dir);
        head.LocalPosition.Value = dir * (shaftLen + headLen * 0.5f);
        var cone = head.AttachComponent<LumoraMeshes.ConeMesh>();
        cone.BottomRadius.Value = r * 2.8f;
        cone.TopRadius.Value = 0f;
        cone.Height.Value = headLen;
        var hr = head.AttachComponent<MeshRenderer>();
        hr.Mesh.Target = cone;
        hr.Material.Target = mat;
    }

    private void RefreshDirectionArrows()
    {
        foreach (var proxy in EnumerateMarkers())
        {
            var axes = proxy?.FindChild("Axes");
            if (axes != null && !axes.IsDestroyed)
                axes.ActiveSelf.Value = ShowDirections.Value;
        }
    }

    private IEnumerable<Slot> EnumerateMarkers()
    {
        yield return _headProxy.Target;
        yield return _leftHandProxy.Target;
        yield return _rightHandProxy.Target;
        yield return _leftFootProxy.Target;
        yield return _rightFootProxy.Target;
        yield return _pelvisProxy.Target;
    }

    private void RefreshOptionalMarkers()
    {
        SetActive(_leftFootProxy.Target, CalibrateFeet.Value);
        SetActive(_rightFootProxy.Target, CalibrateFeet.Value);

        SetActive(_pelvisProxy.Target, FourLegs || CalibratePelvis.Value);
        SetActive(_chestProxy.Target, true);

        // hidden anchors still get baked on Create, the toggle only hides clutter -xlinka
        bool anchors = ShowToolAnchors.Value && !QuadrupedMode.Value;
        SetActive(_leftToolAnchorProxy.Target, anchors);
        SetActive(_rightToolAnchorProxy.Target, anchors);
        SetActive(_leftGrabAnchorProxy.Target, anchors);
        SetActive(_rightGrabAnchorProxy.Target, anchors);
    }

    private static void SetActive(Slot slot, bool active)
    {
        if (slot != null && !slot.IsDestroyed)
            slot.ActiveSelf.Value = active;
    }

    // MARKER SHAPES
    // local -Z is front throughout. shapes are marker children so grabbing, scaling and the halo are untouched -xlinka
    private static Slot ShapePart(Slot marker, string name, in colorHDR fill, float alpha)
    {
        var part = marker.AddSlot(name);
        var material = part.AttachComponent<UnlitMaterial>();
        material.Color = new colorHDR(fill.r, fill.g, fill.b, alpha);
        if (alpha < 0.99f)
            material.BlendMode.Value = BlendMode.Transparent;
        return part;
    }

    private static void Draw(Slot part, LumoraMeshes.ProceduralMesh mesh)
    {
        var renderer = part.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        renderer.Material.Target = part.GetComponent<UnlitMaterial>();
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
    }

    private static void AddHeadsetShape(Slot marker)
    {
        if (marker == null || marker.IsDestroyed)
            return;
        var visor = ShapePart(marker, "Visor", HeadFill, 0.85f);
        visor.LocalPosition.Value = new float3(0f, 0.02f, -0.055f);
        var visorMesh = visor.AttachComponent<LumoraMeshes.BevelBoxMesh>();
        visorMesh.Size.Value = new float3(0.17f, 0.075f, 0.05f);
        visorMesh.Bevel.Value = 0.012f;
        Draw(visor, visorMesh);

        var band = ShapePart(marker, "Band", HeadFill, 0.5f);
        band.LocalPosition.Value = new float3(0f, 0.02f, 0.02f);
        band.LocalRotation.Value = floatQ.AxisAngleRad(float3.Right, MathF.PI * 0.5f);
        var bandMesh = band.AttachComponent<LumoraMeshes.CylinderMesh>();
        bandMesh.Radius.Value = 0.085f;
        bandMesh.Height.Value = 0.03f;
        bandMesh.Segments.Value = 16;
        Draw(band, bandMesh);
    }

    private static void AddHandShape(Slot marker, in colorHDR fill, bool left)
    {
        if (marker == null || marker.IsDestroyed)
            return;

        var palm = ShapePart(marker, "Palm", fill, 0.9f);
        palm.LocalPosition.Value = new float3(0f, 0f, -0.022f);
        var palmMesh = palm.AttachComponent<LumoraMeshes.BevelBoxMesh>();
        palmMesh.Size.Value = new float3(0.078f, 0.024f, 0.085f);
        palmMesh.Bevel.Value = 0.01f;
        Draw(palm, palmMesh);

        var material = palm.GetComponent<UnlitMaterial>()!;
        var joint = palm.AttachComponent<LumoraMeshes.SphereMesh>();
        joint.Radius.Value = 1f;
        joint.Segments.Value = 8;
        joint.Rings.Value = 6;

        // +X is the thumb side on a left hand, finger order flips with the hand
        float side = left ? 1f : -1f;
        float index = side * 0.028f;
        float middle = side * 0.0095f;
        float ring = -side * 0.0095f;
        float little = -side * 0.028f;

        AddJointChain(marker, material, joint, "Index",
            (index, -0.064f, 0.0095f), (index, -0.095f, 0.0085f), (index, -0.119f, 0.0072f));
        AddJointChain(marker, material, joint, "Middle",
            (middle, -0.066f, 0.0098f), (middle, -0.100f, 0.0088f), (middle, -0.127f, 0.0075f));
        AddJointChain(marker, material, joint, "Ring",
            (ring, -0.064f, 0.0093f), (ring, -0.095f, 0.0083f), (ring, -0.119f, 0.0070f));
        AddJointChain(marker, material, joint, "Little",
            (little, -0.060f, 0.0085f), (little, -0.085f, 0.0075f), (little, -0.104f, 0.0064f));
        AddJointChain(marker, material, joint, "Thumb",
            (side * 0.038f, -0.008f, 0.0115f), (side * 0.050f, -0.034f, 0.0100f), (side * 0.057f, -0.056f, 0.0086f));

        var axes = marker.FindChild("Axes", recursive: false);
        if (axes != null && !axes.IsDestroyed)
            axes.LocalPosition.Value = new float3(0f, 0.045f, 0f);
    }

    private static void AddJointChain(Slot marker, UnlitMaterial material, LumoraMeshes.SphereMesh mesh,
        string name, (float x, float z, float r) a, (float x, float z, float r) b, (float x, float z, float r) c)
    {
        var joints = new[] { a, b, c };
        for (int i = 0; i < joints.Length; i++)
        {
            var ball = marker.AddSlot(name + (i + 1));
            ball.LocalPosition.Value = new float3(joints[i].x, 0f, joints[i].z);
            ball.LocalScale.Value = float3.One * joints[i].r;
            var renderer = ball.AttachComponent<MeshRenderer>();
            renderer.Mesh.Target = mesh;
            renderer.Material.Target = material;
            renderer.ShadowCastMode.Value = ShadowCastMode.Off;
        }
    }

    private static void AddFootShape(Slot marker, in colorHDR fill)
    {
        if (marker == null || marker.IsDestroyed)
            return;
        var sole = ShapePart(marker, "Sole", fill, 0.9f);
        sole.LocalPosition.Value = new float3(0f, -0.02f, -0.03f);
        var soleMesh = sole.AttachComponent<LumoraMeshes.BevelBoxMesh>();
        soleMesh.Size.Value = new float3(0.075f, 0.03f, 0.17f);
        soleMesh.Bevel.Value = 0.012f;
        Draw(sole, soleMesh);

        var toe = ShapePart(marker, "Toe", fill, 0.9f);
        toe.LocalPosition.Value = new float3(0f, -0.012f, -0.115f);
        var toeMesh = toe.AttachComponent<LumoraMeshes.SphereMesh>();
        toeMesh.Radius.Value = 0.032f;
        toeMesh.Segments.Value = 12;
        toeMesh.Rings.Value = 8;
        Draw(toe, toeMesh);
    }

    private static void AddPelvisShape(Slot marker, in colorHDR fill)
    {
        if (marker == null || marker.IsDestroyed)
            return;
        var block = ShapePart(marker, "Hips", fill, 0.85f);
        var mesh = block.AttachComponent<LumoraMeshes.BevelBoxMesh>();
        mesh.Size.Value = new float3(0.2f, 0.09f, 0.13f);
        mesh.Bevel.Value = 0.018f;
        Draw(block, mesh);
    }

    private static void AddSideLabel(Slot marker, in LocaleText text, colorHDR fill)
    {
        if (marker == null || marker.IsDestroyed)
            return;
        var label = marker.AddSlot("Label");
        label.LocalPosition.Value = new float3(0f, 0.085f, 0f);
        label.AttachComponent<FaceLocalUser>();
        var renderer = label.AttachComponent<TextRenderer>();
        LocaleTextRegistry.Bind(renderer.Text, in text);
        renderer.Size.Value = 0.05f;
        renderer.Color.Value = new color(fill.r, fill.g, fill.b, 1f);
        renderer.HorizontalAlign.Value = TextHorizontalAlignment.Center;
        renderer.VerticalAlign.Value = TextVerticalAlignment.Middle;
        renderer.OutlineThickness.Value = 1.2f;
    }

    private static void AddEyeBalls(Slot head)
    {
        if (head == null || head.IsDestroyed)
            return;
        AddEyeBall(head, -0.032f);
        AddEyeBall(head, 0.032f);
    }

    private static void AddEyeBall(Slot head, float xOffset)
    {
        var eye = head.AddSlot("Eye");
        eye.LocalPosition.Value = new float3(xOffset, 0.02f, -0.06f);   // local -Z is view/front
        var mesh = eye.AttachComponent<LumoraMeshes.SphereMesh>();
        mesh.Radius.Value = 0.014f;
        mesh.Segments.Value = 12;
        mesh.Rings.Value = 8;
        var renderer = eye.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        var material = eye.AttachComponent<UnlitMaterial>();
        material.Color = new colorHDR(1f, 1f, 1f, 1f);
        renderer.Material.Target = material;
    }

    // CONTROL PANEL (Helio canvas)

    private void BuildControlPanel()
    {
        var panelSlot = Slot.AddSlot("Controls");
        _controls.Target = panelSlot;
        panelSlot.LocalPosition.Value = new float3(0.7f, 1.15f, 0f);
        panelSlot.LocalScale.Value = float3.One * CanvasScale;
        // floatQ.Euler is radians, (yaw, pitch, roll) order. yaw 180 so the canvas reads along +Z, tool roots -Z
        // faces the user -xlinka
        const float deg = MathF.PI / 180f;
        panelSlot.LocalRotation.Value = floatQ.Euler(180f * deg, 10f * deg, 0f);

        // dash palette on this panel only, UITheme is shared with the inspectors so set this instance not the type
        // defaults -xlinka
        var theme = panelSlot.AttachComponent<UITheme>();
        _panelTheme = theme;
        theme.PanelBackground.Value = DashTheme.Panel;
        theme.Header.Value = DashTheme.Surface;
        theme.Separator.Value = DashTheme.Divider;
        theme.Border.Value = DashTheme.OutlineStrong;
        theme.Accent.Value = DashTheme.Accent;
        theme.ButtonFill.Value = DashTheme.Surface;
        theme.ButtonText.Value = DashTheme.Text;
        theme.PositiveFill.Value = DashTheme.Positive;
        theme.NegativeFill.Value = DashTheme.Negative;
        theme.TextPrimary.Value = DashTheme.Text;
        theme.TextDim.Value = DashTheme.TextDim;
        theme.CornerRadius.Value = DashTheme.RadiusPanel;
        // dash font not the generic in-world one, it has the checkbox tick glyph and the fallback font draws a bloody
        // question mark -xlinka
        var font = panelSlot.AddSlot("Font").AttachComponent<FontProvider>();
        font.URL.Value = DashTheme.FontRegular;
        font.FallbackURLs.Add(DashTheme.FontRegular);
        theme.Font.Target = font;

        var panel = panelSlot.AttachComponent<PanelShell>();
        panel.SetTitle(AvatarStudioLocale.Title);
        // height covers the mirror option and leg-fit row, this layout doesn't scroll so controls spill below if it's short -xlinka
        panel.Size.Value = new float2(400f, 954f);
        panel.TitleTextSize.Value = 22f;
        panel.HeaderHeight.Value = 52f;
        panel.AllowGrab.Value = true;
        panel.Scalable.Value = false;
        theme.ApplyTo(panel);

        var content = panel.ContentSlot!;
        var b = new UIBuilder(content);
        b.Font(theme.ThemeFont)
            .TextColor(DashTheme.Text)
            .ForegroundColor(DashTheme.Accent)
            .BackgroundColor(DashTheme.Surface)
            .RoundedSprite(theme.RoundedSprite);

        var layout = b.VerticalLayout(6f, DashTheme.Gap);
        layout.StretchWidth.Value = true;
        layout.StretchHeight.Value = false;
        layout.PaddingLeft.Value = 14f;
        layout.PaddingRight.Value = 14f;
        layout.PaddingTop.Value = 14f;
        layout.PaddingBottom.Value = 14f;
        FillToParent(b.Current);

        // status line, two lines tall so longer states dont clip, dim so the buttons stay loud
        SetRowHeight(b, 44f);
        var status = b.Text(AvatarStudioLocale.Looking, 14f, DashTheme.TextDim);
        status.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        status.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        _statusText.Target = status;

        // HEAD
        // Center Head sets the position, the axis buttons snap the view frame's forward/up/right onto the head bone's
        // nearest axis so an oddly authored skull still gives a clean upright view
        AddSectionLabel(b, AvatarStudioLocale.HeadSection);
        SetRowHeight(b, 38f);
        Gate(b.Button(AvatarStudioLocale.CenterHead, OnCenterHead, DashTheme.SurfaceHover), needsHead: true);

        SetRowHeight(b, 38f);
        var axes = SplitRow(b, 3);
        Gate(CellButton(b, axes[0], AvatarStudioLocale.Forward, OnHeadForward, DashTheme.SurfaceHover), needsHead: true);
        Gate(CellButton(b, axes[1], AvatarStudioLocale.Up, OnHeadUp, DashTheme.SurfaceHover), needsHead: true);
        Gate(CellButton(b, axes[2], AvatarStudioLocale.Right, OnHeadRight, DashTheme.SurfaceHover), needsHead: true);

        // LIMBS
        AddSectionLabel(b, AvatarStudioLocale.LimbsSection);
        SetRowHeight(b, 38f);
        var limbs = SplitRow(b, 2);
        Gate(CellButton(b, limbs[0], AvatarStudioLocale.Hands, OnHands, DashTheme.SurfaceHover), needsHead: true);
        Gate(CellButton(b, limbs[1], AvatarStudioLocale.Body, OnBody, DashTheme.SurfaceHover), needsHead: true);

        SetRowHeight(b, 38f);
        Gate(b.Button(AvatarStudioLocale.FitPelvis, OnFitPelvis, DashTheme.SurfaceHover), needsHead: true);

        SetRowHeight(b, 42f);
        Gate(b.Button(AvatarStudioLocale.AlignAll, OnAlignAll, DashTheme.Accent), needsHead: true);

        SetRowHeight(b, 38f);
        Round(b.Button(AvatarStudioLocale.AlignToolAnchors, OnToolAnchors, DashTheme.SurfaceHover), DashTheme.RadiusControl);

        SetRowHeight(b, 38f);
        Gate(b.Button(AvatarStudioLocale.ShowBones, OnShowBones, DashTheme.SurfaceHover), needsHead: false);

        AddToggleRow(b, ToggleRows[0].Label, ToggleRows[0].State);

        SetRowHeight(b, 50f);
        var create = b.Button(AvatarStudioLocale.Create, OnCreate, DashTheme.Positive);
        // strips the handles and destroys the studio, no undo
        create.ActOnRelease.Value = true;
        Gate(create, needsHead: true);
        _createButton.Target = create;

        AddSectionLabel(b, AvatarStudioLocale.OptionsSection);
        var rows = ToggleRows;
        for (int i = 1; i < rows.Length; i++)
            AddToggleRow(b, rows[i].Label, rows[i].State);
    }

    private (LocaleText Label, Sync<bool> State)[] ToggleRows => new[]
    {
        (ProtectionLocale.StudioToggle, ProtectAvatar),
        (AvatarStudioLocale.MirrorEditing, MirrorEditing),
        (AvatarStudioLocale.CalibrateFeet, CalibrateFeet),
        (AvatarStudioLocale.CalibratePelvis, CalibratePelvis),
        (AvatarStudioLocale.SetupEyes, SetupEyes),
        (AvatarStudioLocale.ShowDirections, ShowDirections),
        (AvatarStudioLocale.ShowToolAnchors, ShowToolAnchors),
        (AvatarStudioLocale.Quadruped, QuadrupedMode),
        (AvatarStudioLocale.Taur, TaurMode),
    };

    // press runs on the pressers machine so bind a method every machine can bind
    // a lambda only binds on the panels builder, the others refuse -xlinka
    [SyncMethod] private void OnCenterHead(Button button, UIInteractionContext context) => AlignHeadPosition();
    [SyncMethod] private void OnHeadForward(Button button, UIInteractionContext context) => AlignHeadAxis(forward: true, up: false, right: false);
    [SyncMethod] private void OnHeadUp(Button button, UIInteractionContext context) => AlignHeadAxis(forward: false, up: true, right: false);
    [SyncMethod] private void OnHeadRight(Button button, UIInteractionContext context) => AlignHeadAxis(forward: false, up: false, right: true);
    [SyncMethod] private void OnHands(Button button, UIInteractionContext context) => AlignHands();
    [SyncMethod] private void OnBody(Button button, UIInteractionContext context) => AlignBody();
    [SyncMethod]
    private void OnFitPelvis(Button button, UIInteractionContext context)
    {
        var rig = RequireRig();
        var avatar = rig == null ? null : ResolveAvatarRoot(rig);
        if (avatar == null || FourLegs)
            return;
        var pose = AvatarCalibration.ComputePelvisFromLegs(avatar, rig!);
        if (!pose.Valid)
            return;
        CalibratePelvis.Value = true;
        ApplyMarkerPose(_pelvisProxy.Target, avatar, pose);
    }
    [SyncMethod] private void OnAlignAll(Button button, UIInteractionContext context) => AlignMarkersToRig();
    [SyncMethod] private void OnToolAnchors(Button button, UIInteractionContext context) => AlignToolAnchors();
    [SyncMethod] private void OnShowBones(Button button, UIInteractionContext context) => ShowBones();
    [SyncMethod] private void OnCreate(Button button, UIInteractionContext context) => RunCreate();

    private void ShowBones()
    {
        var rig = RequireRig();
        var avatar = rig == null ? null : ResolveAvatarRoot(rig);
        if (avatar == null || avatar.IsDestroyed || World == null)
            return;
        RigReport.Spawn(World, avatar.SlotName.Value ?? "Model", BoneReport(avatar, rig!), Slot.GlobalPosition);
    }

    internal string BoneReport(Slot avatar, HumanoidRig rig)
    {
        string name = avatar.SlotName.Value ?? "Model";
        var bones = OwnParts.Component<SkeletonBuilder>(avatar) ?? OwnParts.Component<SkeletonBuilder>(rig.Slot);
        return QuadrupedMode.Value && ResolveQuadRig(avatar, rig) is { } animal
            ? RigReport.DescribeFourLegs(animal, bones, name)
            : RigReport.Describe(rig, bones, name);
    }

    // close fires on the pressing machine, so every machine listens
    private void WirePanel()
    {
        var panel = _controls.Target?.GetComponent<PanelShell>();
        if (ReferenceEquals(panel, _wiredPanel))
            return;
        if (_wiredPanel != null)
            _wiredPanel.CloseRequested -= OnCloseRequested;
        _wiredPanel = panel;
        if (panel != null)
            panel.CloseRequested += OnCloseRequested;
    }

    private void OnCloseRequested(PanelShell panel) => Slot.Destroy();

    private static void AddSectionLabel(UIBuilder b, in LocaleText text)
    {
        SetRowHeight(b, 22f);
        var label = b.Text(in text, 12f, DashTheme.TextMuted);
        label.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        label.VerticalAlignment.Value = TextVerticalAlignment.Middle;
    }

    private static List<RectTransform> SplitRow(UIBuilder b, int columns, float[]? widths = null)
    {
        b.Empty("Row");
        b.Descend();
        var weights = new float[columns * 2 - 1];
        for (int i = 0; i < weights.Length; i++)
            weights[i] = (i % 2 == 0) ? (widths != null ? widths[i / 2] : 1f) : 0.06f;
        var splits = b.SplitIntoColumns(weights);
        var cells = new List<RectTransform>(columns);
        for (int i = 0; i < splits.Count; i += 2)
            cells.Add(splits[i]);
        b.Ascend();
        return cells;
    }

    private Button CellButton(UIBuilder b, RectTransform cell, in LocaleText label, Action<Button, UIInteractionContext>? pressed, in color fill)
    {
        b.DescendInto(cell);
        var button = b.Button(in label, pressed, fill);
        FillToParent(button.Slot);
        b.Ascend();
        return button;
    }

    private static Text CellText(UIBuilder b, RectTransform cell, in LocaleText content, float size, in color tint,
        TextHorizontalAlignment alignment)
    {
        b.DescendInto(cell);
        var text = b.Text(in content, size, tint);
        text.WordWrap.Value = false;
        text.HorizontalAlignment.Value = alignment;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        FillToParent(text.Slot);
        b.Ascend();
        return text;
    }

    private void Gate(Button button, bool needsHead)
    {
        if (button == null || button.IsDestroyed)
            return;
        (needsHead ? _needsHead : _needsRig).Add(button);
        Round(button, DashTheme.RadiusControl);

        // Button derives its disabled colour as a flat grey thats LIGHTER than the button on this panel so disabled
        // controls turn into white fucking slabs
        // recolour it and dim the label with it -xlinka
        foreach (var driver in button.StateTints)
            driver.DisabledColor.Value = DashTheme.Field;

        var label = button.Slot?.FindChild("Text", recursive: true)?.GetComponent<Text>();
        if (label != null && !label.IsDestroyed)
        {
            var textDriver = button.AddStateTint(label.Color, label.Color.Value, TintBlend.Replace);
            textDriver.HoverColor.Value = label.Color.Value;
            textDriver.PushedColor.Value = label.Color.Value;
            textDriver.DisabledColor.Value = DashTheme.TextMuted;
        }
    }

    private void MirrorMarkers()
    {
        if (!MirrorEditing.Value || _headProxy.Target is not { IsDestroyed: false } plane)
        {
            _mirrorPoses.Clear();
            _mirrorPlane = null;
            return;
        }
        bool planeMoved = ReferenceEquals(_mirrorPlane, plane)
            && (_mirrorPlanePosition != plane.GlobalPosition || _mirrorPlaneRotation != plane.GlobalRotation);
        _mirrorPlane = plane;
        _mirrorPlanePosition = plane.GlobalPosition;
        _mirrorPlaneRotation = plane.GlobalRotation;
        MirrorPair(_leftHandProxy.Target, _rightHandProxy.Target, plane, planeMoved);
        MirrorPair(_leftFootProxy.Target, _rightFootProxy.Target, plane, planeMoved);
        MirrorPair(_leftToolAnchorProxy.Target, _rightToolAnchorProxy.Target, plane, planeMoved);
        MirrorPair(_leftGrabAnchorProxy.Target, _rightGrabAnchorProxy.Target, plane, planeMoved);
        MirrorPair(_frontLeftPawProxy.Target, _frontRightPawProxy.Target, plane, planeMoved);
        MirrorPair(_rearLeftPawProxy.Target, _rearRightPawProxy.Target, plane, planeMoved);
    }

    private void MirrorPair(Slot? left, Slot? right, Slot plane, bool planeMoved)
    {
        if (left is not { IsDestroyed: false } || right is not { IsDestroyed: false })
            return;
        var current = (left.GlobalPosition, left.GlobalRotation, right.GlobalPosition, right.GlobalRotation);
        if (_mirrorPoses.TryGetValue(left, out var before))
        {
            bool leftChanged = current.Item1 != before.LeftPosition || current.Item2 != before.LeftRotation;
            bool rightChanged = current.Item3 != before.RightPosition || current.Item4 != before.RightRotation;
            var leftHand = left.GetComponent<Grabbable>()?.Grabber;
            var rightHand = right.GetComponent<Grabbable>()?.Grabber;
            // only the holder mirrors a drag. neither held and the authority mirrors inspector edits and undo
            // both moving at once is an alignment not a one-sided edit -xlinka
            bool mayAct = leftHand != null || rightHand != null
                ? ReferenceEquals((leftHand ?? rightHand)?.OwningUser, World.LocalUser)
                : World.IsAuthority;
            if (mayAct && !(leftHand != null && rightHand != null)
                && (leftChanged != rightChanged || planeMoved && !leftChanged && !rightChanged))
            {
                var from = leftChanged ? left : right;
                var to = leftChanged ? right : left;
                if (!to.LocalPosition.IsBlockedByDrive && !to.LocalRotation.IsBlockedByDrive
                    && to.LocalPosition.IsWriteAllowedQuietly() && to.LocalRotation.IsWriteAllowedQuietly())
                {
                    var local = plane.GlobalPointToLocal(from.GlobalPosition);
                    local.x = -local.x;
                    to.GlobalPosition = plane.LocalPointToGlobal(local);
                    var rotation = plane.GlobalRotationToLocal(from.GlobalRotation);
                    to.GlobalRotation = plane.GlobalRotation * MirrorTransform.ReflectRotation(rotation, float3.Right);
                }
            }
        }
        _mirrorPoses[left] = (left.GlobalPosition, left.GlobalRotation, right.GlobalPosition, right.GlobalRotation);
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        WirePanel();
        MirrorMarkers();

        if (World?.IsAuthority != true)
            return;
        var status = _statusText.Target;
        if (status == null || status.IsDestroyed)
            return;

        _rigSearchBackoff -= World?.Time?.Delta ?? 0f;
        _statusPoll -= World?.Time?.Delta ?? 0f;
        if (_statusPoll > 0f)
            return;
        _statusPoll = 0.25f;

        var rig = FindRigQuiet();
        bool rigFound = rig != null && !rig.IsDestroyed;
        bool headOnRig = rigFound && IsHeadMarkerOnRig(rig!);
        bool rigless = !(headOnRig && HeadsABody(rig!)) && HasRiglessHeadThrottled();
        bool ready = (rigFound && headOnRig) || rigless;

        if (_stateKnown && ready == _lastReady && rigFound == _lastRigFound && rigless == _lastRigless)
            return;
        _stateKnown = true;
        _lastReady = ready;
        _lastRigFound = rigFound;
        _lastRigless = rigless;

        LocaleTextRegistry.Bind(status, rigless ? AvatarStudioLocale.Rigless
            : !rigFound ? AvatarStudioLocale.NoModel
            : !headOnRig ? AvatarStudioLocale.Found
            : AvatarStudioLocale.Ready);

        // a rigless avatar gets the head buttons and Create, hands and body need a rig
        foreach (var button in _needsHead)
        {
            if (button != null && !button.IsDestroyed)
                button.Interactable.Value = rigless ? RiglessButtons.Contains(button.PressAction.MethodName ?? "") : ready;
        }
        foreach (var button in _needsRig)
        {
            if (button != null && !button.IsDestroyed)
                button.Interactable.Value = rigFound;
        }
    }

    // measured against the head bone, or the nearest bone if there isn't one, so a rig with an odd head name still counts
    private bool IsHeadMarkerOnRig(HumanoidRig rig)
    {
        var marker = _headProxy.Target;
        if (marker == null || marker.IsDestroyed)
            return false;
        var head = rig.TryGetBone(BodyNode.Head);
        if (MarkerOverBone(marker, head, HeadDetectionRadius))
            return true;
        var avatar = ResolveAvatarRoot(rig);
        var view = AvatarCalibration.ComputeView(avatar, rig);
        float radius = HeadDetectionRadius * MathF.Max(MathF.Abs(marker.GlobalScale.x), 0.0001f);
        if (view.Valid && float3.Distance(avatar.LocalPointToGlobal(view.LocalPosition), marker.GlobalPosition) <= radius)
            return true;
        if (head is { IsDestroyed: false })
            return false;

        foreach (var node in HumanoidRig.RequiredBones)
        {
            var bone = rig.TryGetBone(node);
            if (bone == null || bone.IsDestroyed)
                continue;
            if ((bone.GlobalPosition - marker.GlobalPosition).Length <= HeadDetectionRadius)
                return true;
        }
        return false;
    }

    // no IEnumerable GetComponentsInChildren, it allocates per slot and wrapped in a List it walks the whole bloody world -xlinka
    private HumanoidRig? _cachedRig;
    private float _rigSearchBackoff;
    private readonly List<HumanoidRig> _rigSearchBuffer = new();
    private readonly List<SkeletonBuilder> _skeletonSearchBuffer = new();

    private bool CachedRigStillValid()
    {
        var rig = _cachedRig;
        return rig != null && !rig.IsDestroyed && IsCandidate(rig.Slot) && rig.Bones.Count > 0;
    }

    private HumanoidRig? FindRigQuiet()
    {
        if (CachedRigStillValid() && IsHeadMarkerOnRig(_cachedRig!))
            return _cachedRig;

        // only the miss path is throttled, a hit never gets here
        if (_rigSearchBackoff > 0f)
            return CachedRigStillValid() ? _cachedRig : null;
        _rigSearchBackoff = RigSearchBackoffSeconds;
        _cachedRig = null;

        var world = World;
        if (world?.RootSlot == null)
            return null;

        _rigSearchBuffer.Clear();
        world.RootSlot.GetComponentsInChildren(_rigSearchBuffer);
        int bestScore = -1;
        for (int i = 0; i < _rigSearchBuffer.Count; i++)
        {
            var rig = _rigSearchBuffer[i];
            if (rig != null && !rig.IsDestroyed && IsCandidate(rig.Slot) && rig.Bones.Count > 0)
            {
                int score = ScoreRig(rig);
                if (score > bestScore)
                {
                    bestScore = score;
                    _cachedRig = rig;
                }
            }
        }
        _rigSearchBuffer.Clear();
        if (_cachedRig != null && bestScore >= 10)
            return _cachedRig;

        _skeletonSearchBuffer.Clear();
        world.RootSlot.GetComponentsInChildren(_skeletonSearchBuffer);
        for (int i = 0; i < _skeletonSearchBuffer.Count; i++)
        {
            var skeleton = _skeletonSearchBuffer[i];
            if (IsCandidate(skeleton?.Slot))
            {
                var candidate = EnsureRig(skeleton!);
                if (candidate != null)
                {
                    int score = ScoreRig(candidate);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        _cachedRig = candidate;
                    }
                }
            }
        }
        _skeletonSearchBuffer.Clear();
        return _cachedRig;
    }

    // a model appearing is human-scale, a second of status label lag is invisible and it's a quarter of the walks
    private const float RigSearchBackoffSeconds = 1f;

    // "Align All" snaps every marker onto the frames Create will write
    private void AlignMarkersToRig()
    {
        var rig = RequireRig();
        if (rig == null) return;
        var avatar = ResolveAvatarRoot(rig);
        if (avatar == null || avatar.IsDestroyed)
            return;
        AlignMarkersToComputedReferences(avatar, rig);
    }

    // position only, orientation is the Forward/Up/Right buttons so recentring keeps a hand-tuned facing
    private void AlignHeadPosition()
    {
        if (RiglessHead() is { } things)
        {
            RiglessAvatar.CenterSideways(_headProxy.Target, things);
            return;
        }
        var rig = RequireRig();
        if (rig == null) return;
        var avatar = ResolveAvatarRoot(rig);
        var pose = AvatarCalibration.ComputeView(avatar, rig, ResolveQuadRig(avatar, rig));
        if (pose.Valid && _headProxy.Target != null)
            _headProxy.Target.GlobalPosition = avatar.LocalPointToGlobal(pose.LocalPosition);
    }

    private void AlignHeadAxis(bool forward, bool up, bool right)
    {
        if (RiglessHead() is { } things && _headProxy.Target is { IsDestroyed: false } marker)
        {
            if (forward)
                RiglessAvatar.SnapAxis(marker, things, marker.Backward, flattenLocalY: true, flattenLocalZ: false);
            if (up)
                RiglessAvatar.SnapAxis(marker, things, marker.Up, flattenLocalY: false, flattenLocalZ: true);
            if (right)
                RiglessAvatar.SnapAxis(marker, things, marker.Right, flattenLocalY: true, flattenLocalZ: false);
            return;
        }
        var rig = RequireRig();
        if (rig == null) return;
        var head = _headProxy.Target;
        var bone = rig.TryGetBone(BodyNode.Head);
        if (head == null || head.IsDestroyed || bone == null || bone.IsDestroyed)
            return;

        if (forward)
            SnapMarkerAxis(head, bone, head.Backward, flattenLocalY: true);  // view forward is local -Z, keep level
        if (up)
            SnapMarkerAxis(head, bone, head.Up, flattenLocalZ: true);        // up stays out of the forward plane
        if (right)
            SnapMarkerAxis(head, bone, head.Right, flattenLocalY: true);     // right stays level
    }

    // rotates marker so fromWorld lines up with the nearest bone axis
    // flatten in the markers own frame, drop local Y to stay level and local Z to stay out of the forward plane, so
    // the snap doesnt pitch/roll the other axes
    private static void SnapMarkerAxis(Slot marker, Slot bone, float3 fromWorld, bool flattenLocalY = false, bool flattenLocalZ = false)
    {
        if (fromWorld.LengthSquared < 1e-8f)
            return;
        fromWorld = fromWorld.Normalized;
        float3 axis = GetClosestAxis(bone, fromWorld);
        float3 local = marker.GlobalDirectionToLocal(axis);
        if (flattenLocalY) local.y = 0f;
        if (flattenLocalZ) local.z = 0f;
        float3 toWorld = marker.LocalDirectionToGlobal(local);
        if (toWorld.LengthSquared < 1e-8f)
            return;
        marker.GlobalRotation = FabrikSolver.FromToRotation(fromWorld, toWorld.Normalized) * marker.GlobalRotation;
    }

    private static readonly float3[] LocalAxes = [float3.Right, float3.Up, float3.Forward];

    // bone local axis +-X/+-Y/+-Z in world space closest to worldDir, so the head frame follows however the hell the
    // skull was authored -xlinka
    private static float3 GetClosestAxis(Slot slot, float3 worldDir)
    {
        floatQ rot = slot.GlobalRotation;
        float3 best = worldDir;
        float bestAbs = -1f;
        foreach (var local in LocalAxes)
        {
            float3 world = rot * local;
            float d = float3.Dot(world, worldDir);
            float a = d < 0f ? -d : d;
            if (a > bestAbs)
            {
                bestAbs = a;
                best = d < 0f ? -world : world;
            }
        }
        return best.LengthSquared > 1e-8f ? best.Normalized : worldDir;
    }

    // grip axes come off the forearm chain, imported hand bones are often rolled sideways, fuck knows why -xlinka
    private void AlignHands()
    {
        var rig = RequireRig();
        if (rig == null) return;
        var avatar = ResolveAvatarRoot(rig);
        if (avatar == null || avatar.IsDestroyed)
            return;
        if (QuadrupedMode.Value)
        {
            AlignQuadMarkers(avatar, rig, head: false);
            return;
        }
        ApplyMarkerPose(_leftHandProxy.Target, avatar, AvatarCalibration.ComputeHandGrip(avatar, rig, rightSide: false));
        ApplyMarkerPose(_rightHandProxy.Target, avatar, AvatarCalibration.ComputeHandGrip(avatar, rig, rightSide: true));
    }

    private void AlignToolAnchors()
    {
        SquareAnchorToHand(_leftToolAnchorProxy.Target, _leftHandProxy.Target);
        SquareAnchorToHand(_leftGrabAnchorProxy.Target, _leftHandProxy.Target);
        SquareAnchorToHand(_rightToolAnchorProxy.Target, _rightHandProxy.Target);
        SquareAnchorToHand(_rightGrabAnchorProxy.Target, _rightHandProxy.Target);
    }

    private static void SquareAnchorToHand(Slot anchor, Slot hand)
    {
        if (anchor == null || anchor.IsDestroyed || hand == null || hand.IsDestroyed)
            return;
        anchor.GlobalRotation = hand.GlobalRotation;
    }

    // pelvis + feet from geometric body-forward frames, turns on those calibration options when the rig has the bones
    private void AlignBody()
    {
        var rig = RequireRig();
        if (rig == null) return;
        var avatar = ResolveAvatarRoot(rig);
        if (avatar == null || avatar.IsDestroyed)
            return;
        if (FourLegs)
        {
            AlignQuadMarkers(avatar, rig, head: false);
            return;
        }
        if (rig.TryGetBone(BodyNode.LeftFoot) != null && rig.TryGetBone(BodyNode.RightFoot) != null)
            CalibrateFeet.Value = true;
        if (rig.TryGetBone(BodyNode.Hips) != null)
            CalibratePelvis.Value = true;
        ApplyMarkerPose(_pelvisProxy.Target, avatar, AvatarCalibration.ComputePelvis(avatar, rig));
        ApplyMarkerPose(_leftFootProxy.Target, avatar, AvatarCalibration.ComputeFoot(avatar, rig, rightSide: false));
        ApplyMarkerPose(_rightFootProxy.Target, avatar, AvatarCalibration.ComputeFoot(avatar, rig, rightSide: true));
    }

    // references are measured against world up. a model standing some other way because gravity turned the local user
    // measures wrong and stays wrong once worn, so refuse it
    private bool StandsTurned(HumanoidRig rig)
    {
        var person = World?.LocalUser?.Root;
        if (person == null || float3.Dot(person.PersonUp, float3.Up) > 0.9999f
            || !AvatarCalibration.TryComputeBodyAxes(rig, out var body, out _, out _) || float3.Dot(body, float3.Up) > 0.7f)
            return false;
        LumoraLogger.Warn("AvatarStudio: refused, the model is not standing on the world's up");
        ToolNotice.Say(World, StudioTurnedTitle.Resolve(), StudioTurnedText.Resolve());
        return true;
    }

    private static readonly LocaleText StudioTurnedTitle = "AvatarStudio.TurnedTitle".AsLocale("Avatar not measured");
    private static readonly LocaleText StudioTurnedText = "AvatarStudio.TurnedText".AsLocale("It has to stand upright in the world. Bring it out on normal gravity.");

    private void AlignMarkersToComputedReferences(Slot avatar, HumanoidRig rig)
    {
        if (StandsTurned(rig))
            return;
        if (QuadrupedMode.Value)
        {
            AlignQuadMarkers(avatar, rig, head: true);
            RefreshOptionalMarkers();
            RefreshDirectionArrows();
            return;
        }
        if (TaurMode.Value)
        {
            AlignTaurMarkers(avatar, rig);
            RefreshOptionalMarkers();
            RefreshDirectionArrows();
            return;
        }
        AvatarCalibration.AlignAvatarFacing(avatar, rig);

        bool hasFeet = rig.TryGetBone(BodyNode.LeftFoot) != null && rig.TryGetBone(BodyNode.RightFoot) != null;
        bool hasPelvis = rig.TryGetBone(BodyNode.Hips) != null;
        if (hasFeet)
            CalibrateFeet.Value = true;
        if (hasPelvis)
            CalibratePelvis.Value = true;

        ApplyMarkerPose(_headProxy.Target, avatar, AvatarCalibration.ComputeView(avatar, rig));
        var leftGrip = AvatarCalibration.ComputeHandGrip(avatar, rig, rightSide: false);
        var rightGrip = AvatarCalibration.ComputeHandGrip(avatar, rig, rightSide: true);
        ApplyMarkerPose(_leftHandProxy.Target, avatar, leftGrip);
        ApplyMarkerPose(_rightHandProxy.Target, avatar, rightGrip);
        ApplyMarkerPose(_leftToolAnchorProxy.Target, avatar, AvatarCalibration.ComputeToolAnchor(avatar, rig, false, leftGrip));
        ApplyMarkerPose(_rightToolAnchorProxy.Target, avatar, AvatarCalibration.ComputeToolAnchor(avatar, rig, true, rightGrip));
        ApplyMarkerPose(_leftGrabAnchorProxy.Target, avatar, AvatarCalibration.ComputeGrabAnchor(avatar, rig, false, leftGrip));
        ApplyMarkerPose(_rightGrabAnchorProxy.Target, avatar, AvatarCalibration.ComputeGrabAnchor(avatar, rig, true, rightGrip));
        if (hasFeet)
        {
            ApplyMarkerPose(_leftFootProxy.Target, avatar, AvatarCalibration.ComputeFoot(avatar, rig, rightSide: false));
            ApplyMarkerPose(_rightFootProxy.Target, avatar, AvatarCalibration.ComputeFoot(avatar, rig, rightSide: true));
        }
        if (hasPelvis)
            ApplyMarkerPose(_pelvisProxy.Target, avatar, AvatarCalibration.ComputePelvis(avatar, rig));

        RefreshOptionalMarkers();
        RefreshDirectionArrows();
        LumoraLogger.Debug($"AvatarStudio: auto-aligned markers from computed references on '{avatar.SlotName.Value}'");
    }

    private QuadrupedRig? ResolveQuadRig(Slot avatar, HumanoidRig rig)
    {
        if (!FourLegs)
            return null;
        var quad = OwnParts.Component<QuadrupedRig>(avatar);
        if (quad != null && (!TaurMode.Value || TaurBody.IsTaurMap(quad, rig)))
            return quad;
        var skeleton = OwnParts.Component<SkeletonBuilder>(avatar) ?? OwnParts.Component<SkeletonBuilder>(rig.Slot);
        if (skeleton == null)
            return null;
        bool fresh = quad == null;
        quad ??= avatar.AttachComponent<QuadrupedRig>();
        if (!TaurMode.Value)
            quad.PopulateFromSkeleton(skeleton);
        else if (!TaurBody.Populate(quad, skeleton, rig, force: true))
        {
            if (fresh)
                quad.Destroy();
            return null;
        }
        return quad;
    }

    // head and hands from the biped set, the rest from the four-legged map
    private void AlignTaurMarkers(Slot avatar, HumanoidRig rig)
    {
        AvatarCalibration.AlignAvatarFacing(avatar, rig);
        ApplyMarkerPose(_headProxy.Target, avatar, AvatarCalibration.ComputeView(avatar, rig, ResolveQuadRig(avatar, rig)));
        var leftGrip = AvatarCalibration.ComputeHandGrip(avatar, rig, rightSide: false);
        var rightGrip = AvatarCalibration.ComputeHandGrip(avatar, rig, rightSide: true);
        ApplyMarkerPose(_leftHandProxy.Target, avatar, leftGrip);
        ApplyMarkerPose(_rightHandProxy.Target, avatar, rightGrip);
        ApplyMarkerPose(_leftToolAnchorProxy.Target, avatar, AvatarCalibration.ComputeToolAnchor(avatar, rig, false, leftGrip));
        ApplyMarkerPose(_rightToolAnchorProxy.Target, avatar, AvatarCalibration.ComputeToolAnchor(avatar, rig, true, rightGrip));
        ApplyMarkerPose(_leftGrabAnchorProxy.Target, avatar, AvatarCalibration.ComputeGrabAnchor(avatar, rig, false, leftGrip));
        ApplyMarkerPose(_rightGrabAnchorProxy.Target, avatar, AvatarCalibration.ComputeGrabAnchor(avatar, rig, true, rightGrip));
        AlignQuadMarkers(avatar, rig, head: false);
    }

    private void AlignQuadMarkers(Slot avatar, HumanoidRig faceRig, bool head)
    {
        var quad = ResolveQuadRig(avatar, faceRig);
        if (quad == null)
            return;
        // taur facing already comes from the upper body's shoulders
        if (!TaurMode.Value)
            quad.AlignAvatarFacing();
        if (head)
            ApplyMarkerPose(_headProxy.Target, avatar, AvatarCalibration.ComputeView(avatar, faceRig, quad));
        ApplyMarkerPose(_chestProxy.Target, avatar, AvatarCalibration.ComputeQuadBone(avatar, quad, QuadNode.Chest));
        ApplyMarkerPose(_pelvisProxy.Target, avatar, AvatarCalibration.ComputeQuadBone(avatar, quad, QuadNode.Pelvis));
        ApplyMarkerPose(_frontLeftPawProxy.Target, avatar, AvatarCalibration.ComputeQuadBone(avatar, quad, QuadNode.FrontLeftPaw));
        ApplyMarkerPose(_frontRightPawProxy.Target, avatar, AvatarCalibration.ComputeQuadBone(avatar, quad, QuadNode.FrontRightPaw));
        ApplyMarkerPose(_rearLeftPawProxy.Target, avatar, AvatarCalibration.ComputeQuadBone(avatar, quad, QuadNode.RearLeftPaw));
        ApplyMarkerPose(_rearRightPawProxy.Target, avatar, AvatarCalibration.ComputeQuadBone(avatar, quad, QuadNode.RearRightPaw));
        CalibratePelvis.Value = true;
    }

    private static void ApplyMarkerPose(Slot marker, Slot avatar, in AvatarCalibration.RefPose pose)
    {
        if (!pose.Valid || marker == null || marker.IsDestroyed || avatar == null || avatar.IsDestroyed)
            return;
        marker.GlobalPosition = avatar.LocalPointToGlobal(pose.LocalPosition);
        marker.GlobalRotation = avatar.GlobalRotation * pose.LocalRotation;
    }

    // yaw pelvis markers local -Z along the rigs geometric forward, shoulder line x hips->head, horizontal only
    // never a bones rotation, hips on imported anthro rigs are often authored facing behind the body ffs -xlinka
    private void FacePelvisForward(HumanoidRig rig)
    {
        var pelvis = _pelvisProxy.Target;
        if (pelvis == null || pelvis.IsDestroyed)
            return;
        float3? fwd = rig.WorldForwardAxis ?? rig.GuessForwardAxis();
        if (!fwd.HasValue || fwd.Value.LengthSquared < 1e-8f)
            return;
        // Up fallback like the spawn, facing exactly away is a 180 with no axis and a horizontal one flips the hips upside down
        pelvis.GlobalRotation = FabrikSolver.FromToRotation(pelvis.Backward, fwd.Value.Normalized, float3.Up) * pelvis.GlobalRotation;
    }

    private HumanoidRig RequireRig()
    {
        var rig = FindRig();
        if (rig == null || rig.IsDestroyed)
        {
            LumoraLogger.Warn("AvatarStudio: nothing to align to - put the head marker over the avatar's head first");
            return null!;
        }
        return StandsTurned(rig) ? null! : rig;
    }

    private static void AlignMarker(Slot marker, Slot bone, bool copyRotation = false)
    {
        if (marker == null || marker.IsDestroyed || bone == null || bone.IsDestroyed)
            return;
        marker.GlobalPosition = bone.GlobalPosition;
        if (copyRotation)
            marker.GlobalRotation = bone.GlobalRotation;
    }

    // not the shared checkbox, its tick character has no glyph in the dash face or in-world fallback and renders as ? -xlinka
    private void AddToggleRow(UIBuilder b, in LocaleText label, Sync<bool> state)
    {
        SetRowHeight(b, 36f);
        var cells = SplitRow(b, 2, new[] { 0.74f, 0.26f });
        CellText(b, cells[0], in label, 14f, DashTheme.Text, TextHorizontalAlignment.Left);

        var pill = CellButton(b, cells[1], state.Value ? AvatarStudioLocale.On : AvatarStudioLocale.Off, null, DashTheme.Surface);
        pill.Slot.AttachComponent<PressToggle>().TargetValue.Target = state;
        Round(pill, 14f);
        PaintToggle(pill, state.Value);
        _togglePills.Add(pill);
    }

    // pills follow the value, not the press, the optional-marker refresh flips these too -xlinka
    private void PaintToggles()
    {
        var rows = ToggleRows;
        for (int i = 0; i < _togglePills.Count && i < rows.Length; i++)
            PaintToggle(_togglePills[i], rows[i].State.Value);
    }

    private void Round(Button? button, float radius)
    {
        if (button == null || button.IsDestroyed || _panelTheme == null || _panelTheme.IsDestroyed)
            return;
        var image = button.Slot?.GetComponent<Image>();
        if (image == null || image.IsDestroyed)
            return;
        image.Texture.Target = _panelTheme.RoundedSprite;
        image.NineSlice.Value = true;
        image.Borders.Value = new float4(radius, radius, radius, radius);
    }

    private static void PaintToggle(Button? pill, bool on)
    {
        if (pill == null || pill.IsDestroyed)
            return;

        var fill = on ? DashTheme.Accent : DashTheme.Surface;
        var image = pill.Slot?.GetComponent<Image>();
        // tint is DRIVEN by the button's color driver, a field write gets overwritten next apply
        // reconfigure the driver, AddStateTint reuses the one already holding the field -xlinka
        if (image != null && !image.IsDestroyed)
            pill.AddStateTint(image.Tint, fill);

        var text = pill.Slot?.FindChild("Text", recursive: true)?.GetComponent<Text>();
        if (text != null && !text.IsDestroyed)
        {
            LocaleTextRegistry.Bind(text, on ? AvatarStudioLocale.On : AvatarStudioLocale.Off);
            text.Color.Value = on ? DashTheme.OnAccent : DashTheme.TextDim;
        }
    }

    private static void SetRowHeight(UIBuilder b, float height)
    {
        b.MinHeight(height).PreferredHeight(height).FlexibleHeight(0f);
    }

    private static void FillToParent(Slot slot)
    {
        var rect = slot.GetComponent<RectTransform>() ?? slot.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = float2.Zero;
        rect.OffsetMax.Value = float2.Zero;
    }


    public void RunCreate()
    {
        var rig = FindRig();
        // no body under the head marker but somethings there, a box head, prop hands, antlers with three bones, so
        // each markers things become that body part under a pose driver -xlinka
        bool onRig = rig != null && !rig.IsDestroyed && IsHeadMarkerOnRig(rig) && HeadsABody(rig);
        if (!onRig && !QuadrupedMode.Value && World != null && HasRiglessHead())
        {
            var made = RiglessAvatar.Build(World, Slot, RiglessMarkers());
            if (made != null)
            {
                if (ProtectAvatar.Value)
                    ItemSeals.Protect(made);
                Slot.Destroy();
            }
            return;
        }
        if (rig == null || rig.IsDestroyed)
        {
            LumoraLogger.Warn("AvatarStudio: no rigged model found under the markers - line them up and try again");
            return;
        }

        var avatar = ResolveAvatarRoot(rig);
        if (avatar == null || avatar.IsDestroyed)
            return;

        // four legs picked but not all four found, stop here or it comes out as a person standing on two of them
        // hips and chest with no chain between them would create fine and then never go on, so stop them here too
        if (QuadrupedMode.Value && World != null && ResolveQuadRig(avatar, rig) is { } quadMap
            && (!quadMap.IsQuadruped || !QuadrupedIKSolver.HasSpine(quadMap)))
        {
            string animalName = avatar.SlotName.Value ?? "Model";
            RigReport.Spawn(World, animalName, BoneReport(avatar, rig), Slot.GlobalPosition);
            LumoraLogger.Warn($"AvatarStudio: '{animalName}' {(quadMap.IsQuadruped ? "has no chain from its hips to its chest" : "has no four whole legs")}; create refused, report put up");
            return;
        }

        // a rig that isn't a whole body would get IK over half a skeleton, say what's missing and stop before anything
        // on the model changes
        if (!FourLegs && !rig.IsHumanoid && World != null)
        {
            string modelName = avatar.SlotName.Value ?? "Model";
            var bones = OwnParts.Component<SkeletonBuilder>(avatar) ?? OwnParts.Component<SkeletonBuilder>(rig.Slot);
            RigReport.Spawn(World, modelName, RigReport.Describe(rig, bones, modelName), Slot.GlobalPosition);
            LumoraLogger.Warn($"AvatarStudio: '{modelName}' is not a whole body; create refused, report put up");
            return;
        }

        // import already put AvatarForm + AvatarIK on the model slot, ResolveObjectRoot is a different slot
        // attaching there = two AvatarIK fighting over one rig, a right mess. reuse the import slot, sweep stray
        // duplicates -xlinka
        foreach (var strayIk in new List<AvatarIK>(OwnParts.Components<AvatarIK>(avatar)))
            if (strayIk.Slot != avatar)
                strayIk.Destroy();
        foreach (var strayRoot in new List<AvatarForm>(OwnParts.Components<AvatarForm>(avatar)))
            if (strayRoot.Slot != avatar)
                strayRoot.Destroy();

        var skeleton = OwnParts.Component<SkeletonBuilder>(avatar) ?? OwnParts.Component<SkeletonBuilder>(rig.Slot);
        if (skeleton == null)
        {
            LumoraLogger.Warn("AvatarStudio: rig has no skeleton; cannot create");
            return;
        }

        // strip import-time helpers, per-bone pose handles with grab + collider + visual, whole-model grabs, object
        // roots
        // the finished avatar gets one root grab through the equip path
        AvatarRigSetup.RemovePoseHandles(rig);
        foreach (var grab in new List<Grabbable>(OwnParts.Components<Grabbable>(avatar)))
            grab.Destroy();
        foreach (var objectRoot in new List<ObjectRoot>(OwnParts.Components<ObjectRoot>(avatar)))
            objectRoot.Destroy();

        var form = avatar.GetComponent<AvatarForm>() ?? avatar.AttachComponent<AvatarForm>();

        // the tickbox is the avatar's body from here on both ways, equip keeps it and never guesses again. two legs
        // takes away whatever a four-legged guess left so hands, trackers and calibration read the biped rig -xlinka
        form.BodyType.Value = TaurMode.Value ? AvatarBodyType.Taur
            : QuadrupedMode.Value ? AvatarBodyType.Quadruped : AvatarBodyType.Biped;
        if (!FourLegs)
        {
            foreach (var guessedIk in new List<QuadrupedIK>(OwnParts.Components<QuadrupedIK>(avatar)))
                guessedIk.Destroy();
            foreach (var guessedRig in new List<QuadrupedRig>(OwnParts.Components<QuadrupedRig>(avatar)))
                guessedRig.Destroy();
        }

        if (QuadrupedMode.Value
            && avatar.GetComponent<QuadrupedRig>() == null
            && OwnParts.Component<QuadrupedRig>(avatar) == null)
        {
            var forced = avatar.AttachComponent<QuadrupedRig>();
            forced.PopulateFromSkeleton(skeleton);
            LumoraLogger.Debug(
                $"AvatarStudio: quadruped mode - built a QuadrupedRig with {forced.Bones.Count} bones mapped "
                + $"(IsQuadruped={forced.IsQuadruped}), bypassing pose detection");
        }

        // references first, so the paw markers key the legs when the body is mapped
        if (TaurMode.Value && BuildReferencesFromMarkers(avatar))
        {
            var taurRig = OwnParts.Component<QuadrupedRig>(avatar) ?? avatar.AttachComponent<QuadrupedRig>();
            if (!TaurBody.Populate(taurRig, skeleton, rig, force: true))
                LumoraLogger.Warn("AvatarStudio: taur picked, but no person on four legs was found in the bones");
        }

        var quadrupedIk = QuadrupedIK.TryAttachFor(avatar, skeleton, rig);
        if (quadrupedIk != null)
        {
            if (!BuildReferencesFromMarkers(avatar))
            {
                if (quadrupedIk is TaurIK)
                    AvatarCalibration.AutoPlaceTaurReferences(avatar, quadrupedIk.Rig.Target, rig);
                else
                    AvatarCalibration.AutoPlaceQuadReferences(avatar, quadrupedIk.Rig.Target, rig);
            }
            quadrupedIk.GenerateBodyColliders(again: true);
        }
        else
        {
            var avatarIk = avatar.GetComponent<AvatarIK>() ?? avatar.AttachComponent<AvatarIK>();
            avatarIk.Enabled.Value = true;
            avatarIk.Skeleton.Target = skeleton;
            avatarIk.Rig.Target = rig;
            AvatarCalibration.AlignAvatarFacing(avatar, rig);
            if (!BuildReferencesFromMarkers(avatar))
                AvatarCalibration.AutoPlaceReferences(avatar, rig, CalibrateFeet.Value, CalibratePelvis.Value);
            avatarIk.GenerateBodyColliders(again: true);
        }

        // unworn avatar grabbable, coarse body colliders + one root Grabbable
        // BlockWhenWorn = pickable on the ground, ungrabbable once worn under a user root. equipping stays its own
        // action via the equip target/menu
        var avatarGrab = avatar.GetComponent<Grabbable>() ?? avatar.AttachComponent<Grabbable>();
        avatarGrab.BlockWhenWorn.Value = true;

        // hide the head from the wearer unless the model already has an override for it
        AvatarCalibration.EnsureHeadViewOverride(avatar, rig);

        // made here once and marked so equip never adds them again. eyes go by the tickbox alone since blink and gaze
        // work off shapes on the many avatars with no eye bones
        if (!(avatar.GetComponent<AvatarForm>()?.FaceSetUp.Value ?? false))
            AvatarEquipManager.SetUpFace(avatar, SetupEyes.Value);

        (avatar.GetComponent<AvatarForm>() ?? avatar.AttachComponent<AvatarForm>()).EnsureEquipTarget();
        LumoraLogger.Debug($"AvatarStudio: created avatar '{avatar.SlotName.Value}' - click it to equip");
        if (ProtectAvatar.Value)
            ItemSeals.Protect(avatar);
        Slot.Destroy();
    }

    private List<RiglessAvatar.Marker> RiglessMarkers()
    {
        var markers = new List<RiglessAvatar.Marker>
        {
            new(_headProxy.Target, BodyNode.Head, HeadDetectionRadius),
            new(_leftHandProxy.Target, BodyNode.LeftHand, LimbDetectionRadius, _leftToolAnchorProxy.Target, _leftGrabAnchorProxy.Target),
            new(_rightHandProxy.Target, BodyNode.RightHand, LimbDetectionRadius, _rightToolAnchorProxy.Target, _rightGrabAnchorProxy.Target),
        };
        if (CalibratePelvis.Value)
            markers.Add(new(_pelvisProxy.Target, BodyNode.Hips, LimbDetectionRadius));
        if (CalibrateFeet.Value)
        {
            markers.Add(new(_leftFootProxy.Target, BodyNode.LeftFoot, LimbDetectionRadius));
            markers.Add(new(_rightFootProxy.Target, BodyNode.RightFoot, LimbDetectionRadius));
        }
        return markers;
    }

    private readonly List<Collider> _riglessBuffer = new();

    private bool HasRiglessHead()
        => World != null && !QuadrupedMode.Value
           && RiglessAvatar.At(World, Slot, new(_headProxy.Target, BodyNode.Head, HeadDetectionRadius), _riglessBuffer).Count > 0;

    // the status check walks every collider and grabbable, so a miss backs off like the rig search
    private double _riglessMissAt = double.NegativeInfinity;

    private bool HasRiglessHeadThrottled()
    {
        double now = World?.Time?.TotalTime ?? 0.0;
        if (now - _riglessMissAt < RigSearchBackoffSeconds)
            return false;
        if (HasRiglessHead())
            return true;
        _riglessMissAt = now;
        return false;
    }

    // a rig with a few bones (antlers, a tail) under the head marker is a prop and goes the rigless way
    private bool HeadsABody(HumanoidRig rig) => QuadrupedMode.Value || RiglessAvatar.IsBody(rig);

    // what the head marker sits on when there's no body under it, for the head buttons to square up with
    private List<Slot>? RiglessHead()
    {
        if (World == null || QuadrupedMode.Value)
            return null;
        var rig = FindRigQuiet();
        if (rig is { IsDestroyed: false } && IsHeadMarkerOnRig(rig) && HeadsABody(rig))
            return null;
        var things = RiglessAvatar.At(World, Slot, new(_headProxy.Target, BodyNode.Head, HeadDetectionRadius), _riglessBuffer);
        return things.Count > 0 ? things : null;
    }

    private static readonly HashSet<string> RiglessButtons = new()
    {
        nameof(OnCreate), nameof(OnCenterHead), nameof(OnHeadForward), nameof(OnHeadUp), nameof(OnHeadRight),
    };

    private bool BuildReferencesFromMarkers(Slot avatar)
    {
        if (avatar == null || avatar.IsDestroyed || _headProxy.Target == null || _headProxy.Target.IsDestroyed)
            return false;

        var existing = avatar.FindChild("AvatarReferences", recursive: false);
        if (existing != null && !existing.IsDestroyed)
            existing.Destroy();

        var root = avatar.AddSlot("AvatarReferences");
        root.LocalPosition.Value = float3.Zero;
        root.LocalRotation.Value = floatQ.Identity;

        PlaceReferenceFromMarker(root, avatar, _headProxy.Target, AvatarReferenceKind.View, "View");
        PlaceReferenceFromMarker(root, avatar, _leftHandProxy.Target, AvatarReferenceKind.LeftHandGrip, "LeftHandGrip");
        PlaceReferenceFromMarker(root, avatar, _rightHandProxy.Target, AvatarReferenceKind.RightHandGrip, "RightHandGrip");
        if (CalibrateFeet.Value)
        {
            PlaceReferenceFromMarker(root, avatar, _leftFootProxy.Target, AvatarReferenceKind.LeftFoot, "LeftFoot");
            PlaceReferenceFromMarker(root, avatar, _rightFootProxy.Target, AvatarReferenceKind.RightFoot, "RightFoot");
        }
        if (CalibratePelvis.Value)
            PlaceReferenceFromMarker(root, avatar, _pelvisProxy.Target, AvatarReferenceKind.Pelvis, "Pelvis");

        if (!QuadrupedMode.Value)
        {
            PlaceReferenceFromMarker(root, avatar, _leftToolAnchorProxy.Target, AvatarReferenceKind.LeftHandToolAnchor, "LeftHandToolAnchor");
            PlaceReferenceFromMarker(root, avatar, _rightToolAnchorProxy.Target, AvatarReferenceKind.RightHandToolAnchor, "RightHandToolAnchor");
            PlaceReferenceFromMarker(root, avatar, _leftGrabAnchorProxy.Target, AvatarReferenceKind.LeftHandGrabAnchor, "LeftHandGrabAnchor");
            PlaceReferenceFromMarker(root, avatar, _rightGrabAnchorProxy.Target, AvatarReferenceKind.RightHandGrabAnchor, "RightHandGrabAnchor");
        }

        if (FourLegs)
        {
            PlaceReferenceFromMarker(root, avatar, _frontLeftPawProxy.Target, AvatarReferenceKind.FrontLeftPaw, "FrontLeftPaw");
            PlaceReferenceFromMarker(root, avatar, _frontRightPawProxy.Target, AvatarReferenceKind.FrontRightPaw, "FrontRightPaw");
            PlaceReferenceFromMarker(root, avatar, _rearLeftPawProxy.Target, AvatarReferenceKind.RearLeftPaw, "RearLeftPaw");
            PlaceReferenceFromMarker(root, avatar, _rearRightPawProxy.Target, AvatarReferenceKind.RearRightPaw, "RearRightPaw");
        }

        return true;
    }

    private static void PlaceReferenceFromMarker(Slot referenceRoot, Slot avatar, Slot marker, AvatarReferenceKind kind, string name)
    {
        if (referenceRoot == null || avatar == null || marker == null || marker.IsDestroyed)
            return;

        var slot = referenceRoot.AddSlot(name);
        slot.LocalPosition.Value = avatar.GlobalPointToLocal(marker.GlobalPosition);
        slot.LocalRotation.Value = avatar.GlobalRotation.Inverse * marker.GlobalRotation;
        slot.AttachComponent<AvatarReferencePoint>().Kind.Value = kind;
    }

    // NOT a physics overlap, queries only see registered bodies and imported bone colliders might not be registered
    private HumanoidRig FindRig()
    {
        var world = World;
        if (world?.RootSlot == null)
            return null!;

        var rigs = new List<HumanoidRig>();
        foreach (var skeleton in new List<SkeletonBuilder>(world.RootSlot.GetComponentsInChildren<SkeletonBuilder>()))
        {
            if (!IsCandidate(skeleton?.Slot))
                continue;
            var rig = EnsureRig(skeleton!);
            if (rig != null && !rigs.Contains(rig))
                rigs.Add(rig);
        }
        foreach (var rig in new List<HumanoidRig>(world.RootSlot.GetComponentsInChildren<HumanoidRig>()))
        {
            if (rig == null || rig.IsDestroyed || !IsCandidate(rig.Slot))
                continue;
            if (!rigs.Contains(rig))
                rigs.Add(rig);
        }

        if (rigs.Count == 0)
        {
            LumoraLogger.Warn("AvatarStudio: no rigged/skinned model in the world - import a humanoid model first");
            return null!;
        }

        HumanoidRig? best = null;
        int bestScore = 0;
        foreach (var rig in rigs)
        {
            int score = ScoreRig(rig);
            if (score > bestScore)
            {
                bestScore = score;
                best = rig;
            }
        }
        if (best != null)
            return best;

        // nothing under the markers but exactly one candidate, use it
        if (rigs.Count == 1)
            return rigs[0];

        LumoraLogger.Warn("AvatarStudio: markers aren't over any of the rigged models - line them up over the avatar");
        return null!;
    }

    // a skeleton riding on a head or hand part of a made avatar is a prop, never a body to rig again
    private bool IsCandidate(Slot? slot)
        => slot != null && !slot.IsDestroyed && !slot.IsDescendantOf(Slot) && slot.ActiveUserRoot == null
           && OwnParts.Above<AvatarPoseDriver>(slot) == null;

    // builds a rig from the skeleton if missing, same as avatar import. null if no usable bones map
    private static HumanoidRig? EnsureRig(SkeletonBuilder skeleton)
    {
        var rig = skeleton.Slot.GetComponent<HumanoidRig>();
        if (rig == null)
        {
            rig = skeleton.Slot.AttachComponent<HumanoidRig>();
            rig.PopulateFromSkeleton(skeleton);
            LumoraLogger.Debug($"AvatarStudio: built a HumanoidRig from '{skeleton.Slot.SlotName.Value}' (IsHumanoid={rig.IsHumanoid}, {rig.Bones.Count} bones)");
        }
        return rig.Bones.Count > 0 ? rig : null;
    }

    private int ScoreRig(HumanoidRig rig)
    {
        int score = 0;
        score += IsHeadMarkerOnRig(rig) ? 10 : 0;
        score += MarkerOverBone(_leftHandProxy.Target, rig.TryGetBone(BodyNode.LeftHand), LimbDetectionRadius) ? 1 : 0;
        score += MarkerOverBone(_rightHandProxy.Target, rig.TryGetBone(BodyNode.RightHand), LimbDetectionRadius) ? 1 : 0;
        if (CalibrateFeet.Value)
        {
            score += MarkerOverBone(_leftFootProxy.Target, rig.TryGetBone(BodyNode.LeftFoot), LimbDetectionRadius) ? 1 : 0;
            score += MarkerOverBone(_rightFootProxy.Target, rig.TryGetBone(BodyNode.RightFoot), LimbDetectionRadius) ? 1 : 0;
        }
        if (CalibratePelvis.Value)
            score += MarkerOverBone(_pelvisProxy.Target, rig.TryGetBone(BodyNode.Hips), LimbDetectionRadius) ? 1 : 0;
        return score;
    }

    // radius scales with the marker like the visible halo, so the cue and the test stay in sync
    private static bool MarkerOverBone(Slot marker, Slot bone, float radius)
    {
        if (marker == null || marker.IsDestroyed || bone == null || bone.IsDestroyed)
            return false;
        float scaled = radius * MathF.Max(marker.GlobalScale.x, 0.0001f);
        return (marker.GlobalPosition - bone.GlobalPosition).LengthSquared <= scaled * scaled;
    }

    // highest ObjectRoot ancestor, else the topmost non-world ancestor (import root), where the avatar runtime lives
    private static Slot ResolveObjectRoot(Slot from)
    {
        Slot best = from;
        Slot withRoot = null!;
        for (var s = from; s != null && !s.IsRootSlot; s = s.Parent)
        {
            best = s;
            if (s.GetComponent<ObjectRoot>() != null)
                withRoot = s;
        }
        return withRoot ?? best;
    }

    private static Slot ResolveAvatarRoot(HumanoidRig rig)
    {
        if (rig == null || rig.IsDestroyed)
            return null!;
        var avatar = ResolveObjectRoot(rig.Slot);
        var existingIk = OwnParts.Component<AvatarIK>(avatar);
        if (existingIk != null && !existingIk.IsDestroyed)
            return existingIk.Slot;
        var existingQuad = OwnParts.Component<QuadrupedIK>(avatar);
        return existingQuad != null && !existingQuad.IsDestroyed ? existingQuad.Slot : avatar;
    }

}
