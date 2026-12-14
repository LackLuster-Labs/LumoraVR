// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components;
using LumoraMeshes = Lumora.Core.Components.Meshes;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

public abstract partial class MeshRendererHookBase<T, U> : ComponentHook<T>, ILodRangeTarget, IDrawnInstance, IDrawnInstances, IPlacedRenderer, IViewMaterialTarget
    where T : MeshRenderer
    where U : Node3D
{
    protected struct RendererData
    {
        public Node3D gameObject;
        public MeshInstance3D meshInstance;
        public U meshRenderer;
    }

    private MeshInstance3D meshInstance = null!;
    private int _lastSurfaceOverrideCount;

    // PerSurfaceOrdering = one MeshInstance3D per surface each with its own SortingOffset, so draw order isnt capped
    // by godots piddly 256-level render_priority -xlinka
    private readonly System.Collections.Generic.List<MeshInstance3D> _perSurfaceInstances = new();
    private const float PerSurfaceSortStride = Lumora.Core.Components.MeshRenderer.PerSurfaceSortStride;

    protected abstract bool UseMeshInstance { get; }

    // instance is placed from the slots world transform in Place, not by its parent node
    protected override bool ReadsNodePose => !UseMeshInstance;

    protected bool meshWasChanged { get; private set; }
    private bool _meshHeld;

    public U MeshRenderer { get; protected set; } = null!;

    protected abstract void AssignMesh(U renderer, Mesh mesh);

    protected virtual void OnAttachRenderer()
    {
    }

    protected virtual void OnCleanupRenderer()
    {
    }

    // RenderLayerOverrideHook only walks existing nodes so instances made later stay on the default layer, invisible
    // to layer-masked capture cameras. inherit the override at creation
    private void ApplyInheritedRenderLayer(VisualInstance3D visual)
    {
        // MeshRenderer.ViewLayers is per renderer and beats any inherited override
        if (Owner.ViewLayers != 0)
        {
            visual.Layers = Helpers.RenderHelper.ForWorld(Owner.World, (uint)Owner.ViewLayers);
            return;
        }
        uint layers = visual.Layers;
        for (var slot = Owner.Slot; slot != null; slot = slot.Parent)
        {
            var layerOverride = slot.GetComponent<RenderLayerOverride>();
            if (layerOverride != null && layerOverride.Enabled && layerOverride.Layer.Value != 0)
            {
                layers = (uint)layerOverride.Layer.Value;
                break;
            }
        }
        visual.Layers = Helpers.RenderHelper.ForWorld(Owner.World, layers);
        if (visual is MeshInstance3D mesh && EyeViewShadows.HiddenFromEyesOnly(visual.Layers))
            EyeViewShadows.Follow(mesh);
    }

    public override void ApplyChanges()
    {
        if (attachedNode == null)
        {
            return;
        }

        if (Owner.Dormant)
        {
            LetGoWhileAsleep();
            return;
        }

        if (Owner.Mesh.Target != null && IsMeshAssetAvailable())
        {
            if (MeshRenderer == null)
            {
                if (UseMeshInstance)
                {
                    meshInstance = new MeshInstance3D();
                    meshInstance.Name = "MeshRenderer";
                    meshInstance.TopLevel = true;
                    ApplyInheritedRenderLayer(meshInstance);
                    attachedNode.AddChild(meshInstance);
                    MeshRenderer = (meshInstance as U)!;
                    _rangeApplied = false;
                    _instanceParamsStale = true;
                    WatchSlot(true);
                    Place(true);
                }
                else
                {
                    var gameObject = new Node3D();
                    gameObject.Name = "MeshRenderer";
                    attachedNode.AddChild(gameObject);
                    MeshRenderer = (gameObject as U)!;
                }
                OnAttachRenderer();
            }
            else if (_placeStale && Owner.Slot.IsActive)
            {
                Place(true);
            }

            // a joiner often drains before the provider uploads and a SyncRef never re-fires on mesh data, so re-pull
            // while the held mesh is empty -xlinka
            bool meshRefChanged = Owner.Mesh.GetWasChangedAndClear();
            bool haveRealMesh = meshInstance?.Mesh is ArrayMesh curMesh && curMesh.GetSurfaceCount() > 0;
            meshWasChanged = meshRefChanged || !haveRealMesh || _meshSourceReplaced || _meshHeld;
            var lightmap = LightmapReceiver.For(Owner);
            if (meshWasChanged)
            {
                _meshSourceReplaced = false;

                var heldSource = _surfaceSource;
                _surfaceSource = null;
                var godotMesh = GetGodotMeshFromAsset();
                // a baked mesh keeps drawing what it had till the new one is uploaded. holding for the bake too swapped
                // hundreds at once and corrupted the new atlas on the card - xlinka
                _meshHeld = haveRealMesh && UseMeshInstance && lightmap != null && Owner.Mesh.Target is MeshProvider next
                    && godotMesh == null && (next.IsLoadPending || next.Asset?.Hook is MeshAssetHook { UploadOnItsWay: true });
                if (_meshHeld)
                {
                    _surfaceSource = heldSource;
                    meshWasChanged = false;
                    if (godotMesh == null)
                        Owner.MarkChangeDirty();
                }
                else if (UseMeshInstance && meshInstance != null)
                {
                    meshInstance.Mesh = godotMesh;
                }
                else
                {
                    AssignMesh(MeshRenderer, godotMesh!);
                }

                // COME BACK UNTIL THE MESH ACTUALLY ARRIVES
                // finished decodes dirty nothing so a null here is final without a requeue, nasty. bounded for broken
                // assets -xlinka
                if (!_meshHeld && godotMesh == null && Owner.Mesh.Target != null && Owner is { IsDestroyed: false })
                {
                    // count against the cap only once the provider has nothing coming, a slow load would trip it and
                    // the prop stays missing till something re-dirties the hook -xlinka
                    bool stillArriving = Owner.Mesh.Target is MeshProvider pending
                        && (pending.IsLoadPending || pending.Asset?.Hook is MeshAssetHook { UploadOnItsWay: true });

                    if (stillArriving || _meshWaitFrames < MeshWaitFrameLimit)
                    {
                        if (!stillArriving)
                            _meshWaitFrames++;
                        Owner.MarkChangeDirty();
                    }
                    else if (!_meshWaitGaveUp)
                    {
                        _meshWaitGaveUp = true;
                        LumoraLogger.Warn($"MeshRendererHook '{Owner.Slot?.SlotName.Value}': mesh "
                                        + $"{Owner.Mesh.Target.GetType().Name} never produced geometry after "
                                        + $"{MeshWaitFrameLimit} frames with nothing still loading; "
                                        + "the renderer stays empty.");
                    }
                }
                else if (godotMesh != null)
                {
                    _meshWaitFrames = 0;
                    _meshWaitGaveUp = false;
                }
            }

            ApplyBoundsOverride();

            // no material means no draw, a null godot override shows the bloody default material instead
            // check the contents, imported lists can hold index preserving holes
            // soft bodies draw their own deformed copy, see SetLocallyHiddenMesh - xlinka
            ApplyVisible();

            // see MeshRenderer.ExtraCullMargin, vertex-shader-displaced UI needs bigger cull bounds
            if (meshInstance != null && meshInstance.ExtraCullMargin != CullMargin)
            {
                meshInstance.ExtraCullMargin = CullMargin;
            }

            if (Owner.ViewLayers != _viewLayersApplied)
            {
                _viewLayersApplied = Owner.ViewLayers;
                if (meshInstance != null)
                {
                    meshInstance.Layers = (uint)Helpers.RenderHelper.PUBLIC_LAYER;
                    ApplyInheritedRenderLayer(meshInstance);
                }
                foreach (var surface in _perSurfaceInstances)
                {
                    if (!GodotObject.IsInstanceValid(surface))
                        continue;
                    surface.Layers = (uint)Helpers.RenderHelper.PUBLIC_LAYER;
                    ApplyInheritedRenderLayer(surface);
                }
            }

            bool renderQueueApplied = false;
            if (Owner.SortingOrder.GetWasChangedAndClear())
            {
                ApplyRenderQueue();
                renderQueueApplied = true;
            }

            if (Owner.ShadowCastMode.GetWasChangedAndClear())
            {
                ApplyShadowCastMode(Owner.ShadowCastMode.Value);
            }

            bool materialRefsChanged = Owner.MaterialsChanged
                || Owner.SurfaceOverridesChanged
                || AnyChanged(Owner.Materials)
                || AnyChanged(Owner.SurfaceOverrides);
            bool surfacePrioritiesChanged = Owner.SurfaceRenderPrioritiesChanged
                || AnyChanged(Owner.SurfaceRenderPriorities);
            bool surfaceAssignmentsChanged = Owner.SurfaceAssignmentsChanged || meshWasChanged;
            bool overlayChanged = Owner.OverlayOrderChanged;
            bool materialsChanged = _surfaceStillLoading || _vertexWaiting || materialRefsChanged || surfacePrioritiesChanged
                || surfaceAssignmentsChanged || overlayChanged;

            if (materialsChanged)
            {
                Owner.MaterialsChanged = false;
                Owner.SurfaceOverridesChanged = false;
                Owner.SurfaceRenderPrioritiesChanged = false;
                Owner.SurfaceAssignmentsChanged = false;
                Owner.OverlayOrderChanged = false;
                ApplyMaterials();
                if (!renderQueueApplied)
                    ApplyRenderQueue();
                _instanceParamsStale = true;
                ApplyVisible();
            }

            ApplyInstanceParams();
            ApplyTransparencySortGroup();
            SyncPerSurfaceInstances();
            LightmapBinding.Apply(meshInstance, lightmap, _meshHeld);
            foreach (var surface in _perSurfaceInstances) LightmapBinding.Apply(surface, lightmap, _meshHeld);
            ApplyLodRange();
            ReportOnce();
            TellWearing(DrawsPlain());
            RefreshStreamDensity();
        }
        else
        {
            ReportMissing();
            CleanupRenderer(destroyingWorld: false);
            TellWearing(false);
        }

        BatchedBy?.RendererChanged();
    }

    private static readonly global::Godot.Collections.Array<global::Godot.Collections.Array> SplitNoBlendShapes = new();
    private static readonly global::Godot.Collections.Dictionary SplitNoLods = new();

    // see MeshRenderer.SetInstanceParams. rewritten on a fresh instance and after a material swap because godot files
    // instance uniforms against the instances material
    private static readonly StringName InstanceParamsName = "instance_params";
    private bool _instanceParamsStale = true;

    private void ApplyInstanceParams()
    {
        if (!Owner.HasInstanceParams || meshInstance == null || (!Owner.InstanceParamsChanged && !_instanceParamsStale))
            return;
        Owner.InstanceParamsChanged = false;
        _instanceParamsStale = false;
        var value = Owner.InstanceParams;
        Lumora.Godot.Helpers.InstanceUniforms.Set(meshInstance, InstanceParamsName, new Vector4(value.x, value.y, value.z, value.w));
    }

    // Shared unchanged material instances need no value-change notification. Copies and per-surface toon stand-ins do. - xlinka
    private void TellWearing(bool plain)
    {
        var materials = Owner.Materials;
        for (int i = 0; i < materials.Count; i++)
        {
            var element = materials.GetElement(i);
            if (element?.Target is { } provider)
                provider.SetWearer(element, plain && provider is MaterialProvider and not PoiyomiMaterial);
        }
    }

    private bool DrawsPlain()
    {
        if (meshInstance == null || !_materialsApplied || _surfaceStillLoading || Owner.PerSurfaceOrdering
            || _perSurfaceInstances.Count > 0 || Owner.HasOverlayOrder || Owner.ViewLayers != 0
            || Owner.SurfaceOverrides.Count > 0)
            return false;
        var priorities = Owner.SurfaceRenderPriorities;
        for (int i = 0; i < priorities.Count; i++)
        {
            if (priorities.GetValue(i, Lumora.Core.Components.MeshRenderer.NoSurfaceRenderPriority)
                != Lumora.Core.Components.MeshRenderer.NoSurfaceRenderPriority)
                return false;
        }
        return true;
    }

    private int _missingApplies;
    private bool _missingReported;

    // reported after a short grace, mesh refs are wired in a second pass after components build so no mesh is normal
    // for the first few frames
    private void ReportMissing()
    {
        if (_missingReported || _reported)
            return;
        if (++_missingApplies < MissingGraceApplies)
        {
            // keep re-dirtying or the counter never advances, nothing else re-drives a hook that took the empty
            // branch. same bloody trap as the mesh wait above
            if (Owner is { IsDestroyed: false })
                Owner.MarkChangeDirty();
            return;
        }

        _missingReported = true;
        var target = Owner.Mesh.Target;
        LumoraLogger.Debug($"MeshRendererHook '{Owner.Slot?.SlotName.Value}': NO RENDERER after "
                        + $"{MissingGraceApplies} applies - Mesh.Target={(target == null ? "null" : target.GetType().Name)}, "
                        + $"assetAvailable={IsMeshAssetAvailable()}, materials={Owner.Materials.Count}, "
                        + $"enabled={Owner.Enabled}, slotActive={Owner.Slot?.IsActive}");
    }

    private LodVisibilityRange _lodRange = LodVisibilityRange.Unbounded;

    // last band written to the instances so a re-apply that didnt change it, mesh re-upload or material swap, skips
    // pushing five visibility props through marshalling
    // cleared when an instance is created, a fresh one has engine defaults
    private LodVisibilityRange _appliedRange = LodVisibilityRange.Unbounded;
    private bool _rangeApplied;

    public void SetLodVisibilityRange(in LodVisibilityRange range)
    {
        if (_lodRange.Equals(range))
            return;
        _lodRange = range;
        ApplyLodRange();
        BatchedBy?.RendererChanged();
    }

    public bool TryGetLargestDimension(out float size)
    {
        size = 0f;
        if (meshInstance == null || meshInstance.Mesh == null)
            return false;
        var aabb = meshInstance.GetAabb();
        float scale = LargestScale(_hasPlaced ? _placed.Basis : meshInstance.GlobalTransform.Basis);
        size = Mathf.Max(aabb.Size.X, Mathf.Max(aabb.Size.Y, aabb.Size.Z)) * scale;
        return size > 0f;
    }

    private void ApplyLodRange()
    {
        // torn down. a LOD group resetting to an unbounded band on teardown can land after the component is gone
        if (Owner == null)
            return;

        var effective = LodVisibilityRange.Tightest(
            in _lodRange,
            LodVisibilityRange.To(Owner.MaxViewDistance, Owner.ViewDistanceFadeMargin));
        if (effective.Equals(LodVisibilityRange.Unbounded))
            effective = AutoRange();
        if (_rangeApplied && _appliedRange.Equals(effective))
            return;
        _appliedRange = effective;
        _rangeApplied = true;
        effective.ApplyTo(meshInstance);
        foreach (var inst in _perSurfaceInstances)
            effective.ApplyTo(inst);
    }

    // NOTHING TO SEE PAST A PIXEL
    // no distance or LOD band, so stop at a sphere under 1/2000 of the distance, a pixel at 1440p over 75 degrees
    // never on a user, a panel, a private interface, or anything on a band or in an order of its own -xlinka
    private const float AutoRangeRatio = 2000f;
    private float _autoRangeScale;
    private Aabb _customBounds;

    private LodVisibilityRange AutoRange()
    {
        _autoRangeScale = 0f;
        if (meshInstance == null || meshInstance.Mesh is not { } mesh || !_hasPlaced)
            return LodVisibilityRange.Unbounded;
        var slot = Owner.Slot;
        if (slot == null || slot.ActiveUserRoot != null || Owner.World is not { IsUserspace: false }
            || Owner.Mesh.Target is Helio.UI.LocalMeshSource || Owner.PerSurfaceOrdering || Owner.HasOverlayOrder
            || Owner.ViewLayers != 0)
            return LodVisibilityRange.Unbounded;
        var bounds = _customBounds.Size != Vector3.Zero ? _customBounds : mesh.GetAabb();
        float scale = LargestScale(_placed.Basis);
        // what the vertex stage pushes out counts as size too or a swaying thing gets cut on its rest pose
        float radius = (bounds.Size.Length() * 0.5f + CullMargin) * scale;
        if (!(radius > 0f) || float.IsInfinity(radius))
            return LodVisibilityRange.Unbounded;
        _autoRangeScale = scale;
        return LodVisibilityRange.To(radius * AutoRangeRatio + radius, 0f);
    }

    private static float LargestScale(in Basis basis)
        => Mathf.Max(basis.X.Length(), Mathf.Max(basis.Y.Length(), basis.Z.Length()));

    private void SyncPerSurfaceInstances()
    {
        if (!Owner.PerSurfaceOrdering || _hasTransparencySortGroup)
        {
            if (_perSurfaceInstances.Count > 0)
            {
                foreach (var inst in _perSurfaceInstances)
                    if (GodotObject.IsInstanceValid(inst)) inst.QueueFree();
                _perSurfaceInstances.Clear();
                ApplyVisible();
            }
            return;
        }

        if (meshInstance == null || meshInstance.Mesh is not ArrayMesh combined) return;

        int surfaceCount = combined.GetSurfaceCount();
        meshInstance.Visible = false; // the per-surface instances render in its place

        var parent = meshInstance.GetParent();
        float baseKey = Owner.SortingOrder.Value * PerSurfaceSortStride;
        bool enabled = Owner.Enabled;

        for (int i = 0; i < surfaceCount; i++)
        {
            MeshInstance3D inst;
            if (i < _perSurfaceInstances.Count)
            {
                inst = _perSurfaceInstances[i];
            }
            else
            {
                inst = new MeshInstance3D();
                inst.TopLevel = true;
                inst.IgnoreOcclusionCulling = !_occludable;
                ApplyInheritedRenderLayer(inst);
                parent?.AddChild(inst);
                _perSurfaceInstances.Add(inst);
                _rangeApplied = false;
                if (_hasPlaced)
                    inst.Transform = _placed;
            }

            // held across the native add, a temporary handed to the binding can get finalized mid-call, lovely -xlinka
            var single = new ArrayMesh();
            var surfaceArrays = combined.SurfaceGetArrays(i);
            single.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, surfaceArrays, SplitNoBlendShapes, SplitNoLods);
            System.GC.KeepAlive(surfaceArrays);
            inst.Mesh = single;

            // duplicate, forcing render_priority must not mutate the chunks shared material. SortingOffset carries order
            var srcMat = GetSurfaceMaterial(i);
            if (srcMat != null)
            {
                var mat = CloneMaterial(srcMat);
                mat.RenderPriority = 0;
                inst.SetSurfaceOverrideMaterial(0, mat);
            }

            inst.SortingOffset = i == 0 && Owner.LeadSurfaceSortingOffset is float lead ? lead : baseKey + i;
            // scrolled UI chunks displace verts in the vertex shader so grow cull bounds or Godot culls the chunk up
            // close, ffs
            // mesh local units. these render in the combined instances place so the margin has to reach these too -xlinka
            if (inst.ExtraCullMargin != CullMargin)
                inst.ExtraCullMargin = CullMargin;
            if (inst.CustomAabb != _customBounds)
                inst.CustomAabb = _customBounds;
            inst.Visible = enabled;
        }

        for (int i = _perSurfaceInstances.Count - 1; i >= surfaceCount; i--)
        {
            if (GodotObject.IsInstanceValid(_perSurfaceInstances[i]))
                _perSurfaceInstances[i].QueueFree();
            _perSurfaceInstances.RemoveAt(i);
        }
    }

    internal RigidBodyHook? BatchedBy;

    // batchable when nothing is drawn per instance, no ordering of its own and every surfaces material draws the same
    // in a batch
    internal bool CanBatch
    {
        get
        {
            if (meshInstance == null || _surfaceStillLoading || Owner.HasInstanceParams || Owner.HasOverlayOrder
                || Owner.PerSurfaceOrdering || _perSurfaceInstances.Count > 0 || Owner.ViewLayers != 0 || _hasTransparencySortGroup)
                return false;
            int count = GetSurfaceCount();
            for (int i = 0; i < count; i++)
            {
                int index = _surfaceSource?.SubmeshForSurface(i) ?? i;
                if (Owner.GetSurfaceRenderPriority(index) != Lumora.Core.Components.MeshRenderer.NoSurfaceRenderPriority)
                    return false;
                var block = GetPropertyBlockAsset(index);
                if (block != null && block.IsValid)
                    return false;
                if (GetMaterialAsset(index)?.Hook is not MaterialAssetHook material || !material.Batchable)
                    return false;
            }
            return count > 0;
        }
    }

    // for RigidBodyHook, which places the instance on the render server itself while moving. false while drawing one
    // instance per surface
    internal bool TryGetDrawn(out MeshInstance3D instance)
    {
        instance = meshInstance;
        return instance != null && GodotObject.IsInstanceValid(instance)
            && (!Owner.PerSurfaceOrdering || _hasTransparencySortGroup) && _perSurfaceInstances.Count == 0;
    }

    MeshInstance3D? IDrawnInstance.DrawnInstance
        => TryGetDrawn(out var instance) ? instance : null;

    // the one instance or each surfaces own when they draw one apiece
    void IDrawnInstances.CollectDrawn(System.Collections.Generic.List<MeshInstance3D> into)
    {
        if (_perSurfaceInstances.Count > 0)
        {
            foreach (var surface in _perSurfaceInstances)
            {
                if (surface != null && GodotObject.IsInstanceValid(surface))
                    into.Add(surface);
            }
            return;
        }
        if (meshInstance != null && GodotObject.IsInstanceValid(meshInstance))
            into.Add(meshInstance);
    }

    int IViewMaterialTarget.MaterialIndexOf(int surface) => _surfaceSource?.SubmeshForSurface(surface) ?? surface;

    private Transform3D _placed;
    private bool _hasPlaced;
    private float _sortRadius;
    private float _sortScale;
    // the last in place answer, kept till the list changes or the slot moves to another parent
    private int _inPlaceVersion = -1;
    private Lumora.Core.Slot? _inPlaceParent;
    private bool _inPlace;

    private bool InPlace(Lumora.Core.Slot slot)
    {
        if (RenderInPlace.Count == 0)
            return false;
        if (_inPlaceVersion != RenderInPlace.Version || !ReferenceEquals(_inPlaceParent, slot.Parent))
        {
            _inPlace = RenderInPlace.Covers(slot);
            _inPlaceVersion = RenderInPlace.Version;
            _inPlaceParent = slot.Parent;
        }
        return _inPlace;
    }
    private Lumora.Core.Slot? _watchedSlot;
    private System.Action<Lumora.Core.Slot>? _onSlotMoved;
    private System.Action<Lumora.Core.Slot>? _onSlotActive;

    // moved while inactive so nothing was written, placed when it turns back on
    // spare avatar outfits move with every step, this skips writing them while off
    private bool _placeStale;

    private void WatchSlot(bool on)
    {
        var slot = on ? Owner?.Slot : null;
        if (ReferenceEquals(slot, _watchedSlot))
            return;
        if (_watchedSlot != null && _onSlotMoved != null)
        {
            _watchedSlot.WorldTransformChanged -= _onSlotMoved;
            _watchedSlot.ActiveChanged -= _onSlotActive;
        }
        _watchedSlot = slot;
        if (slot != null)
        {
            _onSlotMoved ??= _ => Place(false);
            // can come from the sync thread so only requests an apply
            _onSlotActive ??= _ =>
            {
                if (_placeStale)
                    Owner?.MarkChangeDirty();
            };
            slot.WorldTransformChanged += _onSlotMoved;
            slot.ActiveChanged += _onSlotActive;
        }
    }

    void IPlacedRenderer.Place(bool force) => Place(force);

    private void Place(bool force)
    {
        if (meshInstance == null || Owner?.Slot is not { IsDestroyed: false } slot)
            return;
        if (!force && !slot.IsActive)
        {
            _placeStale = true;
            return;
        }
        if (!force && AvatarPlacement.Defers(this, slot))
            return;
        if (!SlotHook.TryGetDrawnTransform(slot, out var transform))
            return;
        _placeStale = false;
        ApplyTransparencySortGroup();
        if (!force && _hasPlaced && transform == _placed)
            return;
        // with the view first it glides there over one world frame, see ViewBlend. what rides with you lands with the
        // origin instead
        // in place, drawn where the frame wrote it with everything it is drawn with, see RenderInPlace
        if (_hasPlaced && ViewBlend.On)
        {
            if (InPlace(slot))
            {
                if (_perSurfaceInstances.Count == 0)
                    ViewBlend.Settle(meshInstance.GetInstance());
                foreach (var surface in _perSurfaceInstances)
                    ViewBlend.Settle(surface.GetInstance());
            }
            else
            {
                bool carried = ViewBlend.Carried(slot);
                if (_perSurfaceInstances.Count == 0)
                    ViewBlend.Moved(meshInstance, in _placed, in transform, carried);
                foreach (var surface in _perSurfaceInstances)
                    ViewBlend.Moved(surface, in _placed, in transform, carried);
            }
        }
        _placed = transform;
        _hasPlaced = true;
        if (_sortRadius > 0f && !Mathf.IsEqualApprox(_sortScale, LargestScale(transform.Basis)))
            ApplyRenderQueue();
        // through the node not just the server, the engine re-sends the nodes pose on show or tree re-entry, sneaky -xlinka
        meshInstance.Transform = transform;
        foreach (var surface in _perSurfaceInstances)
            surface.Transform = transform;
        // auto range depends on scale, reapply when the scale changes. a turning thing's axis lengths wobble in the
        // last float bits every frame and that re-sent its range to the engine every frame, it isnt a scale change
        if (_autoRangeScale > 0f && Mathf.Abs(LargestScale(transform.Basis) - _autoRangeScale) > _autoRangeScale * 1e-4f)
            ApplyLodRange();
    }

    // set when GetSurfaceMaterial returns the placeholder, read once per apply
    private bool _surfaceStillLoading;
    private bool _surfaceOnSkin;

    // last ViewLayers applied, so a change applies once
    private int _viewLayersApplied;

    private System.Collections.Generic.Dictionary<Material, Material> _overlayClones = new();
    private System.Collections.Generic.Dictionary<Material, Material> _overlayClonesUsed = new();
    private bool _overlayClonesDepthTest;

    protected virtual void ApplyMaterials()
    {
        if (meshInstance == null) return;

        int count = GetSurfaceCount();

        _surfaceStillLoading = false;
        _surfaceOnSkin = false;
        _materialsApplied = true;
        bool overlay = Owner.HasOverlayOrder;
        if (!overlay || Owner.OverlayDepthTest != _overlayClonesDepthTest)
        {
            _overlayClones.Clear();
            _overlayClonesDepthTest = Owner.OverlayDepthTest;
        }
        _appliedMaterials.Clear();
        if (Lumora.Godot.Helpers.PipelineHold.On)
            Hold.BeginPass(meshInstance);
        for (int i = 0; i < count; i++)
        {
            var material = GetSurfaceMaterial(i);
            if (i == count - 1 && !overlay && material != null)
                material = WithExtraPasses(i, material);
            if (overlay && material != null)
            {
                if (!_overlayClones.TryGetValue(material, out var clone))
                    clone = ToOverlayMaterial(material, Owner.OverlayDepthTest);
                _overlayClonesUsed[material] = clone;
                material = clone;
            }
            material = PlugMaterials.Filter(Owner, meshInstance, i, material)!;
            // re-setting the same material re-files the instance and re-renders every point and spot light shadow on
            // it, bloody hell -xlinka
            if (!ReferenceEquals(meshInstance.GetSurfaceOverrideMaterial(i), material))
                meshInstance.SetSurfaceOverrideMaterial(i, material);
            _appliedMaterials.Add(material);
        }
        // only sources this apply touched survive so swapping materials cant grow the cache forever
        (_overlayClones, _overlayClonesUsed) = (_overlayClonesUsed, _overlayClones);
        _overlayClonesUsed.Clear();

        // re-queue while any surface is on the placeholder, ApplyChanges is queue-driven and a finished texture
        // download dirties nothing so the checker would sit there all session. stop once nothings left on it -xlinka
        if (_surfaceStillLoading && Owner is { IsDestroyed: false })
            Owner.MarkChangeDirty();

        if (meshInstance.MaterialOverride != null)
            meshInstance.MaterialOverride = null;
        _lastSurfaceOverrideCount = count;
        ApplyOcclusionCulling(count);
        ApplyVertexReach();
        TellStreaming(count);

        if (_uiDiagLogged < 3 && Owner.Slot?.Parent?.SlotName?.Value == "HelioTestPanel")
        {
            _uiDiagLogged++;
            int assigned = 0;
            for (int i = 0; i < count; i++)
            {
                if (meshInstance.GetSurfaceOverrideMaterial(i) != null) assigned++;
            }
            LumoraLogger.Debug(
                $"MeshRendererHook.ApplyMaterials[diag]: slot={Owner.Slot?.SlotName.Value} " +
                $"surfaces={count} materials(list)={Owner.Materials.Count} " +
                $"overrides(non-null)={assigned}");
        }
    }

    private int _uiDiagLogged;

    // mesh units the materials vertex stages push past the mesh, see VertexReach
    private float _vertexMargin;
    // a material whose shader is still compiling, looked at again once it lands
    private bool _vertexWaiting;

    private float CullMargin => System.MathF.Max(Owner.ExtraCullMargin, _vertexMargin);

    private void ApplyVertexReach()
    {
        float margin = 0f;
        bool waiting = false;
        float longest = 0f;
        if (meshInstance?.Mesh is { } mesh)
        {
            var size = (_customBounds.Size != Vector3.Zero ? _customBounds : mesh.GetAabb()).Size;
            longest = System.MathF.Max(size.X, System.MathF.Max(size.Y, size.Z));
        }
        for (int i = 0; i < _appliedMaterials.Count; i++)
        {
            var kind = Helpers.VertexReach.Of(_appliedMaterials[i], out float reach, out bool pending);
            margin = System.MathF.Max(margin, Helpers.VertexReach.Margin(kind, reach, longest));
            if (pending)
            {
                int index = _surfaceSource?.SubmeshForSurface(i) ?? i;
                waiting |= GetMaterialAsset(index)?.Hook is MaterialAssetHook { ShaderStillArriving: true };
            }
        }
        _vertexWaiting = waiting;
        if (waiting && Owner is { IsDestroyed: false })
            Owner.MarkChangeDirty();
        if (margin == _vertexMargin)
            return;
        _vertexMargin = margin;
        if (meshInstance != null && meshInstance.ExtraCullMargin != CullMargin)
            meshInstance.ExtraCullMargin = CullMargin;
        foreach (var surface in _perSurfaceInstances)
        {
            if (GodotObject.IsInstanceValid(surface) && surface.ExtraCullMargin != CullMargin)
                surface.ExtraCullMargin = CullMargin;
        }
        _rangeApplied = false;
    }

    // StaticOccluders may only skip it while every surface is depth tested, overlays volumes and world shaders can
    // draw through a wall. never on a user, in private UI, or with its own order or band -xlinka
    private bool _occludable = true;

    private void ApplyOcclusionCulling(int count)
    {
        bool occludable = count > 0 && !Owner.HasOverlayOrder && Owner.ViewLayers == 0
            && Owner.Slot?.ActiveUserRoot == null && Owner.World is { IsUserspace: false };
        for (int i = 0; occludable && i < count; i++)
        {
            int index = _surfaceSource?.SubmeshForSurface(i) ?? i;
            occludable = GetMaterialAsset(index)?.Hook is MaterialAssetHook material && material.DepthTested;
        }
        if (occludable == _occludable || meshInstance == null)
            return;
        _occludable = occludable;
        meshInstance.IgnoreOcclusionCulling = !occludable;
        foreach (var surface in _perSurfaceInstances)
            surface.IgnoreOcclusionCulling = !occludable;
    }

    // never touch the asset material, a duplicate takes the pass and priority and gets dropped when the band clears
    // native = transparent pass with depth write kept so its offset orders it against the dash
    // shader = pass is in its code so priority only. a blending one orders right, an opaque one stays put -xlinka
    private static Material ToOverlayMaterial(Material source, bool depthTest)
    {
        if (source == null)
            return null!;

        var duplicate = CloneMaterial(source);
        if (duplicate is StandardMaterial3D standard)
        {
            if (standard.Transparency == BaseMaterial3D.TransparencyEnum.Disabled)
                standard.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
            standard.DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Always;
            standard.NoDepthTest = !depthTest;
        }
        else if (duplicate is ShaderMaterial shaderMaterial && shaderMaterial.Shader is { } shader)
        {
            // a shader still compiling swaps in when done, until then the clone uses the original shader at the
            // overlay priority
            var transparent = OverlayShaders.For(shader, depthTest, built =>
            {
                if (GodotObject.IsInstanceValid(shaderMaterial) && ReferenceEquals(shaderMaterial.Shader, shader))
                    shaderMaterial.Shader = built;
            });
            if (transparent != null)
                shaderMaterial.Shader = transparent;
        }
        duplicate.RenderPriority = 127;
        return duplicate;
    }

    // Clone shader materials manually: Godot 4.7-dev4 has upstream #110287, which writes uncached defaults through a missing RID during Duplicate(). Reverted upstream in #118373. - xlinka
    protected static Material CloneMaterial(Material source)
    {
        if (source is not ShaderMaterial shaderMaterial)
            return (Material)source.Duplicate();

        var clone = new ShaderMaterial
        {
            Shader = shaderMaterial.Shader,
            RenderPriority = shaderMaterial.RenderPriority,
            NextPass = shaderMaterial.NextPass,
        };
        var shader = shaderMaterial.Shader;
        if (shader == null)
            return clone;

        foreach (var entry in shader.GetShaderUniformList())
        {
            var info = entry.AsGodotDictionary();
            if (!info.TryGetValue("name", out var nameVariant))
                continue;
            var name = nameVariant.AsStringName();
            var value = shaderMaterial.GetShaderParameter(name);
            if (value.VariantType != Variant.Type.Nil)
                clone.SetShaderParameter(name, value);
        }
        return clone;
    }

    private readonly LoadingSkinWatch _loadingSkin = new();

    // materials past the last submesh draw again over the last surface, one pass each in order, the way the package
    // means them. the chain is this renderers own copy so the shared materials are never written, and a shared
    // material is a new object whenever its content changes, so a different base or pass rebuilds it - xlinka
    private Material? _passBase;
    private Material? _passChain;
    private int _passFirst = -1;
    private int _passSubmesh = -1;
    private readonly System.Collections.Generic.List<Material> _passSources = new();
    private readonly System.Collections.Generic.List<Material> _passWanted = new();

    private Material WithExtraPasses(int surface, Material material)
    {
        _passWanted.Clear();
        int first = -1;
        // a generated mesh numbers materials by surface already, only a mesh asset knows its submeshes
        if (_surfaceSource != null && !Owner.LocalAway && !ReferenceEquals(material, LoadingPlaceholderMaterial.Get()))
        {
            first = System.Math.Max(_surfaceSource.SubmeshTotal, _surfaceSource.SubmeshForSurface(surface) + 1);
            for (int index = first; index < Owner.Materials.Count; index++)
            {
                var element = Owner.Materials.GetElement(index);
                if (SharedOf(element.Asset) is Material pass)
                    _passWanted.Add(pass);
                else if (element.Target != null)
                    _surfaceStillLoading = true;
            }
        }
        if (_passWanted.Count == 0)
        {
            _passBase = _passChain = null;
            _passFirst = _passSubmesh = -1;
            _passSources.Clear();
            return material;
        }
        if (_passChain != null && ReferenceEquals(_passBase, material) && SamePasses())
            return _passChain;
        var (head, tail) = CopyChain(material);
        foreach (var pass in _passWanted)
        {
            var (start, end) = CopyChain(pass);
            tail.NextPass = start;
            tail = end;
        }
        _passBase = material;
        _passChain = head;
        _passFirst = first;
        _passSubmesh = _surfaceSource!.SubmeshForSurface(surface);
        _passSources.Clear();
        _passSources.AddRange(_passWanted);
        return head;
    }

    private bool SamePasses()
    {
        if (_passSources.Count != _passWanted.Count)
            return false;
        for (int i = 0; i < _passWanted.Count; i++)
        {
            if (!ReferenceEquals(_passSources[i], _passWanted[i]))
                return false;
        }
        return true;
    }

    // a material and every pass already hung off it, copied, so another pass can go on the end
    private static (Material Head, Material Tail) CopyChain(Material source)
    {
        var head = CloneMaterial(source);
        var tail = head;
        for (int guard = 0; guard < 32 && tail.NextPass is { } next; guard++)
        {
            var copy = CloneMaterial(next);
            tail.NextPass = copy;
            tail = copy;
        }
        return (head, tail);
    }

    // null for procedural meshes, generators already number materials by surface and mapping would shift every one
    private MeshAssetHook? _surfaceSource;

    private Material GetSurfaceMaterial(int surface)
    {
        // its wearer has this world behind another, every surface wears the away look and the list stays as it is
        if (Owner.LocalAway)
            return AwayLookMaterial.Get();

        // materials are numbered by submesh and an empty submesh makes no surface, so read the submesh this surface
        // came from or everything after an empty one wears its neighbours material -xlinka
        int index = _surfaceSource?.SubmeshForSurface(surface) ?? surface;

        // toon with no shader yet gets its stand-in, re-checked every frame until the shader lands
        if (Owner.SurfaceMaterialProvider(index) is PoiyomiMaterial { Asset.DrawsWithoutShader: true, TexturesDisplayReady: true } waiting
            && AvatarFallbackMaterial.WhileShaderArrives(waiting) is { } standIn)
        {
            _loadingSkin.Clear(index, Owner.Slot?.SlotName.Value);
            _surfaceStillLoading = true;
            return standIn;
        }

        if (Owner.IsSurfaceLoading(index))
        {
            _loadingSkin.Note(index, Owner.SurfaceMaterialProvider(index), Owner.Slot?.SlotName.Value);
            _surfaceStillLoading = true;
            _surfaceOnSkin = true;
            return LoadingPlaceholderMaterial.Get();
        }

        _loadingSkin.Clear(index, Owner.Slot?.SlotName.Value);

        var materialAsset = GetMaterialAsset(index);
        var provider = Owner.SurfaceMaterialProvider(index);
        if (DrawnOf(materialAsset) == null && provider != null
            && (provider is not MaterialProvider materialProvider || materialProvider.UseLoadingPlaceholder))
        {
            _surfaceStillLoading = true;
            _surfaceOnSkin = true;
            return LoadingPlaceholderMaterial.Get();
        }
        if (materialAsset == null)
        {
            return null!;
        }

        var propertyBlock = GetPropertyBlockAsset(index);
        if (propertyBlock != null && propertyBlock.IsValid)
        {
            return ApplySurfaceRenderPriority(index, (propertyBlock.ApplyToMaterial(materialAsset) as Material)!);
        }

        // a surface with its own priority writes it onto its material so it gets the components own copy
        // every other surface uses the copy identical materials share
        if (Owner.GetSurfaceRenderPriority(index) != Lumora.Core.Components.MeshRenderer.NoSurfaceRenderPriority)
            return HeldUntilDrawn(surface, provider, ApplySurfaceRenderPriority(index, (DrawnOf(materialAsset) as Material)!));
        return HeldUntilDrawn(surface, provider, (SharedOf(materialAsset) as Material)!);
    }

    // a toon too big for an ubershader keeps its stand-in till this mesh has drawn with its pipelines, see
    // PipelineHold
    // split-instance and overlay-copy surfaces use a different material so they arent held
    private Lumora.Godot.Helpers.PipelineHold? _pipelineHold;
    private Lumora.Godot.Helpers.PipelineHold Hold => _pipelineHold ??= new Lumora.Godot.Helpers.PipelineHold(Rehold);

    private void Rehold()
    {
        var owner = Owner;
        if (owner == null || owner.IsDestroyed)
            return;
        _surfaceStillLoading = true;
        if (owner.World is { } world)
            world.RunSynchronously(() =>
            {
                if (!owner.IsDestroyed)
                    owner.MarkChangeDirty();
            });
        else
            owner.MarkChangeDirty();
    }

    private Material HeldUntilDrawn(int surface, IAssetProvider<MaterialAsset>? provider, Material real)
    {
        if (!Lumora.Godot.Helpers.PipelineHold.On || provider is not PoiyomiMaterial toon || real == null || meshInstance == null
            || Owner.PerSurfaceOrdering || Owner.HasOverlayOrder
            || Hold.Wear(PlugMaterials.Underlying(Owner, surface, meshInstance.GetSurfaceOverrideMaterial(surface)), AvatarFallbackMaterial.WhileShaderArrives(toon) ?? LoadingPlaceholderMaterial.Get(), real) is not { } held)
            return real!;
        _surfaceStillLoading = true;
        return held;
    }

    private Material ApplySurfaceRenderPriority(int index, Material material)
    {
        if (material == null)
        {
            return null!;
        }

        int priority = Owner.GetSurfaceRenderPriority(index);
        if (priority == Lumora.Core.Components.MeshRenderer.NoSurfaceRenderPriority)
        {
            return material;
        }

        if (material.RenderPriority == priority)
        {
            return material;
        }

        MaterialPropertyApplicator.ApplyGodotRenderPriority(material, priority);
        return material;
    }

    // ~10 s at 60 Hz. a local decode lands in a few frames, a peer transfer can take longer, and waiting costs
    // nothing next to the object never showing
    private const int MeshWaitFrameLimit = 600;

    private const int MaxPushAttempts = 3;
    private int _pushAttempts;

    // keeps one MeshProvider loaded for this renderer. swapped on a mesh change, dropped with the hook
    private sealed class ProviderPin : Lumora.Core.Assets.IAssetRef
    {
        private Lumora.Core.Assets.IAssetProvider _target = null!;

        public Lumora.Core.Assets.IAssetProvider Target
        {
            get => _target;
            set => _target = value;
        }

        // the renderer only re-reads the provider when dirtied. a provider swapping the asset under the same ref,
        // reload or other load options, has to fire this or the old mesh stays forever -xlinka
        public System.Action? Updated;

        public void AssetUpdated() => Updated?.Invoke();
    }

    private ProviderPin? _providerPin;
    private MeshProvider? _pinnedProvider;

    private void PinProvider(MeshProvider provider)
    {
        if (ReferenceEquals(_pinnedProvider, provider))
            return;

        ReleaseProviderPin();

        _providerPin = new ProviderPin { Target = provider, Updated = OnPinnedAssetUpdated };
        _pinnedProvider = provider;
        provider.ReferenceSet(_providerPin);
    }

    // a loaded asset other than the drawn one, re-read the provider. a release in between leaves the drawn mesh alone
    private void OnPinnedAssetUpdated()
    {
        if (_pinnedProvider?.Asset is not { } asset || ReferenceEquals(asset.Hook, _surfaceSource) || Owner is not { IsDestroyed: false })
            return;
        _meshSourceReplaced = true;
        Owner.MarkChangeDirty();
    }

    private void ReleaseProviderPin()
    {
        if (_providerPin != null && _pinnedProvider is { IsDestroyed: false })
            _pinnedProvider.ReferenceFreed(_providerPin);
        _providerPin = null;
        _pinnedProvider = null;
    }

    // asleep, see DormantDraw. nothing held so the mesh and pictures can go, the instance holding the mesh is what
    // kept it on the card. woken it builds like new and stays hidden till dressed -xlinka
    private void LetGoWhileAsleep()
    {
        if (MeshRenderer == null && _pinnedProvider == null)
            return;
        ReleaseProviderPin();
        WatchMeshSource(null);
        WatchAssetMesh(null);
        _surfaceSource = null;
        CleanupRenderer(destroyingWorld: false);
        TellWearing(false);
        _dressed = false;
        _dressWaitFrom = 0;
        _materialsApplied = false;
        _meshWaitFrames = 0;
        _meshWaitGaveUp = false;
        _pushAttempts = 0;
        BatchedBy?.RendererChanged();
    }

    // 2 s at 60 Hz
    private const int MissingGraceApplies = 120;
    private int _meshWaitFrames;
    private bool _meshWaitGaveUp;

    private bool _reported;

    private void ReportOnce()
    {
        if (_reported || !LumoraLogger.EnableDebug)
            return;

        if (meshInstance == null || !GodotObject.IsInstanceValid(meshInstance) || meshInstance.Mesh == null)
            return;

        _reported = true;

        // skip canvas chunks, they always match every case below, empty and off while filling, spare material entries
        // otherwise every graph card logs one, a few hundred bloody lines a world -xlinka
        if (Owner.Mesh.Target is Helio.UI.LocalMeshSource)
            return;

        var aabb = meshInstance.GetAabb();
        int surfaces = meshInstance.Mesh.GetSurfaceCount();

        int filled = 0;
        for (int i = 0; i < Owner.Materials.Count; i++)
        {
            if (Owner.Materials.GetElement(i)?.Target != null)
                filled++;
        }

        string report = ($"MeshRendererHook '{Owner.Slot?.SlotName.Value}': {surfaces} surface(s) | "
                       + $"visible={meshInstance.Visible} enabled={Owner.Enabled} "
                       + $"materials={filled}/{Owner.Materials.Count} "
                       + $"aabb=({aabb.Size.X:F2},{aabb.Size.Y:F2},{aabb.Size.Z:F2}) "
                       + $"at ({aabb.Position.X:F2},{aabb.Position.Y:F2},{aabb.Position.Z:F2}) | "
                       + $"node=({meshInstance.GlobalPosition.X:F2},{meshInstance.GlobalPosition.Y:F2},{meshInstance.GlobalPosition.Z:F2}) "
                       + $"scale=({meshInstance.Scale.X:F3},{meshInstance.Scale.Y:F3},{meshInstance.Scale.Z:F3}) "
                       + $"layers={meshInstance.Layers} "
                       // slot global position, so a node out of place shows as the two disagreeing
                       + $"slot=({Owner.Slot?.GlobalPosition.x ?? 0f:F2},{Owner.Slot?.GlobalPosition.y ?? 0f:F2},{Owner.Slot?.GlobalPosition.z ?? 0f:F2}) "
                       + $"slotActive={Owner.Slot?.IsActive}");
        LumoraLogger.Debug(report);
    }

    private const double DressWaitSeconds = 4.0;
    private long _dressWaitFrom;
    private bool _dressed;
    private bool _materialsApplied;

    private void ApplyVisible()
    {
        bool enabled = Owner.Enabled && HasAnyMaterial() && !Owner.IsLocallyHidden;
        // not for panels, their chunks show at once. one waiting on a web image keeps its loading skin
        if (enabled && !_dressed && meshInstance != null && Owner.Mesh.Target is Helio.UI.LocalMeshSource)
            _dressed = true;
        if (enabled && !_dressed && meshInstance != null)
        {
            if (meshInstance.Mesh is not { } shown || shown.GetSurfaceCount() == 0)
                enabled = false;
            else
            {
                long now = System.Diagnostics.Stopwatch.GetTimestamp();
                if (_dressWaitFrom == 0)
                    _dressWaitFrom = now;
                if ((_materialsApplied && !_surfaceOnSkin) || now - _dressWaitFrom > DressWaitSeconds * System.Diagnostics.Stopwatch.Frequency)
                    _dressed = true;
                else
                    enabled = false;
            }
        }
        if (meshInstance != null && meshInstance.Visible != enabled)
            meshInstance.Visible = enabled;
    }

    private bool HasAnyMaterial()
    {
        for (int i = 0; i < Owner.Materials.Count; i++)
        {
            if (Owner.Materials.GetElement(i) is { } reference
                && (reference.Target != null || !reference.Value.IsNull))
                return true;
        }
        return false;
    }

    private MaterialAsset GetMaterialAsset(int index)
    {
        if (Owner.Materials.Count == 0)
        {
            return null!;
        }

        int materialIndex = System.Math.Min(index, Owner.Materials.Count - 1);
        return Owner.Materials.GetElement(materialIndex).Asset;
    }

    private MaterialPropertyBlockAsset GetPropertyBlockAsset(int index)
    {
        if (Owner.SurfaceOverrides.Count == 0 || index >= Owner.SurfaceOverrides.Count)
        {
            return null!;
        }

        return Owner.SurfaceOverrides.GetElement(index).Asset;
    }

    private int GetSurfaceCount()
    {
        return meshInstance?.Mesh?.GetSurfaceCount() ?? 0;
    }

    private static bool AnyChanged<A>(SyncAssetList<A> list) where A : Asset
    {
        bool changed = false;
        foreach (var assetRef in list)
        {
            changed |= assetRef.GetWasChangedAndClear();
        }

        return changed;
    }

    private static bool AnyChanged(SyncIntList list)
    {
        bool changed = false;
        foreach (var field in list)
        {
            changed |= field.GetWasChangedAndClear();
        }

        return changed;
    }

    private void CleanupRenderer(bool destroyingWorld)
    {
        TextureStreaming.Unwear(this);
        WatchSlot(false);
        WatchTransparencySortRoot(null);
        TransparencySortGroups.Forget(meshInstance);
        _hasTransparencySortGroup = false;
        // per-surface instances are siblings of the instance under the slots node so free them one by one -xlinka
        if (!destroyingWorld)
        {
            foreach (var surface in _perSurfaceInstances)
            {
                if (GodotObject.IsInstanceValid(surface))
                    surface.QueueFree();
            }
        }
        _perSurfaceInstances.Clear();
        _appliedMaterials.Clear();
        _meshHeld = false;
        _rangeApplied = false;
        _hasPlaced = false;
        _occludable = true;
        DirectPoses.InstancesFreed++;
        if (!destroyingWorld && MeshRenderer != null && GodotObject.IsInstanceValid(MeshRenderer))
        {
            ((Node)MeshRenderer).QueueFree();
        }
        // if the mesh is set again the renderer builds a fresh instance, never the freed one
        meshInstance = null!;
        MeshRenderer = default!;
        OnCleanupRenderer();
    }

    private MeshHook? _meshSource;
    private bool _meshSourceReplaced;

    private void WatchMeshSource(MeshHook? source)
    {
        if (ReferenceEquals(_meshSource, source))
            return;
        if (_meshSource != null)
        {
            _meshSource.MeshReplaced -= OnMeshSourceReplaced;
            _meshSource.SurfacesRebuilt -= OnMeshSourceRebuilt;
        }
        _meshSource = source;
        if (source != null)
        {
            source.MeshReplaced += OnMeshSourceReplaced;
            source.SurfacesRebuilt += OnMeshSourceRebuilt;
        }
    }

    private MeshAssetHook? _watchedAssetMesh;

    private void WatchAssetMesh(MeshAssetHook? source)
    {
        if (ReferenceEquals(_watchedAssetMesh, source))
            return;
        if (_watchedAssetMesh != null)
            _watchedAssetMesh.SurfacesRebuilt -= OnAssetMeshRebuilt;
        _watchedAssetMesh = source;
        if (source != null)
            source.SurfacesRebuilt += OnAssetMeshRebuilt;
    }

    private void OnAssetMeshRebuilt()
    {
        var instance = meshInstance;
        if (instance != null && GodotObject.IsInstanceValid(instance) && instance.Mesh is { } shown
            && ReferenceEquals(shown, _watchedAssetMesh?.GodotMesh))
            RestoreSurfaceMaterials(instance, shown);
        // may have more surfaces than the last apply saw
        if (Owner is { IsDestroyed: false })
        {
            Owner.SurfaceAssignmentsChanged = true;
            Owner.MarkChangeDirty();
        }
    }

    private void OnMeshSourceReplaced()
    {
        _meshSourceReplaced = true;
        if (Owner is { IsDestroyed: false })
            Owner.MarkChangeDirty();
    }

    // last per-surface materials from ApplyMaterials, overlay copies included
    private readonly System.Collections.Generic.List<Material?> _appliedMaterials = new();

    // in-place rebuild strips the material off every surface after the first, cheers godot, reapply before this frame draws -xlinka
    private void OnMeshSourceRebuilt()
    {
        var instance = meshInstance;
        if (instance == null || !GodotObject.IsInstanceValid(instance) || instance.Mesh is not { } shown
            || !ReferenceEquals(shown, _meshSource?.GodotMesh))
            return;
        RestoreSurfaceMaterials(instance, shown);
    }

    private void RestoreSurfaceMaterials(MeshInstance3D instance, Mesh shown)
    {
        int count = System.Math.Min(shown.GetSurfaceCount(), _appliedMaterials.Count);
        bool restored = false;
        for (int i = 0; i < count; i++)
        {
            var material = _appliedMaterials[i];
            if (material == null)
                continue;
            // freed since applied because the provider reloaded it, the next apply has the live one
            if (!GodotObject.IsInstanceValid(material))
            {
                _appliedMaterials[i] = null;
                if (Owner is { IsDestroyed: false })
                {
                    Owner.SurfaceAssignmentsChanged = true;
                    Owner.MarkChangeDirty();
                }
                continue;
            }
            if (ReferenceEquals(instance.GetSurfaceOverrideMaterial(i), material))
                continue;
            instance.SetSurfaceOverrideMaterial(i, material);
            restored = true;
        }
        // instance uniforms are filed against the instance's material
        if (restored)
        {
            _instanceParamsStale = true;
            ApplyInstanceParams();
        }
    }

    public override void Destroy(bool destroyingWorld)
    {
        BatchedBy?.RendererChanged();
        BatchedBy = null;
        WatchMeshSource(null);
        WatchAssetMesh(null);
        // world teardown frees everything anyway, touching providers then risks hitting something already gone
        if (!destroyingWorld)
            ReleaseProviderPin();
        CleanupRenderer(destroyingWorld);
        meshInstance = null!;
        MeshRenderer = default!;
        base.Destroy(destroyingWorld);
    }

    protected virtual bool IsMeshAssetAvailable()
    {
        return Owner.Mesh.Target != null;
    }

    // matters for any mesh whose shader moves vertices far from the authored geometry, godot culls on the mesh AABB
    // so a bubble field just fucks off once its origin leaves the frustum. a zero Aabb clears the override -xlinka
    private void ApplyBoundsOverride()
    {
        if (meshInstance == null) return;

        var aabb = new Aabb();
        if (Owner.Mesh.Target is LumoraMeshes.ProceduralMesh proceduralMesh && proceduralMesh.UseCustomBounds.Value)
        {
            var box = proceduralMesh.CustomBounds.Value;
            var min = box.Min;
            var size = box.Max - box.Min;
            aabb = new Aabb(new Vector3(min.x, min.y, min.z), new Vector3(size.x, size.y, size.z));
        }

        _customBounds = aabb;
        if (meshInstance.CustomAabb != aabb)
            meshInstance.CustomAabb = aabb;
    }

    protected virtual Mesh GetGodotMeshFromAsset()
    {
        var meshComponent = Owner.Mesh.Target;
        if (meshComponent == null) return null!;

        if (meshComponent is LumoraMeshes.ProceduralMesh proceduralMesh)
        {
            if (proceduralMesh.Hook is MeshHook meshHook)
            {
                WatchMeshSource(meshHook);
                if (meshHook.GodotMesh != null)
                    return meshHook.GodotMesh;
            }
            LumoraLogger.Debug("MeshRendererHookBase: ProceduralMesh hook not ready");
            return null!;
        }

        if (meshComponent is MeshProvider meshProvider)
        {
            // OnUrlChanged only loads if AssetReferenceCount > 0 and MeshRenderer's plain SyncRef refcounts nothing,
            // so pin here
            // no AssetRef member, a new sync member would change the saved shape of every world on disk -xlinka
            PinProvider(meshProvider);

            if (meshProvider.Asset?.Hook is MeshAssetHook meshAssetHook)
            {
                // SetMeshData drops the upload if Hook is null and never retries, annoying as shit - xlinka
                // only a few retries and space them out or we queue the same main-thread upload over and over - xlinka
                if (!meshAssetHook.IsValid && meshProvider.Asset.MeshData != null && _pushAttempts < MaxPushAttempts)
                {
                    _pushAttempts++;
                    meshAssetHook.UploadMesh(meshProvider.Asset.MeshData);
                }

                if (meshAssetHook.IsValid)
                {
                    _surfaceSource = meshAssetHook;
                    WatchAssetMesh(meshAssetHook);
                    return meshAssetHook.GodotMesh;
                }
            }
            // asset still decoding/uploading, ArrayMesh builds deferred on the main thread, not an error. the
            // renderer re-applies when it finishes
            LumoraLogger.Debug("MeshRendererHookBase: MeshProvider mesh asset/hook not ready yet");
            return null!;
        }

        LumoraLogger.Warn($"MeshRendererHookBase: Unsupported mesh component type {meshComponent.GetType().Name}");
        return null!;
    }

    protected virtual void ApplySortingOrder(int sortingOrder)
    {
        ApplyRenderQueue();
    }

    protected virtual void ApplyRenderQueue()
    {
        if (meshInstance == null)
        {
            return;
        }

        _sortRadius = 0f;
        if (Owner.HasOverlayOrder)
        {
            meshInstance.SortingOffset = Owner.OverlayOrder;
            return;
        }

        // Owner.Material ADDS an entry on an empty list so read the list. on an unlinked renderer an empty material
        // lands first and every material shifts one surface late, first surface in godots plain white. nasty -xlinka
        var materialQueue = Owner.Materials.Count > 0 ? Owner.Materials.GetElement(0).Asset?.RenderQueue ?? -1 : -1;
        // queues already set material priority, treating 3000 as metres breaks world transparency - xlinka
        float offset = TransparencySortGroups.SortingOffset(materialQueue, Owner.SortingOrder.Value,
            TransparencySortGroups.Available);
        // Nested orbs can share a centre. Sort by the near surface unless the author supplied an order.
        if (Owner.SortingOrder.Value == 0 && materialQueue < 4000 && !Owner.PerSurfaceOrdering)
        {
            _sortRadius = Owner.Mesh.Target switch
            {
                LumoraMeshes.SphereMesh sphere => sphere.Radius.Value,
                LumoraMeshes.IcoSphereMesh ico => ico.Radius.Value,
                _ => 0f,
            };
            if (_sortRadius > 0f)
            {
                _sortScale = _hasPlaced ? LargestScale(_placed.Basis) : 1f;
                offset += _sortRadius * _sortScale;
            }
        }
        meshInstance.SortingOffset = offset;
    }

    protected virtual void ApplyShadowCastMode(ShadowCastMode shadowCastMode)
    {
        if (meshInstance != null)
        {
            switch (shadowCastMode)
            {
                case ShadowCastMode.Off:
                    meshInstance.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                    break;
                case ShadowCastMode.On:
                    // On casts with the materials own culling, Culling None already casts from both faces
                    // DoubleSided only for a back-culled surface that should also cast from its back -xlinka
                    meshInstance.CastShadow = GeometryInstance3D.ShadowCastingSetting.On;
                    break;
                case ShadowCastMode.ShadowsOnly:
                    meshInstance.CastShadow = GeometryInstance3D.ShadowCastingSetting.ShadowsOnly;
                    break;
                case ShadowCastMode.TwoSided:
                    meshInstance.CastShadow = GeometryInstance3D.ShadowCastingSetting.DoubleSided;
                    break;
            }
        }
    }

}
