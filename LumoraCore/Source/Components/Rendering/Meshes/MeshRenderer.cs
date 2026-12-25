// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering")]
public class MeshRenderer : ImplementableComponent
{
    public const int NoSurfaceRenderPriority = int.MinValue;

    public readonly SyncRef<Component> Mesh;

    public readonly SyncAssetList<MaterialAsset> Materials;
    [OldName("MaterialPropertyBlocks")]
    public readonly SyncAssetList<MaterialPropertyBlockAsset> SurfaceOverrides;
    public readonly SyncIntList SurfaceRenderPriorities;

    public readonly Sync<ShadowCastMode> ShadowCastMode;

    // lower values render first
    public readonly Sync<int> SortingOrder;

    // each surface is its own MeshInstance3D ordered by SortingOffset, gets round godots piss poor 256-level
    // render_priority cap -xlinka
    public bool PerSurfaceOrdering { get; set; }

    private Slot? _transparencySortRoot;
    public Slot? TransparencySortRoot
    {
        get => _transparencySortRoot;
        set
        {
            if (ReferenceEquals(_transparencySortRoot, value))
                return;
            _transparencySortRoot = value;
            RunApplyChanges();
        }
    }

    // metres the group root may move from the spot last sent to the renderer before this renderer sends it again,
    // 0 = every move. for groups that move every frame and sit well apart, like nameplates
    public float TransparencySortSlack { get; set; }

    // the group draws before every see-through thing of the same priority, see Canvas.SortsFirst
    private bool _transparencySortFirst;
    public bool TransparencySortFirst
    {
        get => _transparencySortFirst;
        set
        {
            if (_transparencySortFirst == value)
                return;
            _transparencySortFirst = value;
            RunApplyChanges();
        }
    }

    // surface key in that mode = SortingOrder * stride + index
    public const float PerSurfaceSortStride = 1024f;

    // per-surface mode, replaces surface 0s key so it can draw ahead of earlier renderers
    // a windows backing goes down before anything of any window. null = usual key
    public float? LeadSurfaceSortingOffset { get; set; }

    // meshs OWN LOCAL UNITS, on a slot scaled to 0.001 a margin of 1 buys one millimetre of world
    // for vertex shader displacement, the instance AABB comes from undisplaced verts so godot culls too bloody early -xlinka
    public float ExtraCullMargin { get; set; }

    // metres, 0 = any distance. shares the Godot visibility range with LodGroup and the hook keeps the tighter -xlinka
    public float MaxViewDistance { get; set; }
    public float ViewDistanceFadeMargin { get; set; }

    // render layers replacing the inherited ones, 0 for none. set by a view material override, one look for some
    // views and another for the rest
    // never replicated, every peer works out its own views -xlinka
    public int ViewLayers { get; private set; }

    public void SetViewLayers(int layers)
    {
        if (ViewLayers == layers)
            return;
        ViewLayers = layers;
        RunApplyChanges();
    }

    // absolute sorting offset, replaces RenderQueue + SortingOrder. materials get duplicated into the transparent
    // pass since an opaque-pass mesh draws before every transparent surface whatever its offset
    // OverlayDepthTest off also drops the depth write so a skeleton hand draws bones through joints. never replicated -xlinka
    public const int NoOverlayOrder = int.MinValue;
    public int OverlayOrder { get; private set; } = NoOverlayOrder;
    public bool OverlayDepthTest { get; private set; } = true;
    public bool OverlayOrderChanged { get; set; }
    public bool HasOverlayOrder => OverlayOrder != NoOverlayOrder;

    public void SetOverlayOrder(int order, bool depthTest = true)
    {
        if (OverlayOrder == order && OverlayDepthTest == depthTest)
            return;
        OverlayOrder = order;
        OverlayDepthTest = depthTest;
        OverlayOrderChanged = true;
        RunApplyChanges();
    }

    public void ClearOverlayOrder()
    {
        if (OverlayOrder == NoOverlayOrder)
            return;
        OverlayOrder = NoOverlayOrder;
        OverlayDepthTest = true;
        OverlayOrderChanged = true;
        RunApplyChanges();
    }

    private Component? _locallyHiddenMesh;

    public bool IsLocallyHidden => _locallyHiddenMesh != null && ReferenceEquals(Mesh.Target, _locallyHiddenMesh);

    public void SetLocallyHiddenMesh(Component? mesh)
    {
        if (ReferenceEquals(_locallyHiddenMesh, mesh))
            return;
        _locallyHiddenMesh = mesh;
        RunApplyChanges();
    }

    // read as `instance uniform vec4 instance_params`, a shader without it gets nothing. never replicated -xlinka
    public float4 InstanceParams { get; private set; }
    public bool HasInstanceParams { get; private set; }
    public bool InstanceParamsChanged { get; set; }

    public void SetInstanceParams(in float4 value)
    {
        if (HasInstanceParams && InstanceParams == value)
            return;
        InstanceParams = value;
        HasInstanceParams = true;
        InstanceParamsChanged = true;
        RunApplyChanges();
    }

    // every surface drawn in the away look on this machine, the Materials list underneath never changes
    // never replicated or saved, see AwayLook -xlinka
    public bool LocalAway { get; private set; }

    public void SetLocalAway(bool away)
    {
        if (LocalAway == away)
            return;
        LocalAway = away;
        MaterialsChanged = true;
        RunApplyChanges();
    }

    public bool MaterialsChanged { get; set; }
    public bool SurfaceOverridesChanged { get; set; }
    public bool SurfaceRenderPrioritiesChanged { get; set; }
    public bool SurfaceAssignmentsChanged { get; set; }

    // mesh DATA changes like ClearSurfaces + re-add never hit the SyncRef WasChanged path, so anything rebuilding the
    // ArrayMesh in place has to call this or surface override materials go stale. piss easy to forget -xlinka
    public void FlagSurfacesDirty()
    {
        SurfaceAssignmentsChanged = true;
        RunApplyChanges();
    }

    public void EnsureExactSurfaceRenderPriorityCount(int count)
    {
        if (SurfaceRenderPriorities.EnsureExactCount(count, NoSurfaceRenderPriority))
        {
            SurfaceRenderPrioritiesChanged = true;
        }
    }

    public void SetSurfaceRenderPriority(int index, int priority)
    {
        if (SurfaceRenderPriorities.GetValue(index, NoSurfaceRenderPriority) == priority)
        {
            return;
        }

        SurfaceRenderPriorities.SetValue(index, priority);
        SurfaceRenderPrioritiesChanged = true;
    }

    public int GetSurfaceRenderPriority(int index)
    {
        return SurfaceRenderPriorities.GetValue(index, NoSurfaceRenderPriority);
    }

    public AssetRef<MaterialAsset> Material
    {
        get
        {
            if (Materials.Count == 0)
            {
                return Materials.Add();
            }

            return Materials.GetElement(0);
        }
    }

    private readonly LoadingSurfaceLatch _loadingSurfaces = new();

    public bool IsSurfaceLoading(int surfaceIndex)
    {
        int index = SurfaceMaterialIndex(surfaceIndex);
        if (index < 0)
            return false;
        var reference = Materials.GetElement(index);
        return (!reference.Value.IsNull && reference.Target == null)
            || _loadingSurfaces.IsLoading(index, reference.Target);
    }

    public IAssetProvider<MaterialAsset>? SurfaceMaterialProvider(int surfaceIndex)
    {
        int index = SurfaceMaterialIndex(surfaceIndex);
        return index < 0 ? null : Materials.GetElement(index).Target;
    }

    // surfaces past the end of the list use the last material, same as the hook
    private int SurfaceMaterialIndex(int surfaceIndex)
    {
        int count = Materials.Count;
        if (count == 0 || surfaceIndex < 0)
            return -1;
        return surfaceIndex < count ? surfaceIndex : count - 1;
    }

    public MeshRenderer()
    {
        Mesh = new SyncRef<Component>(this);
        Materials = new SyncAssetList<MaterialAsset>(this);
        SurfaceOverrides = new SyncAssetList<MaterialPropertyBlockAsset>(this);
        SurfaceRenderPriorities = new SyncIntList(this);
        ShadowCastMode = new Sync<ShadowCastMode>(this, Components.ShadowCastMode.On);
        SortingOrder = new Sync<int>(this, 0);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        Materials.OnChanged += OnMaterialsChanged;
        SurfaceOverrides.OnChanged += OnSurfaceOverridesChanged;
        SurfaceRenderPriorities.OnChanged += OnSurfaceRenderPrioritiesChanged;
        // plain SyncRef<Component> doesnt re-fire on resolve, thanks for nothing, and a joiners provider can decode
        // after this -xlinka
        Mesh.OnObjectAvailable += OnMeshRefResolved;
        Mesh.OnTargetChange += OnMeshRefResolved;
        // panel chunks stay awake, a reopened panel with blank icons looks broken and theyre tiny anyway
        _dormancy = new DormantDraw(this, ApplyDormant, () => Mesh.Target is Helio.UI.LocalMeshSource);
    }

    public override void OnStart()
    {
        base.OnStart();
        _dormancy.Start();
    }

    public override void OnEnabled()
    {
        base.OnEnabled();
        _dormancy?.Look();
    }

    public override void OnDisabled()
    {
        base.OnDisabled();
        _dormancy?.Look();
    }

    // out of sight a while and holding nothing, see DormantDraw. this machine only
    private DormantDraw _dormancy = null!;

    public bool Dormant => _dormancy?.Dormant ?? false;

    private void ApplyDormant(bool dormant)
    {
        DormantDraw.Mark(Materials, dormant);
        DormantDraw.Mark(SurfaceOverrides, dormant);
        // woken surfaces count as loading again so the hook keeps them hidden till their pictures are back
        if (dormant)
            _loadingSurfaces.Reset();
        RunApplyChanges();
    }

    private void OnMeshRefResolved(SyncRef<Component> reference)
    {
        FlagSurfacesDirty();
    }

    // SyncList doesnt forward element events so a material finishing its load only turns up here
    // queue the apply from here, the flag alone leaves the surface stuck on its loading placeholder -xlinka
    private void OnMaterialsChanged(SyncAssetList<MaterialAsset> list)
    {
        // an entry added or repointed while asleep is a live reference till its marked
        if (Dormant)
            DormantDraw.Mark(list, true);
        MaterialsChanged = true;
        RunApplyChanges();
    }

    private void OnSurfaceOverridesChanged(SyncAssetList<MaterialPropertyBlockAsset> list)
    {
        if (Dormant)
            DormantDraw.Mark(list, true);
        SurfaceOverridesChanged = true;
        RunApplyChanges();
    }

    private void OnSurfaceRenderPrioritiesChanged(SyncIntList list)
    {
        SurfaceRenderPrioritiesChanged = true;
        RunApplyChanges();
    }

    public override void OnDestroy()
    {
        _dormancy?.Stop();
        Materials.OnChanged -= OnMaterialsChanged;
        SurfaceOverrides.OnChanged -= OnSurfaceOverridesChanged;
        SurfaceRenderPriorities.OnChanged -= OnSurfaceRenderPrioritiesChanged;
        base.OnDestroy();
    }

    // convex hull collider of the drawn mesh on this slot, so it can be stood on, thrown or carried
    // an existing one for the same mesh is left alone
    [SyncMethod]
    public void AddConvexHullCollider()
    {
        if (Lumora.Core.Components.Meshes.ConvexHullPointSource.Resolve(this) is { } mesh)
            ConvexHullCollider.Ensure(Slot, mesh);
    }

    // several convex hull colliders picked in a dialog, for shapes one hull would fill in
    [SyncMethod]
    [InspectorOnly]
    public void SplitIntoConvexHulls()
    {
        if (Lumora.Core.Components.Meshes.ConvexHullPointSource.Resolve(this) != null)
            ConvexSplitDialog.Open(this);
    }
}
