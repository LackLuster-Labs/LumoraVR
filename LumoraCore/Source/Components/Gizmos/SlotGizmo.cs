// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Gizmos;

[GizmoForComponent(typeof(Slot))]
[ComponentCategory("Utility/Gizmos")]
public class SlotGizmo : ImplementableComponent, IGizmo, IGizmoDragHost
{
    public const float BUTTON_SIZE = 0.025f;

    public const float BUTTONS_OFFSET = 0.025f;

    public const float BUTTON_SEPARATION = 0.005f;

    public readonly SyncRef<Slot> TargetSlotRef = null!;

    // synced so the authority can clear it when that user leaves
    // never persisted, the owning user doesnt survive the session
    [NonPersistent]
    public readonly SyncRef<User> Owner = null!;

    public readonly Sync<bool> Active = null!;

    public readonly Sync<bool> IsFolded = null!;

    public readonly Sync<bool> IsLocalSpace = null!;

    // 0=translate, 1=rotate, 2=scale
    public readonly Sync<int> ActiveMode = null!;

    // owners preference sets the shared layout, other users preferences never overwrite it
    [NonPersistent]
    public readonly Sync<EngineSettings.GizmoControlStyle> ControlStyle = null!;

    public readonly SyncRef<Component> LinkedInspector = null!;

    public event Action<int> OnModeChanged = null!;

    public event Action<bool> OnSpaceChanged = null!;

    public event Action OnOpenParentRequested = null!;

    public Slot TargetSlot => (TargetSlotRef?.Target) ?? null!;

    // a rig is one users. its type, fold, target and pose are written from their machine alone, everyone else
    // only looks at it, or the last one to touch it wins for everyone
    public bool IsMine => Owner?.Target is { } owner && ReferenceEquals(owner, World?.LocalUser);

    // the owner moves it, unless an older build made it in a byte the owner cant write. then nobody moves it and
    // their clear all still takes it
    private bool WritesRig => IsMine && World is { LocalUser: { } local } world && WorldGizmos.MadeBy(Slot, world, local);

    bool IGizmo.IsActive
    {
        get => Active?.Value ?? false;
        set
        {
            if (Active != null)
                Active.Value = value;
        }
    }

    public override void OnAwake()
    {
        base.OnAwake();
        WorldGizmos.For(World)?.Enrol(this);
        TargetSlotRef.OnTargetChange += _ => HandleTargetChanged();
        Owner.OnTargetChange += _ => WorldGizmos.For(World)?.ReindexOwner(this);
        Active.OnChanged += OnActiveChanged;
        IsFolded.OnChanged += OnFoldedChanged;
        IsLocalSpace.OnChanged += OnLocalSpaceChanged;
        ActiveMode.OnChanged += OnActiveModeChanged;
        ControlStyle.OnChanged += _ => ApplyControlStyle();
    }

    public override void OnInit()
    {
        base.OnInit();
        Active.Value = true;
        IsLocalSpace.Value = true;
    }

    private void OnActiveChanged(bool newValue)
    {
        ApplyChromeVisibility();
        NotifyChanged();
    }

    private void OnFoldedChanged(bool newValue)
    {
        ApplyChromeVisibility();
        NotifyChanged();
    }

    private void OnLocalSpaceChanged(bool newValue)
    {
        if (IsMine)
            WorldGizmos.For(World)?.PickSpace(World?.LocalUser, newValue);
        FollowTarget();
        OnSpaceChanged?.Invoke(newValue);
    }

    private void OnActiveModeChanged(int newMode)
    {
        if (IsMine)
            WorldGizmos.For(World)?.PickMode(World?.LocalUser, newMode);
        ApplyChromeVisibility();
        OnModeChanged?.Invoke(newMode);
    }

    // a rig the local user opens starts in the type they last picked, theirs alone
    private void StartInPickedType()
    {
        if (!IsMine)
            return;
        var (mode, local) = WorldGizmos.For(World)?.PickedType(World?.LocalUser) ?? (0, true);
        ActiveMode.Value = mode;
        IsLocalSpace.Value = local;
    }

    // slot whose events were wired to, kept separately so a re-target unwires cleanly
    private Slot? _watchedTarget;

    // only the peer that spawned or re-targeted this gizmo builds its content. elsewhere the rig arrives over the
    // wire and a second peers own "Bounds" slot would duplicate it
    // so remote peers resolve the chrome by name and wait if it hasnt landed -xlinka
    private bool _buildsChrome;

    public void Setup(Slot targetSlot) => Setup(targetSlot, World?.LocalUser);

    public void Setup(Slot targetSlot, User? owner)
    {
        if (targetSlot == null || targetSlot.IsRootSlot)
            return;

        _buildsChrome = true;
        Owner.Target = owner!;
        UpdateControlPreference();
        StartInPickedType();
        BuildHandles(targetSlot);
        TargetSlotRef.Target = targetSlot;
        HandleTargetChanged();
    }

    // runs on every peer, including ones that only received this gizmo, so the outline is live everywhere
    private void HandleTargetChanged()
    {
        var target = TargetSlotRef?.Target;
        if (ReferenceEquals(target, _watchedTarget))
            return;

        var previous = _watchedTarget;
        UnsubscribeTarget();
        UnsubscribeBoundsSources();
        var registry = WorldGizmos.For(World);
        if (previous != null)
            registry?.Untrack(previous, this);
        _parkedTarget = null;

        if (target == null || target.IsDestroyed)
        {
            _boundsAnimated = false;
            DropCompanions(deferred: false);
            if (previous != null)
                OnTargetGone(TargetSlotRef?.RawTarget == null);
            RefreshHeadFlags(null);
            NotifyChanged();
            return;
        }
        if (UndoGraveyard.Holds(target))
        {
            _boundsAnimated = false;
            _parkedTarget = target;
            OnTargetGone(refCleared: false);
            RefreshHeadFlags(null);
            NotifyChanged();
            return;
        }

        ShowAgain();
        SubscribeTarget(target);
        registry?.Track(target, this);
        EnsureChromeSlots();
        RecomputeBounds();
        FollowTarget();
        ApplyChromeVisibility();
        RaiseCompanions(target);
        NotifyChanged();
    }

    // COMPANIONS -xlinka
    private readonly List<ComponentGizmo> _companions = new();

    private void RaiseCompanions(Slot target)
    {
        DropCompanions(deferred: false);
        if (!_buildsChrome || World?.LocalUser is not { } local || !ReferenceEquals(Owner?.Target, local))
            return;
        if (GizmoHelper.InAnotherPerson(target))
            return;
        foreach (var text in target.GetComponents<TextRenderer>())
        {
            if (text.IsDestroyed || text.IsLocalElement || GizmoHelper.HasComponentGizmo(text))
                continue;
            if (GizmoHelper.SpawnComponentGizmo(text) is { } gizmo)
                _companions.Add(gizmo);
        }
    }

    private void DropCompanions(bool deferred)
    {
        if (_companions.Count == 0)
            return;
        var local = World?.LocalUser;
        foreach (var gizmo in _companions)
        {
            if (gizmo == null || gizmo.IsDestroyed || local == null || !ReferenceEquals(gizmo.Owner?.Target, local))
                continue;
            if (deferred)
                World?.RunSynchronously(() => { if (!gizmo.IsDestroyed) gizmo.DestroySelf(); });
            else
                gizmo.DestroySelf();
        }
        _companions.Clear();
    }

    // MANIPULATION HANDLES
    // no collision shapes, a handle sits in or on its target and a physics ray only returns the target
    // each handle hit-tests the beam itself, local box or ring for rotation, laser prefers it over anything in front -xlinka
    private Slot? _handlesRoot;
    private Slot? _translateGroup;
    private Slot? _rotateGroup;
    private Slot? _scaleGroup;
    private readonly List<TransformHandle> _handles = new();
    private GizmoModeToolbar? _modeToolbar;

    private const float ArrowShaftRadius = 0.0055f;
    private const float ArrowTipRadius = 0.017f;
    private const float ArrowShaftLength = 0.12f;
    private const float ArrowTipLength = 0.03f;
    private const float RingRadius = 0.25f;

    private int _draggingHandles;

    // chrome ie the name label hides while true so it doesnt sit in the way
    public bool IsInteracting => _draggingHandles > 0;

    public void NotifyHandleDrag(bool dragging)
    {
        int previous = _draggingHandles;
        _draggingHandles = System.Math.Max(0, dragging ? previous + 1 : previous - 1);
        if ((previous > 0) != (_draggingHandles > 0))
        {
            UpdateModeToolbarVisibility();
            ApplyDragFocus();
            NotifyChanged();
        }
    }

    // hidden slots and per-renderer values are local so dragging on another users gizmo needs no edit right -xlinka
    private const float HeldAlpha = 0.55f;
    private readonly List<Slot> _focusHidden = new();
    private readonly List<MeshRenderer> _focusThinned = new();
    private readonly List<TransformHandle> _receivedHandles = new();

    private void ApplyDragFocus()
    {
        ClearDragFocus();
        if (_draggingHandles <= 0)
            return;

        var handles = RigHandles();
        TransformHandle? held = null;
        foreach (var handle in handles)
        {
            if (handle is { IsDestroyed: false, IsDragging: true })
            {
                held = handle;
                break;
            }
        }
        if (held == null)
            return;

        foreach (var handle in handles)
        {
            if (handle.IsDestroyed || handle.Slot is not { IsRemoved: false } slot)
                continue;
            if (!ReferenceEquals(handle, held))
            {
                slot.SetLocallyHidden(true);
                _focusHidden.Add(slot);
                continue;
            }
            foreach (var renderer in slot.GetComponentsInChildren<MeshRenderer>())
            {
                renderer.SetInstanceParams(HeldLook(renderer));
                _focusThinned.Add(renderer);
            }
        }
    }

    private void ClearDragFocus()
    {
        foreach (var slot in _focusHidden)
        {
            if (!slot.IsDestroyed)
                slot.SetLocallyHidden(false);
        }
        foreach (var renderer in _focusThinned)
        {
            if (!renderer.IsDestroyed)
                renderer.SetInstanceParams(new float4(1f, 1f, 1f, 1f));
        }
        _focusHidden.Clear();
        _focusThinned.Clear();
    }

    private static float4 HeldLook(MeshRenderer renderer) => renderer.Mesh.Target switch
    {
        Meshes.ArrowMesh or Meshes.CylinderMesh => new float4(0.4f, 1f, 0.4f, HeldAlpha),
        Meshes.TorusMesh => new float4(1f, 0.5f, 1f, HeldAlpha),
        _ => new float4(0.6f, 0.6f, 0.6f, HeldAlpha),
    };

    // a peer that only received this rig never built the list and can still drag its handles
    private List<TransformHandle> RigHandles()
    {
        if (_handles.Count > 0)
            return _handles;
        _receivedHandles.Clear();
        Slot?.FindChild("Handles", recursive: false)?.GetComponentsInChildren(_receivedHandles);
        return _receivedHandles;
    }

    private void BuildHandles(Slot? target)
    {
        if (_handlesRoot != null && !_handlesRoot.IsRemoved)
            return;
        if (target == null || Slot == null)
            return;

        var root = Slot.AddSlot("Handles");
        _handlesRoot = root;

        var chrome = WorldGizmos.For(World);
        var xMat = chrome?.GetMaterial(World, GizmoMaterialKind.AxisX);
        var yMat = chrome?.GetMaterial(World, GizmoMaterialKind.AxisY);
        var zMat = chrome?.GetMaterial(World, GizmoMaterialKind.AxisZ);
        var centerMat = chrome?.GetMaterial(World, GizmoMaterialKind.Center);

        // separate groups so normal modes show one operation and All Gizmo shows all three
        _translateGroup = root.AddSlot("Translate");
        _rotateGroup = root.AddSlot("Rotate");
        _scaleGroup = root.AddSlot("Scale");

        // maps the handles local +Y onto each axis, all the geometry is authored along +Y
        var xAxis = new float3(1f, 0f, 0f);
        var yAxis = new float3(0f, 1f, 0f);
        var zAxis = new float3(0f, 0f, 1f);
        var yToX = floatQ.AxisAngleRad(zAxis, -MathF.PI / 2f);
        var yToZ = floatQ.AxisAngleRad(xAxis, MathF.PI / 2f);

        // TRANSLATE: three axis arrows, three plane pads that slide in the plane between two arrows, free-drag cube
        // in the center for view-plane moves
        BuildArrow(_translateGroup, target, "X", xAxis, yToX, xMat);
        BuildArrow(_translateGroup, target, "Y", yAxis, floatQ.Identity, yMat);
        BuildArrow(_translateGroup, target, "Z", zAxis, yToZ, zMat);
        BuildPlanePad(_translateGroup, target, "YZ", xAxis, yToX, chrome?.GetMaterial(World, GizmoMaterialKind.PlaneYZ));
        BuildPlanePad(_translateGroup, target, "XZ", yAxis, floatQ.Identity, chrome?.GetMaterial(World, GizmoMaterialKind.PlaneXZ));
        BuildPlanePad(_translateGroup, target, "XY", zAxis, yToZ, chrome?.GetMaterial(World, GizmoMaterialKind.PlaneXY));
        BuildFreeCube(_translateGroup, target, chrome?.GetMaterial(World, GizmoMaterialKind.FreeMove));

        // ROTATE: three torus rings
        BuildRing(_rotateGroup, target, "X", xAxis, yToX, xMat);
        BuildRing(_rotateGroup, target, "Y", yAxis, floatQ.Identity, yMat);
        BuildRing(_rotateGroup, target, "Z", zAxis, yToZ, zMat);

        // SCALE: uniform cube at center plus per-axis cubes on thin connectors
        BuildScaleCube(_scaleGroup, target, centerMat);
        BuildAxisScaleCube(_scaleGroup, target, "X", 0, xAxis, yToX, xMat);
        BuildAxisScaleCube(_scaleGroup, target, "Y", 1, yAxis, floatQ.Identity, yMat);
        BuildAxisScaleCube(_scaleGroup, target, "Z", 2, zAxis, yToZ, zMat);
        ApplyControlStyle();
    }

    private static void AttachVisual(Slot slot, Meshes.ProceduralMesh mesh, Lumora.Core.Assets.UnlitOverlayMaterial? material)
    {
        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
        if (material != null)
            renderer.Material.Target = material;
    }

    private void BuildArrow(Slot parent, Slot target, string name, float3 axis, floatQ orientation,
        Lumora.Core.Assets.UnlitOverlayMaterial? material)
    {
        var handle = parent.AddSlot($"Translate{name}");
        handle.LocalRotation.Value = orientation;

        var component = handle.AttachComponent<TranslateHandle>();
        component.TargetSlot.Target = target;
        component.AxisReference.Target = Slot;
        component.LocalAxis.Value = axis;
        _handles.Add(component);

        // pick box a hair fatter than the shaft so a thin arrow is catchable, spans shaft plus tip from where the mesh starts
        component.SetPickBox(
            new float3(0f, 0.02f + (ArrowShaftLength + ArrowTipLength) * 0.5f, 0f),
            new float3(0.045f, ArrowShaftLength + ArrowTipLength, 0.045f));

        // one arrow mesh shaft + tip, authored along +Y from its origin
        var meshSlot = handle.AddSlot("Arrow");
        meshSlot.LocalPosition.Value = new float3(0f, 0.02f, 0f);
        var arrow = meshSlot.AttachComponent<Meshes.ArrowMesh>();
        arrow.ShaftRadius.Value = ArrowShaftRadius;
        arrow.ShaftLength.Value = ArrowShaftLength;
        arrow.TipRadius.Value = ArrowTipRadius;
        arrow.TipLength.Value = ArrowTipLength;
        arrow.Segments.Value = 12;
        AttachVisual(meshSlot, arrow, material);
    }

    // small square between two arrows, drags the target in that plane. axis = the planes NORMAL
    private void BuildPlanePad(Slot parent, Slot target, string name, float3 normal, floatQ orientation,
        Lumora.Core.Assets.UnlitOverlayMaterial? material)
    {
        var handle = parent.AddSlot($"Plane{name}");
        handle.LocalRotation.Value = orientation; // local +Y = plane normal, pad lies in local XZ

        var component = handle.AttachComponent<PlaneTranslateHandle>();
        component.TargetSlot.Target = target;
        component.AxisReference.Target = Slot;
        component.LocalAxis.Value = normal;
        _handles.Add(component);

        var padSlot = handle.AddSlot("Pad");
        padSlot.LocalPosition.Value = new float3(0.0375f, 0f, 0.0375f);
        var mesh = padSlot.AttachComponent<Meshes.BoxMesh>();
        mesh.Size.Value = new float3(0.025f, 0.004f, 0.025f);
        AttachVisual(padSlot, mesh, material);

        // pad rides a child slot so its offset folds into the handle-local pick box
        component.SetPickBox(padSlot.LocalPosition.Value, new float3(0.03f, 0.012f, 0.03f));
    }

    private void BuildFreeCube(Slot parent, Slot target, Lumora.Core.Assets.UnlitOverlayMaterial? material)
    {
        var handle = parent.AddSlot("FreeMove");

        var component = handle.AttachComponent<FreeTranslateHandle>();
        component.TargetSlot.Target = target;
        component.AxisReference.Target = Slot;
        _handles.Add(component);

        var mesh = handle.AttachComponent<Meshes.BoxMesh>();
        mesh.Size.Value = float3.One * 0.025f;
        AttachVisual(handle, mesh, material);

        component.SetPickBox(float3.Zero, float3.One * 0.04f);
    }

    private void BuildRing(Slot parent, Slot target, string name, float3 axis, floatQ orientation,
        Lumora.Core.Assets.UnlitOverlayMaterial? material)
    {
        var ring = parent.AddSlot($"Rotate{name}");
        ring.LocalRotation.Value = orientation;

        var component = ring.AttachComponent<RotateHandle>();
        component.TargetSlot.Target = target;
        component.AxisReference.Target = Slot;
        component.LocalAxis.Value = axis;
        component.Radius.Value = RingRadius;
        _handles.Add(component);

        // one torus for the visual, rings lie in the meshs local XZ round +Y same as the ring slot
        // a circle isnt a box so no pick box, RotateHandle overrides the base test with ray-vs-ring off its own Radius
        var torus = ring.AttachComponent<Meshes.TorusMesh>();
        torus.MajorRadius.Value = RingRadius;
        torus.MinorRadius.Value = 0.004f;
        torus.MajorSegments.Value = 48;
        torus.MinorSegments.Value = 8;
        AttachVisual(ring, torus, material);
    }

    // axis-scale cube out along the axis on a thin connector, dragging it stretches that ONE local-scale component
    private void BuildAxisScaleCube(Slot parent, Slot target, string name, int axisIndex, float3 axis,
        floatQ orientation, Lumora.Core.Assets.UnlitOverlayMaterial? material)
    {
        var handle = parent.AddSlot($"Scale{name}");
        handle.LocalRotation.Value = orientation;

        var component = handle.AttachComponent<AxisScaleHandle>();
        component.TargetSlot.Target = target;
        component.AxisReference.Target = Slot;
        component.LocalAxis.Value = axis;
        component.ScaleAxisIndex.Value = axisIndex;
        _handles.Add(component);

        var connectorSlot = handle.AddSlot("Connector");
        connectorSlot.LocalPosition.Value = new float3(0f, 0.075f, 0f);
        var connector = connectorSlot.AttachComponent<Meshes.CylinderMesh>();
        connector.Radius.Value = 0.0015f;
        connector.Height.Value = 0.15f;
        connector.Segments.Value = 6;
        AttachVisual(connectorSlot, connector, material);

        var cubeSlot = handle.AddSlot("Cube");
        cubeSlot.LocalPosition.Value = new float3(0f, 0.15f, 0f);
        var cube = cubeSlot.AttachComponent<Meshes.BoxMesh>();
        cube.Size.Value = float3.One * 0.025f;
        AttachVisual(cubeSlot, cube, material);

        // only the cube is grabbable, the connector is just a line to look at not aim for
        component.SetPickBox(cubeSlot.LocalPosition.Value, float3.One * 0.04f);
    }

    private void BuildScaleCube(Slot parent, Slot target, Lumora.Core.Assets.UnlitOverlayMaterial? material)
    {
        var handle = parent.AddSlot("ScaleUniform");

        var component = handle.AttachComponent<ScaleHandle>();
        component.TargetSlot.Target = target;
        component.AxisReference.Target = Slot;
        _handles.Add(component);

        var mesh = handle.AttachComponent<Meshes.BoxMesh>();
        mesh.Size.Value = float3.One * 0.05f;
        AttachVisual(handle, mesh, material);

        component.SetPickBox(float3.Zero, float3.One * 0.07f);
    }

    // CHROME VISIBILITY: never polled. a same-value Sync write fires fuck all so the mode switch has to call this directly
    private bool _chromeVisible;

    private void ApplyChromeVisibility()
    {
        // read the flag first, a peer that only RECEIVED this gizmo has no handles root and the bounds clock still
        // needs box visibility
        bool visible = Active.Value && !IsFolded.Value;
        _chromeVisible = visible;
        UpdateModeToolbarVisibility();

        var root = _handlesRoot;
        if (root == null || root.IsRemoved)
            return;

        if (root.ActiveSelf.Value != visible)
            root.ActiveSelf.Value = visible;

        // All Gizmo picks the operation by which handle is grabbed, no mode switch
        int mode = ActiveMode.Value;
        bool all = ControlStyle.Value == EngineSettings.GizmoControlStyle.AllGizmo;
        SetGroupActive(_translateGroup, visible && (all || mode == 0));
        SetGroupActive(_rotateGroup, visible && (all || mode == 1));
        SetGroupActive(_scaleGroup, visible && (all || mode == 2));
    }

    private static void SetGroupActive(Slot? group, bool active)
    {
        if (group != null && !group.IsRemoved && group.ActiveSelf.Value != active)
            group.ActiveSelf.Value = active;
    }

    // the mode buttons are the owners controls, anyone elses press on them would switch the owners rig
    private void UpdateModeToolbarVisibility()
    {
        bool mine = IsMine;
        if (ControlStyle.Value == EngineSettings.GizmoControlStyle.Cubes && _modeToolbar == null && mine)
        {
            var toolbar = Slot.AddLocalSlot("Mode controls");
            toolbar.Persistent.Value = false;
            _modeToolbar = toolbar.AttachComponent<GizmoModeToolbar>();
            _modeToolbar.Setup(this);
        }
        if (_modeToolbar is { IsDestroyed: false })
            SetGroupActive(_modeToolbar.Slot, ControlStyle.Value == EngineSettings.GizmoControlStyle.Cubes
                && mine && Active.Value && !IsFolded.Value && !IsInteracting);
    }

    private void UpdateControlPreference()
    {
        if (!IsInteracting && Owner.Target == World?.LocalUser
            && ControlStyle.Value != EngineSettings.GizmoControls)
            ControlStyle.Value = EngineSettings.GizmoControls;
    }

    private void ApplyControlStyle()
    {
        // combined layout, axis cubes sit past the arrows and rings, uniform-scale cube gets its own corner, centre
        // stays free for translation
        // change geometry and pick box together, going back to a single mode too
        bool all = ControlStyle.Value == EngineSettings.GizmoControlStyle.AllGizmo;
        foreach (var handle in _handles)
        {
            if (handle is AxisScaleHandle)
            {
                var cube = handle.Slot.FindChild("Cube", recursive: false);
                var connector = handle.Slot.FindChild("Connector", recursive: false);
                float end = all ? .30f : .15f;
                float start = all ? .18f : 0f;
                if (cube != null) cube.LocalPosition.Value = new float3(0, end, 0);
                if (connector != null)
                {
                    connector.LocalPosition.Value = new float3(0, (start + end) * .5f, 0);
                    var mesh = connector.GetComponent<Meshes.CylinderMesh>();
                    if (mesh != null) mesh.Height.Value = end - start;
                }
                handle.SetPickBox(new float3(0, end, 0), float3.One * .04f);
            }
            else if (handle is ScaleHandle)
            {
                handle.Slot.LocalPosition.Value = all ? float3.One * -.09f : float3.Zero;
            }
        }
        ApplyChromeVisibility();
    }

    // smaller at arm's reach, with a gentler distance floor for laser editing - xlinka
    // each peer sizes for its own head with a local drive, a plain write hands every peer the writers size
    // deadband cos a write costs a transform push and under a couple of percent its less than a pixel anyway -xlinka
    internal static float HandleScale(float userScale, float distance) => MathF.Max(userScale * 0.5f, distance * 0.35f);

    private const float ScaleDeadband = 0.02f;
    private float _chromeDistance = -1f;
    private float _chromeUserScale = -1f;
    private Slot? _headSlot;
    private Slot? _sizedRoot;
    private FieldDrive<float3>? _sizeDrive;

    // a peer that only received the rig finds its handles root by name once it lands
    private FieldDrive<float3>? SizeDrive()
    {
        if (_sizedRoot is { IsRemoved: false })
            return _sizeDrive;
        ReleaseSizeDrive();
        var root = _handlesRoot is { IsRemoved: false } built ? built : Slot?.FindChild("Handles", recursive: false);
        if (root == null || root.IsRemoved)
            return null;
        _sizedRoot = root;
        _sizeDrive = FieldDrive<float3>.CreateLocal(this);
        _sizeDrive.LocalValueOnly = true;
        _sizeDrive.DriveTarget(root.LocalScale);
        _chromeDistance = -1f;
        return _sizeDrive;
    }

    private void ReleaseSizeDrive()
    {
        _sizeDrive?.Dispose();
        _sizeDrive = null;
        _sizedRoot = null;
    }

    private void UpdateChromeScale()
    {
        var drive = SizeDrive();
        if (drive == null || !drive.IsLinkValid)
            return;

        var userRoot = World?.LocalUser?.Root;
        if (userRoot == null)
        {
            _headSlot = null;
            return;
        }
        if (_headSlot == null || _headSlot.IsDestroyed)
            _headSlot = userRoot.HeadSlot;
        if (_headSlot == null)
            return;

        var delta = _headSlot.GlobalPosition - Slot.GlobalPosition;
        float distance = MathF.Sqrt(delta.LengthSquared);
        float userScale = ScaleOf(userRoot);

        // a full state for the rig lands on a driven field too so the deadband only holds while the field still has
        // the local size
        if (_chromeDistance > 0f
            && MathF.Abs(distance - _chromeDistance) <= _chromeDistance * ScaleDeadband
            && MathF.Abs(userScale - _chromeUserScale) <= _chromeUserScale * ScaleDeadband
            && MathF.Abs(drive.DrivenValue.x - HandleScale(_chromeUserScale, _chromeDistance)) < 1e-5f)
            return;

        _chromeDistance = distance;
        _chromeUserScale = userScale;
        drive.SetValue(float3.One * HandleScale(userScale, distance));
    }

    // BOUNDS: cached in target local space, re-measured on subtree or component change, deferred, rate limited
    // ANIMATED TARGETS: animators, soft bodies and live bones fire no change, cheers, so a 2 Hz clock while on screen -xlinka
    private const float BoundsRecomputeInterval = 0.1f;
    private const float AnimatedBoundsInterval = 0.5f;
    private static readonly BoundingBox FallbackBounds = new(new float3(-0.1f, -0.1f, -0.1f), new float3(0.1f, 0.1f, 0.1f));

    private bool _boundsAnimated;
    // a canvas element, its box follows its rect which moves with layout and fires nothing the gizmo hears
    private bool _boundsRect;
    private readonly List<Component> _boundsSources = new();
    private BoundingBox _localBounds = FallbackBounds;
    private bool _boundsDirty;
    private double _lastBoundsTime = double.NegativeInfinity;
    private int _boundsVersion;

    private Slot? _boundsRoot;
    private Slot? _labelRoot;
    private float3 _boundsLocalPosition = float3.Zero;
    private floatQ _boundsLocalRotation = floatQ.Identity;
    private float3 _boundsLocalScale = float3.One;
    private float3 _labelLocalPosition = float3.Zero;

    // cached, never computed per frame
    public BoundingBox LocalBounds => _localBounds;

    // only bumped when LocalBounds actually changed so the visual can skip redrawing geometry that didnt move
    public int BoundsVersion => _boundsVersion;

    // the bounds wireframe hangs off this so following the target costs nothing past the gizmos own follow
    public Slot? BoundsRoot => _boundsRoot != null && !_boundsRoot.IsRemoved ? _boundsRoot : null;

    // unrotated and unscaled, for the name label
    public Slot? LabelRoot => _labelRoot != null && !_labelRoot.IsRemoved ? _labelRoot : null;

    public void InvalidateBounds() => _boundsDirty = true;

    private void RecomputeBounds()
    {
        _boundsDirty = false;
        _lastBoundsTime = World?.Time?.TotalTime ?? 0.0;

        UnsubscribeBoundsSources();
        var target = TargetSlotRef.Target;
        if (target == null || target.IsDestroyed)
        {
            _boundsAnimated = false;
            return;
        }

        _boundsRect = RectBounds.TryLocalBounds(target, out var bounds);
        if (_boundsRect)
        {
            _boundsAnimated = false;
            _boundsSources.Clear();
        }
        else if (!SlotBoundsHelper.TryComputeLocalBounds(target, out bounds, _boundsSources, out _boundsAnimated))
        {
            bounds = FallbackBounds;
            _boundsSources.Clear();
        }
        SubscribeBoundsSources();

        if (!SameBox(bounds, _localBounds))
        {
            _localBounds = bounds;
            _boundsVersion++;
            NotifyChanged();
        }
        SyncBoundsTransform();
        _modeToolbar?.UpdatePlacement();
    }

    private static bool SameBox(in BoundingBox a, in BoundingBox b)
        => Approximately(a.Min, b.Min) && Approximately(a.Max, b.Max);

    private static bool Approximately(in float3 a, in float3 b)
        => MathF.Abs(a.x - b.x) < 1e-5f && MathF.Abs(a.y - b.y) < 1e-5f && MathF.Abs(a.z - b.z) < 1e-5f;

    private void SubscribeBoundsSources()
    {
        for (int i = 0; i < _boundsSources.Count; i++)
            _boundsSources[i].Changed += OnBoundsSourceChanged;
    }

    private void UnsubscribeBoundsSources()
    {
        for (int i = 0; i < _boundsSources.Count; i++)
        {
            var source = _boundsSources[i];
            if (source != null)
                source.Changed -= OnBoundsSourceChanged;
        }
        _boundsSources.Clear();
    }

    private void OnBoundsSourceChanged(IChangeable changed) => _boundsDirty = true;

    // only creates them on the peer that owns the build, _buildsChrome
    private bool EnsureChromeSlots()
    {
        var gizmoSlot = Slot;
        if (gizmoSlot == null || gizmoSlot.IsRemoved)
            return false;
        if (_boundsRoot is { IsRemoved: false } && _labelRoot is { IsRemoved: false })
            return true;

        _boundsRoot = gizmoSlot.FindChild("Bounds", recursive: false);
        _labelRoot = gizmoSlot.FindChild("Label", recursive: false);
        if (_buildsChrome)
        {
            _boundsRoot ??= gizmoSlot.AddSlot("Bounds");
            _labelRoot ??= gizmoSlot.AddSlot("Label");
        }
        if (_boundsRoot == null || _labelRoot == null)
            return false;

        // force the first write through
        _boundsLocalPosition = new float3(float.NaN, 0f, 0f);
        _labelLocalPosition = new float3(float.NaN, 0f, 0f);
        _boundsLocalRotation = new floatQ(float.NaN, 0f, 0f, 1f);
        _boundsLocalScale = new float3(float.NaN, 1f, 1f);
        return true;
    }

    // every write is guarded, in local space mode the offsets are constant so moving or spinning the target writes nothing here
    private void SyncBoundsTransform()
    {
        var target = TargetSlotRef?.Target;
        var gizmoSlot = Slot;
        if (target == null || target.IsDestroyed || gizmoSlot == null || _targetGone)
            return;
        if (!EnsureChromeSlots() || !WritesRig)
            return;
        var boundsRoot = _boundsRoot!;

        var position = gizmoSlot.GlobalPointToLocal(target.GlobalPosition);
        var rotation = gizmoSlot.GlobalRotationToLocal(target.GlobalRotation);
        var scale = gizmoSlot.GlobalScaleToLocal(target.GlobalScale);

        if (!Approximately(position, _boundsLocalPosition))
        {
            _boundsLocalPosition = position;
            boundsRoot.LocalPosition.Value = position;
        }
        if (!Approximately(rotation, _boundsLocalRotation))
        {
            _boundsLocalRotation = rotation;
            boundsRoot.LocalRotation.Value = rotation;
        }
        if (!Approximately(scale, _boundsLocalScale))
        {
            _boundsLocalScale = scale;
            boundsRoot.LocalScale.Value = scale;
        }

        var labelRoot = _labelRoot!;
        float3 labelPosition;
        // standing off, the name goes with the handles since over the head is where its owner never looks
        if (_standsOff && Owner?.Target?.Root is { } ownerRoot)
            labelPosition = gizmoSlot.GlobalPointToLocal(gizmoSlot.GlobalPosition + UpOf(ownerRoot) * (StandOffLabelLift * ScaleOf(ownerRoot)));
        else
        {
            var center = _localBounds.Center;
            var top = new float3(center.x, _localBounds.Max.y, center.z);
            labelPosition = gizmoSlot.GlobalPointToLocal(target.LocalPointToGlobal(top));
        }
        if (!Approximately(labelPosition, _labelLocalPosition))
        {
            _labelLocalPosition = labelPosition;
            labelRoot.LocalPosition.Value = labelPosition;
        }
    }

    private static bool Approximately(in floatQ a, in floatQ b)
        => MathF.Abs(a.x - b.x) < 1e-5f && MathF.Abs(a.y - b.y) < 1e-5f
        && MathF.Abs(a.z - b.z) < 1e-5f && MathF.Abs(a.w - b.w) < 1e-5f;

    // LIVE TRACKING: WorldTransformChanged fires after all component updates, coalesced once per frame
    // a move never re-renders, the wireframe rides the hierarchy. only a rename or shape change reaches the hook -xlinka
    private void SubscribeTarget(Slot target)
    {
        UnsubscribeTarget();
        _watchedTarget = target;
        target.WorldTransformChanged += OnTargetTransformChanged;
        target.SubtreeStructureChanged += OnTargetStructureChanged;
        target.SlotName.OnChanged += OnTargetRenamed;
        target.OnPrepareDestroy += OnTargetDestroyed;
        target.ParentChanged += OnTargetMoved;
        target.ActiveChanged += OnTargetMoved;
    }

    private void UnsubscribeTarget()
    {
        if (_watchedTarget == null)
            return;
        _watchedTarget.WorldTransformChanged -= OnTargetTransformChanged;
        _watchedTarget.SubtreeStructureChanged -= OnTargetStructureChanged;
        _watchedTarget.SlotName.OnChanged -= OnTargetRenamed;
        _watchedTarget.OnPrepareDestroy -= OnTargetDestroyed;
        _watchedTarget.ParentChanged -= OnTargetMoved;
        _watchedTarget.ActiveChanged -= OnTargetMoved;
        _watchedTarget = null;
    }

    private void OnTargetTransformChanged(Slot slot) => FollowTarget();

    private void OnTargetStructureChanged(Slot slot) => _boundsDirty = true;

    private void OnTargetRenamed(string newName) => NotifyChanged(); // the name label re-reads the target

    private void OnTargetDestroyed(Slot slot) => LoseTarget();

    // parking moves the target or an ancestor under the switched-off graveyard, fires as an active change
    // an inactive target under a parked ancestor gets no event, OnUpdate catches it
    private void OnTargetMoved(Slot slot)
    {
        if (UndoGraveyard.Holds(slot))
            LoseTarget();
    }

    // TARGET GONE: destroyed, parked in the undo graveyard or ref cleared. a delete mostly parks, alive
    // owner removes the rig after the loss report, a guests removal inside a peers destroy is refused and scored
    // other peers hide it and write nothing, with the owner gone the authority removes it -xlinka
    private bool _targetGone;
    private bool _removalQueued;
    private bool _parking;
    private Slot? _parkedTarget;
    private int _hierarchyEpoch = -1;

    private void LoseTarget()
    {
        var target = _watchedTarget;
        UnsubscribeTarget();
        UnsubscribeBoundsSources();
        WorldGizmos.For(World)?.Untrack(target, this);
        _boundsAnimated = false;
        _parkedTarget = target is { IsDestroyed: false } ? target : null;
        OnTargetGone(refCleared: false);
    }

    private void OnTargetGone(bool refCleared)
    {
        if (_parking || IsDestroyed || (refCleared && Owner?.RawTarget == null))
            return;
        _targetGone = true;
        ClearDragFocus();
        Slot?.SetLocallyHidden(true);
        if (MayTakeDown())
            QueueRemoval();
    }

    private void ShowAgain()
    {
        if (!_targetGone)
            return;
        _targetGone = false;
        Slot?.SetLocallyHidden(false);
    }

    private bool MayTakeDown()
    {
        var owner = Owner?.Target;
        return owner != null ? ReferenceEquals(owner, World?.LocalUser) : World?.IsAuthority == true;
    }

    private void QueueRemoval()
    {
        if (_removalQueued || World == null)
            return;
        _removalQueued = true;
        World.RunSynchronously(() =>
        {
            _removalQueued = false;
            if (IsDestroyed || !_targetGone || !MayTakeDown())
                return;
            // the owners own removal is a normal destroy. cleaning up after a user who left is engine work, same as a leavers body
            using (Owner?.Target == null ? World?.DataModelPermissions?.EnterSystemBypass() : null)
                DestroySelf();
        });
    }

    private bool HierarchyMoved()
    {
        int epoch = Slot.HierarchyEpoch;
        if (epoch == _hierarchyEpoch)
            return false;
        _hierarchyEpoch = epoch;
        return true;
    }

    private const float PanelRigMargin = 40f;

    // offset own-head handles ahead of the chest so their geometry cannot cover the view
    // use synced pose so all peers agree while leaving the target box in place - xlinka
    private const float OwnHeadReach = 0.15f;
    private const float StandOffAhead = 0.45f;
    private const float StandOffBelow = 0.25f;
    // off to one side too, from straight above and behind the forward arrow otherwise lies under the up arrow
    private const float StandOffAside = 0.2f;
    private const float StandOffLabelLift = 0.24f;

    private bool _standsOff;
    private bool _inViewersHead;

    public bool StandsOff => _standsOff;

    // target is in the local users own head as their eyes see it, worked out per machine
    public bool InViewersHead => _inViewersHead;

    // hidden from that users own view or so near their eyes a rig on it would sit on them
    private static bool InHeadOf(Slot target, UserRoot? root)
    {
        if (root is not { IsDestroyed: false } || root.Slot is not { } body || !ReferenceEquals(target.ActiveUserRoot, root)
            || root.HeadSlot is not { IsDestroyed: false } head)
            return false;
        for (var walk = target; walk != null && !ReferenceEquals(walk, body); walk = walk.Parent)
        {
            var components = walk.Components;
            for (int i = 0; i < components.Count; i++)
            {
                if (components[i] is Avatar.LocalViewOverride { Enabled.Value: true, HidesFromOwnView: true })
                    return true;
            }
        }
        float reach = OwnHeadReach * ScaleOf(root);
        return (target.GlobalPosition - head.GlobalPosition).LengthSquared < reach * reach;
    }

    private static float ScaleOf(UserRoot root)
    {
        var scale = root.Slot?.GlobalScale ?? float3.One;
        float s = (MathF.Abs(scale.x) + MathF.Abs(scale.y) + MathF.Abs(scale.z)) / 3f;
        return s > 1e-4f ? s : 1f;
    }

    private static float3 UpOf(UserRoot root) => ((root.Slot?.GlobalRotation ?? floatQ.Identity) * float3.Up).Normalized;

    // ahead of the chest and to the right at the owners own level, turns with their head. below the view, never in the face
    private static float3 StandOffPoint(UserRoot root, Slot head)
    {
        float s = ScaleOf(root);
        var up = UpOf(root);
        var look = head.GlobalRotation * float3.Backward;
        var ahead = look - up * float3.Dot(look, up);
        if (ahead.LengthSquared < 1e-4f)
        {
            // straight up or down the crown of the head points the way the face would
            var crown = head.GlobalRotation * float3.Up;
            ahead = (crown - up * float3.Dot(crown, up)) * (float3.Dot(look, up) < 0f ? 1f : -1f);
        }
        ahead = ahead.LengthSquared > 1e-8f ? ahead.Normalized : float3.Backward;
        var right = float3.Cross(ahead, up);
        return head.GlobalPosition + ahead * (StandOffAhead * s) + right * (StandOffAside * s) - up * (StandOffBelow * s);
    }

    // true when either flag changed
    private bool RefreshHeadFlags(Slot? target)
    {
        bool standsOff = false, viewers = false;
        if (target is { IsDestroyed: false } && !_targetGone)
        {
            var ownerRoot = Owner?.Target?.Root;
            standsOff = InHeadOf(target, ownerRoot);
            var localRoot = World?.LocalUser?.Root;
            viewers = (ReferenceEquals(localRoot, ownerRoot) ? standsOff : InHeadOf(target, localRoot))
                && !Avatar.LocalViewOverride.ExternalViewShowsHead;
        }
        if (standsOff == _standsOff && viewers == _inViewersHead)
            return false;
        _standsOff = standsOff;
        _inViewersHead = viewers;
        ApplyEyeLayers();
        NotifyChanged();
        return true;
    }

    // another users rig on the local users head sits on their eyes so the eyes skip its handles and mirrors keep them
    private void ApplyEyeLayers()
    {
        if (Slot?.FindChild("Handles", recursive: false) is not { IsRemoved: false } handles)
            return;
        int layers = _inViewersHead && !_standsOff ? RenderLayerOverride.LocalHeadLayer : 0;
        foreach (var renderer in handles.GetComponentsInChildren<MeshRenderer>())
            renderer.SetViewLayers(layers);
    }

    // a panels rig stands off its corner, handles in its middle take the beam from its rows
    private float3 RigPosition(Slot target)
    {
        RefreshHeadFlags(target);
        if (_standsOff && Owner?.Target?.Root is { } ownerRoot && ownerRoot.HeadSlot is { IsDestroyed: false } head)
            return StandOffPoint(ownerRoot, head);
        // a canvas element's rig sits on its rect, its slot is usually the canvas origin
        if (RectBounds.IsChild(target, out var rect, out var canvas))
            return RectBounds.Center(rect, canvas);
        if (target.GetComponent<Lumora.Core.Components.UI.PanelShell>() is not { } panel)
            return target.GlobalPosition;
        var half = panel.Size.Value * 0.5f;
        return target.LocalPointToGlobal(new float3(half.x + PanelRigMargin, -half.y - PanelRigMargin, 0f));
    }

    // the gizmo slot is the only transform writer, the hook just lays out local-space children under it
    // two writers on one node fight like shit, rotation lost every round
    private void FollowTarget()
    {
        // a rig destroyed this frame keeps its watches until its OnDestroy later in the same update
        var target = TargetSlotRef.Target;
        if (target == null || target.IsDestroyed || Slot == null || Slot.IsRemoved || IsDestroyed || _targetGone)
            return;
        // other machines take the rigs pose from the owner, a second writer means the last one to write wins for everyone
        if (!WritesRig)
        {
            RefreshHeadFlags(target);
            return;
        }
        Slot.GlobalPosition = RigPosition(target);
        Slot.GlobalRotation = IsLocalSpace.Value ? target.GlobalRotation : floatQ.Identity;
        SyncBoundsTransform();
        _modeToolbar?.UpdatePlacement();
    }

    // re-selecting the ALREADY-ACTIVE mode within this window resets that transform, tap Translate twice = zero
    // position
    // done here not in OnActiveModeChanged, a same-value write never fires the Sync change event, of course
    private const float ModeDoubleTapSeconds = 0.4f;
    private float _lastModeSwitchTime = -10f;
    private int _lastSwitchedMode = -1;

    // double-tap = reset position
    public void SwitchToTranslation() => SwitchMode(0);

    // double-tap = reset rotation
    public void SwitchToRotation() => SwitchMode(1);

    // double-tap = reset scale
    public void SwitchToScale() => SwitchMode(2);

    private void SwitchMode(int mode)
    {
        if (!IsMine)
            return;
        float now = (float)(World?.Time?.TotalTime ?? 0.0);
        bool doubleTap = mode == _lastSwitchedMode && now - _lastModeSwitchTime < ModeDoubleTapSeconds;
        _lastSwitchedMode = mode;
        _lastModeSwitchTime = now;

        ActiveMode.Value = mode;
        ApplyChromeVisibility(); // same-value writes don't fire OnChanged, show the switch now

        if (!doubleTap)
            return;
        var target = TargetSlotRef.Target;
        if (target == null || target.IsDestroyed)
            return;
        // undoable reset, the Reset* methods are plain writes so the pose gets wrapped here
        var undo = SlotTransformUndoBatch.Begin(target, mode switch
        {
            0 => UndoLocale.ResetPosition,
            1 => UndoLocale.ResetRotation,
            _ => UndoLocale.ResetScale,
        });
        switch (mode)
        {
            case 0: ResetPosition(); break;
            case 1: ResetRotation(); break;
            default: ResetScale(); break;
        }
        InspectorUndo.Record(this, undo?.Commit());
    }

    public void ToggleSpace()
    {
        if (IsMine)
            IsLocalSpace.Value = !IsLocalSpace.Value;
    }

    public void ToggleFolded()
    {
        if (IsMine)
            IsFolded.Value = !IsFolded.Value;
    }

    // a step up on another users rig would build a second set of handles inside it in this machines byte, and those
    // outlive the owners delete at the world root
    public void OpenParent()
    {
        var parent = TargetSlotRef.Target?.Parent;
        if (parent == null || parent.IsRootSlot || !IsMine)
            return;

        OnOpenParentRequested?.Invoke();

        var inspector = LinkedInspector.Target;
        Retarget(parent, Owner.Target);
        if (inspector != null)
            LinkedInspector.Target = inspector;
    }

    public void ResetPosition()
    {
        if (TargetSlotRef.Target != null)
        {
            TargetSlotRef.Target.LocalPosition.Value = float3.Zero;
        }
    }

    public void ResetRotation()
    {
        if (TargetSlotRef.Target != null)
        {
            TargetSlotRef.Target.LocalRotation.Value = floatQ.Identity;
        }
    }

    public void ResetScale()
    {
        if (TargetSlotRef.Target != null)
        {
            TargetSlotRef.Target.LocalScale.Value = float3.One;
        }
    }

    // POOLING: a dismissed gizmo parks. clear everything naming the old target or a parked rig keeps a dead slot
    // alive with handles armed, piss easy to miss -xlinka

    // ready for Retarget afterward
    internal void Park()
    {
        _draggingHandles = 0;
        ClearDragFocus();
        LinkedInspector.Target = null!;
        _parking = true;
        try
        {
            TargetSlotRef.Target = null!; // the ref handler unwires the watches and untracks
        }
        finally
        {
            _parking = false;
        }
        ShowAgain();
        Owner.Target = null!;
        for (int i = 0; i < _handles.Count; i++)
        {
            if (_handles[i] is { IsDestroyed: false } handle)
                handle.TargetSlot.Target = null!;
        }

        Active.Value = false;
        IsFolded.Value = false;
        _chromeDistance = -1f;
        _chromeUserScale = -1f;
        if (Slot != null && !Slot.IsRemoved)
            Slot.ActiveSelf.Value = false;
    }

    // works on a fresh gizmo and on a parked one
    internal void Retarget(Slot target, User? owner)
    {
        if (target == null || target.IsRootSlot)
            return;

        _buildsChrome = true;
        if (Slot != null && !Slot.IsRemoved)
        {
            Slot.ActiveSelf.Value = true;
            Slot.Name.Value = $"Gizmo_{target.Name.Value}";
        }

        Owner.Target = owner!;
        UpdateControlPreference();
        StartInPickedType();
        Active.Value = true;
        IsFolded.Value = false;
        LinkedInspector.Target = null!;

        BuildHandles(target);
        for (int i = 0; i < _handles.Count; i++)
        {
            if (_handles[i] is { IsDestroyed: false } handle)
                handle.TargetSlot.Target = target;
        }

        TargetSlotRef.Target = target;
        HandleTargetChanged();
    }

    internal void DestroySelf()
    {
        UnsubscribeTarget();
        UnsubscribeBoundsSources();
        var registry = WorldGizmos.For(World);
        registry?.Untrack(TargetSlotRef?.RawTarget, this);
        registry?.Unpark(this);
        Slot?.Destroy();
    }

    public override void OnStart()
    {
        base.OnStart();
        UpdateControlPreference();
        UpdateModeToolbarVisibility();
        // a gizmo that came over the wire never ran Setup, its target ref might already be resolved and its chrome
        // slots might still be in flight
        HandleTargetChanged();
        if (Slot != null)
            Slot.SubtreeStructureChanged += OnOwnStructureChanged;
    }

    private void OnOwnStructureChanged(Slot slot)
    {
        // a received rig's handles can land after the flags were worked out
        if (_inViewersHead && !_standsOff)
            ApplyEyeLayers();
        if (_boundsRoot is { IsRemoved: false } && _labelRoot is { IsRemoved: false })
            return;
        if (!EnsureChromeSlots())
            return;
        SyncBoundsTransform();
        NotifyChanged();
    }

    public override void OnUserLeft(User user)
    {
        // authority prunes, other peers would have the delete refused. RawTarget cos the leavers ref already reads
        // null
        // a rig of theirs naming nobody, parked or half built, is matched by its mint byte
        if (World is not { IsAuthority: true } world || user == null || Slot is not { IsDestroyed: false } slot)
            return;
        var named = Owner?.RawTarget;
        byte minted = slot.ReferenceID.GetUserByte();
        if (ReferenceEquals(user, named)
            || ((named == null || named.IsDestroyed) && RefIDConstants.IsValidUserByte(minted) && user.HoldsByte(minted)))
        {
            using (world.DataModelPermissions?.EnterSystemBypass())
                DestroySelf();
        }
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        UpdateControlPreference();

        var target = _watchedTarget;
        if (target == null)
        {
            var parked = _parkedTarget;
            if (parked != null && HierarchyMoved() && (parked.IsDestroyed || !UndoGraveyard.Holds(parked)))
            {
                _parkedTarget = null;
                if (!parked.IsDestroyed)
                    HandleTargetChanged();
            }
            return;
        }
        if (target.IsDestroyed || (HierarchyMoved() && UndoGraveyard.Holds(target)))
        {
            LoseTarget();
            return;
        }

        double now = World?.Time?.TotalTime ?? 0.0;
        if (_boundsAnimated && _chromeVisible && now - _lastBoundsTime >= AnimatedBoundsInterval)
            _boundsDirty = true;
        // held, the rig rides the rect every frame, else ten times a second
        if (_boundsRect && _chromeVisible && (IsInteracting || now - _lastBoundsTime >= BoundsRecomputeInterval))
        {
            _boundsDirty = true;
            FollowTarget();
        }
        if (_boundsDirty && now - _lastBoundsTime >= BoundsRecomputeInterval)
            RecomputeBounds();

        // folded or hidden gizmo has nothing on screen to size, costs nothing per frame
        if (_chromeVisible)
        {
            // a head turning on its own or the view going out to third person and back moves no target
            if (RefreshHeadFlags(target) || _standsOff)
                FollowTarget();
            UpdateChromeScale();
        }
    }

    public override void OnChanges()
    {
        base.OnChanges();
        // space-mode toggles change which rotation the gizmo mirrors, re-follow on any field change
        FollowTarget();
    }

    public override void OnDestroy()
    {
        ClearDragFocus();
        ReleaseSizeDrive();
        DropCompanions(deferred: true);
        if (Slot != null)
            Slot.SubtreeStructureChanged -= OnOwnStructureChanged;
        UnsubscribeTarget();
        UnsubscribeBoundsSources();
        var registry = WorldGizmos.For(World);
        registry?.Untrack(TargetSlotRef?.RawTarget, this);
        registry?.Unpark(this);
        registry?.Forget(this);
        base.OnDestroy();
    }
}
