// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Math;
using Lumora.Core.Logging;

namespace Lumora.Godot.Hooks;

// Node3D is made with the slot, except canvas and local slots which get one on the first RequestNode3D()
// refcounted by the components that need it, freed at 0 when shouldDestroy is set
[ImplementableHook(typeof(Slot))]
public class SlotHook : Hook<Slot>, ISlotHook
{
    private static readonly Dictionary<Node, Slot> _nodeToSlot = new();

    private Slot _lastParent = null!;
    private int _node3DRequests;
    private bool _shouldDestroy;
    private SlotHook _parentHook = null!;
    private WorldHook _worldHook = null!;
    private bool _didDeferLog;

    // LocalViewOverride pushes its per-view transform through here, never the node directly
    // the slot stays the only writer of its transform so an override cant race the slots update and flicker a frame.
    // null uses the slots real value -xlinka
    private float3? _overridePosition;
    private floatQ? _overrideRotation;
    private float3? _overrideScale;

    private Vector3 _appliedPosition;
    private Quaternion _appliedRotation;
    private Vector3 _appliedScale;
    private ulong _positionVersion, _rotationVersion, _scaleVersion;
    private bool _appliedVisible;
    private string _appliedName = null!;
    // pose changed while nothing read this node, not written yet
    private bool _poseStale;
    private bool _cutLoose;

    // renderers and colliders place from the slot, so a slot with only those, or nothing, leaves its node unmoved -xlinka
    private int _poseReaders;
    private bool _poseReadOnParent;
    private bool _poseHeldForAttachments;

    // drawn away from its own pose, a view override, body between physics steps, body placing its renderers
    // counted over every world, a renderer only looks up its parents while nonzero
    private static int _drawnElsewhere;
    private bool _countedElsewhere;
    private bool _drivenValid;

    // placed in the world and not under the parents node, a body that goes with its simulation space
    private bool _placedInWorld;
    private float3 _drivenScale = float3.One;
    private float3 _drivenPosition;
    private floatQ _drivenRotation;
    private bool _drawsDirect;

    private bool ShouldDeferHierarchy
    {
        get
        {
            if (Owner?.World == null)
                return false;

            // defer if were still decoding a batch, sync fields like Name and ParentSlotRef might not be filled in yet
            var refController = Owner.World.ReferenceController;
            if (refController?.IsDecodingBatch == true)
                return true;

            // defer if the world isnt running yet, client still connecting
            if (!Owner.World.IsAuthority && Owner.World.State != World.WorldState.Running)
                return true;

            return false;
        }
    }

    public Node3D GeneratedNode3D { get; private set; } = null!;

    public WorldHook WorldHook => _worldHook ??= (WorldHook)Owner.World.Hook;

    public static IHook<Slot> Constructor()
    {
        return new SlotHook();
    }

    public static Slot? GetSlotFromNode(Node? node)
    {
        var current = node;
        while (current != null)
        {
            if (_nodeToSlot.TryGetValue(current, out var slot))
                return slot;
            current = current.GetParent();
        }
        return null;
    }

    public Node3D ForceGetNode3D()
    {
        if (GeneratedNode3D == null || !GodotObject.IsInstanceValid(GeneratedNode3D))
        {
            GenerateNode3D();
        }
        return GeneratedNode3D!;
    }

    public Node3D RequestNode3D() => RequestNode3D(true);

    public Node3D RequestNode3D(bool readsPose)
    {
        _node3DRequests++;
        if (readsPose)
            AddPoseReader();
        return ForceGetNode3D();
    }

    public void FreeNode3D() => FreeNode3D(true);

    public void FreeNode3D(bool readsPose)
    {
        if (readsPose)
            RemovePoseReader();
        _node3DRequests--;
        TryDestroy();
    }

    // for nodes attached by hand (gizmo mesh or label), the node keeps its pose from then on
    public void HoldPoseForAttachments()
    {
        if (_poseHeldForAttachments)
            return;
        _poseHeldForAttachments = true;
        AddPoseReader();
    }

    private void AddPoseReader()
    {
        if (_poseReaders++ == 0)
            PoseReadChanged();
    }

    private void RemovePoseReader()
    {
        if (--_poseReaders == 0)
            PoseReadChanged();
    }

    // read state propagates up the chain, the node takes or drops its pose on the next flush
    private void PoseReadChanged()
    {
        bool read = _poseReaders > 0;
        if (_parentHook != null && _poseReadOnParent != read)
        {
            _poseReadOnParent = read;
            if (read)
                _parentHook.AddPoseReader();
            else
                _parentHook.RemovePoseReader();
        }
        if (!_shouldDestroy && Owner is { IsDestroyed: false } && Owner.World != null)
            Owner.World.UpdateManager?.RegisterHookUpdate(Owner);
    }

    private void TryDestroy(bool destroyingWorld = false)
    {
        if (!_shouldDestroy)
            return;
        // a closing world frees no node one by one, so the component hooks never hand their requests back and waiting
        // on them never ended. the map below kept every slot that had a component, and through them the whole closed
        // world, gigabytes after leaving it -xlinka
        destroyingWorld |= Owner?.World is { IsDisposed: true };
        if (_node3DRequests > 0 && !destroyingWorld)
            return;

        if (!destroyingWorld)
        {
            if (GeneratedNode3D != null && GodotObject.IsInstanceValid(GeneratedNode3D))
            {
                _nodeToSlot.Remove(GeneratedNode3D);
                GeneratedNode3D.QueueFree();
            }

            _parentHook?.FreeNode3D(_poseReadOnParent);
        }
        else if (GeneratedNode3D != null)
        {
            // still unregister even when destroying the world
            _nodeToSlot.Remove(GeneratedNode3D);
        }

        GeneratedNode3D = null!;
        _placed = false;
        _lastParent = null!;
        _parentHook = null!;
        _poseReadOnParent = false;
    }

    private void GenerateNode3D()
    {
        GeneratedNode3D = new Node3D();
        _placed = false;
        _placedInWorld = false;
        _appliedName = SafeNodeName(Owner.SlotName.Value);
        GeneratedNode3D.Name = _appliedName;

        _nodeToSlot[GeneratedNode3D] = Owner;

        UpdateParent();
        SetData();
    }

    // godot forbids empty node names and during load a child slot exists before its name decodes, cheers, so fall back to Slot
    private static string SafeNodeName(string? name)
        => string.IsNullOrWhiteSpace(name) ? "Slot" : name;

    private bool _hierarchyRetryQueued;

    private void RetryHierarchy()
    {
        if (_hierarchyRetryQueued || _shouldDestroy || Owner.IsDestroyed)
            return;
        _hierarchyRetryQueued = true;
        // never enqueue directly from ApplyChanges, the slot queue drains until empty
        Owner.World.RunInUpdates(1, () =>
        {
            _hierarchyRetryQueued = false;
            if (!_shouldDestroy && !Owner.IsDestroyed)
                Owner.World.UpdateManager?.RegisterHookUpdate(Owner);
        });
    }

    private void UpdateParent()
    {
        if (ShouldDeferHierarchy || Owner.IsParentUnknown || Owner.HasPendingParent)
        {
            RetryHierarchy();
            return;
        }

        var parent = Owner.Parent;
        if (_lastParent == parent && GeneratedNode3D.GetParent() != null && !Owner.IsRootSlot)
            return;

        SlotHook? parentHook = null;
        Node3D? parentNode;
        if (Owner == Owner.World.RootSlot)
        {
            parentNode = Owner.World.GodotSceneRoot as Node3D;
        }
        else
        {
            var parentSlot = parent;
            if (parentSlot == null && Owner.ParentSlotRef.Value.IsNull
                && Owner.World.State == World.WorldState.Running)
                parentSlot = Owner.World.RootSlot;
            parentHook = parentSlot?.Hook as SlotHook;
            if (parentHook == null)
            {
                RetryHierarchy();
                return;
            }
            parentNode = parentHook.ForceGetNode3D();
        }

        if (parentNode == null || !GodotObject.IsInstanceValid(parentNode) || parentNode.IsQueuedForDeletion())
        {
            RetryHierarchy();
            return;
        }

        // keep the existing attachment until the replacement is usable, cache the parent only after success
        bool read = _poseReaders > 0;
        if (parentHook != _parentHook)
            parentHook?.RequestNode3D(read);
        if (GeneratedNode3D.GetParent() != parentNode)
        {
            if (GeneratedNode3D.GetParent() != null)
            {
                GeneratedNode3D.Reparent(parentNode, false);
                // re-entering the tree every instance below pushes its nodes pose to the render server and a renderers node only
                // has the pose last written to it, sneaky
                PlaceRenderersUnder(Owner, true);
            }
            else
                parentNode.AddChild(GeneratedNode3D);
        }
        if (parentHook != _parentHook)
        {
            _parentHook?.FreeNode3D(_poseReadOnParent);
            _poseReadOnParent = parentHook != null && read;
        }
        _parentHook = parentHook!;
        _lastParent = parent;
    }
    // render-only transform override, null leaves that part alone. main thread only
    // writes the node straight away so an override changing without the slot changing still lands
    // true when it changed anything
    public bool SetLocalTransformOverride(float3? position, floatQ? rotation, float3? scale)
    {
        if (SameOverride(_overridePosition, position)
            && SameOverride(_overrideRotation, rotation)
            && SameOverride(_overrideScale, scale))
            return false;

        bool had = HasOverride;
        _overridePosition = position;
        _overrideRotation = rotation;
        _overrideScale = scale;
        if (had != HasOverride)
            _overridden += had ? -1 : 1;
        NoteDrawnElsewhere();

        if (GeneratedNode3D != null && GodotObject.IsInstanceValid(GeneratedNode3D))
        {
            SetData();
            MovingShadowCasters.NoteMoved(this);
        }
        PlaceRenderersUnder(Owner, false);
        return true;
    }

    // slots with a view override on their node, over every world
    private static int _overridden;

    internal static bool AnyOverridden => _overridden > 0;

    // null means pose the bone from its slot. zero scale gives null too, a hide goes through each meshs binds so a mesh left
    // off its list keeps drawing
    internal static DrawnBones.Local? OverriddenLocal(Slot slot)
    {
        if (slot.Hook is not SlotHook { HasOverride: true } hook)
            return null;
        var scale = hook._overrideScale is { } size && !Lumora.Core.Components.Avatar.LocalViewOverride.IsEffectivelyZero(size) ? hook._overrideScale : null;
        if (!hook._overridePosition.HasValue && !hook._overrideRotation.HasValue && !scale.HasValue)
            return null;
        return new DrawnBones.Local(hook._overridePosition ?? slot.LocalPosition.Value,
            hook._overrideRotation ?? slot.LocalRotation.Value, scale ?? slot.LocalScale.Value);
    }

    private bool HasOverride => _overridePosition.HasValue || _overrideRotation.HasValue || _overrideScale.HasValue;

    private void NoteDrawnElsewhere()
    {
        bool elsewhere = _drawsDirect || _drivenValid || HasOverride;
        if (elsewhere == _countedElsewhere)
            return;
        _countedElsewhere = elsewhere;
        _drawnElsewhere += elsewhere ? 1 : -1;
    }

    // false while a body places the slot's renderers on the render server itself
    internal static bool TryGetDrawnTransform(Slot slot, out Transform3D transform)
    {
        if (_drawnElsewhere == 0)
        {
            transform = ToTransform(slot.LocalToWorld);
            return true;
        }
        if (slot.Hook is SlotHook own && own._drawsDirect)
        {
            transform = default;
            return false;
        }
        transform = ToTransform(DrawnWorld(slot));
        return true;
    }

    // nearest slot at or above this one drawn elsewhere uses its drawn local pose on its parent's drawn world,
    // everything below follows by its own poses
    private static float4x4 DrawnWorld(Slot slot)
    {
        Slot? at = slot;
        SlotHook? hook = null;
        for (; at != null; at = at.Parent)
        {
            if (at.Hook is SlotHook h && (h._drivenValid || h.HasOverride))
            {
                hook = h;
                break;
            }
        }
        if (at == null || hook == null)
            return slot.LocalToWorld;
        var world = hook._placedInWorld ? float4x4.TRS(hook._drivenPosition, hook._drivenRotation, hook._drivenScale)
            : at.Parent is not { } parent ? hook.DrawnLocal() : DrawnWorld(parent) * hook.DrawnLocal();
        return ReferenceEquals(at, slot) ? world : world * Between(at, slot);
    }

    private static float4x4 Between(Slot top, Slot slot)
        => ReferenceEquals(slot.Parent, top) || slot.Parent == null ? slot.LocalTransform : Between(top, slot.Parent) * slot.LocalTransform;

    private float4x4 DrawnLocal()
    {
        var slot = Owner;
        var position = _drivenValid ? _drivenPosition : _overridePosition ?? slot.LocalPosition.Value;
        var rotation = _drivenValid ? _drivenRotation : _overrideRotation ?? slot.LocalRotation.Value;
        return float4x4.TRS(position, rotation, _overrideScale ?? slot.LocalScale.Value);
    }

    private static Transform3D ToTransform(in float4x4 m)
        => new(new Basis(new Vector3(m.c0.x, m.c0.y, m.c0.z), new Vector3(m.c1.x, m.c1.y, m.c1.z), new Vector3(m.c2.x, m.c2.y, m.c2.z)),
            new Vector3(m.c3.x, m.c3.y, m.c3.z));

    // re-places every renderer at or under the slot
    internal static void PlaceRenderersUnder(Slot? slot, bool force)
    {
        if (slot == null || slot.IsDestroyed)
            return;
        foreach (var component in slot.Components)
        {
            if (component is Lumora.Core.Components.MeshRenderer renderer && renderer.Hook is IPlacedRenderer placed)
                placed.Place(force);
        }
        foreach (var child in slot.Children)
            PlaceRenderersUnder(child, force);
        foreach (var child in slot.LocalChildren)
            PlaceRenderersUnder(child, force);
    }

    // while on a body, RigidBodyHook, places the slots renderers on the render server itself and they take the slots
    // pose back when its off
    internal void DrawRenderersDirect(bool on)
    {
        if (_drawsDirect == on)
            return;
        _drawsDirect = on;
        NoteDrawnElsewhere();
        if (!on)
            PlaceRenderersUnder(Owner, true);
    }

    private void SetData()
    {
        if (GeneratedNode3D == null) return;

        _positionVersion = Owner.LocalPosition.Version;
        _rotationVersion = Owner.LocalRotation.Version;
        _scaleVersion = Owner.LocalScale.Version;
        _appliedVisible = Owner.ActiveSelf.Value && !Owner.IsLocallyHidden;
        GeneratedNode3D.Visible = _appliedVisible;
        if (_placedInWorld) return;
        _appliedPosition = ToGodotVector3(_overridePosition ?? Owner.LocalPosition.Value);
        GeneratedNode3D.Position = _appliedPosition;
        _appliedRotation = ToGodotQuaternion(_overrideRotation ?? Owner.LocalRotation.Value);
        GeneratedNode3D.Quaternion = _appliedRotation;
        _appliedScale = ToGodotVector3(_overrideScale ?? Owner.LocalScale.Value);
        GeneratedNode3D.Scale = _appliedScale;
    }

    private void UpdateData()
    {
        if (GeneratedNode3D == null) return;

        // Slot.SetLocallyHidden moves no field so compare the result, dont wait for a change
        bool activeChanged = Owner.ActiveSelf.GetWasChangedAndClear();
        bool visible = Owner.ActiveSelf.Value && !Owner.IsLocallyHidden;
        if (activeChanged || visible != _appliedVisible)
        {
            _appliedVisible = visible;
            GeneratedNode3D.Visible = visible;
        }

        // a simulated body draws its node itself via DrivePose, the slots pose would drag it back to the last physics step
        bool driven = Owner.NodePoseDriven;
        bool positionMoved = false, rotationMoved = false, scaled = false;

        // loading updates field versions without change events, even if the node already exists - xlinka
        ulong positionVersion = Owner.LocalPosition.Version;
        ulong rotationVersion = Owner.LocalRotation.Version;
        ulong scaleVersion = Owner.LocalScale.Version;
        bool positionChanged = Owner.LocalPosition.GetWasChangedAndClear() || _positionVersion != positionVersion;
        bool rotationChanged = Owner.LocalRotation.GetWasChangedAndClear() || _rotationVersion != rotationVersion;
        bool scaleChanged = Owner.LocalScale.GetWasChangedAndClear() || _scaleVersion != scaleVersion;
        _positionVersion = positionVersion;
        _rotationVersion = rotationVersion;
        _scaleVersion = scaleVersion;
        if (positionChanged && !driven)
        {
            var position = ToGodotVector3(_overridePosition ?? Owner.LocalPosition.Value);
            if (position != _appliedPosition)
            {
                _appliedPosition = position;
                positionMoved = true;
            }
        }

        if (rotationChanged && !driven)
        {
            var rotation = ToGodotQuaternion(_overrideRotation ?? Owner.LocalRotation.Value);
            if (rotation != _appliedRotation)
            {
                _appliedRotation = rotation;
                rotationMoved = true;
            }
        }

        if (scaleChanged)
        {
            var scale = ToGodotVector3(_overrideScale ?? Owner.LocalScale.Value);
            if (scale != _appliedScale)
            {
                _appliedScale = scale;
                scaled = true;
            }
        }

        bool moved = positionMoved || rotationMoved || scaled;

        // nothing reads this nodes pose, a bone nothing hangs off or a slot with only renderers and colliders, so keep the
        // pose here, leave the node
        // when something needs it the whole pose goes over at once
        // one placed in the world gets all of it from PlaceInWorld
        if (Owner.NodePoseUnused || _poseReaders == 0)
        {
            if (moved)
                _poseStale = true;
            // nothing reads this nodes position so stop following the parent too, each root move notified every skeleton node
            // every bloody frame
            // only where the parents pose is read, nothing moves a node below a cut-loose one -xlinka
            if (!_cutLoose && (_parentHook == null || _parentHook._poseReaders > 0) && GeneratedNode3D.IsInsideTree())
            {
                _cutLoose = true;
                GeneratedNode3D.TopLevel = true;
            }
        }
        else if (_cutLoose || _poseStale)
        {
            if (!_placedInWorld)
            {
                if (_cutLoose)
                {
                    _cutLoose = false;
                    GeneratedNode3D.TopLevel = false;
                }
                _poseStale = false;
                WriteWholePose();
            }
        }
        // each write notifies every node below so a move and a turn share one write
        // positive scale only, the node reads scale back out of the matrix so a mirrored one comes back axes flipped,
        // cheers godot -xlinka
        else if (positionMoved && rotationMoved && !scaled
            && _appliedScale.X > 0f && _appliedScale.Y > 0f && _appliedScale.Z > 0f)
        {
            var basis = new Basis(_appliedRotation);
            basis.Column0 *= _appliedScale.X;
            basis.Column1 *= _appliedScale.Y;
            basis.Column2 *= _appliedScale.Z;
            GeneratedNode3D.Transform = new Transform3D(basis, _appliedPosition);
        }
        else
        {
            if (positionMoved)
                GeneratedNode3D.Position = _appliedPosition;
            if (rotationMoved)
                GeneratedNode3D.Quaternion = _appliedRotation;
            if (scaled && !_placedInWorld)
                GeneratedNode3D.Scale = _appliedScale;
        }

        // a slot that keeps moving gets its shadows from copies at a lower rate so the lights around it dont re-render
        // every frame, see MovingShadowCasters
        if (moved)
            MovingShadowCasters.NoteMoved(this);

        // compare against the requested name not the nodes, the engine uniquifies sibling names on attach
        // never on the changed flag alone, naming beside same-named siblings walks Name2, Name3 till one is free, fucking godot
        Owner.SlotName.GetWasChangedAndClear();
        var slotName = SafeNodeName(Owner.SlotName.Value);
        if (!string.Equals(_appliedName, slotName, System.StringComparison.Ordinal))
        {
            _appliedName = slotName;
            GeneratedNode3D.Name = slotName;
        }
    }

    private bool WaitsForRequest
        => _node3DRequests == 0 && (Owner.IsLocalElement || Owner.Parent?.GetComponent<Helio.UI.RectTransform>() != null);

    public override void Initialize()
    {
        if (WaitsForRequest)
            return;

        if (ShouldDeferHierarchy)
        {
            if (!_didDeferLog)
            {
                Lumora.Core.Logging.Logger.Debug($"SlotHook.Initialize: Deferring Node3D creation for '{Owner.SlotName.Value}'");
                _didDeferLog = true;
            }
            return;
        }

        GenerateNode3D();
        Lumora.Core.Logging.Logger.Debug($"SlotHook.Initialize: Created Node3D for slot '{Owner.SlotName.Value}'");
    }

    public override void ApplyChanges()
    {
        if (GeneratedNode3D == null || !GodotObject.IsInstanceValid(GeneratedNode3D))
        {
            if (ShouldDeferHierarchy || WaitsForRequest)
            {
                return;
            }

            GenerateNode3D();
            if (GeneratedNode3D == null || !GodotObject.IsInstanceValid(GeneratedNode3D))
            {
                return;
            }
        }

        if (Owner.Parent != _lastParent || !Placed)
        {
            UpdateParent();
        }

        UpdateData();
    }

    // a node with a parent keeps one till its freed, nothing takes a slots node out of the tree, it only ever moves
    // under another
    // asking godot every flush is a call across plus a wrapper lookup for every moving slot
    private bool _placed;

    private bool Placed => _placed || (_placed = GeneratedNode3D.GetParent() != null);

    // world space, root is where the worlds own root node stands. whatever the parents node does from here on doesnt show
    internal void PlaceInWorld(in float3 position, in floatQ rotation, in float3 scale, in Transform3D root)
    {
        var node = GeneratedNode3D;
        if (node == null || !GodotObject.IsInstanceValid(node))
            return;
        if (!_placedInWorld)
        {
            _placedInWorld = true;
            node.TopLevel = true;
        }
        var basis = new Basis(ToGodotQuaternion(rotation));
        basis.Column0 *= scale.x;
        basis.Column1 *= scale.y;
        basis.Column2 *= scale.z;
        node.Transform = root * new Transform3D(basis, ToGodotVector3(position));
        _drivenPosition = position;
        _drivenRotation = rotation;
        _drivenScale = scale;
        _drivenValid = true;
        NoteDrawnElsewhere();
        PlaceRenderersUnder(Owner, false);
    }

    internal void LeaveWorld()
    {
        if (!_placedInWorld)
            return;
        _placedInWorld = false;
        _drivenPosition = Owner.LocalPosition.Value;
        _drivenRotation = Owner.LocalRotation.Value;
        if (GeneratedNode3D == null || !GodotObject.IsInstanceValid(GeneratedNode3D))
            return;
        _appliedPosition = ToGodotVector3(_overridePosition ?? Owner.LocalPosition.Value);
        _appliedRotation = ToGodotQuaternion(_overrideRotation ?? Owner.LocalRotation.Value);
        _appliedScale = ToGodotVector3(_overrideScale ?? Owner.LocalScale.Value);
        if (_cutLoose && (Owner.NodePoseUnused || _poseReaders == 0))
        {
            _poseStale = true;
            return;
        }
        _cutLoose = _poseStale = false;
        GeneratedNode3D.TopLevel = false;
        GeneratedNode3D.Position = _appliedPosition;
        GeneratedNode3D.Quaternion = _appliedRotation;
        GeneratedNode3D.Scale = _appliedScale;
    }

    // parent node's space, on and between physics steps
    public void DrivePose(in Vector3 position, in Quaternion rotation)
    {
        var node = GeneratedNode3D;
        if (node == null || (position == _appliedPosition && rotation == _appliedRotation))
            return;
        _appliedPosition = position;
        _appliedRotation = rotation;
        var basis = new Basis(rotation);
        basis.Column0 *= _appliedScale.X;
        basis.Column1 *= _appliedScale.Y;
        basis.Column2 *= _appliedScale.Z;
        node.Transform = new Transform3D(basis, position);
        _drivenPosition = new float3(position.X, position.Y, position.Z);
        _drivenRotation = new floatQ(rotation.X, rotation.Y, rotation.Z, rotation.W);
        _drivenValid = true;
        NoteDrawnElsewhere();
        PlaceRenderersUnder(Owner, false);
    }

    // node stayed put while its renderers were drawn elsewhere, so the next pose always writes, even one equal to the last
    public void ForgetDrivenPose()
    {
        _appliedPosition = new Vector3(float.NaN, float.NaN, float.NaN);
        _appliedRotation = new Quaternion(float.NaN, float.NaN, float.NaN, float.NaN);
    }

    // something needs a pose that was left unwritten, write all of it whatever changed
    private void WriteWholePose()
    {
        if (GeneratedNode3D == null || !GodotObject.IsInstanceValid(GeneratedNode3D))
            return;
        bool driven = Owner.NodePoseDriven;
        if (!driven)
        {
            _appliedPosition = ToGodotVector3(_overridePosition ?? Owner.LocalPosition.Value);
            _appliedRotation = ToGodotQuaternion(_overrideRotation ?? Owner.LocalRotation.Value);
        }
        _appliedScale = ToGodotVector3(_overrideScale ?? Owner.LocalScale.Value);
        bool posed = !float.IsNaN(_appliedPosition.X) && !float.IsNaN(_appliedRotation.X);
        if (posed && _appliedScale.X > 0f && _appliedScale.Y > 0f && _appliedScale.Z > 0f)
        {
            var basis = new Basis(_appliedRotation);
            basis.Column0 *= _appliedScale.X;
            basis.Column1 *= _appliedScale.Y;
            basis.Column2 *= _appliedScale.Z;
            GeneratedNode3D.Transform = new Transform3D(basis, _appliedPosition);
            return;
        }
        if (posed)
        {
            GeneratedNode3D.Position = _appliedPosition;
            GeneratedNode3D.Quaternion = _appliedRotation;
        }
        GeneratedNode3D.Scale = _appliedScale;
    }

    // drive over, node goes back to the slot's own pose
    public void EndDrive()
    {
        LeaveWorld();
        if (_drivenValid)
        {
            _drivenValid = false;
            NoteDrawnElsewhere();
        }
        PlaceRenderersUnder(Owner, false);
        if (GeneratedNode3D == null || !GodotObject.IsInstanceValid(GeneratedNode3D))
            return;
        var position = ToGodotVector3(_overridePosition ?? Owner.LocalPosition.Value);
        var rotation = ToGodotQuaternion(_overrideRotation ?? Owner.LocalRotation.Value);
        if (position != _appliedPosition)
        {
            _appliedPosition = position;
            GeneratedNode3D.Position = position;
        }
        if (rotation != _appliedRotation)
        {
            _appliedRotation = rotation;
            GeneratedNode3D.Quaternion = rotation;
        }
    }

    public override void Destroy(bool destroyingWorld)
    {
        if (!destroyingWorld)
            MovingShadowCasters.Forget(this);
        _drivenValid = false;
        _drawsDirect = false;
        _placedInWorld = false;
        if (HasOverride)
            _overridden--;
        _overridePosition = null;
        _overrideRotation = null;
        _overrideScale = null;
        NoteDrawnElsewhere();
        _shouldDestroy = true;
        TryDestroy(destroyingWorld);
    }

    private static Vector3 ToGodotVector3(float3 v)
    {
        return new Vector3(v.x, v.y, v.z);
    }

    private static Quaternion ToGodotQuaternion(floatQ q)
    {
        return new Quaternion(q.x, q.y, q.z, q.w);
    }

    private static bool SameOverride(float3? a, float3? b)
    {
        if (a.HasValue != b.HasValue) return false;
        return !a.HasValue || a.Value == b!.Value;
    }

    private static bool SameOverride(floatQ? a, floatQ? b)
    {
        if (a.HasValue != b.HasValue) return false;
        return !a.HasValue || a.Value == b!.Value;
    }
}

public interface ISlotHook : IHook<Slot>
{
}
