// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

// scale 0 hides through layers, a real zero scale loses the shadow and ShadowsOnly also drops mirrors and cameras
// renderers under the slot go on RenderHelper.LOCAL_HEAD_LAYER, only eye cameras mask that off and EyeViewShadows casts
// the shadow for them
// a skinned body gets the SkinnedMeshHook EYE-VIEW TWIN on EYES_ONLY_LAYER with this bone collapsed, its Shadow casts whole
// a move, turn or scale for one kind of view is a copy on that views own band through ViewPoseCopies, the node itself only
// moves for Any
// skins follow slots and not nodes, so Any also poses the bones for SkeletonHook and a hide takes them out of each listed
// meshs binds - xlinka
[ImplementableHook(typeof(LocalViewOverride))]
public class LocalViewOverrideHook : ComponentHook<LocalViewOverride>
{
    // frames to keep looking for something to hide before deciding this slot has none
    // bounded so a LocalViewOverride on a slot with no geometry cant re-dirty forever
    private const int HideRetryLimit = 240;

    private int _hideRetries = HideRetryLimit;
    // the override's hierarchy version last decided against. a head part off or back means deciding again -xlinka
    private int _seenHierarchy = -1;
    private readonly System.Collections.Generic.List<Node3D> _departed = new();
    private bool _hiddenFromView;
    private uint _hiddenLayer;
    private bool _transformOverridden;
    // each instances layer mask before we moved it so restore puts back what was really there, not a guessed default
    // a renderer on the private/hidden band or under a RenderLayerOverride would come back with a public bit it never had
    private readonly System.Collections.Generic.Dictionary<Node3D, int> _priorLayers = new();

    // skinned hooks collapsing this bone for the wearer. registered on the activation edge and re-collected during
    // the retry window so a late hook still joins
    private readonly System.Collections.Generic.List<SkinnedMeshHook> _collapsedRenderers = new();
    private readonly System.Collections.Generic.List<SkinnedMeshRenderer> _rendererScratch = new();

    private readonly ViewPoseCopies _copies = new();
    private float3? _copyPosition;
    private floatQ? _copyRotation;
    private float3? _copyScale;

    internal int CopyCount => _copies.Count;

    public static IHook<LocalViewOverride> Constructor() => new LocalViewOverrideHook();

    // the override reaches the node through SlotHook.SetLocalTransformOverride, nothing hangs here
    protected override bool ReadsNodePose => false;

    public override void Initialize()
    {
        base.Initialize();
        LumoraLogger.Debug($"LocalViewOverrideHook: Initialized on '{Owner.Slot.SlotName.Value}'");
    }

    public override void ApplyChanges()
    {
        bool restructured = Owner.HierarchyVersion != _seenHierarchy;
        _seenHierarchy = Owner.HierarchyVersion;
        var context = Owner.Context.Value;
        if (!Owner.Enabled || !Applies(context))
        {
            ClearAll();
            return;
        }

        bool hasScale = Owner.HasScaleOverride.Value;
        float3 scale = Owner.ScaleOverride.Value;
        bool hide = hasScale && LocalViewOverride.IsEffectivelyZero(scale);
        float3? position = Owner.HasPositionOverride.Value ? Owner.PositionOverride.Value : null;
        floatQ? rotation = Owner.HasRotationOverride.Value ? Owner.RotationOverride.Value : null;
        // zero scale is handled by the layer swap so it cant reach the transform too, both at once collapse the
        // geometry as well as hiding it and take the shadow with it
        float3? scaleOverride = hasScale && !hide ? scale : null;

        if (context == ViewContext.Any)
        {
            SetHidden(false, 0u);
            SetSkinnedCollapse(false);
            _copies.Clear();
            PushTransform(position, rotation, hasScale ? scale : null);
            SetSkinnedHide(hide, restructured);
            ScheduleRetry(hide);
            return;
        }

        PushTransform(null, null, null);
        SetSkinnedHide(false);
        bool eyes = context is ViewContext.UserView or ViewContext.ExternalView;
        SetHidden(hide, eyes ? (uint)Helpers.RenderHelper.LOCAL_HEAD_LAYER : Helpers.RenderHelper.NotIn(context, (uint)Helpers.RenderHelper.PUBLIC_LAYER));
        SetSkinnedCollapse(hide && eyes, restructured);
        ScheduleRetry(hide);
        FollowCopies(!hide && (position.HasValue || rotation.HasValue || scaleOverride.HasValue), context,
            position, rotation, scaleOverride);
    }

    public override void Destroy(bool destroyingWorld)
    {
        if (!destroyingWorld)
            ClearAll();
        else
        {
            _collapsedRenderers.Clear();
            _hiddenSkins.Clear();
            _copies.Clear();
        }

        base.Destroy(destroyingWorld);
    }

    // the wearers own view only under their own root, the same screen looking from outside only while it does
    // mirrors portals and cameras on every machine
    private bool Applies(ViewContext context) => context switch
    {
        ViewContext.UserView => IsLocalUser() && !LocalViewOverride.ExternalViewShowsHead,
        ViewContext.ExternalView => LocalViewOverride.ExternalViewShowsHead,
        _ => true,
    };

    private void ClearAll()
    {
        SetHidden(false, 0u);
        SetSkinnedCollapse(false);
        SetSkinnedHide(false);
        _hideRetries = HideRetryLimit;
        _copies.Clear();
        PushTransform(null, null, null);
    }

    private void FollowCopies(bool wanted, ViewContext context, float3? position, floatQ? rotation, float3? scale)
    {
        var slotNode = (Owner.Slot?.Hook as SlotHook)?.GeneratedNode3D;
        if (!wanted || slotNode == null || !GodotObject.IsInstanceValid(slotNode))
        {
            _copies.Clear();
            return;
        }
        _copyPosition = position;
        _copyRotation = rotation;
        _copyScale = scale;
        _copies.Follow(slotNode, context, OverrideDelta);
    }

    // overridden pose against the real one in world space = parent * overridden local * (parent * local)^-1
    private Transform3D? OverrideDelta()
    {
        var slot = Owner?.Slot;
        if (slot == null || slot.IsDestroyed)
            return null;
        var parent = Transform3D.Identity;
        if (slot.Parent != null && !SlotHook.TryGetDrawnTransform(slot.Parent, out parent))
            return null;
        var real = Local(slot.LocalPosition.Value, slot.LocalRotation.Value, slot.LocalScale.Value);
        if (Mathf.IsZeroApprox(real.Basis.Determinant()))
            return null;
        var moved = Local(_copyPosition ?? slot.LocalPosition.Value, _copyRotation ?? slot.LocalRotation.Value,
            _copyScale ?? slot.LocalScale.Value);
        return parent * moved * real.AffineInverse() * parent.AffineInverse();
    }

    private static Transform3D Local(in float3 position, in floatQ rotation, in float3 scale)
    {
        var q = new Quaternion(rotation.x, rotation.y, rotation.z, rotation.w);
        q = q.LengthSquared() > 1e-12f ? q.Normalized() : Quaternion.Identity;
        var basis = new Basis(q).Scaled(new Vector3(scale.x, scale.y, scale.z));
        return new Transform3D(basis, new Vector3(position.x, position.y, position.z));
    }

    private void PushTransform(float3? position, floatQ? rotation, float3? scale)
    {
        bool wanted = position.HasValue || rotation.HasValue || scale.HasValue;
        if (!wanted && !_transformOverridden)
            return;

        if (Owner.Slot?.Hook is not SlotHook slotHook)
            return;

        _transformOverridden = wanted;
        if (!slotHook.SetLocalTransformOverride(position, rotation, scale))
            return;
        // a skeleton built later reads the override when it builds
        _rendererScratch.Clear();
        Owner.CollectBoundRenderers(_rendererScratch);
        _skeletonScratch.Clear();
        foreach (var renderer in _rendererScratch)
        {
            if (renderer.Skeleton.Target?.Hook is SkeletonHook skeleton && _skeletonScratch.Add(skeleton))
                skeleton.OverrideMoved();
        }
        _skeletonScratch.Clear();
        _rendererScratch.Clear();
    }

    private readonly System.Collections.Generic.HashSet<SkeletonHook> _skeletonScratch = new();

    private readonly System.Collections.Generic.List<SkinnedMeshHook> _hiddenSkins = new();

    private void SetSkinnedHide(bool hidden, bool restructured = false)
    {
        if (!hidden)
        {
            foreach (var hook in _hiddenSkins)
                hook.RemoveHide(Owner);
            _hiddenSkins.Clear();
            return;
        }

        _rendererScratch.Clear();
        Owner.CollectSkinnedRenderers(_rendererScratch);
        for (int i = _hiddenSkins.Count - 1; i >= 0; i--)
        {
            var held = _hiddenSkins[i];
            if (_rendererScratch.Exists(r => ReferenceEquals(r.Hook, held)))
                continue;
            held.RemoveHide(Owner);
            _hiddenSkins.RemoveAt(i);
        }
        if (restructured)
        {
            foreach (var hook in _hiddenSkins)
                hook.RefreshHide();
        }
        foreach (var renderer in _rendererScratch)
        {
            if (renderer.Hook is not SkinnedMeshHook hook || _hiddenSkins.Contains(hook))
                continue;
            hook.AddHide(Owner);
            _hiddenSkins.Add(hook);
        }
        _rendererScratch.Clear();
    }

    private void SetHidden(bool hidden, uint layer)
    {
        if (hidden && _hiddenFromView && layer != _hiddenLayer)
            SetHidden(false, _hiddenLayer);

        // re-applied every pass while active to catch MeshInstance3Ds created after us, restore only runs on the edge
        // so a slot that never hid never pays for the walk
        if (!hidden && !_hiddenFromView)
            return;

        var slotNode = (Owner.Slot?.Hook as SlotHook)?.GeneratedNode3D;
        if (slotNode == null || !GodotObject.IsInstanceValid(slotNode))
        {
            _hiddenFromView = hidden && _hiddenFromView;
            return;
        }

        if (hidden)
        {
            ReleaseDeparted(slotNode);
            HideUnder(slotNode, unchecked((int)layer));
            // the eyes skip the layer and the shadow with it, so a copy casts it for them and goes again on restore
            if (layer == (uint)Helpers.RenderHelper.LOCAL_HEAD_LAYER)
            {
                foreach (var node in _priorLayers.Keys)
                {
                    if (node is MeshInstance3D mesh && GodotObject.IsInstanceValid(mesh))
                        EyeViewShadows.Follow(mesh);
                }
            }
        }
        else
        {
            // every instance moved goes back, also one that has left the slot since
            foreach (var (node, before) in _priorLayers)
            {
                if (node is VisualInstance3D visual && GodotObject.IsInstanceValid(visual))
                    SkinnedMeshHook.RestoreAfterHide(visual, (uint)before);
            }
            _priorLayers.Clear();
        }

        _hiddenFromView = hidden;
        _hiddenLayer = hidden ? layer : 0u;
    }

    // the layer hide by node, but a skinned instance goes by its rig. a head mesh's skeleton can be built in the
    // socket on the head bone while the head part itself is off in the world or in a hand, and that's no head of theirs
    // any more -xlinka
    private void HideUnder(Node3D root, int layer)
    {
        if (root is VisualInstance3D visual && visual.Layers != (uint)layer && !EyeViewShadows.IsCopy(visual)
            && !ViewPoseCopies.IsCopy(visual) && !SkinnedMeshHook.IsEyeTwin(visual) && !LeftTheHide(visual))
        {
            if (!_priorLayers.ContainsKey(root))
                _priorLayers.Add(root, (int)visual.Layers);
            visual.Layers = (uint)layer;
        }

        foreach (Node child in root.GetChildren())
        {
            if (child is Node3D child3D)
                HideUnder(child3D, layer);
        }
    }

    private bool LeftTheHide(Node node)
        => SkinnedMeshHook.RendererDrawnBy(node) is { } renderer && !Owner.CoversRenderer(renderer);

    // instances moved earlier that are no longer the wearer's head get their own layers back, a rigid part that left
    // the slot node and a skinned one whose bones did
    private void ReleaseDeparted(Node3D slotNode)
    {
        if (_priorLayers.Count == 0)
            return;
        _departed.Clear();
        foreach (var (node, before) in _priorLayers)
        {
            if (!GodotObject.IsInstanceValid(node))
            {
                _departed.Add(node);
                continue;
            }
            if (slotNode.IsAncestorOf(node) && !LeftTheHide(node))
                continue;
            if (node is VisualInstance3D visual)
                SkinnedMeshHook.RestoreAfterHide(visual, (uint)before);
            _departed.Add(node);
        }
        foreach (var node in _departed)
            _priorLayers.Remove(node);
        _departed.Clear();
    }

    private void SetSkinnedCollapse(bool hidden, bool restructured = false)
    {
        if (!hidden)
        {
            if (_collapsedRenderers.Count == 0)
                return;
            foreach (var hook in _collapsedRenderers)
                hook.RemoveEyeViewCollapse(Owner);
            _collapsedRenderers.Clear();
            return;
        }

        _rendererScratch.Clear();
        Owner.CollectSkinnedRenderers(_rendererScratch);
        // a mesh taken out of the override's list shows again
        for (int i = _collapsedRenderers.Count - 1; i >= 0; i--)
        {
            var held = _collapsedRenderers[i];
            if (_rendererScratch.Exists(r => ReferenceEquals(r.Hook, held)))
                continue;
            held.RemoveEyeViewCollapse(Owner);
            _collapsedRenderers.RemoveAt(i);
        }
        foreach (var renderer in _rendererScratch)
        {
            if (renderer.Hook is not SkinnedMeshHook hook || _collapsedRenderers.Contains(hook))
                continue;
            hook.AddEyeViewCollapse(Owner);
            _collapsedRenderers.Add(hook);
        }
        _rendererScratch.Clear();
        // a head part off or back, each twin collapses the bones under the slot now
        if (restructured)
        {
            foreach (var hook in _collapsedRenderers)
                hook.RefreshEyeViewCollapse();
        }
    }

    // a fresh avatars instances land after this and nothing re-fires, great, so retry a bounded window or the head
    // stays public -xlinka
    private void ScheduleRetry(bool hidden)
    {
        if (!hidden)
        {
            _hideRetries = HideRetryLimit;
            return;
        }

        if (_hideRetries-- > 0)
            Owner?.MarkChangeDirty();
    }

    private bool IsLocalUser()
    {
        var slot = Owner.Slot;
        while (slot != null)
        {
            var userRoot = slot.GetComponent<UserRoot>();
            if (userRoot != null)
                return userRoot.ActiveUser?.IsLocal ?? false;
            slot = slot.Parent;
        }
        return false;
    }
}
