// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Phos;
using Lumora.Godot.Extensions;
using Lumora.Godot.Helpers;
using System.Collections.Generic;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

[ImplementableHook(typeof(SkinnedMeshRenderer))]
public partial class SkinnedMeshHook : ComponentHook<SkinnedMeshRenderer>, ILodRangeTarget
{
    private LodVisibilityRange _lodRange = LodVisibilityRange.Unbounded;

    private LodVisibilityRange _drawRange = LodVisibilityRange.Unbounded;
    private float _appliedDrawDistance;

    public void SetLodVisibilityRange(in LodVisibilityRange range)
    {
        if (_lodRange.Equals(range))
            return;
        _lodRange = range;
        ApplyRanges();
    }

    private LodVisibilityRange VisibleRange => LodVisibilityRange.Tightest(_lodRange, _drawRange);

    private void ApplyRanges()
    {
        var range = VisibleRange;
        range.ApplyTo(_meshInstance);
        if (_twin != null && _twin.Alive)
        {
            range.ApplyTo(_twin.Instance);
            range.ApplyTo(_twin.Shadow);
        }
    }

    private MeshInstance3D _meshInstance = null!;

    // for AvatarPictures. null while not built and bound, or not meant to be drawn
    internal MeshInstance3D? PictureSource
        => MeshInstanceAlive && _meshApplied && Owner.Enabled && (Owner.Slot?.IsActive ?? false) && !Owner.LocallyHiddenWhole
            && _meshInstance.Mesh != null ? _meshInstance : null;

    // mesh instance and skeleton are godot nodes that can be freed under us, teardown or SkeletonHook rebuild, and a
    // null check does NOT catch a freed one, great
    // every entry point revalidates, never trust the cached pointer -xlinka
    private bool MeshInstanceAlive => _meshInstance != null && GodotObject.IsInstanceValid(_meshInstance);
    private bool SkeletonAlive => _skeleton != null && GodotObject.IsInstanceValid(_skeleton) && !_skeleton.IsQueuedForDeletion();
    private ArrayMesh _arrayMesh = null!;

    // surface -> submesh for _arrayMesh. an empty submesh makes no surface so the numbering diverges from there,
    // materials go by submesh. null = one to one
    private int[]? _surfaceSubmeshes;
    // submeshes in the mesh asset, slots past them redraw the last one as extra passes
    private int _submeshTotal;
    private readonly ExtraPassChain _extraPasses = new();
    private bool _extraWorn;
    private Material? _extraOverlay;

    // RenderingServer refuses surface 257 and up, MAX_MESH_SURFACES, one engine error per rejected surface
    private const int MaxGodotMeshSurfaces = 256;
    private SkeletonHook _skeletonHook = null!;
    private Skeleton3D _skeleton = null!;
    private bool _meshApplied;
    private bool _skeletonBound;
    private int _lastBindAttemptBoneCount = -1;
    // a mesh with bones that no skeleton takes says so once, see TellUnbound -xlinka
    private long _unboundSinceMs = -1;
    private bool _toldUnbound;
    private const long TellUnboundAfterMs = 10000;
    private bool _realMaterialApplied;
    private bool _appliedSimple;
    private bool _appliedAway;

    // woken from DormantDraw it stays hidden till its real materials are on or WakeHideMs runs out, an outfit
    // toggled back on shows whole a moment later instead of flashing the loading skin -xlinka
    private const long WakeHideMs = 4000;
    private bool _slept;
    private long _wokeAt;

    private bool HiddenAfterWake()
    {
        if (_wokeAt == 0)
            return false;
        if ((_meshApplied && _realMaterialApplied) || System.Environment.TickCount64 - _wokeAt > WakeHideMs)
        {
            _wokeAt = 0;
            return false;
        }
        return true;
    }

    // once ApplyMaterial dresses it the placeholder requeue stops so nothing comes back to show it, ask for that pass here
    private void ShowAfterWake()
    {
        if (_wokeAt == 0 || Owner is not { IsDestroyed: false } owner)
            return;
        if (owner.World is { } world)
            world.RunSynchronously(() =>
            {
                if (!owner.IsDestroyed)
                    owner.MarkChangeDirty();
            });
        else
            owner.MarkChangeDirty();
    }

    private GeometryInstance3D.ShadowCastingSetting _appliedShadow = GeometryInstance3D.ShadowCastingSetting.On;

    // worker build in flight so we dont double-dispatch, plus the last applied asset and vertex count so a lingering
    // dirty flag cant loop rebuilds forever -xlinka
    private bool _meshBuildInFlight;
    private MeshDataAsset _appliedAsset = null!;
    private int _appliedMeshVcount = -1;
    private int _appliedInfluences = 4;
    private int _appliedHideVersion;
    private bool[]? _appliedHidden;

    // same hidden triangles as the last build, even if the set was passed in again since
    private static bool SameHidden(bool[]? a, bool[]? b)
    {
        if (ReferenceEquals(a, b))
            return true;
        if (a == null || b == null || a.Length != b.Length)
            return false;
        return System.MemoryExtensions.SequenceEqual<bool>(a, b);
    }

    // mesh bone index -> Godot skeleton bone index
    private Dictionary<int, int> _boneIndexMap = new Dictionary<int, int>();

    // EYE-VIEW TWIN
    // only for the local users worn avatar, the override hook never registers for other avatars -xlinka
    private readonly List<LocalViewOverride> _eyeCollapses = new List<LocalViewOverride>();
    private EyeViewTwin? _twin;
    // rebuild swaps _arrayMesh before the twin re-mirrors, writes against the old mesh = an index error per surface
    // cached so per-frame paths need no read
    private ArrayMesh? _twinMesh;
    private uint _realLayersBeforeTwin;
    private bool _realLayersSwapped;
    // the real instance was already off the eyes when the twin came, the head hide moved it and gives it back itself
    private bool _realLayersOwnedElsewhere;

    // which renderer an instance draws, real or twin. the head hide goes by the rig, never by where the instance sits
    // main thread only -xlinka
    private static readonly Dictionary<ulong, SkinnedMeshHook> _drawnBy = new();
    private ulong _meshInstanceId;
    private ulong _twinInstanceId;

    internal static SkinnedMeshRenderer? RendererDrawnBy(Node node)
        => node != null && _drawnBy.TryGetValue(node.GetInstanceId(), out var hook) && hook.Owner is { IsDestroyed: false } owner
            ? owner : null;

    internal static bool IsEyeTwin(Node node)
        => _drawnBy.TryGetValue(node.GetInstanceId(), out var hook) && hook._twin?.Instance == node;

    // When binding moves the real mesh out of the head slot, the twin still owns its layer.
    internal static void RestoreAfterHide(VisualInstance3D node, uint layers)
    {
        if (_drawnBy.TryGetValue(node.GetInstanceId(), out var hook) && hook._meshInstance == node && hook._realLayersSwapped)
        {
            hook._realLayersBeforeTwin = layers;
            hook._realLayersOwnedElsewhere = false;
            return;
        }
        node.Layers = layers;
    }

    public override void Initialize()
    {
        base.Initialize();

        _meshInstance = new MeshInstance3D();
        _meshInstance.Name = "SkinnedMeshInstance";
        _meshInstanceId = _meshInstance.GetInstanceId();
        _drawnBy[_meshInstanceId] = this;

        // under the slot node first, TryBindToSkeleton reparents it under the Skeleton3D once that exists
        attachedNode.AddChild(_meshInstance);
        LumoraLogger.Debug($"SkinnedMeshHook: Initialized and added mesh to '{Owner.Slot.SlotName.Value}'");

        TryBindToSkeleton();

        if (Owner.Vertices.Count > 0 || Owner.MeshAsset.Target != null)
        {
            ApplyMesh();
        }
    }

    public override void ApplyChanges()
    {
        if (!MeshInstanceAlive)
            return;

        // only retry on a changed bone list, a never-mapping renderer would rebuild its mesh on every bloody
        // blendshape weight -xlinka
        bool zeroMapRetry = _skeletonBound && _boneIndexMap.Count == 0 && Owner.BoneNames.Count > 0
            && Owner.BoneNames.Count != _lastBindAttemptBoneCount;

        // the skeleton ref can change during streamed arrival. refresh bindings on its ready signal too, a bone table
        // rebuild keeps the node but can change every bone index
        bool skeletonStale = _skeletonBound && !SkeletonAlive;
        bool skeletonChanged = Owner.SkeletonChanged;
        Owner.SkeletonChanged = false;
        if (skeletonStale || skeletonChanged)
        {
            DestroyEyeViewTwin(logIt: false);
            _skeletonBound = false;
            _skeleton = null!;
            _skeletonHook = null!;
            _boneIndexMap.Clear();
            Owner.HookBindingComplete = false;
        }

        if (!_skeletonBound || zeroMapRetry)
        {
            TryBindToSkeleton();
        }

        // a parked or dormant avatar lets go of its mesh lease and the provider drops its file too, it rebuilds once
        // neither applies - xlinka
        bool asleep = Owner.Dormant;
        if (Owner.LocalParked || asleep)
        {
            _meshInstance.Visible = false;
            DestroyEyeViewTwin(logIt: false);
            if (_arrayMesh != null && _meshApplied)
            {
                _meshInstance.Mesh = null;
                LetGoOfMesh(_arrayMesh, _meshLease);
                _meshLease = null;
                _arrayMesh = null!;
                TellGpuMesh(null, 0, 0);
                _appliedAsset = null!;
                _meshApplied = false;
                _appliedBake = null;
                _wantedBake = null;
                _shapeMap = null;
            }
            if (asleep)
            {
                _slept = true;
                _realMaterialApplied = false;
            }
            return;
        }
        if (_slept)
        {
            _slept = false;
            _wokeAt = System.Environment.TickCount64;
        }

        // consume the flag here. left set, shouldApplyMesh is true on EVERY pass and anything dirtying this hook
        // regularly means a full mesh rebuild every fucking frame -xlinka
        bool shouldApplyMesh = Owner.MeshDataChanged || !_meshApplied || HoldsNewAsset();
        Owner.MeshDataChanged = false;
        if (shouldApplyMesh && (Owner.Vertices.Count > 0 || Owner.MeshAsset.Target != null))
        {
            ApplyMesh();
        }

        if (GodotObject.IsInstanceValid(_meshInstance))
        {
            // TryBindToSkeleton reparents this mesh under the Skeleton3D outside the slots Node3D so the slots
            // visibility cascade misses it, slot active gets checked here -xlinka
            bool visible = Owner.Enabled && (Owner.Slot?.IsActive ?? false) && !Owner.LocallyHiddenWhole && !HiddenAfterWake();
            _meshInstance.Visible = visible;
            ApplyCullBox();

            // push the renderers cast setting to the instance or every skinned mesh casts regardless and avatar
            // shadows off saves fuck all
            // the twin never casts, its shadow copy casts for the wearers eyes and the real instance for every other view -xlinka
            var shadow = Owner.LocalShadowCulled ? GeometryInstance3D.ShadowCastingSetting.Off : ShadowSetting(Owner.ShadowCastMode.Value);
            if (shadow != _appliedShadow)
            {
                _meshInstance.CastShadow = shadow;
                _appliedShadow = shadow;
            }
            if (_twin != null && _twin.Alive)
                _twin.Follow(visible, shadow);

            // hard cut with a few metres of give, a fade would turn every material on the body see-through -xlinka
            float draw = Owner.LocalDrawDistance;
            if (draw != _appliedDrawDistance)
            {
                _appliedDrawDistance = draw;
                _drawRange = draw > 0f ? new LodVisibilityRange(0f, 0f, draw, System.MathF.Max(2f, draw * 0.05f), false) : LodVisibilityRange.Unbounded;
                ApplyRanges();
            }
        }

        // material changed, target reassigned, or keep retrying while the real asset loads so the neutral fallback is
        // replaced as soon as the lit material is valid -xlinka
        bool materialsChanged = Owner.MaterialsChanged;
        Owner.MaterialsChanged = false;
        if (Owner.LocalSimpleShading != _appliedSimple)
        {
            _appliedSimple = Owner.LocalSimpleShading;
            materialsChanged = true;
        }
        if (Owner.LocalAway != _appliedAway)
        {
            _appliedAway = Owner.LocalAway;
            materialsChanged = true;
        }
        if (materialsChanged | Owner.Material.GetWasChangedAndClear())
        {
            _realMaterialApplied = false;
            ApplyMaterial();
        }
        else if (_meshApplied && !_realMaterialApplied)
        {
            ApplyMaterial();
        }

        // Material-list elements do not notify renderers when a texture finishes. Requeue every placeholder path until all surfaces bind their real materials. - xlinka
        RequeueWhilePlaceholderShown();

        if (Owner.BlendWeightsChanged)
        {
            ApplyBlendShapeWeights(incremental: true);
            Owner.BlendWeightsChanged = false;
        }
    }

    private static GeometryInstance3D.ShadowCastingSetting ShadowSetting(ShadowCastMode mode) => mode switch
    {
        ShadowCastMode.Off => GeometryInstance3D.ShadowCastingSetting.Off,
        ShadowCastMode.ShadowsOnly => GeometryInstance3D.ShadowCastingSetting.ShadowsOnly,
        ShadowCastMode.TwoSided => GeometryInstance3D.ShadowCastingSetting.DoubleSided,
        _ => GeometryInstance3D.ShadowCastingSetting.On,
    };

    // Read shape names once per immutable mesh. Once a surface exists, every build path makes their count match the render-server count, whose getter waits behind pending uploads. - xlinka
    private ArrayMesh? _countedMesh;
    private int _countedShapes;
    // the counted meshs normal keeper, see BlendShapeNormalKeeper, -1 for a build without one
    private int _countedKeeper = -1;

    private int ShapeCountOf(ArrayMesh mesh)
    {
        if (!ReferenceEquals(_countedMesh, mesh))
        {
            _countedMesh = mesh;
            _countedShapes = mesh.GetSurfaceCount() > 0 ? mesh.GetBlendShapeCount() : 0;
            _countedKeeper = _countedShapes > 0 && IsKeeper(mesh, _countedShapes - 1) ? _countedShapes - 1 : -1;
        }
        return _countedShapes;
    }

    private static bool IsKeeper(ArrayMesh mesh, int index)
    {
        using var name = mesh.GetBlendShapeName(index);
        return name.ToString() == BlendShapeNormalKeeper.Name;
    }

    // anything swapping the mesh, instance or twin must write the whole set again -xlinka
    private float[] _appliedWeights = System.Array.Empty<float>();
    private ArrayMesh? _weightsMesh;
    private MeshInstance3D? _weightsInstance;
    private MeshInstance3D? _weightsTwin;

    private void ApplyBlendShapeWeights(bool incremental = false)
    {
        if (_meshInstance == null || !GodotObject.IsInstanceValid(_meshInstance) || _arrayMesh == null)
            return;

        // bound by the count blend_weights is sized to, never more. writing past it errors and every error captures a
        // managed backtrace every frame for animated weights, which freezes a GLB avatar import for ~10 s. ffs
        // no surface no weights -xlinka
        int n = ShapeCountOf(_arrayMesh);
        if (n <= 0)
            return;

        int weights = Owner.BlendShapeNames.Count;
        var twin = _twin != null && _twin.Alive && ReferenceEquals(_twinMesh, _arrayMesh) ? _twin.Instance : null;
        // made and freed with the twin, so the twin's full write covers it too
        var twinShadow = twin != null ? _twin!.Shadow : null;
        bool full = !incremental || _appliedWeights.Length != n || !ReferenceEquals(_weightsMesh, _arrayMesh)
            || !ReferenceEquals(_weightsInstance, _meshInstance) || !ReferenceEquals(_weightsTwin, twin) || _followersChanged;
        _followersChanged = false;
        _weightFollowers.RemoveAll(f => !GodotObject.IsInstanceValid(f) || f.IsQueuedForDeletion());
        if (full)
        {
            if (_appliedWeights.Length != n)
                _appliedWeights = new float[n];
            _weightsMesh = _arrayMesh;
            _weightsInstance = _meshInstance;
            _weightsTwin = twin;
        }
        var map = _shapeMap;
        int keeper = _countedKeeper;
        float drawn = 0f;
        for (int i = 0; i < n; i++)
        {
            if (i == keeper)
                continue;
            int shape = map != null && i < map.Length ? map[i] : i;
            float weight = shape < weights ? Owner.GetEffectiveBlendShapeWeight(shape) : 0f;
            // the gpu cant sum infinity and a graph can write one, every vertex and normal on the body would go with it
            if (!float.IsFinite(weight))
                weight = 0f;
            drawn += Drawn(weight);
            if (!full && _appliedWeights[i] == weight)
                continue;
            _appliedWeights[i] = weight;
            Write(i, weight);
        }
        if (keeper >= 0)
        {
            float keep = BlendShapeNormalKeeper.WeightFor(drawn);
            if (full || _appliedWeights[keeper] != keep)
            {
                _appliedWeights[keeper] = keep;
                Write(keeper, keep);
            }
        }
        WatchShapes(weights);

        void Write(int i, float weight)
        {
            _meshInstance.SetBlendShapeValue(i, weight);
            twin?.SetBlendShapeValue(i, weight);
            twinShadow?.SetBlendShapeValue(i, weight);
            foreach (var follower in _weightFollowers)
            {
                if (ReferenceEquals(follower.Mesh, _arrayMesh))
                    follower.SetBlendShapeValue(i, weight);
            }
        }
    }

    // starts with every shape. once settled only shapes the GPU treats as zero, absolute weight <= 0.0001, that
    // nothing claims, drives or has seen moving get left out
    // weighted shapes never get folded into the vertices, GPU accumulation order and normal normalisation change the
    // result. at least one shape stays so godot still runs that normalisation
    // an omitted shape going past the GPU weight threshold asks for a shared worker rebuild, its motion is missing
    // till the replacement lands - xlinka
    private int[]? _shapeMap;
    private SharedSkinnedMeshes.Bake? _appliedBake;
    private SharedSkinnedMeshes.Bake? _wantedBake;
    private float[]? _restWeights;
    private bool[]? _moved;
    private bool _bakeArmed;
    private bool _bakeFailed;
    private const double BakeSettleSeconds = 4.0;
    private const float GpuWeightFloor = 0.0001f;

    private static float Drawn(float weight) => System.MathF.Abs(weight) > GpuWeightFloor ? weight : 0f;

    private void ArmBake(PhosMesh mesh)
    {
        // already waiting out a settle, keep what it saw moving
        if (_bakeArmed)
            return;
        _restWeights = null;
        _moved = null;
        if (!SharedSkinnedMeshes.Baking || _bakeFailed || mesh.BlendShapeCount == 0 || !MeshInstanceAlive)
            return;
        int count = mesh.BlendShapeCount;
        _restWeights = new float[count];
        _moved = new bool[count];
        for (int i = 0; i < count; i++)
            _restWeights[i] = i < Owner.BlendShapeNames.Count ? Owner.GetEffectiveBlendShapeWeight(i) : 0f;
        _bakeArmed = true;
        var tree = _meshInstance.GetTree();
        if (tree == null)
        {
            _bakeArmed = false;
            return;
        }
        tree.CreateTimer(BakeSettleSeconds).Timeout += () =>
        {
            _bakeArmed = false;
            if (MeshInstanceAlive && !Owner.IsDestroyed)
                PlanBake(null);
        };
    }

    private void WatchShapes(int weights)
    {
        if (_appliedBake == null)
        {
            // full mesh, note what moves before the bake
            var rest = _restWeights;
            var moved = _moved;
            if (rest == null || moved == null)
                return;
            for (int i = 0; i < rest.Length && i < weights; i++)
            {
                if (!moved[i] && Owner.GetEffectiveBlendShapeWeight(i) != rest[i])
                    moved[i] = true;
            }
            return;
        }
        // baked, a left-out shape the gpu would now draw needs a new build that keeps it. checked against the build
        // already requested so a shape on its way isnt requested again every frame
        var target = _wantedBake ?? _appliedBake;
        var flags = target.Left;
        int[]? newly = null;
        int found = 0;
        for (int i = 0; i < flags.Length && i < weights; i++)
        {
            if (!flags[i])
                continue;
            if (Drawn(Owner.GetEffectiveBlendShapeWeight(i)) == 0f)
                continue;
            newly ??= new int[flags.Length];
            newly[found++] = i;
        }
        if (found > 0)
            PlanBake(newly[..found]);
    }

    // keeps what is claimed, driven, seen moving or at a weight plus the extra shapes asked for, leaves the rest out
    private void PlanBake(int[]? alsoKeep)
    {
        var asset = Owner.MeshAsset.Asset;
        var mesh = asset?.MeshData;
        if (asset == null || mesh == null || !SharedSkinnedMeshes.Baking || _bakeFailed)
            return;
        int count = mesh.BlendShapeCount;
        if (count == 0 || Owner.BlendShapeNames.Count < count)
            return;
        var keep = new bool[count];
        var previous = _wantedBake ?? _appliedBake;
        if (previous != null)
        {
            foreach (int k in previous.Kept)
                if (k < count)
                    keep[k] = true;
        }
        if (alsoKeep != null)
        {
            foreach (int k in alsoKeep)
                if (k < count)
                    keep[k] = true;
        }
        for (int i = 0; i < count; i++)
        {
            if (Owner.IsShapeClaimed(i) || Owner.IsShapeDriven(i) || (_moved != null && i < _moved.Length && _moved[i])
                || Drawn(Owner.GetEffectiveBlendShapeWeight(i)) != 0f)
                keep[i] = true;
        }
        int kept = 0;
        for (int i = 0; i < count; i++)
            if (keep[i])
                kept++;
        if (kept == 0)
        {
            keep[0] = true;
            kept = 1;
        }
        if (kept == count)
        {
            // everything moves after all, back to the full build if a smaller one is shown or on its way
            if (_appliedBake == null && _wantedBake == null)
                return;
            _wantedBake = null;
            ApplyMeshFromAsset(mesh, asset);
            return;
        }
        var keptList = new int[kept];
        for (int i = 0, k = 0; i < count; i++)
        {
            if (keep[i])
                keptList[k++] = i;
        }
        var bake = new SharedSkinnedMeshes.Bake(keptList, count);
        if (Equals(bake, _appliedBake))
        {
            _wantedBake = _appliedBake;
            return;
        }
        _wantedBake = bake;
        // a build in flight takes this one up when it lands, see FinalizeMeshFromAsset
        ApplyMeshFromAsset(mesh, asset);
    }

    private void ApplyMaterial()
    {
        if (!MeshInstanceAlive || _arrayMesh == null) return;

        int surfaces = _arrayMesh.GetSurfaceCount();
        if (surfaces <= 0) return;

        bool allApplied = true;
        if (PipelineHold.On)
            Hold.BeginPass(_meshInstance, _twin != null && _twin.Alive ? _twin.Instance : null);
        _extraWorn = false;
        _extraOverlay = null;
        for (int surface = 0; surface < surfaces; surface++)
            allApplied &= ApplySurfaceMaterial(surface, surface == surfaces - 1);
        // only the real material carries extra slot passes, every stand-in and skin draws alone
        if (!_extraWorn)
            _extraPasses.Drop();
        SetOverlay(_extraOverlay);

        _realMaterialApplied = allApplied;
        if (allApplied)
            ShowAfterWake();
        TellStreaming(surfaces);
    }

    // true once the surface has its final material and needs no more retries
    private bool ApplySurfaceMaterial(int surface, bool last = false)
    {
        int index = SubmeshOf(surface);
        // its wearer has this world behind another, see MeshRendererHookBase.GetSurfaceMaterial
        if (_appliedAway)
        {
            SetSurfaceMaterial(surface, AwayLookMaterial.Get());
            _loadingSkin.Clear(index);
            return true;
        }
        var provider = Owner.MaterialFor(index);
        bool loading = Owner.IsSurfaceLoading(index);

        // the simple stand-in doesnt use the toons shader so that compiling blocks nothing -xlinka
        if (loading && _appliedSimple && provider is PoiyomiMaterial { TexturesDisplayReady: true })
            loading = false;

        // toon with no shader yet or none coming after a failed build, use the stand-in or the loading skin till that
        // can draw
        // never the material itself, that draws plain fucking white. stays unlatched so the frame the shader lands
        // swaps it in -xlinka
        if (!_appliedSimple && provider is PoiyomiMaterial { Asset.DrawsWithoutShader: true } waiting)
        {
            if (waiting.TexturesDisplayReady && AvatarFallbackMaterial.WhileShaderArrives(waiting) is { } standIn)
            {
                SetSurfaceMaterial(surface, standIn);
                _loadingSkin.Clear(index);
                return false;
            }
            loading = true;
        }

        // nothing assigned is authored not loading, so no override, no loading skin, latched to stop the retry loop -xlinka
        if (provider == null && !loading)
        {
            SetSurfaceMaterial(surface, null);
            return true;
        }

        var materialAsset = provider?.Asset;
        if (!loading && materialAsset != null && DrawnOf(materialAsset) is Material godotMaterial)
        {
            bool passesReady = true;
            if (_appliedSimple && provider is PoiyomiMaterial toon)
                godotMaterial = AvatarFallbackMaterial.For(toon);
            else
            {
                // the chain goes on before the hold so the hold warms and compares what is actually drawn
                if (last && !_appliedSimple)
                {
                    _extraWorn = true;
                    int passes = _extraPasses.Collect(Owner.Materials, System.Math.Max(_submeshTotal, index + 1));
                    // while an item covers this body its pass has the overlay slot, the lone pass rides the chain
                    if (passes == 1 && surface == 0 && !ItemPasses.Covers(Owner))
                    {
                        _extraPasses.Drop();
                        _extraOverlay = _extraPasses.Lone;
                    }
                    else
                        godotMaterial = _extraPasses.Wear(godotMaterial, materialAsset);
                    passesReady = !_extraPasses.Pending;
                }
                if (PipelineHold.On && provider is PoiyomiMaterial heavy
                    && Hold.Wear(PlugMaterials.Underlying(Owner, surface, _meshInstance!.GetSurfaceOverrideMaterial(surface)), AvatarFallbackMaterial.WhileShaderArrives(heavy) ?? LoadingPlaceholderMaterial.Get(), godotMaterial) is { } held)
                {
                    SetSurfaceMaterial(surface, held);
                    _loadingSkin.Clear(index);
                    return false;
                }
            }
            SetSurfaceMaterial(surface, godotMaterial);
            _loadingSkin.Clear(index);
            return passesReady;
        }

        _loadingSkin.Note(index, provider, Owner.Slot?.SlotName.Value);

        // assigned but arriving, loading skin and dont latch so the arrival re-drive swaps in the real material -xlinka
        SetSurfaceMaterial(surface, LoadingPlaceholderMaterial.Get());
        return false;
    }

    private int SubmeshOf(int surface) =>
        _surfaceSubmeshes != null && surface < _surfaceSubmeshes.Length ? _surfaceSubmeshes[surface] : surface;

    internal int MaterialIndexOf(int surface) => SubmeshOf(surface);

    // instances drawing this body that take its blend weights too, a views own materials via ViewMaterialOverrideHook
    private readonly List<MeshInstance3D> _weightFollowers = new();
    private bool _followersChanged;

    internal void FollowWeights(MeshInstance3D instance, bool on)
    {
        if (on == _weightFollowers.Contains(instance))
            return;
        if (on)
            _weightFollowers.Add(instance);
        else
            _weightFollowers.Remove(instance);
        _followersChanged = true;
        if (on)
            ApplyBlendShapeWeights();
    }

    // skip the same material, setting it re-files the instance and re-renders the shadow of every light around the
    // body, see MeshRendererHookBase.ApplyMaterials
    private void SetSurfaceMaterial(int surface, Material? material)
    {
        material = PlugMaterials.Filter(Owner, _meshInstance, surface, material);
        material = PeopleScreenFilters.Filter(Owner, material);
        if (!ReferenceEquals(_meshInstance!.GetSurfaceOverrideMaterial(surface), material))
            _meshInstance.SetSurfaceOverrideMaterial(surface, material);
        if (_twin == null || !_twin.Alive || !ReferenceEquals(_twinMesh, _arrayMesh))
            return;
        if (!ReferenceEquals(_twin.Instance.GetSurfaceOverrideMaterial(surface), material))
            _twin.Instance.SetSurfaceOverrideMaterial(surface, material);
        if (!ReferenceEquals(_twin.Shadow.GetSurfaceOverrideMaterial(surface), material))
            _twin.Shadow.SetSurfaceOverrideMaterial(surface, material);
    }

    // an item's pass goes on the body and its eye-view twin while one covers them, never on the shadow copy, see
    // ItemPasses
    private void SetOverlay(Material? overlay)
    {
        var drawn = ItemPasses.Overlay(Owner, overlay);
        if (!ReferenceEquals(_meshInstance!.MaterialOverlay, drawn))
            _meshInstance.MaterialOverlay = drawn;
        if (_twin == null || !_twin.Alive || !ReferenceEquals(_twinMesh, _arrayMesh))
            return;
        if (!ReferenceEquals(_twin.Instance.MaterialOverlay, drawn))
            _twin.Instance.MaterialOverlay = drawn;
        if (!ReferenceEquals(_twin.Shadow.MaterialOverlay, overlay))
            _twin.Shadow.MaterialOverlay = overlay;
    }

    private readonly LoadingSkinWatch _loadingSkin = new();

    // a toon too big for an ubershader keeps its stand-in till this body has drawn with its pipelines, see PipelineHold
    private PipelineHold? _pipelineHold;
    private PipelineHold Hold => _pipelineHold ??= new PipelineHold(Rehold);

    private void Rehold()
    {
        _realMaterialApplied = false;
        RequeueWhilePlaceholderShown();
    }

    // safe from the deferred mesh finalize, the datamodel write goes through the worlds synchronous queue not
    // straight into the change buckets from a Godot callback -xlinka
    private void RequeueWhilePlaceholderShown()
    {
        if (_realMaterialApplied || !_meshApplied)
            return;

        var owner = Owner;
        if (owner == null || owner.IsDestroyed)
            return;

        var world = owner.World;
        if (world == null)
        {
            owner.MarkChangeDirty();
            return;
        }

        world.RunSynchronously(() =>
        {
            if (!owner.IsDestroyed)
                owner.MarkChangeDirty();
        });
    }

    private static SkeletonHook? FindSkeletonHook(Lumora.Core.Slot bone, Skeleton3D skeleton)
    {
        for (Lumora.Core.Slot? at = bone; at != null; at = at.Parent)
            foreach (var builder in at.GetComponents<SkeletonBuilder>())
                if (builder.Hook is SkeletonHook hook && ReferenceEquals(hook.GetSkeleton(), skeleton))
                    return hook;
        return null;
    }

    private void TryBindToSkeleton()
    {
        // also called from the stale-skeleton path, the instance may be gone by then
        if (!MeshInstanceAlive)
            return;

        if (Owner.Skeleton.Target != null)
        {
            _skeletonHook = (Owner.Skeleton.Target.Hook as SkeletonHook)!;
            if (_skeletonHook != null)
            {
                _skeleton = _skeletonHook.GetSkeleton();
            }
        }

        // no skeleton ref, walk up from the first bone slot's node to find the Skeleton3D
        if (_skeleton == null && Owner.Bones.Count > 0 && Owner.Bones[0] != null)
        {
            var boneSlot = Owner.Bones[0]!;
            var slotHook = boneSlot.Hook as SlotHook;
            if (slotHook != null)
            {
                var node = slotHook.GeneratedNode3D;
                if (node != null)
                {
                    var parent = node.GetParent();
                    while (parent != null)
                    {
                        if (parent is Skeleton3D skel)
                        {
                            _skeleton = skel;
                            _skeletonHook = FindSkeletonHook(boneSlot, skel)!;
                            break;
                        }
                        parent = parent.GetParent();
                    }
                }
            }
        }

        if (!SkeletonAlive)
        {
            if (_meshInstance.GetParent() == null)
            {
                attachedNode.AddChild(_meshInstance);
                LumoraLogger.Debug("SkinnedMeshHook: No skeleton found - added mesh as static");
            }
            TellUnbound("found no skeleton");
            return;
        }

        // SkeletonAlive already proved this non-null, the daft analyser cant see through the property
        if (_skeleton!.GetBoneCount() == 0)
        {
            if (_meshInstance.GetParent() == null)
            {
                attachedNode.AddChild(_meshInstance);
                LumoraLogger.Debug("SkinnedMeshHook: Skeleton has no bones - added mesh as static");
            }
            TellUnbound($"has a skeleton '{_skeleton.Name}' with no bones");
            return;
        }
        _unboundSinceMs = -1;

        BuildBoneIndexMap();

        if (_meshInstance.GetParent() != null)
        {
            if (_meshInstance.GetParent() != _skeleton)
            {
                _meshInstance.GetParent().RemoveChild(_meshInstance);
                _skeleton.AddChild(_meshInstance);
                LumoraLogger.Debug("SkinnedMeshHook: Reparented mesh under skeleton");
            }
        }
        else
        {
            _skeleton.AddChild(_meshInstance);
            LumoraLogger.Debug("SkinnedMeshHook: Added mesh as child of skeleton");
        }

        // IDENTITY. inverse binds already carry mesh space -> bone space, anything left on the instance applies twice
        // and slides the body off its armature. the armature places the mesh not its authored node -xlinka
        _meshInstance.Transform = Transform3D.Identity;

        // ".." because the mesh was just parented under the skeleton
        _meshInstance.Skeleton = new NodePath("..");

        _skeletonBound = true;
        _lastBindAttemptBoneCount = Owner.BoneNames.Count;
        LumoraLogger.Debug($"SkinnedMeshHook: Bound to skeleton '{_skeleton.Name}' with {_skeleton.GetBoneCount()} bones, mapped {_boneIndexMap.Count} mesh bones");

        if ((_boneIndexMap.Count > 0 || Owner.BoneNames.Count == 0)
            && (Owner.Vertices.Count > 0 || Owner.MeshAsset.Target != null))
        {
            var asset = Owner.MeshAsset.Asset;
            if (_meshApplied && asset != null && ReferenceEquals(asset, _appliedAsset))
            {
                // asset vertices use mesh-bone indices, a new skeleton only needs a new Skin. keep the geometry, no
                // decode/upload again
                BuildAndAssignSkinFromAsset(asset);
            }
            else
            {
                _meshApplied = false;
                ApplyMesh();
            }
        }

        // stops the component's update-loop re-drive polling
        if (_boneIndexMap.Count > 0)
        {
            Owner.HookBindingComplete = true;
        }

        RefreshEyeViewTwin();
    }

    // once a mesh after its stayed unbound a while, a skeleton still building isnt worth a line. a mesh with no bones
    // of its own, a visor or prop with only shapes, draws right from its slot and has nothing to tell -xlinka
    private void TellUnbound(string why)
    {
        bool? skinned = Owner.MeshSkinned;
        if (skinned == false)
        {
            _unboundSinceMs = -1;
            return;
        }
        long now = System.Environment.TickCount64;
        if (_unboundSinceMs < 0)
            _unboundSinceMs = now;
        if (_toldUnbound || skinned == null || now - _unboundSinceMs < TellUnboundAfterMs)
            return;
        _toldUnbound = true;
        var first = Owner.Bones.Count > 0 ? Owner.Bones[0] : null;
        string drawn = _meshInstance.Mesh != null
            ? "is drawn unskinned in its bind pose from its own slot"
            : "is not drawn till one binds";
        string mesh = Owner.MeshAsset.Asset is { } asset ? $"its mesh has {asset.BoneCount} bones" : "its mesh carries bone weights";
        string rig = _skeletonHook is { } skeletonHook ? $"; its rig {skeletonHook.DescribeBones()}" : string.Empty;
        LumoraLogger.Warn($"SkinnedMeshHook: '{Owner.Slot?.SlotName.Value}' {why} for {TellUnboundAfterMs / 1000} s and {drawn} "
            + $"({mesh}; skeleton ref {SkeletonRefText()}, {Owner.Bones.Count} bone slots, first '{first?.SlotName.Value ?? "none"}', {Owner.BoneNames.Count} bone names{rig})");
    }

    private string SkeletonRefText()
    {
        var reference = Owner.Skeleton;
        if (reference.Value.IsNull)
            return "none";
        if (reference.Target is { } skeleton)
            return $"'{skeleton.Slot?.SlotName.Value}'";
        return $"{reference.State.ToString().ToLowerInvariant()} on {reference.Value}";
    }

    // BONES ARE LOOKED UP BY THE DATAMODEL'S NAMES
    // Godot refuses some and SkeletonHook.GodotBoneName renames those, so resolve through the hook, slot before name -xlinka
    private SkeletonHook? OwnSkeletonHook
        => _skeletonHook != null && _skeleton != null && ReferenceEquals(_skeletonHook.GetSkeleton(), _skeleton) ? _skeletonHook : null;

    private int FindSkeletonBone(string? boneName)
    {
        if (string.IsNullOrEmpty(boneName) || _skeleton == null)
            return -1;
        if (OwnSkeletonHook is { } hook)
            return hook.GetBoneIndex(boneName);
        return _skeleton.FindBone(SkeletonHook.GodotBoneName(boneName));
    }

    private int FindSkeletonBone(Lumora.Core.Slot? boneSlot, string? boneName)
    {
        if (boneSlot != null && OwnSkeletonHook is { } hook && hook.GetBoneIndex(boneSlot) is int index and >= 0)
            return index;
        return FindSkeletonBone(boneName);
    }

    private bool TryMappedBone(string? name, out int bone, out Transform3D correction)
    {
        bone = -1;
        correction = Transform3D.Identity;
        if (!Owner.TryGetBoneBinding(name, out var target, out var transform) || target == null || OwnSkeletonHook is not { } hook)
            return false;
        bone = hook.GetBoneIndex(target);
        if (bone < 0)
            return false;
        correction = transform.ToGodot();
        return true;
    }

    private string BindNameOf(int bone)
    {
        string skeletonName = _skeleton.GetBoneName(bone);
        if (OwnSkeletonHook?.GetBoneSourceName(bone) is { } source && SkeletonHook.GodotBoneName(source) != source)
            return source;
        return skeletonName;
    }

    private void BuildBoneIndexMap()
    {
        _boneIndexMap.Clear();

        if (_skeleton == null)
            return;

        // mapping priority = BoneNames, then Bones slot refs, then the SkeletonBuilder's order, else 1:1
        if (Owner.BoneNames.Count > 0)
        {
            int missing = 0;
            string firstMissing = string.Empty;
            for (int meshBoneIdx = 0; meshBoneIdx < Owner.BoneNames.Count; meshBoneIdx++)
            {
                string boneName = Owner.BoneNames[meshBoneIdx];
                int skelBoneIdx = TryMappedBone(boneName, out int mapped, out _) ? mapped : FindSkeletonBone(boneName);

                if (skelBoneIdx >= 0)
                {
                    _boneIndexMap[meshBoneIdx] = skelBoneIdx;
                }
                else
                {
                    _boneIndexMap[meshBoneIdx] = 0;
                    if (missing++ == 0)
                        firstMissing = boneName;
                }
            }
            if (missing > 0)
                LumoraLogger.Warn($"SkinnedMeshHook: {missing} of {Owner.BoneNames.Count} bones not in the skeleton (first '{firstMissing}'), mapped to bone 0");
            LumoraLogger.Debug($"SkinnedMeshHook: Built bone map from names - {_boneIndexMap.Count} mappings");
            return;
        }

        if (Owner.Bones.Count > 0)
        {
            for (int meshBoneIdx = 0; meshBoneIdx < Owner.Bones.Count; meshBoneIdx++)
            {
                var boneSlot = Owner.Bones[meshBoneIdx];
                if (boneSlot != null)
                {
                    int skelBoneIdx = FindSkeletonBone(boneSlot, boneSlot.SlotName.Value);

                    if (skelBoneIdx >= 0)
                    {
                        _boneIndexMap[meshBoneIdx] = skelBoneIdx;
                    }
                    else
                    {
                        _boneIndexMap[meshBoneIdx] = 0;
                    }
                }
                else
                {
                    _boneIndexMap[meshBoneIdx] = 0;
                }
            }
            LumoraLogger.Debug($"SkinnedMeshHook: Built bone map from slots - {_boneIndexMap.Count} mappings");
            return;
        }

        if (Owner.Skeleton.Target != null && Owner.Skeleton.Target.BoneNames.Count > 0)
        {
            var skelBuilder = Owner.Skeleton.Target;
            for (int meshBoneIdx = 0; meshBoneIdx < skelBuilder.BoneNames.Count; meshBoneIdx++)
            {
                var boneSlot = meshBoneIdx < skelBuilder.BoneSlots.Count ? skelBuilder.BoneSlots[meshBoneIdx] : null;
                int skelBoneIdx = FindSkeletonBone(boneSlot, skelBuilder.BoneNames[meshBoneIdx]);

                if (skelBoneIdx >= 0)
                {
                    _boneIndexMap[meshBoneIdx] = skelBoneIdx;
                }
            }
            LumoraLogger.Debug($"SkinnedMeshHook: Built bone map from SkeletonBuilder - {_boneIndexMap.Count} mappings");
            return;
        }

        for (int i = 0; i < _skeleton.GetBoneCount(); i++)
        {
            _boneIndexMap[i] = i;
        }
        LumoraLogger.Debug($"SkinnedMeshHook: Using direct bone index mapping (fallback)");
    }

    // returns 0 for invalid indices to prevent Godot errors
    private int RemapBoneIndex(int meshBoneIndex)
    {
        if (meshBoneIndex < 0)
            return 0;

        if (_boneIndexMap.TryGetValue(meshBoneIndex, out int skelBoneIndex))
        {
            int boneCount = _skeleton?.GetBoneCount() ?? 0;
            if (skelBoneIndex < 0 || skelBoneIndex >= boneCount)
                return 0;
            return skelBoneIndex;
        }

        int maxBone = (_skeleton?.GetBoneCount() ?? 1) - 1;
        return System.Math.Clamp(meshBoneIndex, 0, System.Math.Max(0, maxBone));
    }

    private void ApplyMesh()
    {
        if (!MeshInstanceAlive)
            return;

        LumoraLogger.Debug($"SkinnedMeshHook: full mesh rebuild on '{Owner.Slot?.SlotName.Value}'");

        var phosAsset = Owner.MeshAsset.Asset;
        if (phosAsset?.MeshData is { VertexCount: > 0 } phosMesh)
        {
            ApplyMeshFromAsset(phosMesh, phosAsset);
            return;
        }

        if (!Owner.MeshAsset.Value.IsNull)
        {
            // replacement asset still arriving, keep the old geometry up and let the arrival callback swap it, no
            // empty-instance flash
            _meshApplied = false;
            Owner.HookBindingComplete = false;
            return;
        }

        if (Owner.Vertices.Count == 0 || Owner.Indices.Count == 0)
        {
            LumoraLogger.Debug("SkinnedMeshHook: No mesh data");
            _meshInstance.Mesh = null;
            _meshApplied = false;
            return;
        }

        LetGoOfMesh(_arrayMesh, _meshLease);
        _meshLease = null;
        _arrayMesh = new ArrayMesh();
        _surfaceSubmeshes = null;
        _submeshTotal = 0;

        var arrays = new global::Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);

        var vertices = new Vector3[Owner.Vertices.Count];
        for (int i = 0; i < Owner.Vertices.Count; i++)
        {
            var v = Owner.Vertices[i];
            vertices[i] = new Vector3(v.x, v.y, v.z);
        }
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;

        Vector3[]? baseNormals = null;
        if (Owner.Normals.Count == Owner.Vertices.Count)
        {
            baseNormals = new Vector3[Owner.Normals.Count];
            for (int i = 0; i < Owner.Normals.Count; i++)
            {
                var n = Owner.Normals[i];
                baseNormals[i] = new Vector3(n.x, n.y, n.z);
            }
            arrays[(int)Mesh.ArrayType.Normal] = baseNormals;
        }

        Vector2[]? baseUVs = null;
        if (Owner.UVs.Count == Owner.Vertices.Count)
        {
            baseUVs = new Vector2[Owner.UVs.Count];
            for (int i = 0; i < Owner.UVs.Count; i++)
            {
                var uv = Owner.UVs[i];
                baseUVs[i] = new Vector2(uv.x, uv.y);
            }
            arrays[(int)Mesh.ArrayType.TexUV] = baseUVs;
        }

        var indices = new int[Owner.Indices.Count];
        int minIndex = int.MaxValue;
        int maxIndex = -1;
        for (int i = 0; i < Owner.Indices.Count; i++)
        {
            int index = Owner.Indices[i];
            if (index > maxIndex) maxIndex = index;
            if (index < minIndex) minIndex = index;
            indices[i] = index;
        }

        // an index outside the vertex buffer is an OOB read at draw time, Vulkan device-lost not a glitch, no thanks.
        // same guard as MeshHook -xlinka
        if (Owner.Indices.Count > 0 && (maxIndex >= Owner.Vertices.Count || minIndex < 0))
        {
            LumoraLogger.Error($"SkinnedMeshHook: Index range [{minIndex}, {maxIndex}] invalid for vertex count {Owner.Vertices.Count} on slot '{Owner.Slot?.SlotName?.Value}' - surface skipped");
            arrays.Dispose();
            return;
        }
        arrays[(int)Mesh.ArrayType.Index] = indices;

        // bone data only goes on once the skeleton has real mappings, godot errors on bone indices that don't exist yet
        bool hasBoneData = Owner.BoneIndices.Count == Owner.Vertices.Count &&
                           Owner.BoneWeights.Count == Owner.Vertices.Count;
        bool hasValidMappings = _boneIndexMap.Count > 0 && SkeletonAlive && _skeleton.GetBoneCount() > 0;

        if (hasBoneData && hasValidMappings)
        {
            // Godot wants 4 bone indices per vertex in SKELETON bone space, hence the remap
            var boneIndices = new int[Owner.Vertices.Count * 4];
            for (int i = 0; i < Owner.BoneIndices.Count; i++)
            {
                var bi = Owner.BoneIndices[i];
                boneIndices[i * 4 + 0] = RemapBoneIndex(bi.x);
                boneIndices[i * 4 + 1] = RemapBoneIndex(bi.y);
                boneIndices[i * 4 + 2] = RemapBoneIndex(bi.z);
                boneIndices[i * 4 + 3] = RemapBoneIndex(bi.w);
            }
            arrays[(int)Mesh.ArrayType.Bones] = boneIndices;

            var boneWeights = new float[Owner.Vertices.Count * 4];
            for (int i = 0; i < Owner.BoneWeights.Count; i++)
            {
                var bw = Owner.BoneWeights[i];
                boneWeights[i * 4 + 0] = bw.x;
                boneWeights[i * 4 + 1] = bw.y;
                boneWeights[i * 4 + 2] = bw.z;
                boneWeights[i * 4 + 3] = bw.w;
            }
            KeepStrongest(boneWeights, Owner.MaxBoneInfluences);
            arrays[(int)Mesh.ArrayType.Weights] = boneWeights;

            LumoraLogger.Debug($"SkinnedMeshHook: Added bone data for {Owner.Vertices.Count} vertices with {_boneIndexMap.Count} bone mappings");
        }
        else if (hasBoneData)
        {
            LumoraLogger.Debug($"SkinnedMeshHook: Skipping bone data - skeleton not ready (mappings={_boneIndexMap.Count}, skelBones={_skeleton?.GetBoneCount() ?? 0})");
        }
        else
        {
            LumoraLogger.Warn($"SkinnedMeshHook: Missing bone data - indices:{Owner.BoneIndices.Count} weights:{Owner.BoneWeights.Count} verts:{Owner.Vertices.Count}");
        }

        int vertexCount = Owner.Vertices.Count;
        int shapeCount = Owner.BlendShapeNames.Count;
        bool hasBlendShapes = shapeCount > 0 && Owner.BlendShapeVertices.Count == shapeCount * vertexCount;
        global::Godot.Collections.Array<global::Godot.Collections.Array> blendShapes = null!;
        var shapeArrayPool = new List<global::Godot.Collections.Array>();
        if (hasBlendShapes)
        {
            _arrayMesh.ClearBlendShapes();
            _arrayMesh.BlendShapeMode = (Mesh.BlendShapeMode)Owner.BlendShapeMode.Value;
            bool relative = _arrayMesh.BlendShapeMode == Mesh.BlendShapeMode.Relative;
            bool keepNormals = relative && baseNormals != null;
            for (int s = 0; s < shapeCount; s++)
                _arrayMesh.AddBlendShape(Owner.BlendShapeNames[s]);
            if (keepNormals)
                _arrayMesh.AddBlendShape(BlendShapeNormalKeeper.Name);

            blendShapes = new global::Godot.Collections.Array<global::Godot.Collections.Array>();

            var sv = new Vector3[vertexCount];
            var sn = baseNormals != null && Owner.HasBlendShapeNormals ? new Vector3[vertexCount] : null;

            for (int s = 0; s < shapeCount; s++)
            {
                int baseIdx = s * vertexCount;
                for (int i = 0; i < vertexCount; i++)
                {
                    var v = Owner.BlendShapeVertices[baseIdx + i];
                    sv[i] = new Vector3(v.x, v.y, v.z);
                    if (sn != null)
                    {
                        var n = Owner.BlendShapeNormals[baseIdx + i];
                        sn[i] = relative ? SurfaceBlendShapes.Direction(baseNormals![i], n) : new Vector3(n.x, n.y, n.z);
                    }
                }
                blendShapes.Add(ShapeArrays(arrays, shapeArrayPool, sv, sn, null));
            }
            if (keepNormals)
            {
                System.Array.Clear(sv);
                blendShapes.Add(ShapeArrays(arrays, shapeArrayPool, sv, null, null));
            }
        }

        // CRITICAL. a rejected blend-shape surface add leaves no surface at all and the whole mesh vanishes, cheers
        // godot
        // detect the drop via the surface count and fall back to a plain surface, body renders even without morphs -xlinka
        if (hasBlendShapes)
        {
            int beforeSurfaces = _arrayMesh.GetSurfaceCount();
            _arrayMesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, blendShapes, NoLods);
            if (_arrayMesh.GetSurfaceCount() == beforeSurfaces)
            {
                LumoraLogger.Warn($"SkinnedMeshHook: blend-shape surface rejected on slot '{Owner.Slot?.SlotName?.Value}' ({shapeCount} shapes) - rendering without morphs so the mesh still shows.");
                _arrayMesh.ClearBlendShapes();
                _arrayMesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, NoBlendShapes, NoLods);
            }
        }
        else
        {
            _arrayMesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, NoBlendShapes, NoLods);
        }

        for (int i = 0; i < shapeArrayPool.Count; i++)
            shapeArrayPool[i].Dispose();
        // Array<T> is a typed view over an untyped Array, the untyped one owns the storage
        if (blendShapes != null)
            ((global::Godot.Collections.Array)blendShapes).Dispose();
        arrays.Dispose();

        _meshInstance.Mesh = _arrayMesh;
        ApplyBlendShapeWeights();

        // real asset if loaded, else a non-latching fallback the update loop replaces
        ApplyMaterial();

        _meshApplied = true;
        TellGpuMesh(_arrayMesh, Owner.Vertices.Count, _arrayMesh.GetBlendShapeCount());
        RefreshEyeViewTwin();
        RequeueWhilePlaceholderShown();
        LumoraLogger.Debug($"SkinnedMeshHook: Applied mesh with {Owner.Vertices.Count} vertices, {Owner.Indices.Count / 3} triangles");
    }

    // per-vertex tangents, xyz + handedness w, accumulate per triangle then Gram-Schmidt
    // the synced skinned-mesh path carries no tangents so normal-mapped materials get a garbage basis without this,
    // speckles on detail -xlinka
    private static float[] ComputeTangents(Vector3[] positions, Vector3[] normals, Vector2[] uvs, int[] indices)
    {
        int n = positions.Length;
        var tan = new Vector3[n];
        var bitan = new Vector3[n];

        for (int t = 0; t + 2 < indices.Length; t += 3)
        {
            int i0 = indices[t], i1 = indices[t + 1], i2 = indices[t + 2];
            if (i0 < 0 || i1 < 0 || i2 < 0 || i0 >= n || i1 >= n || i2 >= n)
                continue;

            Vector3 e1 = positions[i1] - positions[i0];
            Vector3 e2 = positions[i2] - positions[i0];
            Vector2 d1 = uvs[i1] - uvs[i0];
            Vector2 d2 = uvs[i2] - uvs[i0];

            float denom = d1.X * d2.Y - d2.X * d1.Y;
            float r = System.Math.Abs(denom) < 1e-12f ? 0f : 1f / denom;

            Vector3 sdir = new Vector3(
                (d2.Y * e1.X - d1.Y * e2.X) * r,
                (d2.Y * e1.Y - d1.Y * e2.Y) * r,
                (d2.Y * e1.Z - d1.Y * e2.Z) * r);
            Vector3 tdir = new Vector3(
                (d1.X * e2.X - d2.X * e1.X) * r,
                (d1.X * e2.Y - d2.X * e1.Y) * r,
                (d1.X * e2.Z - d2.X * e1.Z) * r);

            tan[i0] += sdir; tan[i1] += sdir; tan[i2] += sdir;
            bitan[i0] += tdir; bitan[i1] += tdir; bitan[i2] += tdir;
        }

        var result = new float[n * 4];
        for (int i = 0; i < n; i++)
        {
            Vector3 nv = normals[i];
            Vector3 tv = tan[i];
            // Gram-Schmidt, make the tangent orthogonal to the normal
            Vector3 ortho = tv - nv * nv.Dot(tv);
            ortho = ortho.LengthSquared() > 1e-12f ? ortho.Normalized() : new Vector3(1f, 0f, 0f);
            float w = nv.Cross(tv).Dot(bitan[i]) < 0f ? -1f : 1f;
            result[i * 4 + 0] = ortho.X;
            result[i * 4 + 1] = ortho.Y;
            result[i * 4 + 2] = ortho.Z;
            result[i * 4 + 3] = w;
        }
        return result;
    }

    // Skin stays attached or godot falls back to rest poses. a provider can swap its asset under the same
    // reference, the old build stays till the new asset has mesh data - xlinka
    private bool HoldsNewAsset()
        => _meshApplied && Owner.MeshAsset.Asset is { MeshData.VertexCount: > 0 } asset && !ReferenceEquals(asset, _appliedAsset);

    // needs the skeleton first, returns with _meshApplied false so the update loop re-enters -xlinka
    private void ApplyMeshFromAsset(PhosMesh mesh, MeshDataAsset asset)
    {
        // IsInstanceValid before ANY call on it, a null check doesn't cover a disposed node
        if (!MeshInstanceAlive)
        {
            _meshApplied = false;
            return;
        }

        if (asset.BoneCount > 0 && (!SkeletonAlive || _skeleton.GetBoneCount() == 0))
        {
            _meshApplied = false;
            return;
        }
        bool anyIndices = false;
        foreach (var sm in mesh.Submeshes)
        {
            if (sm.IndexCount > 0) { anyIndices = true; break; }
        }
        if (!anyIndices)
        {
            _meshApplied = false;
            return;
        }
        if (_meshBuildInFlight)
            return; // a worker build is already running for this hook
        // a new asset starts with every shape again, the bake follows once it settles
        if (!ReferenceEquals(_appliedAsset, asset))
        {
            _wantedBake = null;
            _bakeFailed = false;
        }
        if (_wantedBake != null && _wantedBake.Count != mesh.BlendShapeCount)
            _wantedBake = null;
        if (!SharedSkinnedMeshes.Baking)
            _wantedBake = null;
        if (_meshApplied && ReferenceEquals(_appliedAsset, asset) && _appliedMeshVcount == mesh.VertexCount && Equals(_appliedBake, _wantedBake)
            && _appliedInfluences == Owner.MaxBoneInfluences
            && (_appliedHideVersion == Owner.LocalHideVersion || SameHidden(_appliedHidden, Owner.LocallyHiddenTriangles)))
            return; // already built this exact mesh, don't rebuild on a lingering dirty flag

        // triangles something else draws locally stay out of the build, read here on the world side
        var hidden = Owner.LocallyHiddenTriangles;
        int hideVersion = Owner.LocalHideVersion;

        _meshBuildInFlight = true;
        var bake = _wantedBake;
        int influences = Owner.MaxBoneInfluences;
        var lease = SharedSkinnedMeshes.Acquire(mesh, hidden, bake, influences, () =>
        {
            var made = BuildArrayMeshCore(mesh, hidden, bake, influences, out int sc, out int[] map);
            return new SharedSkinnedMeshes.Built(made, sc, map, bake?.Kept);
        });
        lease.Ready.ContinueWith(_ => MainThreadWork.Post("skinned mesh", () => FinalizeMeshFromAsset(lease, bake, influences, mesh, asset, hidden, hideVersion)),
            System.Threading.Tasks.TaskScheduler.Default);
    }

    // the mesh this renderer shows came from the shared table, released there, never disposed here
    private SharedSkinnedMeshes.Lease? _meshLease;

    // what the renderer holds on the gpu now for AvatarMemory, the shared build or this hooks own mesh and its own skinned output
    private void TellGpuMesh(object? build, long vertices, int shapes)
    {
        if (Owner == null)
            return;
        Owner.GpuMeshBytes = build == null ? 0 : AvatarMemory.GpuMeshBytesOf(vertices, shapes);
        Owner.GpuOwnBytes = build == null ? 0 : AvatarMemory.OwnBytesOf(vertices);
        Owner.GpuMesh = build;
    }

    private void LetGoOfMesh(ArrayMesh? mesh, SharedSkinnedMeshes.Lease? lease)
    {
        if (lease != null)
            SharedSkinnedMeshes.Release(lease);
        else
            mesh?.Dispose();
    }

    // always pass these, a left-out array is made fresh per call and can finalize while native still reads it
    // 0xC0000005, release builds only, nightmare. these live for good and are only read, from any thread -xlinka
    private static readonly global::Godot.Collections.Array<global::Godot.Collections.Array> NoBlendShapes = new();
    private static readonly global::Godot.Collections.Dictionary NoLods = new();

    // UpdateWhenOffscreen off pins the cull box to the rest pose so godot stops following the bones for it, on lets
    // it follow them. only written on a change, a write re-files the instance and the shadows round it
    private ArrayMesh? _cullBoxMesh;
    private bool _cullBoxFixed;

    private void ApplyCullBox()
    {
        if (!MeshInstanceAlive || _arrayMesh == null)
            return;
        WatchNonFinite();
        bool fixedBox = !Owner.UpdateWhenOffscreen.Value;
        if (ReferenceEquals(_cullBoxMesh, _arrayMesh) && _cullBoxFixed == fixedBox)
            return;
        _cullBoxMesh = _arrayMesh;
        _cullBoxFixed = fixedBox;
        var box = fixedBox ? _arrayMesh.GetAabb() : FollowBox();
        if (_meshInstance.CustomAabb != box)
            _meshInstance.CustomAabb = box;
        if (_twin != null && _twin.Alive)
        {
            _twin.Instance.CustomAabb = box;
            if (_twin.Shadow.CustomAabb != box)
                _twin.Shadow.CustomAabb = box;
        }
    }

    // a vertex keeps its strongest few weights scaled back up to a whole, the rest go to zero. godot still blends four
    // slots so this is the look of fewer bones not a cheaper skin. a vertex with no weight at all is left as it came
    internal static void KeepStrongest(float[] weights, int influences)
    {
        if (influences >= 4 || influences < 1)
            return;
        System.Span<int> order = stackalloc int[4];
        for (int v = 0; v + 3 < weights.Length; v += 4)
        {
            for (int i = 0; i < 4; i++)
            {
                int at = i;
                while (at > 0 && weights[v + order[at - 1]] < weights[v + i])
                {
                    order[at] = order[at - 1];
                    at--;
                }
                order[at] = i;
            }
            float kept = 0f;
            for (int i = 0; i < influences; i++)
                kept += weights[v + order[i]];
            if (!(kept > 0f))
                continue;
            float scale = 1f / kept;
            for (int i = 0; i < 4; i++)
                weights[v + order[i]] = i < influences ? weights[v + order[i]] * scale : 0f;
        }
    }

    private static global::Godot.Collections.Array ShapeArrays(global::Godot.Collections.Array surface,
        List<global::Godot.Collections.Array> pool, Vector3[] positions, Vector3[]? normals, float[]? tangents)
    {
        var shape = new global::Godot.Collections.Array();
        pool.Add(shape);
        shape.Resize((int)Mesh.ArrayType.Max);
        shape[(int)Mesh.ArrayType.Vertex] = positions;
        shape[(int)Mesh.ArrayType.Normal] = normals != null ? normals : surface[(int)Mesh.ArrayType.Normal];
        shape[(int)Mesh.ArrayType.Tangent] = tangents != null ? tangents : surface[(int)Mesh.ArrayType.Tangent];
        return shape;
    }

    // PURE mesh-resource build, no scene tree, no Owner/data-model writes, safe on a worker thread
    // shapeCount is the blendshape count actually applied, 0 if godot rejected the morph surface, surfaceSubmeshes
    // the submesh per surface -xlinka
    private ArrayMesh BuildArrayMeshCore(PhosMesh mesh, bool[]? hidden, SharedSkinnedMeshes.Bake? bake, int influences, out int shapeCount, out int[] surfaceSubmeshes)
    {
        int vcount = mesh.VertexCount;

        var arrayMesh = new ArrayMesh();

        var rp = mesh.RawPositions;
        var positions = new Vector3[vcount];
        for (int i = 0; i < vcount; i++)
            positions[i] = new Vector3(rp[i].x, rp[i].y, rp[i].z);
        // the shapes this build carries, in the renderer's order
        int[]? keptShapes = bake?.Kept;

        var rn = mesh.RawNormals;
        Vector3[]? nrmArr = null;
        if (rn != null && rn.Length >= vcount)
        {
            nrmArr = new Vector3[vcount];
            for (int i = 0; i < vcount; i++)
                nrmArr[i] = new Vector3(rn[i].x, rn[i].y, rn[i].z);
        }

        var ruv = mesh.RawUV0s;
        Vector2[]? uvArr = null;
        if (ruv != null && ruv.Length >= vcount)
        {
            uvArr = new Vector2[vcount];
            for (int i = 0; i < vcount; i++)
                uvArr[i] = new Vector2(ruv[i].x, ruv[i].y);
        }

        // UV1, the lightmap/detail second channel, so it survives the skinned path too -xlinka
        var ruv1 = mesh.RawUV1s;
        Vector2[]? uv2Arr = null;
        if (ruv1 != null && ruv1.Length >= vcount)
        {
            uv2Arr = new Vector2[vcount];
            for (int i = 0; i < vcount; i++)
                uv2Arr[i] = new Vector2(ruv1[i].x, ruv1[i].y);
        }

        // tangents for normal maps, 4 floats per vertex, xyz + handedness w, plus vertex colors -xlinka
        float[]? tanArr = null;
        var rtan = mesh.RawTangents;
        if (mesh.HasTangents && rtan != null && rtan.Length >= vcount)
        {
            tanArr = new float[vcount * 4];
            for (int i = 0; i < vcount; i++)
            {
                var t = rtan[i];
                tanArr[i * 4 + 0] = t.x;
                tanArr[i * 4 + 1] = t.y;
                tanArr[i * 4 + 2] = t.z;
                tanArr[i * 4 + 3] = t.w;
            }
        }

        Color[]? colArr = null;
        var rcol = mesh.RawColors;
        if (mesh.HasColors && rcol != null && rcol.Length >= vcount)
        {
            colArr = new Color[vcount];
            for (int i = 0; i < vcount; i++)
            {
                var c = rcol[i];
                colArr[i] = new Color(c.r, c.g, c.b, c.a);
            }
        }

        int[]? boneArr = null;
        float[]? weightArr = null;
        if (mesh.HasBoneBindings)
        {
            var bind = mesh.RawBoneBindings;
            boneArr = new int[vcount * 4];
            weightArr = new float[vcount * 4];
            for (int i = 0; i < vcount; i++)
            {
                var b = bind[i];
                boneArr[i * 4 + 0] = (int)b.boneIndices.x;
                boneArr[i * 4 + 1] = (int)b.boneIndices.y;
                boneArr[i * 4 + 2] = (int)b.boneIndices.z;
                boneArr[i * 4 + 3] = (int)b.boneIndices.w;
                weightArr[i * 4 + 0] = b.boneWeights.x;
                weightArr[i * 4 + 1] = b.boneWeights.y;
                weightArr[i * 4 + 2] = b.boneWeights.z;
                weightArr[i * 4 + 3] = b.boneWeights.w;
            }
            KeepStrongest(weightArr, influences);
        }

        // tangents are per vertex and a vertex can be on any surface, one submesh alone leaves a garbage basis
        int totalIndices = 0;
        foreach (var sm in mesh.Submeshes)
        {
            if (sm != null && sm.Topology == PhosTopology.Triangles)
                totalIndices += sm.IndexCount;
        }

        var allIndices = new int[totalIndices];
        int writeAt = 0;
        foreach (var sm in mesh.Submeshes)
        {
            if (sm == null || sm.IndexCount <= 0 || sm.Topology != PhosTopology.Triangles)
                continue;
            System.Array.Copy(sm.RawIndices, 0, allIndices, writeAt, sm.IndexCount);
            writeAt += sm.IndexCount;
        }

        // no tangents but normals + UVs, so GENERATE. without tangents a normal-mapped material gets a shit tangent
        // basis
        // speckled white cracks on detail, unstable dark lighting when a blendshape perturbs the mesh -xlinka
        if (tanArr == null && nrmArr != null && uvArr != null && allIndices.Length >= 3)
            tanArr = ComputeTangents(positions, nrmArr, uvArr, allIndices);

        shapeCount = keptShapes?.Length ?? mesh.BlendShapeCount;
        var morphs = shapeCount > 0 ? new SurfaceBlendShapes(mesh, keptShapes, nrmArr, tanArr) : null;
        if (MeshSurfacePacker.Ready)
        {
            var packed = BuildPacked(mesh, hidden, positions, nrmArr, uvArr, uv2Arr, tanArr, colArr, boneArr, weightArr, morphs, out var packedSurfaces);
            if (packed != null)
            {
                arrayMesh.Dispose();
                surfaceSubmeshes = packedSurfaces;
                return packed;
            }
        }
        if (morphs != null)
        {
            arrayMesh.ClearBlendShapes();
            arrayMesh.BlendShapeMode = Mesh.BlendShapeMode.Relative;
            foreach (string name in morphs.Names)
                arrayMesh.AddBlendShape(name);
        }

        // ONE SURFACE PER SUBMESH. -xlinka
        var subset = new SurfaceSubset(vcount);
        var built = new List<int>();
        int dropped = 0;

        var firstTriangle = FirstTriangles(mesh);

        for (int index = 0; index < mesh.Submeshes.Count; index++)
        {
            var sm = mesh.Submeshes[index];
            // surfaces draw as triangles, a points submesh fed as triangles draws noise or gets refused
            if (sm == null || sm.IndexCount <= 0 || sm.Topology != PhosTopology.Triangles)
                continue;

            int[]? kept = Visible(sm, firstTriangle[index]);
            if (kept != null && kept.Length == 0)
                continue;

            if (built.Count >= MaxGodotMeshSurfaces)
            {
                dropped++;
                continue;
            }

            if (AddSurface(sm, kept))
            {
                built.Add(index);
                continue;
            }

            if (shapeCount == 0)
            {
                LumoraLogger.Warn($"SkinnedMeshHook: submesh {index} ({sm.IndexCount} indices) was refused by the renderer and will not draw.");
                continue;
            }

            // godot rejected the morph surface, brilliant. drop morphs for the WHOLE mesh and restart, blend shapes
            // are per mesh so half-morphed isnt valid
            LumoraLogger.Warn($"SkinnedMeshHook: Phos blend-shape surface rejected ({shapeCount} shapes) - rendering without morphs so the mesh still shows.");
            arrayMesh.ClearSurfaces();
            arrayMesh.ClearBlendShapes();
            shapeCount = 0;
            morphs = null;
            built.Clear();
            dropped = 0;
            index = -1;
        }

        if (dropped > 0)
            LumoraLogger.Warn($"SkinnedMeshHook: mesh has {mesh.Submeshes.Count} submeshes but Godot caps a mesh at {MaxGodotMeshSurfaces} surfaces - {dropped} surface(s) past the cap will not render.");

        surfaceSubmeshes = built.ToArray();
        return arrayMesh;

        int[]? Visible(PhosSubmesh sm, int first) => KeptIndices(sm, first, hidden);

        bool AddSurface(PhosSubmesh sm, int[]? kept)
        {
            var source = kept ?? sm.RawIndices;
            int sourceCount = kept?.Length ?? sm.IndexCount;
            bool part = subset.Take(source, sourceCount);
            System.Span<int> used = part ? subset.Vertices : System.Span<int>.Empty;
            int count = part ? used.Length : vcount;

            var arrays = new global::Godot.Collections.Array();
            var shapeArrays = new List<global::Godot.Collections.Array>();
            global::Godot.Collections.Array<global::Godot.Collections.Array>? blendShapes = null;
            try
            {
                arrays.Resize((int)Mesh.ArrayType.Max);
                arrays[(int)Mesh.ArrayType.Vertex] = part ? SurfaceSubset.Gather(positions, used) : positions;
                if (nrmArr != null)
                    arrays[(int)Mesh.ArrayType.Normal] = part ? SurfaceSubset.Gather(nrmArr, used) : nrmArr;
                if (uvArr != null)
                    arrays[(int)Mesh.ArrayType.TexUV] = part ? SurfaceSubset.Gather(uvArr, used) : uvArr;
                if (uv2Arr != null)
                    arrays[(int)Mesh.ArrayType.TexUV2] = part ? SurfaceSubset.Gather(uv2Arr, used) : uv2Arr;
                float[]? extraUV = null;
                var uvFormat = MeshUVChannels.Set(arrays, mesh, ref extraUV, part ? used : default);
                if (tanArr != null)
                    arrays[(int)Mesh.ArrayType.Tangent] = part ? SurfaceSubset.Gather4(tanArr, used) : tanArr;
                if (colArr != null)
                    arrays[(int)Mesh.ArrayType.Color] = part ? SurfaceSubset.Gather(colArr, used) : colArr;
                if (boneArr != null && weightArr != null)
                {
                    arrays[(int)Mesh.ArrayType.Bones] = part ? SurfaceSubset.Gather4(boneArr, used) : boneArr;
                    arrays[(int)Mesh.ArrayType.Weights] = part ? SurfaceSubset.Gather4(weightArr, used) : weightArr;
                }

                if (part)
                {
                    arrays[(int)Mesh.ArrayType.Index] = Variant.CreateFrom(subset.Indices);
                }
                else
                {
                    var indices = new int[sourceCount];
                    System.Array.Copy(source, indices, sourceCount);
                    arrays[(int)Mesh.ArrayType.Index] = indices;
                }

                int before = arrayMesh.GetSurfaceCount();
                if (morphs == null)
                {
                    arrayMesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, NoBlendShapes, NoLods, uvFormat);
                    return arrayMesh.GetSurfaceCount() > before;
                }

                blendShapes = new global::Godot.Collections.Array<global::Godot.Collections.Array>();

                var sv = new Vector3[count];
                for (int s = 0; s < morphs.Names.Length; s++)
                {
                    var (normal, tangent) = morphs.Read(s, used, sv);
                    blendShapes.Add(ShapeArrays(arrays, shapeArrays, sv, normal, tangent));
                }

                arrayMesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, blendShapes, NoLods, uvFormat);
                return arrayMesh.GetSurfaceCount() > before;
            }
            finally
            {
                for (int i = 0; i < shapeArrays.Count; i++)
                    shapeArrays[i].Dispose();
                // Array<T> is a typed view over an untyped Array, the untyped one owns the storage
                if (blendShapes != null)
                    ((global::Godot.Collections.Array)blendShapes).Dispose();
                arrays.Dispose();
            }
        }
    }

    // first triangle index of each submesh across all triangle submeshes, for the hidden set
    private static int[] FirstTriangles(PhosMesh mesh)
    {
        var firstTriangle = new int[mesh.Submeshes.Count];
        int triangleCount = 0;
        for (int index = 0; index < mesh.Submeshes.Count; index++)
        {
            firstTriangle[index] = triangleCount;
            var sm = mesh.Submeshes[index];
            if (sm != null && sm.Topology == PhosTopology.Triangles)
                triangleCount += sm.IndexCount / 3;
        }
        return firstTriangle;
    }

    // a submesh's triangles minus the hidden ones, null when none of them is hidden
    private static int[]? KeptIndices(PhosSubmesh sm, int first, bool[]? hidden)
    {
        if (hidden == null)
            return null;
        int triangles = sm.IndexCount / 3;
        int keep = 0;
        for (int t = 0; t < triangles; t++)
            if (first + t >= hidden.Length || !hidden[first + t])
                keep++;
        if (keep == triangles)
            return null;
        var result = new int[keep * 3];
        int at = 0;
        var raw = sm.RawIndices;
        for (int t = 0; t < triangles; t++)
        {
            if (first + t < hidden.Length && hidden[first + t])
                continue;
            result[at++] = raw[t * 3];
            result[at++] = raw[t * 3 + 1];
            result[at++] = raw[t * 3 + 2];
        }
        return result;
    }

    // the surfaces BuildArrayMeshCore's loop makes, packed here and created in one call so vertex data goes up from
    // this worker, not queued on the render thread where a new body holds it for tens of bloody ms
    // null when any surface is outside the packer, then the loop builds it -xlinka
    private static ArrayMesh? BuildPacked(PhosMesh mesh, bool[]? hidden, Vector3[] positions, Vector3[]? nrmArr, Vector2[]? uvArr,
        Vector2[]? uv2Arr, float[]? tanArr, Color[]? colArr, int[]? boneArr, float[]? weightArr, SurfaceBlendShapes? morphs,
        out int[] surfaceSubmeshes)
    {
        surfaceSubmeshes = System.Array.Empty<int>();
        int vcount = mesh.VertexCount;
        var subset = new SurfaceSubset(vcount);
        var firstTriangle = FirstTriangles(mesh);
        var built = new List<int>();
        var surfaces = new List<global::Godot.Collections.Dictionary>();
        int dropped = 0;
        try
        {
            for (int index = 0; index < mesh.Submeshes.Count; index++)
            {
                var sm = mesh.Submeshes[index];
                if (sm == null || sm.IndexCount <= 0 || sm.Topology != PhosTopology.Triangles)
                    continue;
                int[]? kept = KeptIndices(sm, firstTriangle[index], hidden);
                if (kept != null && kept.Length == 0)
                    continue;
                if (built.Count >= MaxGodotMeshSurfaces)
                {
                    dropped++;
                    continue;
                }

                var source = kept ?? sm.RawIndices;
                int sourceCount = kept?.Length ?? sm.IndexCount;
                bool part = subset.Take(source, sourceCount);
                int[]? used = part ? subset.Vertices.ToArray() : null;
                int count = used?.Length ?? vcount;
                float[]? custom = null;
                bool extra = MeshUVChannels.Values(mesh, ref custom, out var customValues, used);
                var s = new SurfaceArrays
                {
                    Count = count,
                    Vertex = used != null ? SurfaceSubset.Gather(positions, used) : positions,
                    Normal = nrmArr == null ? null : used != null ? SurfaceSubset.Gather(nrmArr, used) : nrmArr,
                    UV = uvArr == null ? null : used != null ? SurfaceSubset.Gather(uvArr, used) : uvArr,
                    UV2 = uv2Arr == null ? null : used != null ? SurfaceSubset.Gather(uv2Arr, used) : uv2Arr,
                    Custom1 = extra ? customValues.ToArray() : null,
                    Flags = extra ? (long)MeshUVChannels.Format : 0,
                    Tangent = tanArr == null ? null : used != null ? SurfaceSubset.Gather4(tanArr, used) : tanArr,
                    Color = colArr == null ? null : used != null ? SurfaceSubset.Gather(colArr, used) : colArr,
                    Bones = boneArr == null || weightArr == null ? null : used != null ? SurfaceSubset.Gather4(boneArr, used) : boneArr,
                    Weights = boneArr == null || weightArr == null ? null : used != null ? SurfaceSubset.Gather4(weightArr, used) : weightArr,
                    Index = part ? subset.Indices.ToArray() : source,
                    IndexCount = sourceCount,
                    Shapes = morphs?.Names.Length ?? 0,
                };
                if (morphs != null)
                    s.Shape = (shape, into) => morphs.Read(shape, used, into);
                var packed = MeshSurfacePacker.Pack(s);
                if (packed == null)
                    return null;
                surfaces.Add(packed);
                built.Add(index);
            }
            if (surfaces.Count == 0)
                return null;

            var result = MeshSurfacePacker.Build(surfaces, morphs?.Names);
            if (result == null)
                return null;
            if (dropped > 0)
                LumoraLogger.Warn($"SkinnedMeshHook: mesh has {mesh.Submeshes.Count} submeshes but Godot caps a mesh at {MaxGodotMeshSurfaces} surfaces - {dropped} surface(s) past the cap will not render.");
            surfaceSubmeshes = built.ToArray();
            return result;
        }
        finally
        {
            MeshSurfacePacker.Release(surfaces);
        }
    }

    // main thread, assign the mesh, build the Skin which needs the Skeleton3D, mirror blendshape names, apply
    // material
    // falls back to a sync main-thread build if the worker build threw -xlinka
    private void FinalizeMeshFromAsset(SharedSkinnedMeshes.Lease? lease, SharedSkinnedMeshes.Bake? bake, int influences, PhosMesh mesh, MeshDataAsset asset,
        bool[]? hidden, int hideVersion)
    {
        _meshBuildInFlight = false;
        var made = lease?.Result ?? default;
        ArrayMesh built = made.Mesh!;
        int shapeCount = made.ShapeCount;
        int[] surfaceSubmeshes = made.SurfaceSubmeshes ?? System.Array.Empty<int>();
        if (built == null)
        {
            // the shared build threw so this renderer builds its own below on the main thread with every shape kept.
            // a baked build that threw isnt requested again on this mesh
            if (bake != null)
            {
                _bakeFailed = true;
                _wantedBake = null;
            }
            SharedSkinnedMeshes.Release(lease);
            lease = null;
            bake = null;
        }

        if (!MeshInstanceAlive || Owner.IsDestroyed)
        {
            SharedSkinnedMeshes.Release(lease);
            return; // hook/instance was torn down while the worker built
        }
        // went to sleep while the worker built, woken it builds again
        if (Owner.Dormant)
        {
            SharedSkinnedMeshes.Release(lease);
            return;
        }
        if (!ReferenceEquals(Owner.MeshAsset.Asset, asset) || !ReferenceEquals(asset.MeshData, mesh))
        {
            // the renderer changed assets while this worker ran. never let a late completion put the old mesh back,
            // schedule the current request without a user edit
            SharedSkinnedMeshes.Release(lease);
            Owner.World.RunSynchronously(() =>
            {
                if (!Owner.IsDestroyed)
                {
                    Owner.MeshDataChanged = true;
                    Owner.HookBindingComplete = false;
                    Owner.MarkChangeDirty();
                }
            });
            return;
        }

        // diagnostic, did the WORKER build succeed or are we rebuilding on the main thread, aka the fucking freeze -xlinka
        bool offThreadOk = built != null;
        long _finalizeStart = System.Diagnostics.Stopwatch.GetTimestamp();

        if (built == null)
        {
            try
            {
                built = BuildArrayMeshCore(mesh, hidden, null, influences, out shapeCount, out surfaceSubmeshes);
            }
            catch (System.Exception ex)
            {
                LumoraLogger.Error($"SkinnedMeshHook: main-thread fallback mesh build failed: {ex.Message}");
                return;
            }
        }

        var old = _arrayMesh;
        var oldLease = _meshLease;
        _arrayMesh = built;
        _meshLease = lease;
        TellGpuMesh((object?)lease?.Entry ?? built, mesh.VertexCount, shapeCount);
        _surfaceSubmeshes = surfaceSubmeshes;
        _submeshTotal = mesh.Submeshes.Count;
        _appliedBake = bake;
        _appliedInfluences = influences;
        _shapeMap = bake?.Kept;
        // skin first with the old mesh off. a mesh with a skin that has fewer binds than its bones is an engine error
        // per surface and a part swapping meshes hits it both ways, ffs
        // nothing draws in between
        _meshInstance.Mesh = null;
        BuildAndAssignSkinFromAsset(asset);
        _meshInstance.Mesh = _arrayMesh;
        if (!ReferenceEquals(old, built) || oldLease != null)
            LetGoOfMesh(old, oldLease);

        // Godot's cull box for a skinned instance follows the skeleton, so the margin only covers morphs -xlinka
        var restAabb = _arrayMesh.GetAabb();
        NoteStreamRest(restAabb);
        _meshInstance.ExtraCullMargin = restAabb.Size.Length();
        _cullBoxMesh = null;
        ApplyCullBox();

        // moving avatars take baked light probes without putting their rest pose into a bake
        _meshInstance.GIMode = GeometryInstance3D.GIModeEnum.Dynamic;

        // SyncFieldList writes need the world lock and this finalize runs off-lock via CallDeferred so ThreadCheck
        // throws
        // queued on the worlds sync action pass with a system bypass so it applies once equipped/host-owned -xlinka
        int nameCount = bake != null ? mesh.BlendShapeCount : shapeCount;
        if (nameCount > 0 && Owner.BlendShapeNames.Count != nameCount)
        {
            var names = new string[nameCount];
            for (int s = 0; s < nameCount; s++)
                names[s] = mesh.BlendShapes[s].Name;
            var owner = Owner;
            owner.World?.RunSynchronously(() =>
            {
                if (owner == null || owner.IsDestroyed)
                    return;
                using (owner.World?.DataModelPermissions?.EnterSystemBypass())
                {
                    owner.BlendShapeNames.Clear();
                    for (int s = 0; s < names.Length; s++)
                        owner.BlendShapeNames.Add(names[s]);
                    // never cleared, weights arrive with the component, package body sliders or a saves own, before
                    // the mesh does -xlinka
                    while (owner.BlendShapeWeights.Count > names.Length)
                        owner.BlendShapeWeights.RemoveAt(owner.BlendShapeWeights.Count - 1);
                    while (owner.BlendShapeWeights.Count < names.Length)
                        owner.BlendShapeWeights.Add(0f);
                }
                ApplyBlendShapeWeights();
            });
        }

        ApplyBlendShapeWeights();

        // real asset if loaded, else a non-latching fallback the update loop replaces once the lit asset loads
        ApplyMaterial();

        _appliedAsset = asset;
        _appliedMeshVcount = mesh.VertexCount;
        _appliedHideVersion = hideVersion;
        _appliedHidden = hidden;
        _meshApplied = true;
        Owner.HookBindingComplete = true;
        RefreshHide();
        RefreshEyeViewTwin();

        // another build asked for while this one was building because a shape started moving, build that now
        if (!Equals(_wantedBake, bake))
            ApplyMeshFromAsset(mesh, asset);
        else if (bake == null)
            ArmBake(mesh);

        // hidden triangles changed mid-build, rebuild with the new set
        if (hideVersion != Owner.LocalHideVersion && !SameHidden(hidden, Owner.LocallyHiddenTriangles))
        {
            var owner = Owner;
            owner.World?.RunSynchronously(() =>
            {
                if (!owner.IsDestroyed)
                {
                    owner.MeshDataChanged = true;
                    owner.MarkChangeDirty();
                }
            });
        }

        // HookBindingComplete stops the per-update re-drive so only this brings in the real material when textures land -xlinka
        RequeueWhilePlaceholderShown();
        if (!LumoraLogger.EnableDebug)
            return;
        double _finalizeMs = (System.Diagnostics.Stopwatch.GetTimestamp() - _finalizeStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        var aabb = _meshInstance.GetAabb();
        int surfaces = _arrayMesh?.GetSurfaceCount() ?? 0;
        int skeletonBones = (_skeleton != null && GodotObject.IsInstanceValid(_skeleton)) ? _skeleton.GetBoneCount() : -1;
        LumoraLogger.Debug($"SkinnedMeshHook '{Owner.Slot?.SlotName.Value}': {mesh.VertexCount} verts, {surfaces} surface(s), "
                       + $"{mesh.BlendShapeCount} shapes, {asset.BoneCount} bind bones vs {skeletonBones} skeleton bones | "
                       + $"visible={_meshInstance.Visible} enabled={Owner.Enabled} materials={Owner.Materials.Count} "
                       + $"aabb=({aabb.Size.X:F2},{aabb.Size.Y:F2},{aabb.Size.Z:F2}) at ({aabb.Position.X:F2},{aabb.Position.Y:F2},{aabb.Position.Z:F2}) "
                       // WHERE the godot node is and on which layers. visible=True still shows fuck all if the
                       // instance is elsewhere or on a layer the camera doesnt include -xlinka
                       + $"node=({_meshInstance!.GlobalPosition.X:F2},{_meshInstance.GlobalPosition.Y:F2},{_meshInstance.GlobalPosition.Z:F2}) "
                       + $"scale=({_meshInstance.Scale.X:F2},{_meshInstance.Scale.Y:F2},{_meshInstance.Scale.Z:F2}) "
                       + $"layers={_meshInstance.Layers} | "
                       + $"skelGlobalScale=({SkeletonGlobalScale().X:F4},{SkeletonGlobalScale().Y:F4},{SkeletonGlobalScale().Z:F4}) "
                       + $"skelGlobalPos=({SkeletonGlobalOrigin().X:F2},{SkeletonGlobalOrigin().Y:F2},{SkeletonGlobalOrigin().Z:F2}) | "
                       + $"offThreadBuild={offThreadOk}, finalize={_finalizeMs:F0}ms");
    }

    private Vector3 SkeletonGlobalScale()
        => (_skeleton != null && GodotObject.IsInstanceValid(_skeleton))
            ? _skeleton.GlobalTransform.Basis.Scale
            : Vector3.Zero;

    private Vector3 SkeletonGlobalOrigin()
        => (_skeleton != null && GodotObject.IsInstanceValid(_skeleton))
            ? _skeleton.GlobalTransform.Origin
            : Vector3.Zero;

    // rest joint nearest a point, ties broken toward the root so a neck goes to the chest, not a hair strand hanging
    // next to it
    private int NearestRestBone(Vector3 at)
    {
        int count = _skeleton.GetBoneCount();
        float nearest = float.MaxValue;
        for (int b = 0; b < count; b++)
            nearest = System.Math.Min(nearest, _skeleton.GetBoneGlobalRest(b).Origin.DistanceTo(at));
        float reach = nearest * 2f + 1e-4f;
        int best = 0, bestDepth = int.MaxValue;
        float bestDistance = float.MaxValue;
        for (int b = 0; b < count; b++)
        {
            float distance = _skeleton.GetBoneGlobalRest(b).Origin.DistanceTo(at);
            if (distance > reach)
                continue;
            int depth = 0;
            for (int p = _skeleton.GetBoneParent(b); p >= 0 && depth < 256; p = _skeleton.GetBoneParent(p))
                depth++;
            if (depth < bestDepth || (depth == bestDepth && distance < bestDistance))
            {
                best = b;
                bestDepth = depth;
                bestDistance = distance;
            }
        }
        return best;
    }

    // merged bones keep the mesh's bind indices and carry the old offset in their bind pose - xlinka
    private void BuildAndAssignSkinFromAsset(MeshDataAsset asset)
    {
        // runs deferred after an off-thread build, the skeleton may have been rebuilt and the old node freed, so revalidate
        if (!SkeletonAlive || !MeshInstanceAlive || asset.BoneCount == 0)
            return;

        // decoration, duplicate suffix or typo in a name is still the same joint, fuzzy match, dont collapse to the
        // root
        // Left_FirstToe against a Left_FirstToey slot would yank toe verts to the bloody origin. ambiguous matches are refused
        var matcher = new Lumora.Core.Assets.BoneNameMatcher();
        for (int b = 0; b < _skeleton.GetBoneCount(); b++)
            matcher.Add(BindNameOf(b), b);

        var bindBones = new int[asset.BoneCount];
        var bindPoses = new Transform3D[asset.BoneCount];
        int unresolved = 0;
        string firstUnresolved = string.Empty;
        int fuzzy = 0;
        for (int i = 0; i < asset.BoneCount; i++)
        {
            string boneName = asset.GetBoneName(i) ?? string.Empty;
            var bind = asset.GetBoneBindPose(i).ToGodot();
            var kind = Lumora.Core.Assets.BoneNameMatcher.MatchKind.Exact;
            int skelBone;
            if (TryMappedBone(boneName, out skelBone, out var correction))
            {
                bind = correction * bind;
            }
            else if (!matcher.TryResolve(boneName, out skelBone, out kind))
            {
                unresolved++;
                // a bone scaled to nothing has no inverse to take
                skelBone = bind.Basis.Determinant() != 0f ? NearestRestBone(bind.AffineInverse().Origin) : 0;
                if (unresolved == 1)
                    firstUnresolved = $"'{boneName}' rides '{_skeleton.GetBoneName(skelBone)}'";
                if (unresolved <= 8)
                    LumoraLogger.Debug($"SkinnedMeshHook: bind bone '{boneName}' not in skeleton - its verts ride '{_skeleton.GetBoneName(skelBone)}', resting beside it.");
                bind = _skeleton.GetBoneGlobalRest(skelBone).AffineInverse();
            }
            else if (kind != Lumora.Core.Assets.BoneNameMatcher.MatchKind.Exact)
            {
                fuzzy++;
                if (fuzzy <= 8)
                    LumoraLogger.Debug($"SkinnedMeshHook: bind bone '{boneName}' matched '{_skeleton.GetBoneName(skelBone)}' by {kind} - names differ, joint is the same.");
            }
            bindBones[i] = skelBone;
            bindPoses[i] = bind;
        }
        if (fuzzy > 8)
            LumoraLogger.Debug($"SkinnedMeshHook: {fuzzy} bind bones matched by name normalization.");
        if (unresolved > 0)
            LumoraLogger.Debug($"SkinnedMeshHook: {unresolved}/{asset.BoneCount} bind bones unresolved against skeleton '{_skeleton.Name}' ({_skeleton.GetBoneCount()} bones); first {firstUnresolved}; each rides the joint nearest where it rested.");

        // skinning canary, once per build. at rest GlobalBoneRest * BindPose has to be ~identity, origin ~0 and basis
        // det ~1, or that bones verts deform
        // scan ALL bones and flag bad ones BY NAME, catches a SUBSET like ears deforming while the body looks fine -xlinka
        int badBones = 0, checkedBones = 0;
        for (int i = 0; LumoraLogger.EnableDebug && i < asset.BoneCount; i++)
        {
            // a merged bind deliberately keeps the fitted offset so identity is not the expected rest - xlinka
            if (Owner.TryGetBoneBinding(asset.GetBoneName(i), out _, out _))
                continue;
            int skelBone = bindBones[i];
            if (skelBone < 0) continue;
            checkedBones++;
            var check = _skeleton.GetBoneGlobalRest(skelBone) * bindPoses[i];
            float originErr = check.Origin.Length();
            float detErr = System.Math.Abs(check.Basis.Determinant() - 1f);
            if (originErr > 0.02f || detErr > 0.05f)
            {
                badBones++;
                if (badBones <= 16)
                    LumoraLogger.Debug($"SkinnedMeshHook[skin-check]: BONE '{asset.GetBoneName(i)}' rest*bind NOT identity - originErr={originErr:F3} detErr={detErr:F3} (its verts deform).");
            }
        }
        if (badBones > 0 && SkinChecked(asset))
            LumoraLogger.Debug($"SkinnedMeshHook[skin-check]: {badBones}/{checkedBones} original binds FAIL rest*bind==identity on mesh '{Owner.Slot?.SlotName.Value}'.");
        else if (badBones == 0 && checkedBones > 0)
            LumoraLogger.Debug($"SkinnedMeshHook[skin-check]: {checkedBones} original binds OK at rest on mesh '{Owner.Slot?.SlotName.Value}'.");

        AssignSkin(bindBones, bindPoses);
    }

    // the skeleton hands out one Skin per bind table via SkeletonHook.ShareSkin, without the hook we make our own
    private SkeletonHook? _skinHost;
    private Skin? _hostedSkin;

    private void AssignSkin(int[] bones, Transform3D[] poses)
    {
        NoteStreamBinds(bones, poses);
        _bindBones = bones;
        _bindPoses = poses;
        _wornAnchors = HiddenAnchors();
        WearSkin();
    }

    // HIDDEN FROM EVERY VIEW
    // each hidden bind goes to one bone at no size, so its part is a point and the shadow goes with it like a rigid
    // part scaled to nothing. other meshes on the same skeleton keep the bone and nothing is drawn twice -xlinka
    private readonly List<LocalViewOverride> _hides = new();
    private int[]? _bindBones;
    private Transform3D[]? _bindPoses;
    // the bone each bind went to, -1 for one that draws. null = nothing hidden
    private int[]? _wornAnchors;

    public void AddHide(LocalViewOverride view)
    {
        if (view == null || _hides.Contains(view))
            return;
        _hides.Add(view);
        RefreshHide();
    }

    public void RemoveHide(LocalViewOverride view)
    {
        if (view != null && _hides.Remove(view))
            RefreshHide();
    }

    public void RefreshHide()
    {
        if (_bindBones == null || !MeshInstanceAlive || !SkeletonAlive || _meshInstance.Skin == null)
            return;
        var anchors = HiddenAnchors();
        if (SkinHide.Same(anchors, _wornAnchors))
            return;
        _wornAnchors = anchors;
        WearSkin();
        if (_twin is { Alive: true } twin)
        {
            twin.Instance.Skin = _meshInstance.Skin;
            twin.Shadow.Skin = _meshInstance.Skin;
        }
    }

    private int[]? HiddenAnchors()
    {
        if (_hides.Count == 0 || _bindBones == null || _skeletonHook == null || !SkeletonAlive)
            return null;
        _hides.RemoveAll(v => v == null || v.IsDestroyed || v.Slot == null || v.Slot.IsDestroyed);
        int[]? anchors = null;
        var bones = new List<int>();
        foreach (var view in _hides)
        {
            bones.Clear();
            CollectCollapsedBones(view, bones);
            anchors = SkinHide.Anchor(_bindBones, bones, _skeletonHook.GetBoneIndex(view.Slot), anchors);
        }
        return anchors;
    }

    private void WearSkin()
    {
        var bones = _bindBones!;
        var poses = _bindPoses!;
        if (_wornAnchors != null)
            (bones, poses) = SkinHide.Binds(bones, poses, _wornAnchors);
        var host = OwnSkeletonHook;
        Skin skin;
        if (host != null)
        {
            skin = host.ShareSkin(bones, poses);
        }
        else
        {
            skin = new Skin();
            skin.SetBindCount(bones.Length);
            for (int i = 0; i < bones.Length; i++)
            {
                skin.SetBindBone(i, bones[i]);
                skin.SetBindPose(i, poses[i]);
            }
        }
        _meshInstance.Skin = skin;
        LetGoOfSkin();
        _skinHost = host;
        _hostedSkin = host != null ? skin : null;
    }

    private void LetGoOfSkin()
    {
        _skinHost?.ReleaseSkin(_hostedSkin);
        _skinHost = null;
        _hostedSkin = null;
    }

    private static readonly HashSet<string> _skinChecked = new();

    private static bool SkinChecked(MeshDataAsset asset)
    {
        string key = asset.AssetURL?.OriginalString ?? asset.GetHashCode().ToString();
        lock (_skinChecked)
            return _skinChecked.Add(key);
    }

    // EYE-VIEW TWIN

    public void AddEyeViewCollapse(LocalViewOverride view)
    {
        if (view == null || _eyeCollapses.Contains(view))
            return;
        _eyeCollapses.Add(view);
        RefreshEyeViewTwin();
    }

    public void RemoveEyeViewCollapse(LocalViewOverride view)
    {
        if (view != null && _eyeCollapses.Remove(view))
            RefreshEyeViewTwin();
    }

    // the hide's slot gained or lost something, a head part off or back. the twin goes again only if the bones
    // under it changed, the full refresh reads every vertex
    public void RefreshEyeViewCollapse()
    {
        if (_eyeCollapses.Count == 0)
            return;
        if (_twin is { Alive: true } twin && _skeletonHook != null)
        {
            var now = new List<int>();
            foreach (var view in _eyeCollapses)
            {
                if (view != null && !view.IsDestroyed && view.Slot != null)
                    CollectCollapsedBones(view, now);
            }
            var held = twin.CollapsedBones;
            if (now.Count == held.Count && now.TrueForAll(bone => System.Linq.Enumerable.Contains(held, bone)))
                return;
        }
        RefreshEyeViewTwin();
    }

    private void CollectCollapsedBones(LocalViewOverride view, List<int> collapsed)
    {
        _skeletonHook.CollectBonesUnder(view.Slot, collapsed);
        var mesh = _appliedAsset?.MeshData;
        // use the binds as built, a hidden one points at another bone by now
        var binds = _bindBones;
        if (mesh == null || binds == null || !SkeletonAlive)
            return;

        // A linked mesh can bind a different skeleton index for the same slot.
        int count = System.Math.Min(mesh.BoneCount, binds.Length);
        for (int i = 0; i < count; i++)
        {
            if (!view.Covers(Owner.ResolveBone(mesh, i)))
                continue;
            int index = binds[i];
            if (index >= 0 && index < _skeleton.GetBoneCount() && !collapsed.Contains(index))
                collapsed.Add(index);
        }
    }

    private void RefreshEyeViewTwin()
    {
        _eyeCollapses.RemoveAll(v => v == null || v.IsDestroyed || v.Slot == null || v.Slot.IsDestroyed);

        bool wanted = _eyeCollapses.Count > 0
            && MeshInstanceAlive && SkeletonAlive && _skeletonBound && _meshApplied
            && _arrayMesh != null && _skeletonHook != null;

        if (!wanted)
        {
            DestroyEyeViewTwin(logIt: true);
            return;
        }

        if (_twin != null && !_twin.Alive)
            DestroyEyeViewTwin(logIt: false);

        // whole subtree, a head, ears or visor rigged to a copy of the armature carry none of the bodys bones -xlinka
        var collapsed = new List<int>(_eyeCollapses.Count);
        foreach (var view in _eyeCollapses)
            CollectCollapsedBones(view, collapsed);
        // nothing to collapse, a stale registration or the override on a slot the importer never made a bone, means
        // the twin is a second draw of the whole body for fuck all
        if (collapsed.Count == 0 || !MeshTouchesCollapsed(collapsed))
        {
            DestroyEyeViewTwin(logIt: true);
            return;
        }

        if (_twin == null && !CreateEyeViewTwin())
            return;

        _twin!.SetCollapsedBones(collapsed);
        // collapse now not on the skeletons next pass, eyes draw the twin this frame, else a frame inside the head
        _twin.FinishPoses();
        MirrorTwinAppearance();
    }

    private bool MeshTouchesCollapsed(List<int> collapsed)
    {
        var skin = MeshInstanceAlive ? _meshInstance.Skin : null;
        var mesh = _appliedAsset?.MeshData;
        if (skin == null || mesh == null || !mesh.HasBoneBindings || !SkeletonAlive)
            return true;

        int bones = _skeleton.GetBoneCount();
        var hidden = new bool[bones];
        foreach (int index in collapsed)
        {
            if (index >= 0 && index < bones)
                hidden[index] = true;
        }
        // parents come before children in the bone table, one pass carries a collapse down the tree
        for (int b = 0; b < bones; b++)
        {
            int parent = _skeleton.GetBoneParent(b);
            if (parent >= 0 && hidden[parent])
                hidden[b] = true;
        }

        int binds = skin.GetBindCount();
        var bindHidden = new bool[binds];
        bool any = false;
        for (int i = 0; i < binds; i++)
        {
            int bone = skin.GetBindBone(i);
            if (bone >= 0 && bone < bones && hidden[bone])
                any = bindHidden[i] = true;
        }
        if (!any)
            return false;

        var bindings = mesh.RawBoneBindings;
        int count = System.Math.Min(mesh.VertexCount, bindings?.Length ?? 0);
        for (int v = 0; v < count; v++)
        {
            var b = bindings![v];
            if (Hits(b.boneIndices.x, b.boneWeights.x) || Hits(b.boneIndices.y, b.boneWeights.y)
                || Hits(b.boneIndices.z, b.boneWeights.z) || Hits(b.boneIndices.w, b.boneWeights.w))
                return true;
        }
        return false;

        bool Hits(float index, float weight)
        {
            int i = (int)index;
            return weight > 0f && i >= 0 && i < binds && bindHidden[i];
        }
    }

    private bool CreateEyeViewTwin()
    {
        var twinSkeleton = _skeletonHook!.CreateTwinSkeleton();
        if (twinSkeleton == null)
            return false;

        var instance = new MeshInstance3D
        {
            Name = "EyeViewInstance",
            Mesh = _arrayMesh,
            Skin = _meshInstance.Skin,
            Layers = (uint)RenderHelper.EYES_ONLY_LAYER,
            // the shadow copy casts instead, head and all
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            GIMode = GeometryInstance3D.GIModeEnum.Dynamic,
            ExtraCullMargin = _meshInstance.ExtraCullMargin,
            CustomAabb = _meshInstance.CustomAabb,
            Transform = Transform3D.Identity,
        };
        twinSkeleton.AddChild(instance);
        instance.Skeleton = new NodePath("..");

        EyeViewShadows.Drop(_meshInstance);
        // on the real skeleton, the head it casts isnt collapsed
        var shadow = EyeViewShadows.Create("EyeViewShadow");
        shadow.Mesh = _arrayMesh;
        shadow.Skin = _meshInstance.Skin;
        shadow.ExtraCullMargin = _meshInstance.ExtraCullMargin;
        shadow.CustomAabb = _meshInstance.CustomAabb;
        _skeleton.AddChild(shadow);
        shadow.Skeleton = new NodePath("..");

        _twin = new EyeViewTwin(twinSkeleton, instance, shadow);
        _twinMesh = _arrayMesh;
        _skeletonHook.RegisterTwin(_twin);
        _twinInstanceId = instance.GetInstanceId();
        _drawnBy[_twinInstanceId] = this;

        // eyes draw the twin, move the real instance to layers the eyes skip
        if (!_realLayersSwapped)
        {
            _realLayersOwnedElsewhere = _meshInstance.Layers == (uint)RenderHelper.LOCAL_HEAD_LAYER;
            _realLayersBeforeTwin = _meshInstance.Layers;
            _realLayersSwapped = true;
        }
        _meshInstance.Layers = (uint)RenderHelper.LOCAL_HEAD_LAYER;

        var bones = new System.Text.StringBuilder();
        foreach (var view in _eyeCollapses)
        {
            if (bones.Length > 0) bones.Append(", ");
            bones.Append(view.Slot?.SlotName.Value);
        }
        LumoraLogger.Debug($"LocalViewOverride: eye-view twin for '{Owner.Slot?.SlotName.Value}' collapsing '{bones}'");
        return true;
    }

    private void DestroyEyeViewTwin(bool logIt)
    {
        if (_twin != null)
        {
            _skeletonHook?.UnregisterTwin(_twin);
            _drawnBy.Remove(_twinInstanceId);
            _twinInstanceId = 0;
            _twin.Free();
            if (logIt)
                LumoraLogger.Debug($"LocalViewOverride: eye-view twin for '{Owner?.Slot?.SlotName.Value}' released");
            _twin = null;
            _twinMesh = null;
        }

        if (_realLayersSwapped)
        {
            if (MeshInstanceAlive && !_realLayersOwnedElsewhere)
                _meshInstance.Layers = _realLayersBeforeTwin;
            _realLayersSwapped = false;
            _realLayersOwnedElsewhere = false;
        }
    }

    private void MirrorTwinAppearance()
    {
        if (_twin == null || !_twin.Alive || !MeshInstanceAlive || _arrayMesh == null)
            return;

        var twin = _twin.Instance;
        var shadow = _twin.Shadow;
        if (!ReferenceEquals(_twinMesh, _arrayMesh))
        {
            twin.Mesh = _arrayMesh;
            shadow.Mesh = _arrayMesh;
            _twinMesh = _arrayMesh;
        }
        var skin = _meshInstance.Skin;
        if (twin.Skin != skin)
            twin.Skin = skin;
        if (shadow.Skin != skin)
            shadow.Skin = skin;
        twin.ExtraCullMargin = _meshInstance.ExtraCullMargin;
        // the copy casts, so a write it does not need re-renders the lights around the body
        if (shadow.ExtraCullMargin != _meshInstance.ExtraCullMargin)
            shadow.ExtraCullMargin = _meshInstance.ExtraCullMargin;
        var box = _meshInstance.CustomAabb;
        if (twin.CustomAabb != box)
            twin.CustomAabb = box;
        if (shadow.CustomAabb != box)
            shadow.CustomAabb = box;
        _twin.Follow(_meshInstance.Visible, _appliedShadow);
        VisibleRange.ApplyTo(twin);
        VisibleRange.ApplyTo(shadow);

        int surfaces = _arrayMesh.GetSurfaceCount();
        for (int surface = 0; surface < surfaces; surface++)
        {
            var material = _meshInstance.GetSurfaceOverrideMaterial(surface);
            twin.SetSurfaceOverrideMaterial(surface, material);
            if (!ReferenceEquals(shadow.GetSurfaceOverrideMaterial(surface), material))
                shadow.SetSurfaceOverrideMaterial(surface, material);
        }
        // a twin made after the last apply takes the overlay slot as well, the shadow copy only the body's own pass
        if (!ReferenceEquals(twin.MaterialOverlay, _meshInstance.MaterialOverlay))
            twin.MaterialOverlay = _meshInstance.MaterialOverlay;
        if (!ReferenceEquals(shadow.MaterialOverlay, _extraOverlay))
            shadow.MaterialOverlay = _extraOverlay;

        ApplyBlendShapeWeights();
    }

    public override void Destroy(bool destroyingWorld)
    {
        ItemPasses.Forget(Owner);
        TextureStreaming.Unwear(this);
        if (_posedFrom != null)
        {
            _posedFrom.PosesPushed -= OnSkeletonPosed;
            _posedFrom = null;
        }
        _extraPasses.Drop();
        if (!destroyingWorld)
            DestroyEyeViewTwin(logIt: false);
        _drawnBy.Remove(_meshInstanceId);
        _drawnBy.Remove(_twinInstanceId);
        _eyeCollapses.Clear();
        _hides.Clear();
        _twin = null;
        _twinMesh = null;

        if (!destroyingWorld && _meshInstance != null && GodotObject.IsInstanceValid(_meshInstance))
        {
            _meshInstance.QueueFree();
        }

        LetGoOfMesh(_arrayMesh, _meshLease);
        _meshLease = null;
        TellGpuMesh(null, 0, 0);
        LetGoOfSkin();

        _meshInstance = null!;
        _arrayMesh = null!;
        _skeletonHook = null!;
        _skeleton = null!;
        _boneIndexMap.Clear();

        base.Destroy(destroyingWorld);
    }
}
