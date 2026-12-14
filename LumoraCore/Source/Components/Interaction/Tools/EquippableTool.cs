// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Interaction;

// gate throws on a denied write so every mutation goes through Guarded which swallows and logs the refusal -xlinka
[ComponentCategory("Interaction/Tools")]
public abstract class EquippableTool : ToolItem
{
    private const float AimRange = 30f;
    private const float DrawnAimRange = 512f;

    private Slot? _visualSlot;
    private UnlitMaterial? _visualMaterial;

    public override bool UsesLaser => true;

    protected override float3 DefaultLocalTip => float3.Backward * 0.075f;

    // checks the gate too, Slot.AddSlot parents before registering so a refused registration leaves an orphan child
    // TryAddSlot sweeps up what this cant foresee -xlinka
    protected bool EditingBlocked
        => World == null || !World.AllowsWorldEditing || World.DataModelPermissions?.SocialLock == true
           || !ToolUseAllowed;

    protected bool ToolUseAllowed
        => World?.DataModelPermissions?.AllowsDomain(World.LocalUser, DataModelPermissionDomain.ToolUse) != false;

    // Spawn domain, for tools that add NEW content. separate from ToolUse so a role can measure and re-material
    // without spawning
    protected bool SpawnBlocked
        => World?.DataModelPermissions?.AllowsDomain(World.LocalUser, DataModelPermissionDomain.Spawn) == false;

    public override bool AllowsEquip(User? user)
        => World?.DataModelPermissions?.AllowsDomain(user, DataModelPermissionDomain.ToolUse) != false && OnRoleList(user);

    protected Slot? VisualSlot => _visualSlot;

    protected UnlitMaterial? VisualMaterial => _visualMaterial;

    protected abstract colorHDR VisualTint { get; }

    public override void OnStart()
    {
        base.OnStart();
        EnsureVisual();

        // same collector as the gizmo mode items, it only scans the user hierarchy so a tool on the floor adds
        // nothing and equip state gates the menu
        // built by the machine that made the tool, like the visual, the rest receive it
        if (Slot != null && IsMintedHere)
        {
            var source = Slot.GetComponent<ToolActionsMenuSource>() ?? Slot.AttachComponent<ToolActionsMenuSource>();
            if (!ReferenceEquals(source.Tool.Target, this))
                source.Tool.Target = this;
        }
    }

    // root ring entries for the holding hand. local client, every menu open, nothing stored or replicated so plain
    // delegates are fine
    public virtual void PopulateToolActions(ContextMenuPage page, ContextMenuContext context)
    {
    }

    protected static readonly float[] ItemFill = { 0.16f, 0.15f, 0.24f, 0.92f };
    protected static readonly float[] ActiveFill = { 0.35f, 0.28f, 0.62f, 0.95f };
    protected static readonly float[] ArmFill = { 0.34f, 0.26f, 0.10f, 0.94f };
    protected static readonly float[] ClearFill = { 0.42f, 0.16f, 0.18f, 0.94f };

    protected bool TryGetAim(out ToolAim aim)
    {
        aim = default;
        var laser = ActiveTool?.Laser;
        if (laser == null)
            return false;

        var origin = laser.RayOrigin;
        var direction = laser.RayDirection;
        if (direction.LengthSquared <= 1e-8f)
            return false;
        direction = direction.Normalized;

        // no interaction target under the beam, use the lasers collider hit (floor, wall, world mesh) at any beam
        // distance
        // the cast below is for the normal and for a laser that hit nothing
        var hitSlot = laser.CurrentHitSlot;
        var hitPoint = laser.CurrentHitPoint;
        if (hitSlot == null && laser.CurrentColliderHitSlot is { IsDestroyed: false } surface)
        {
            hitSlot = surface;
            hitPoint = laser.CurrentColliderHitPoint;
        }
        aim.HitSlot = hitSlot;
        aim.Origin = origin;
        aim.Direction = direction;
        aim.Point = hitSlot != null ? hitPoint : origin + direction * AimRange;
        aim.Normal = -direction;

        // second cast only for the normal, skips our user root so a tool held close doesn't measure the body
        var exclude = Slot?.ActiveUserRoot?.Slot;
        var excludeList = exclude != null ? new[] { exclude } : null;
        if (World?.Physics.Raycast(origin, direction, excludeList, AimRange) is { } physicsHit
            && physicsHit.Normal.LengthSquared > 1e-8f)
        {
            aim.Normal = physicsHit.Normal.Normalized;
            if (hitSlot == null)
            {
                aim.HitSlot = physicsHit.Slot;
                aim.Point = physicsHit.Point;
            }
        }

        return hitSlot != null || aim.HitSlot != null;
    }

    // first drawn thing on the beam, collider or not. the laser only stops at colliders, and world-building tools get
    // pointed at pieces that don't have one yet
    protected Component? DrawnUnderBeam(bool skinned)
    {
        var laser = ActiveTool?.Laser;
        if (laser == null || laser.IsDestroyed || laser.YieldedToOtherSpace)
            return null;
        float range = System.MathF.Max(laser.MaxDistance.Value, 0.01f);
        return World == null ? null : DevToolPick.DrawnUnder(World, laser.CastOrigin, laser.CastDirection, range, skinned);
    }

    // target of a reference card held in the same hand, if any
    protected T? HeldReference<T>() where T : class => HeldReference<T>(out _);

    protected T? HeldReference<T>(out Slot? card) where T : class
    {
        card = null;
        var grabbed = ActiveTool?.Grabber?.GrabbedObjects;
        if (grabbed == null)
            return null;
        foreach (var held in grabbed)
        {
            if (held is Component component && component.Slot?.GetComponent<ReferenceGrip>()?.Target.Target is T target)
            {
                card = component.Slot;
                return target;
            }
        }
        return null;
    }

    // stands a shape's +Y on a surface. NOT LookRotation, that fucker returns the INVERSE and the shape ends up lying
    // flat against the wall it should sit on -xlinka
    protected static floatQ AlignUpTo(float3 normal)
    {
        if (normal.LengthSquared <= 1e-8f)
            return floatQ.Identity;

        normal = normal.Normalized;
        float dot = float3.Dot(float3.Up, normal);
        if (dot > 0.9999f)
            return floatQ.Identity;
        if (dot < -0.9999f)
            return floatQ.AxisAngleRad(float3.Right, MathF.PI);

        var axis = float3.Cross(float3.Up, normal);
        if (axis.LengthSquared <= 1e-8f)
            return floatQ.Identity;
        return floatQ.AxisAngleRad(axis.Normalized, MathF.Acos(System.Math.Clamp(dot, -1f, 1f)));
    }

    // a click on a piece resolves to the grabbable it belongs to, or the hit slot when nothing up the chain is
    // grabbable
    // reparenting or duplicating the bare mesh child of a prop would tear the prop in half
    protected static Slot? ResolveObjectRoot(Slot? hitSlot)
    {
        if (hitSlot == null || hitSlot.IsDestroyed)
            return null;
        // checked on the HIT not just the resolved root, a grabbable can sit above the marker and the root it
        // resolves to reads as editable
        if (ImmutableComponent.IsProtected(hitSlot))
            return null;
        var grabbable = OwnParts.Above<Grabbable>(hitSlot);
        var root = grabbable?.Slot ?? hitSlot;
        return root.IsRootSlot ? null : root;
    }

    protected bool IsOffLimits(Slot? slot) => IsOutOfBounds(slot) || slot!.ActiveUserRoot != null;

    // null, the world root, a protected slot or this tool's own chain, any owner
    protected bool IsOutOfBounds(Slot? slot)
    {
        if (slot == null || slot.IsDestroyed || slot.IsRootSlot)
            return true;
        if (ImmutableComponent.IsProtected(slot))
            return true;
        if (Slot != null && (ReferenceEquals(slot, Slot) || Slot.IsDescendantOf(slot) || slot.IsDescendantOf(Slot)))
            return true;
        var toolSlot = ActiveTool?.Slot;
        return toolSlot != null && (ReferenceEquals(slot, toolSlot) || slot.IsDescendantOf(toolSlot));
    }

    protected UndoManager? UndoManager
        => OwnParts.Component<UndoManager>(World?.LocalUser?.Root?.Slot);

    protected void RecordUndo(IUndoBatch? batch)
    {
        if (batch != null)
            UndoManager?.Record(batch);
    }

    // one press = one history entry even when it changes several things. no-op without an undo manager
    protected UndoBatchScope BeginUndoBatch(Localization.LocaleText description)
    {
        var manager = UndoManager;
        return manager != null ? manager.BeginBatch(description) : default;
    }

    // every tool world write goes through here. the gate throws on refusal and that would escape the press handler
    // and kill the hand's whole input pass
    protected bool Guarded(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (UnauthorizedAccessException ex)
        {
            LumoraLogger.Warn($"{GetType().Name}: refused: {ex.Message}");
            return false;
        }
    }

    protected Slot? TryAddSlot(Slot parent, string name)
        => TryAddChild(parent, () => parent.AddSlot(name));

    protected Slot? TryDuplicate(Slot source, Slot parent)
        => TryAddChild(parent, () => source.Duplicate(parent, preserveGlobalTransform: true));

    // refused create can leave a child attached, Slot.AddSlot links the parent BEFORE the denied registry add and the
    // throw hides the slot from the caller ffs. sweep newcomers out, no empty ghost -xlinka
    private Slot? TryAddChild(Slot parent, Func<Slot?> create)
    {
        int before = parent.ChildCount;
        Slot? made = null;
        if (Guarded(() => made = create()) && made != null)
            return made;

        while (parent.ChildCount > before)
        {
            var stray = parent.Children[parent.ChildCount - 1];
            int count = parent.ChildCount;
            Guarded(() => stray.Destroy());
            if (parent.ChildCount >= count)
                break;
        }
        return null;
    }

    // true when the tool brought its own model, EnsureVisual then leaves the slot alone, a child that happens to be
    // called Visual included
    protected virtual bool KeepsOwnLook => false;

    protected virtual void EnsureVisual()
    {
        if (KeepsOwnLook)
            return;
        if (_visualSlot != null && !_visualSlot.IsRemoved)
        {
            ApplyVisualTint(VisualTint);
            return;
        }
        if (Slot == null)
            return;

        if (!IsMintedHere)
        {
            _visualSlot = Slot.FindChild("Visual", recursive: false);
            _visualMaterial = _visualSlot?.GetComponent<UnlitMaterial>();
            return;
        }

        _visualSlot = Slot.FindChild("Visual", recursive: false) ?? Slot.AddSlot("Visual");
        _visualSlot.LocalPosition.Value = float3.Backward * 0.05f;
        // cone apex is +Y, turn it down the tip direction (Backward)
        // AxisAngle takes DEGREES, this is AxisAngleRad on purpose
        _visualSlot.LocalRotation.Value = floatQ.AxisAngleRad(float3.Right, -MathF.PI * 0.5f);
        _visualSlot.LocalScale.Value = float3.One;

        var cone = _visualSlot.GetComponent<ConeMesh>() ?? _visualSlot.AttachComponent<ConeMesh>();
        cone.BottomRadius.Value = 0.012f;
        cone.TopRadius.Value = 0.004f;
        cone.Height.Value = 0.045f;
        cone.Segments.Value = 14;

        _visualMaterial = _visualSlot.GetComponent<UnlitMaterial>() ?? _visualSlot.AttachComponent<UnlitMaterial>();
        _visualMaterial.BlendMode.Value = BlendMode.Alpha;
        _visualMaterial.Culling.Value = Culling.None;
        ApplyVisualTint(VisualTint);

        var renderer = _visualSlot.GetComponent<MeshRenderer>() ?? _visualSlot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = cone;
        renderer.Material.Target = _visualMaterial;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
        ToolOutline.Ensure(_visualSlot, renderer);

        BuildVisualExtras(_visualSlot);
    }

    protected virtual void BuildVisualExtras(Slot visual)
    {
    }

    protected void ApplyVisualTint(colorHDR tint)
    {
        if (_visualMaterial != null && !_visualMaterial.IsDestroyed)
            _visualMaterial.BaseColor.Value = tint;
    }

    // unlit tip bead, tools show state with it (armed, holding a pick, holding a material) without a second material family
    protected Slot? EnsureBead(Slot visual, string name, float3 localPosition, float radius, colorHDR tint)
    {
        var slot = visual.FindChild(name, recursive: false) ?? visual.AddSlot(name);
        slot.LocalPosition.Value = localPosition;

        var mesh = slot.GetComponent<SphereMesh>() ?? slot.AttachComponent<SphereMesh>();
        mesh.Radius.Value = radius;
        mesh.Segments.Value = 12;
        mesh.Rings.Value = 8;

        var material = slot.GetComponent<UnlitMaterial>() ?? slot.AttachComponent<UnlitMaterial>();
        material.BaseColor.Value = tint;
        material.UseVertexColor.Value = false;

        var renderer = slot.GetComponent<MeshRenderer>() ?? slot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        renderer.Material.Target = material;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
        return slot;
    }

    protected static void SetBeadTint(Slot? bead, colorHDR tint)
    {
        var material = bead?.GetComponent<UnlitMaterial>();
        if (material != null && !material.IsDestroyed)
            material.BaseColor.Value = tint;
    }
}
