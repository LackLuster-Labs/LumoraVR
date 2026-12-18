// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Components.Gizmos;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Interaction;

[ComponentCategory("Interaction/Tools")]
public sealed class DevToolItem : ToolItem, ILaserHitClassifier
{
    public enum SelectionMode
    {
        Single,
        Multi
    }

    // marks developer content, the tag doesn't grant priority through other objects
    private const string DeveloperTag = "Developer";

    public readonly Sync<SelectionMode> Selection = new();
    public readonly SyncRef<Slot> SelectedSlot = new();
    public readonly SyncRef<Slot> CurrentGizmoSlot = new();
    // keeps the model it came with, nothing gets built over it. set on tools that brought their own look in
    public readonly Sync<bool> OwnLook = new();

    private TransformHandle? _activeHandle;
    internal bool IsDraggingGizmo => _activeHandle is { IsDestroyed: false, IsDragging: true };
    private Slot? _visualSlot;
    private UnlitFresnelOverlayMaterial? _visualMaterial;

    public override Slot? HeldVisual => _visualSlot;

    public override bool UsesLaser => true;

    public override bool UsesSecondary => Engine.Current?.InputInterface?.IsVRActive != true;

    protected override float3 DefaultLocalTip => float3.Backward * 0.075f;

    public override void OnInit()
    {
        base.OnInit();
        Selection.Value = SelectionMode.Single;
        EquipName.Value = "Dev Tool";
    }

    public override void OnStart()
    {
        base.OnStart();
        // only the creator builds the visual and menu source. a peer can start this before those children arrive
        // and building them there adds another replicated source per participant
        if (!IsMintedHere)
            return;
        // Developer tag so it's identifiable and kept out of social spaces
        if (Slot != null && string.IsNullOrEmpty(Slot.Tag.Value))
            Slot.Tag.Value = DeveloperTag;
        EnsureVisual();

        // the menu source checks equip state and the summoning hand
        // held and cached tools also live under the user hierarchy and must not add their own menu entries
        if (Slot != null)
        {
            var menuSource = Slot.GetComponent<GizmoModeMenuSource>() ?? Slot.AttachComponent<GizmoModeMenuSource>();
            menuSource.Tool.Target = this;
            if (menuSource.Priority.Value != GizmoModeMenuSource.RingPriority)
                menuSource.Priority.Value = GizmoModeMenuSource.RingPriority;
        }
    }

    // editing is off in Social/Event worlds. UX gate only so no dead gizmos, the host-side permission floor denies
    // the edits anyway
    private bool EditingDisabled => World != null && !World.AllowsWorldEditing;

    // same ToolUse gate as the build tools, no right means no equip and no press once in hand
    public override bool AllowsEquip(User? user)
        => World?.DataModelPermissions?.AllowsDomain(user, DataModelPermissionDomain.ToolUse) != false && OnRoleList(user);

    internal bool IsEquippedInHand(HandTool hand)
        => !IsDestroyed && Enabled.Value && Slot.IsActive && !EditingDisabled
           && hand is { IsDestroyed: false, IsUnderLocalUser: true }
           && ReferenceEquals(ActiveTool, hand) && ReferenceEquals(hand.ActiveToolItem.Target, this)
           && AllowsEquip(World?.LocalUser);

    internal static bool CanManipulateGizmos(InteractionBeam? laser)
    {
        if (laser == null || laser.IsDestroyed)
            return false;
        var hand = laser.Slot.GetComponentInParent<HandTool>(includeSelf: true);
        return hand != null && ReferenceEquals(hand.Laser, laser)
            && hand.ActiveToolItem.Target is DevToolItem tool && tool.IsEquippedInHand(hand);
    }

    // only gizmo controls take priority through geometry, the Developer tag also covers tools and panels
    // which must obey occlusion or tools behind an inspector steal its fucking clicks
    public BeamHitKind ClassifyLaserHit(InteractionBeam laser, Slot hitSlot, IInteractionTarget target)
    {
        if (!CanManipulateGizmos(laser) || hitSlot == null || hitSlot.IsDestroyed)
            return BeamHitKind.Allow;
        Slot? annotated;
        if (target is TransformHandle handle)
            annotated = handle.TargetSlot.Target;
        else if (hitSlot.GetComponentInParents<SlotGizmo>() is { } slotGizmo)
            annotated = slotGizmo.TargetSlot;
        else if (hitSlot.GetComponentInParents<ComponentGizmo>() is { } componentGizmo)
            annotated = componentGizmo.TargetComponent?.Slot;
        else
            return BeamHitKind.Allow;
        // a rig on another user is view only, it doesn't reach through what's in front of it
        return GizmoHelper.InAnotherPerson(annotated) ? BeamHitKind.Allow : BeamHitKind.Prefer;
    }

    public override bool OnPrimaryPress()
    {
        if (EditingDisabled)
        {
            return false;
        }

        var laser = ActiveTool?.Laser;
        var hitSlot = laser?.CurrentHitSlot;
        if (laser == null || hitSlot == null)
        {
            return false;
        }

        // handles, arrows/rings/cubes, take the tools primary. press starts a ray-driven drag on the handle which
        // updates itself from the laser every frame -xlinka
        var handle = hitSlot.GetComponentInParents<TransformHandle>();
        if (handle != null)
        {
            if (handle.BeginToolDrag(laser))
            {
                _activeHandle = handle;
                return true;
            }
            LumoraLogger.Debug($"DevToolItem: handle '{handle.Slot?.SlotName.Value}' refused the drag (dragging={handle.IsDragging}, target={(handle.TargetSlot.Target == null ? "null" : handle.TargetSlot.Target.IsDestroyed ? "destroyed" : "ok")})");
        }

        return false;
    }

    public override bool OnPrimaryHold()
    {
        if (_activeHandle != null)
        {
            // the handle reads its laser in OnUpdate, holding only keeps the claim alive
            if (_activeHandle.IsDragging && !_activeHandle.IsDestroyed)
            {
                return true;
            }
            _activeHandle = null;
        }

        return false;
    }

    public override bool OnPrimaryRelease()
    {
        if (_activeHandle != null)
        {
            _activeHandle.EndToolDrag();
            _activeHandle = null;
            return true;
        }

        return false;
    }

    public override bool OnSecondaryPress() => SelectTarget();

    public bool SelectTarget()
    {
        if (ActiveTool is not HandTool hand || !IsEquippedInHand(hand))
        {
            return false;
        }

        DropStaleSelection();

        var laser = ActiveTool?.Laser;
        var picked = DevToolPick.Pick(laser, Engine.Current?.InputInterface?.IsVRActive == true, out var touched);
        // the element a tip is on wins over the one the beam points at, the beam from a tip through the panel misses it
        var target = touched != null ? ElementAt(touched) : null;
        if (target == null)
        {
            target = ResolveSelectableSlot(picked);
            target = ElementOf(target, laser) ?? target;
        }
        if (target == null)
        {
            return false;
        }

        if (Selection.Value == SelectionMode.Single && SelectedSlot.Target != null && !ReferenceEquals(SelectedSlot.Target, target))
        {
            GizmoHelper.DestroyGizmo(SelectedSlot.Target);
        }

        var gizmo = GizmoHelper.ToggleGizmo(target);
        SelectedSlot.Target = gizmo == null ? null! : target!;
        CurrentGizmoSlot.Target = (gizmo as Component)?.Slot!;
        if (gizmo != null && GizmoHelper.InAnotherPerson(target)
            && Networking.Session.SessionEditConsent.PersonOf(target, World?.LocalUser) is { } person)
            Lumora.Core.Components.UI.EditConsentNotices.Refused(World, person);
        return true;
    }

    // called whenever the gizmo behind it went away, so the tool never holds a selection with nothing
    // on screen to back it
    public void ClearSelection()
    {
        SelectedSlot.Target = null!;
        CurrentGizmoSlot.Target = null!;
    }

    public void DeselectAll()
    {
        GizmoHelper.DeselectAll(World);
        ClearSelection();
    }

    public static bool CanSelectParent(SlotGizmo? gizmo)
        => gizmo is { IsDestroyed: false } && gizmo.TargetSlot?.Parent is { IsDestroyed: false } parent
           && !RefusesParent(parent);

    public bool SelectParent(SlotGizmo? gizmo)
    {
        if (!CanSelectParent(gizmo))
        {
            return false;
        }

        var child = gizmo!.TargetSlot;
        var parent = child.Parent;
        bool ours = ReferenceEquals(SelectedSlot.Target, child);
        gizmo.OpenParent();
        if (!ReferenceEquals(gizmo.TargetSlot, parent))
        {
            return false;
        }

        if (ours)
        {
            SelectedSlot.Target = parent;
            CurrentGizmoSlot.Target = gizmo.Slot;
        }
        return true;
    }

    // RefusesSelection without the notice, for deciding whether to offer the step at all
    private static bool RefusesParent(Slot parent)
        => parent.IsRootSlot || parent.IsLocalElement || ImmutableComponent.IsProtected(parent)
           || Security.ItemSeals.JudgeInside(parent, Security.ItemSeals.ActingAccount(parent.World), Security.SealRule.Inspect,
               out _, out _) != Security.SealVerdict.Allowed;

    // CurrentGizmoSlot isnt the test, a dismissed rig keeps its slot so the next selection can reuse it
    private void DropStaleSelection()
    {
        var selected = SelectedSlot.Target;
        if (selected == null)
            return;
        if (selected.IsDestroyed || !GizmoHelper.HasGizmo(selected))
            ClearSelection();
    }

    public override void OnUnequipped()
    {
        _activeHandle?.EndToolDrag();
        _activeHandle = null;
    }

    private Slot? ResolveSelectableSlot(Slot? hitSlot)
    {
        if (hitSlot == null || hitSlot.IsRootSlot)
        {
            return null;
        }

        var slotGizmo = hitSlot.GetComponentInParents<SlotGizmo>();
        if (slotGizmo?.TargetSlot != null)
        {
            return slotGizmo.TargetSlot;
        }

        // component gizmo chrome maps to the object it annotates, selecting a colliders wireframe picks the colliders
        // slot not the gizmos
        var componentGizmo = hitSlot.GetComponentInParents<ComponentGizmo>();
        if (componentGizmo?.TargetComponent?.Slot is { IsDestroyed: false } annotated)
        {
            return annotated;
        }

        if (IsInActiveToolHierarchy(hitSlot))
        {
            return null;
        }

        if (ImmutableComponent.IsProtected(hitSlot))
        {
            return null;
        }

        if (ObjectBoundary.IsBodyHitbox(hitSlot) && hitSlot.Parent is { IsRootSlot: false } bone)
        {
            hitSlot = bone;
        }

        // a card, cursor or any other local visual maps to the replicated object it belongs to
        var target = GizmoHelper.ReplicatedOwner(hitSlot);
        // a panel selects whole, dragging its canvas alone slides it off the backing
        target = target?.GetComponentInParents<Lumora.Core.Components.UI.PanelShell>()?.Slot ?? target;
        return target == null || RefusesSelection(target) ? null : target;
    }

    // a canvas the world built picks the element under the beam so its own rect shows, Select Parent climbs back to
    // the canvas. our own panels select whole
    // the canvas is the picked slot's own, the one it is laid out on, or one inside the picked object when a grab box,
    // backing or frame in front of the canvas took the beam. an element drawn by this machine alone or refused gives
    // way to the nearest one above it - xlinka
    private const float CanvasBehindPick = 0.05f;

    private Slot? ElementOf(Slot? picked, InteractionBeam? laser)
    {
        if (picked == null || laser == null || laser.IsDestroyed
            || picked.GetComponentInParents<Lumora.Core.Components.UI.PanelShell>() != null)
            return null;
        var direction = laser.CastDirection;
        if (direction.LengthSquared < 1e-8f)
            return null;
        direction = direction.Normalized;
        var origin = laser.CastOrigin;
        // a press on a selected element's own rig still takes that element off
        bool onRig = laser.CurrentHitSlot is { } hit
            && (hit.GetComponentInParents<SlotGizmo>() != null || hit.GetComponentInParents<ComponentGizmo>() != null);
        Slot? under = null;
        if (picked.GetComponent<Helio.UI.Canvas>() is { IsDestroyed: false } own)
            under = Gizmos.RectBounds.ElementUnder(own, origin, direction);
        else if (onRig)
            return null;
        else if (Gizmos.RectBounds.IsElement(picked, out _, out var laidOut))
            under = Gizmos.RectBounds.ElementUnder(laidOut, origin, direction);
        else
            under = ElementInside(picked, origin, direction, PickDistance(laser, picked));
        for (var at = under; at != null && !ReferenceEquals(at, picked); at = at.Parent)
        {
            if (!at.IsLocalElement && !RefusesSelection(at) && !IsInActiveToolHierarchy(at))
                return at;
            if (at.GetComponent<Helio.UI.Canvas>() != null)
                break;
        }
        return null;
    }

    // an element under the tip, or the nearest one above it this machine didnt draw alone and may pick, up to its canvas
    private Slot? ElementAt(Slot touched)
    {
        for (var at = touched; at != null && !at.IsRootSlot; at = at.Parent)
        {
            if (!at.IsLocalElement && !RefusesSelection(at) && !IsInActiveToolHierarchy(at))
                return at;
            if (at.GetComponent<Helio.UI.Canvas>() != null)
                break;
        }
        return null;
    }

    // the nearest canvas inside the picked object the beam reaches just past what it hit
    private static Slot? ElementInside(Slot picked, in float3 origin, in float3 direction, float limit)
    {
        Slot? best = null;
        float nearest = float.PositiveInfinity;
        foreach (var canvas in picked.GetComponentsInChildren<Helio.UI.Canvas>(includeSelf: false))
        {
            if (canvas.IsDestroyed || canvas.Slot is not { IsDestroyed: false } slot || slot.IsLocalElement
                || slot.GetComponentInParents<Lumora.Core.Components.UI.PanelShell>() != null
                || !canvas.TryResolveUISlot(origin, direction, out var element, out var point) || element == null)
                continue;
            float distance = (point - origin).Length;
            if (distance <= limit && distance < nearest)
            {
                best = element;
                nearest = distance;
            }
        }
        return best;
    }

    // how far the beam met the picked object, a little past it so a canvas set into a frame still counts
    private static float PickDistance(InteractionBeam laser, Slot picked)
    {
        float scale = laser.Slot?.ActiveUserRoot?.Slot?.GlobalScale.x ?? 1f;
        float slack = CanvasBehindPick * (scale > 1e-4f ? scale : 1f);
        if (laser.CurrentHitSlot is { } hovered && (ReferenceEquals(hovered, picked) || hovered.IsDescendantOf(picked)))
            return laser.CurrentHitDistance + slack;
        if (laser.CurrentColliderHitSlot is { } surface && (ReferenceEquals(surface, picked) || surface.IsDescendantOf(picked)))
            return (laser.CurrentColliderHitPoint - laser.CastOrigin).Length + slack;
        return float.PositiveInfinity;
    }

    private static bool RefusesSelection(Slot target)
        => target.IsRootSlot || target.IsLocalElement || ImmutableComponent.IsProtected(target)
           || Security.ItemSeals.RefusesHere(target, Security.SealRule.Inspect, inside: true);

    // the tool's selection while its gizmo exists. a user root never counts, body parts go through the same gate as any edit
    public Slot? DestroyableSelection
    {
        get
        {
            DropStaleSelection();
            var selected = SelectedSlot.Target;
            return selected is { IsDestroyed: false } && !RefusesSelection(selected) && selected.GetComponent<UserRoot>() == null
                ? selected
                : null;
        }
    }

    // the slot it was asked for, never whatever is selected by the time the confirm is pressed. assets other things
    // still use stay, one undo brings it back -xlinka
    public bool DestroySelected(Slot? slot)
    {
        if (slot == null || slot.IsDestroyed || RefusesSelection(slot) || slot.GetComponent<UserRoot>() != null || EditingDisabled)
            return false;
        // the strip below throws on a refusal and the press went nowhere, now it says why - xlinka
        if (DeleteRefusal.Refuses(slot))
            return false;
        DeleteRefusal.Watch(slot);
        bool ours = ReferenceEquals(SelectedSlot.Target, slot);
        GizmoHelper.DestroyGizmo(slot);
        bool held = ObjectAssetHolders.HolderAround(slot) != null;
        var manager = UndoManager.ForLocalUser(World);
        var batch = manager != null ? PreserveAssetsUndoBatch.Perform(slot) : null;
        if (batch != null)
            manager!.Record(batch);
        else
            slot.DestroyPreservingAssets();
        if (held)
            ObjectAssetHolders.SayStillUsed(slot);
        if (ours)
            ClearSelection();
        return true;
    }

    private bool IsInActiveToolHierarchy(Slot slot)
    {
        var toolSlot = ActiveTool?.Slot;
        var current = slot;
        while (current != null)
        {
            if (ReferenceEquals(current, toolSlot) || ReferenceEquals(current, Slot))
            {
                return true;
            }

            current = current.Parent;
        }

        return false;
    }

    private void EnsureVisual()
    {
        if (OwnLook.Value)
            return;
        if (_visualSlot != null && !_visualSlot.IsRemoved)
        {
            return;
        }

        _visualSlot = Slot.FindChild("Visual", recursive: false) ?? Slot.AddSlot("Visual");
        _visualSlot.LocalPosition.Value = float3.Backward * 0.05f;
        // cone apex points +Y, rotate it down the tools tip direction which is Backward. AxisAngle is RADIANS
        _visualSlot.LocalRotation.Value = floatQ.AxisAngle(float3.Right, -System.MathF.PI * 0.5f);
        _visualSlot.LocalScale.Value = float3.One;

        // overlay fresnel cos a plain unlit alpha cone gets covered by the hand -xlinka
        // blended not added, an added dark core vanished on a bright sky. the core is a deep red so it shows on a dark
        // floor too, front faces only so the far side never paints over it - xlinka
        var cone = _visualSlot.GetComponent<ConeMesh>() ?? _visualSlot.AttachComponent<ConeMesh>();
        cone.BottomRadius.Value = 0.015f;
        cone.TopRadius.Value = 0.0025f;
        cone.Height.Value = 0.05f;
        cone.Segments.Value = 16;

        _visualMaterial = _visualSlot.GetComponent<UnlitFresnelOverlayMaterial>() ?? _visualSlot.AttachComponent<UnlitFresnelOverlayMaterial>();
        _visualMaterial.FresnelExponent.Value = 1f;
        _visualMaterial.BlendMode.Value = BlendMode.Alpha;
        _visualMaterial.Culling.Value = Culling.Back;
        _visualMaterial.FacingColor.Value = new colorHDR(0.2f, 0.01f, 0.01f, 1f);
        _visualMaterial.EdgeColor.Value = new colorHDR(1f, 0f, 0f, 1f);
        _visualMaterial.HiddenFacingColor.Value = new colorHDR(0f, 0f, 0f, 0.25f);
        _visualMaterial.HiddenEdgeColor.Value = new colorHDR(0.8f, 0f, 0f, 0.25f);

        var renderer = _visualSlot.GetComponent<MeshRenderer>() ?? _visualSlot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = cone;
        renderer.Material.Target = _visualMaterial;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
    }
}
