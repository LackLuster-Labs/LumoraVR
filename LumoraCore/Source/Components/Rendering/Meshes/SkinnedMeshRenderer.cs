// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering")]
public partial class SkinnedMeshRenderer : ImplementableComponent, ICustomMemberNameSource
{
    // BONE REFERENCES

    // bone index i in mesh data = Bones[i]
    // readonly fields never properties, member discovery only sees init-only ISyncMember fields and a list it cant
    // see never gets initialized before OnAwake, replicated or saved. dont fuck with it -xlinka
    public readonly SyncRefList<Slot> Bones = new();

    public readonly SyncFieldList<string> BoneNames = new();

    public readonly SyncRef<SkeletonBuilder> Skeleton = null!;

    // MUST be an AssetRef, StaticAssetProvider only loads while AssetReferenceCount > 0
    // AssetRef.AssetUpdated also re-fires ApplyChanges when the async decode finishes -xlinka
    public readonly AssetRef<MeshDataAsset> MeshAsset = null!;

    // MESH DATA

    public readonly SyncFieldList<float3> Vertices = new();

    public readonly SyncFieldList<float3> Normals = new();

    public readonly SyncFieldList<float2> UVs = new();

    public readonly SyncFieldList<int> Indices = new();

    // up to 4 bones per vertex, indices into Bones
    public readonly SyncFieldList<int4> BoneIndices = new();

    public readonly SyncFieldList<float4> BoneWeights = new();

    // BLENDSHAPES (morph targets, e.g. facial expressions / visemes / blink)

    // mesh-level, shared across surfaces of a mesh
    public readonly SyncFieldList<string> BlendShapeNames = new();

    // flattened, shape k occupies [k*VertexCount, (k+1)*VertexCount)
    // stored as reported so the round-trip honors BlendShapeMode
    public readonly SyncFieldList<float3> BlendShapeVertices = new();

    // per-shape vertex NORMAL deltas, flattened like BlendShapeVertices. empty when the model had none,
    // when present the hook morphs normals too so lighting follows the expression -xlinka
    public readonly SyncFieldList<float3> BlendShapeNormals = new();

    // true when normal morph deltas are present for every shape vertex, so the hook morphs normals too
    public bool HasBlendShapeNormals => BlendShapeVertices.Count > 0 && BlendShapeNormals.Count == BlendShapeVertices.Count;

    // 0..1 on the slider each row gets, rows named for the shapes through GetMemberName, one weight per mesh shape.
    // driven by expression/viseme/blink drivers
    // a typed weight can go past either end, over 1 overdrives a shape and under 0 pushes it the other way -xlinka
    [Range(0f, 1f, "F2", soft: true)]
    public readonly SyncFieldList<float> BlendShapeWeights = new();

    // 0 = Normalized, 1 = Relative (Godot Mesh.BlendShapeMode)
    public readonly Sync<int> BlendShapeMode = new();

    // shapes a user broke the automatic hold on. nothing that claims shapes takes these again, face parts, switches,
    // curves, links, the imported animator, but a real drive still can
    // by name so a reimport keeps them -xlinka
    public readonly SyncFieldList<string> ShapesLeftAlone = new();

    // set when only weights changed, so the hook reapplies weights without a full mesh rebuild
    public bool BlendWeightsChanged { get; set; }

    public int BlendShapeCount => BlendShapeNames.Count;

    public string BlendShapeName(int index)
        => (index >= 0 && index < BlendShapeNames.Count) ? BlendShapeNames[index] : null!;

    public int GetBlendShapeIndex(string name)
    {
        for (int i = 0; i < BlendShapeNames.Count; i++)
        {
            if (string.Equals(BlendShapeNames[i], name, System.StringComparison.Ordinal))
                return i;
        }
        return -1;
    }

    // the shape's own weight, under whatever a claim shows over it
    public float GetBlendShapeWeight(int index)
    {
        if (index < 0 || index >= BlendShapeWeights.Count)
            return 0f;
        return ShowOf(index) is { IsLinkValid: true } show ? show.Stored : BlendShapeWeights[index];
    }

    public void SetBlendShapeWeight(int index, float weight)
    {
        if (index < 0 || index >= BlendShapeWeights.Count)
            return;
        // under a claim this is the weight it comes back to, the field itself shows the claim
        if (ShowOf(index) is { IsLinkValid: true } show)
        {
            show.Stored = weight;
            return;
        }
        if (BlendShapeWeights[index] == weight)
            return;
        BlendShapeWeights[index] = weight;
        BlendWeightsChanged = true;
        RunApplyChanges();
    }

    public void SetBlendShapeWeight(string name, float weight)
        => SetBlendShapeWeight(GetBlendShapeIndex(name), weight);

    // one weight per mesh shape so rows are shape names and the inspector cant add, remove or reorder, the index IS the shape
    public string? GetMemberName(ISyncMember element)
    {
        if (element is not Sync<float> weight || !ReferenceEquals(weight.Parent, BlendShapeWeights))
            return null;
        int index = BlendShapeWeights.IndexOfElement(weight);
        return index >= 0 ? BlendShapeName(index) : null;
    }

    public bool OwnsCollectionShape(ISyncMember collection) => ReferenceEquals(collection, BlendShapeWeights);

    // the list only reports adds and removes and a field edit skips SetBlendShapeWeight, so hook each elements change
    // ourselves, ffs -xlinka
    private void HookBlendShapeWeightElements(int index, int count)
    {
        for (int i = index; i < index + count && i < BlendShapeWeights.Count; i++)
        {
            var element = BlendShapeWeights.GetElement(i);
            element.OnChanged += OnBlendShapeWeightChanged;
            element.Changed += OnBlendShapeWeightLinkChanged;
            if (IsBuilderDriven(element))
                _drivenWeights.Add(element);
        }
    }

    private void UnhookBlendShapeWeightElements(int index, int count)
    {
        for (int i = index; i < index + count && i < BlendShapeWeights.Count; i++)
        {
            var element = BlendShapeWeights.GetElement(i);
            element.OnChanged -= OnBlendShapeWeightChanged;
            element.Changed -= OnBlendShapeWeightLinkChanged;
            _drivenWeights.Remove(element);
            if (ShowOf(i) is { } show && ReferenceEquals(show.Target, element))
            {
                _shows![i] = null;
                show.Dispose();
            }
        }
    }

    private void OnBlendShapeWeightChanged(float value)
    {
        BlendWeightsChanged = true;
        RunApplyChanges();
    }

    // a drive on a weight, a script drive, a copy or a toggle, is the builders, it shows over whatever a face part
    // guessed for that shape and the face part takes the shape back once the drive goes -xlinka
    public bool IsShapeDriven(int index)
        => index >= 0 && index < BlendShapeWeights.Count && IsBuilderDriven(BlendShapeWeights.GetElement(index));

    // a claim showing itself in the field is not somebody's drive
    private static bool IsBuilderDriven(Sync<float> weight) => weight.IsDriven && weight.ActiveLink is not IYieldingLink;

    private readonly HashSet<Sync<float>> _drivenWeights = new(ReferenceEqualityComparer.Instance);
    private List<Avatar.IFaceDriver>? _faceParts;

    // fires on value writes too, so only a change of driven state goes further
    private void OnBlendShapeWeightLinkChanged(IChangeable changed)
    {
        if (changed is not Sync<float> weight)
            return;
        bool flipped = IsBuilderDriven(weight) ? _drivenWeights.Add(weight) : _drivenWeights.Remove(weight);
        if (!flipped)
            return;
        BlendWeightsChanged = true;
        RunApplyChanges();
        TellFaceParts();
    }

    private void TellFaceParts()
    {
        if (_faceParts == null)
            return;
        for (int i = _faceParts.Count - 1; i >= 0; i--)
        {
            var part = _faceParts[i];
            if (part is IWorldElement { IsDestroyed: true })
                _faceParts.RemoveAt(i);
            else
                part.FaceShapesChanged();
        }
    }

    private void NoteFacePart(Avatar.IFaceDriver part)
    {
        _faceParts ??= new List<Avatar.IFaceDriver>();
        if (!_faceParts.Contains(part))
            _faceParts.Add(part);
    }

    // local per-frame override buffer for blink/viseme/expression drivers. every peer runs them from replicated
    // inputs like voice and timers
    // so sending per-frame weights is pure churn, same as the IK bone writes
    private float[]? _runtimeWeights;

    // one owner per shape, higher priority wins regardless of resolve order, drivers re-check at drive time
    // local only, drivers run on every peer from replicated inputs -xlinka
    public const int BlendShapePriorityBlink = 30;
    public const int BlendShapePriorityEye = 25;
    public const int BlendShapePriorityGesture = 22;
    public const int BlendShapePriorityViseme = 20;
    public const int BlendShapePriorityToggle = 15;
    public const int BlendShapePriorityRest = 12;
    // face-tracking shapes the avatar names explicitly beat the same driver's by-name guesses
    public const int BlendShapePriorityNamedExpression = 11;
    public const int BlendShapePriorityExpression = 10;

    private object?[]? _blendShapeOwners;
    private int[]? _blendShapeOwnerPriority;

    // every claim shows in its weight field through a local-only drive owned by the claimer so the slider moves with
    // what the mesh draws, reads as driven and Open Driver finds who holds it
    // nothing gets sent and any real drive takes the field off it, thats YieldingDrive -xlinka
    private YieldingDrive<float>?[]? _shows;

    private YieldingDrive<float>? ShowOf(int index)
        => _shows != null && index >= 0 && index < _shows.Length ? _shows[index] : null;

    // succeeds if unclaimed, already yours, or your priority beats the owners which is a steal. call from the drivers resolve pass
    public bool ClaimBlendShape(int index, object owner, int priority)
    {
        if (owner == null || index < 0 || index >= BlendShapeNames.Count)
            return false;
        if (owner is Avatar.IFaceDriver face)
        {
            NoteFacePart(face);
            if (IsShapeDriven(index))
                return false;
        }
        if (IsLeftAlone(index))
            return false;
        EnsureClaimArrays();
        var current = _blendShapeOwners![index];
        if (current == null || ReferenceEquals(current, owner) || priority > _blendShapeOwnerPriority![index])
        {
            _blendShapeOwners[index] = owner;
            _blendShapeOwnerPriority![index] = priority;
            if (!ReferenceEquals(current, owner))
                ShowClaim(index);
            return true;
        }
        return false;
    }

    // a new holder gets its own drive, so Open Driver names it. the weight under a stolen claim stays the same
    private void ShowClaim(int index)
    {
        var old = _shows![index];
        float stored = old is { IsLinkValid: true } ? old.Stored : StoredOf(index);
        if (old != null)
        {
            _shows[index] = null;
            old.Dispose();
        }
        _showRefused![index] = false;
        _shows[index] = MakeShow(index, stored);
    }

    private float StoredOf(int index) => index < BlendShapeWeights.Count ? BlendShapeWeights[index] : 0f;

    // a free field that still won't take the drive isn't retried every frame, each try allocates
    private bool[]? _showRefused;

    // null while something else holds the field, the weights list is short of the shape, or the world is not running
    private YieldingDrive<float>? MakeShow(int index, float stored)
    {
        if (index >= BlendShapeWeights.Count || _showRefused![index] || World is not { State: Lumora.Core.World.WorldState.Running })
            return null;
        var element = BlendShapeWeights.GetElement(index);
        if (element.ActiveLink != null)
            return null;
        var by = _blendShapeOwners![index] as IWorldElement;
        var show = YieldingDrive<float>.Over(element, by is { IsDestroyed: false } ? by : this, stored);
        _showRefused[index] = show == null;
        return show;
    }

    private void DropShow(int index)
    {
        if (ShowOf(index) is not { } show)
            return;
        _shows![index] = null;
        show.LetGo();
    }

    private void DropShows(bool restore)
    {
        if (_shows == null)
            return;
        for (int i = 0; i < _shows.Length; i++)
        {
            var show = _shows[i];
            if (show == null)
                continue;
            _shows[i] = null;
            if (restore)
                show.LetGo();
            else
                show.Dispose();
        }
    }

    private bool[]? _leftAlone;
    private bool _leftAloneStale = true;
    private bool _leftAloneChanged;

    private bool IsLeftAlone(int index)
    {
        if (ShapesLeftAlone.Count == 0)
            return false;
        if (_leftAloneStale || _leftAlone == null || _leftAlone.Length != BlendShapeNames.Count)
            MapLeftAlone();
        return index < _leftAlone!.Length && _leftAlone[index];
    }

    private void MapLeftAlone()
    {
        int n = BlendShapeNames.Count;
        if (_leftAlone == null || _leftAlone.Length != n)
            _leftAlone = new bool[n];
        else
            System.Array.Clear(_leftAlone);
        for (int i = 0; i < ShapesLeftAlone.Count; i++)
        {
            int shape = GetBlendShapeIndex(ShapesLeftAlone[i]);
            if (shape >= 0)
                _leftAlone[shape] = true;
        }
        _leftAloneStale = false;
    }

    private void OnLeftAloneElementChanged(IChangeable changed) => NoteLeftAloneChanged();

    private void NoteLeftAloneChanged()
    {
        _leftAloneStale = true;
        _leftAloneChanged = true;
    }

    private void HookLeftAloneElements(int index, int count)
    {
        for (int i = index; i < index + count && i < ShapesLeftAlone.Count; i++)
            ShapesLeftAlone.GetElement(i).Changed += OnLeftAloneElementChanged;
        if (count > 0)
            NoteLeftAloneChanged();
    }

    private void UnhookLeftAloneElements(int index, int count)
    {
        for (int i = index; i < index + count && i < ShapesLeftAlone.Count; i++)
            ShapesLeftAlone.GetElement(i).Changed -= OnLeftAloneElementChanged;
        NoteLeftAloneChanged();
    }

    // deferred to the next update since the list can change mid decode. a shape just left alone loses its claim on every
    // machine, one given back is offered to the face parts again
    private void ApplyLeftAlone()
    {
        _leftAloneChanged = false;
        if (_blendShapeOwners != null)
        {
            for (int i = 0; i < _blendShapeOwners.Length; i++)
            {
                if (_blendShapeOwners[i] == null || !IsLeftAlone(i))
                    continue;
                _blendShapeOwners[i] = null;
                _blendShapeOwnerPriority![i] = 0;
                DropShow(i);
                BlendWeightsChanged = true;
            }
        }
        RunApplyChanges();
        TellFaceParts();
    }

    // the synced weight shows again after this. a driver that stops has to release its claims
    // or the shape freezes at its last write and the slider does fuck all -xlinka
    public void ReleaseBlendShape(int index, object owner)
    {
        if (_blendShapeOwners == null || index < 0 || index >= _blendShapeOwners.Length
            || !ReferenceEquals(_blendShapeOwners[index], owner))
            return;
        _blendShapeOwners[index] = null;
        _blendShapeOwnerPriority![index] = 0;
        DropShow(index);
        BlendWeightsChanged = true;
        RunApplyChanges();
    }

    // true while a face part, the animator or anything else holds this shape, then it moves on this machine
    public bool IsShapeClaimed(int index)
        => _blendShapeOwners != null && index >= 0 && index < _blendShapeOwners.Length && _blendShapeOwners[index] != null;

    // what this renderer holds on the gpu, set by its hook when a mesh lands or goes. the build it draws, one object
    // for every renderer sharing that build, with its bytes, plus the skinned output thats its alone -xlinka
    public object? GpuMesh { get; set; }
    public long GpuMeshBytes { get; set; }
    public long GpuOwnBytes { get; set; }

    // check at drive time so a stolen shape isn't written by the previous owner
    public bool OwnsBlendShape(int index, object owner)
        => _blendShapeOwners != null && index >= 0 && index < _blendShapeOwners.Length
           && ReferenceEquals(_blendShapeOwners[index], owner);

    private void EnsureClaimArrays()
    {
        int n = BlendShapeNames.Count;
        if (_blendShapeOwners == null || _blendShapeOwners.Length != n)
        {
            DropShows(restore: true);
            _blendShapeOwners = new object?[n];
            _blendShapeOwnerPriority = new int[n];
            _shows = new YieldingDrive<float>?[n];
            _showRefused = new bool[n];
        }
    }

    // local only, never sent, for per-frame animation
    public void DriveBlendShapeWeight(int index, float weight)
    {
        if (index < 0 || index >= BlendShapeNames.Count)
            return;
        if (_runtimeWeights == null || _runtimeWeights.Length != BlendShapeNames.Count)
            System.Array.Resize(ref _runtimeWeights, BlendShapeNames.Count);
        bool moved = _runtimeWeights[index] != weight;
        _runtimeWeights[index] = weight;
        // a field that moved already queued a redraw on the hook
        if (ShowWeight(index, weight) || !moved)
            return;
        BlendWeightsChanged = true;
        RunApplyChanges();
    }

    // true when the field moved. a real drive taking the field drops this claim's show until the field is free again
    private bool ShowWeight(int index, float weight)
    {
        if (_shows == null || _blendShapeOwners == null || index >= _shows.Length || index >= _blendShapeOwners.Length
            || _blendShapeOwners[index] == null)
            return false;
        var show = _shows[index];
        if (show != null && !show.IsLinkValid)
        {
            _shows[index] = null;
            show.Dispose();
            show = null;
        }
        show ??= _shows[index] = MakeShow(index, StoredOf(index));
        if (show == null)
            return false;
        var field = show.Target;
        float before = field?.Value ?? weight;
        show.SetValue(weight);
        return before != weight;
    }

    public void DriveBlendShapeWeight(string name, float weight)
        => DriveBlendShapeWeight(GetBlendShapeIndex(name), weight);

    // override buffer spans the whole shape set once a driver writes, gate on ownership or unclaimed shapes read 0
    // a face part still holding a shape that just got driven shows the drive until its next resolve -xlinka
    public float GetEffectiveBlendShapeWeight(int index)
    {
        if (_runtimeWeights != null && _blendShapeOwners != null
            && index >= 0 && index < _runtimeWeights.Length && index < _blendShapeOwners.Length
            && _blendShapeOwners[index] is { } owner && !(owner is Avatar.IFaceDriver && IsShapeDriven(index)))
            return _runtimeWeights[index];
        return (index >= 0 && index < BlendShapeWeights.Count) ? BlendShapeWeights[index] : 0f;
    }

    // called at import, names.Length shapes with VertexCount verts each
    public void SetBlendShapes(string[]? names, float3[]? flattenedVertices, int mode)
        => SetBlendShapes(names, flattenedVertices, null, mode);

    // flattenedNormals must line up 1:1 with flattenedVertices or is ignored -xlinka
    public void SetBlendShapes(string[]? names, float3[]? flattenedVertices, float3[]? flattenedNormals, int mode)
    {
        DropShows(restore: false);
        BlendShapeNames.Clear();
        BlendShapeVertices.Clear();
        BlendShapeNormals.Clear();
        BlendShapeWeights.Clear();
        // shape set changed, drop ownership so drivers re-claim against the new indices
        _blendShapeOwners = null;
        _blendShapeOwnerPriority = null;
        _shows = null;
        _showRefused = null;

        if (names == null || names.Length == 0 || flattenedVertices == null)
            return;

        BlendShapeMode.Value = mode;
        foreach (var n in names)
        {
            BlendShapeNames.Add(n);
            BlendShapeWeights.Add(0f);
        }
        foreach (var v in flattenedVertices)
            BlendShapeVertices.Add(v);

        if (flattenedNormals != null && flattenedNormals.Length == flattenedVertices.Length)
        {
            foreach (var n in flattenedNormals)
                BlendShapeNormals.Add(n);
        }

        MeshDataChanged = true;
        LumoraLogger.Debug($"SkinnedMeshRenderer: Set {names.Length} blendshapes (normals: {(BlendShapeNormals.Count > 0 ? "yes" : "no")})");
    }

    // SETTINGS

    public readonly Sync<ShadowCastMode> ShadowCastMode = new();

    // whole-mesh material, what old saves and callers use
    public readonly AssetRef<MaterialAsset> Material = new();

    public readonly SyncAssetList<MaterialAsset> Materials = new();

    // same as MeshRenderer.MaterialsChanged, a list has no was-changed latch so the hook reads and clears this
    public bool MaterialsChanged { get; set; }

    private readonly LoadingSurfaceLatch _loadingSurfaces = new();

    // per-surface entry when the list reaches that far, else Material
    public IAssetProvider<MaterialAsset>? MaterialFor(int surfaceIndex)
    {
        if (surfaceIndex >= 0 && surfaceIndex < Materials.Count)
        {
            var perSurface = Materials[surfaceIndex];
            if (perSurface != null)
                return perSurface;
        }
        return Material.Target;
    }

    public int SurfaceMaterialCount => System.Math.Max(1, Materials.Count);

    // same as MeshRenderer.IsSurfaceLoading, one latch slot per surface so a face material landing after the body
    // material doesnt mark the whole mesh ready. avatars arrive mesh first, textures later -xlinka
    public bool IsSurfaceLoading(int surfaceIndex = 0)
    {
        var reference = surfaceIndex >= 0 && surfaceIndex < Materials.Count
            ? Materials.GetElement(surfaceIndex) : Material;
        if (!reference.Value.IsNull && reference.Target == null)
            return true;
        return _loadingSurfaces.IsLoading(surfaceIndex, MaterialFor(surfaceIndex));
    }

    // on, the cull box follows the pose every frame. off, it stays the rest pose box, cheaper but a limb posed far
    // outside it can vanish at the screen edge
    public readonly Sync<bool> UpdateWhenOffscreen = new();

    // most bones a vertex follows, the strongest kept and scaled back up to a whole. Auto keeps all four
    public readonly Sync<SkinQuality> Quality = new();

    public int MaxBoneInfluences => Quality.Value switch
    {
        SkinQuality.OneBone => 1,
        SkinQuality.TwoBones => 2,
        _ => 4,
    };

    // DRAWN ELSEWHERE
    // triangles count over every triangle submesh in order. never replicated, every peer runs its own soft body -xlinka
    private object? _localHideOwner;

    public bool LocallyHiddenWhole { get; private set; }

    public bool[]? LocallyHiddenTriangles { get; private set; }

    public int LocalHideVersion { get; private set; }

    public void SetLocalHide(object owner, bool whole, bool[]? triangles)
    {
        bool trianglesChanged = !ReferenceEquals(LocallyHiddenTriangles, triangles);
        if (ReferenceEquals(_localHideOwner, owner) && LocallyHiddenWhole == whole && !trianglesChanged)
            return;
        _localHideOwner = owner;
        LocallyHiddenWhole = whole;
        if (trianglesChanged)
        {
            LocallyHiddenTriangles = triangles;
            LocalHideVersion++;
            MeshDataChanged = true;
        }
        RunApplyChanges();
    }

    public void ClearLocalHide(object owner)
    {
        if (!ReferenceEquals(_localHideOwner, owner))
            return;
        _localHideOwner = null;
        bool hadTriangles = LocallyHiddenTriangles != null;
        LocallyHiddenWhole = false;
        LocallyHiddenTriangles = null;
        if (hadTriangles)
        {
            LocalHideVersion++;
            MeshDataChanged = true;
        }
        RunApplyChanges();
    }

    // CHANGE FLAGS

    public bool MeshDataChanged { get; set; }

    public bool SkeletonChanged { get; set; }

    public bool BonesReady => Bones.Count > 0 && Bones[0] != null;

    // null till its mesh is here. false is a mesh with no bones of its own, a shapes-only part made that way, it draws
    // from its own slot and no skeleton is coming for it -xlinka
    public bool? MeshSkinned
    {
        get
        {
            if (!MeshAsset.Value.IsNull)
                return MeshAsset.Asset is { MeshData: { } mesh } asset ? asset.BoneCount > 0 || mesh.HasBoneBindings : null;
            if (Vertices.Count == 0)
                return null;
            return BoneIndices.Count > 0 && BoneWeights.Count > 0;
        }
    }

    public bool HookBindingComplete { get; set; }

    // same as the lists above, element arrival only lands here, so queue the apply
    private void OnMaterialsChanged(SyncAssetList<MaterialAsset> list)
    {
        // an entry added or repointed while asleep is a live reference till its marked
        if (Dormant)
            DormantDraw.Mark(list, true);
        MaterialsChanged = true;
        RunApplyChanges();
    }

    // out of sight a while and holding nothing, the hook lets go of its mesh like a parked one. see DormantDraw,
    // this machine only
    private DormantDraw _dormancy = null!;

    public bool Dormant => _dormancy?.Dormant ?? false;

    private void ApplyDormant(bool dormant)
    {
        DormantDraw.Mark(Material, dormant);
        DormantDraw.Mark(Materials, dormant);
        DormantDraw.Mark(MeshAsset, dormant);
        if (dormant)
            _loadingSurfaces.Reset();
        RunApplyChanges();
    }

    private void MarkRefAgain(IChangeable _)
    {
        if (Dormant)
        {
            DormantDraw.Mark(Material, true);
            DormantDraw.Mark(MeshAsset, true);
        }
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

    private SkeletonBuilder? _watchedSkeleton;

    // ref set isnt skeleton usable. the builders hook makes the platform skeleton later and a mesh that binds before
    // that never builds, so listen for the bloody ready signal
    private void SubscribeToSkeleton()
    {
        var target = Skeleton.Target;
        if (ReferenceEquals(target, _watchedSkeleton))
            return;

        if (_watchedSkeleton != null)
        {
            _watchedSkeleton.SkeletonReady -= OnSkeletonReady;
            _watchedSkeleton.BoneSlots.OnChanged -= SkeletonSlotsChanged;
            WatchSkeletonNames(_watchedSkeleton.BoneNames, false);
        }

        _watchedSkeleton = target;
        if (_watchedSkeleton != null)
        {
            _watchedSkeleton.SkeletonReady += OnSkeletonReady;
            _watchedSkeleton.BoneSlots.OnChanged += SkeletonSlotsChanged;
            WatchSkeletonNames(_watchedSkeleton.BoneNames, true);
        }
        BindingChanged(Skeleton);
    }

    private void OnSkeletonReady()
    {
        BindingChanged(Skeleton);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        WatchBoneBindings();
        Materials.OnChanged += OnMaterialsChanged;
        // the mesh draws under its skeleton not its own slot, so turning the slot or a parent off hides fuck all by
        // itself and the hook has to recheck -xlinka
        Slot.ActiveChanged += OnSlotActiveChanged;

        Skeleton.OnChanged += (field) => { SkeletonChanged = true; SubscribeToSkeleton(); RunApplyChanges(); };
        Skeleton.OnTargetChange += OnSkeletonTargetChanged;
        MeshAsset.OnChanged += (field) => { MeshDataChanged = true; RunApplyChanges(); };
        Quality.OnChanged += (field) => { MeshDataChanged = true; RunApplyChanges(); };
        MeshAsset.Changed += MarkRefAgain;
        Material.Changed += MarkRefAgain;
        _dormancy = new DormantDraw(this, ApplyDormant);
        Bones.OnChanged += BindingChanged;
        BoneNames.OnChanged += (list) => { SkeletonChanged = true; RunApplyChanges(); };
        Vertices.OnChanged += (list) => { MeshDataChanged = true; RunApplyChanges(); };
        Normals.OnChanged += (list) => { MeshDataChanged = true; RunApplyChanges(); };
        UVs.OnChanged += (list) => { MeshDataChanged = true; RunApplyChanges(); };
        Indices.OnChanged += (list) => { MeshDataChanged = true; RunApplyChanges(); };
        BoneIndices.OnChanged += (list) => { MeshDataChanged = true; RunApplyChanges(); };
        BoneWeights.OnChanged += (list) => { MeshDataChanged = true; RunApplyChanges(); };
        BlendShapeWeights.ElementsAdded += (list, index, count) => HookBlendShapeWeightElements(index, count);
        BlendShapeWeights.ElementsRemoving += (list, index, count) => UnhookBlendShapeWeightElements(index, count);
        HookBlendShapeWeightElements(0, BlendShapeWeights.Count);
        BlendShapeNames.OnChanged += (list) => _leftAloneStale = true;
        ShapesLeftAlone.ElementsAdded += (list, index, count) => HookLeftAloneElements(index, count);
        ShapesLeftAlone.ElementsRemoving += (list, index, count) => UnhookLeftAloneElements(index, count);
        HookLeftAloneElements(0, ShapesLeftAlone.Count);

        LumoraLogger.Debug($"SkinnedMeshRenderer: Awake on slot '{Slot.SlotName.Value}'");
    }

    public override void OnInit()
    {
        base.OnInit();
        ShadowCastMode.Value    = Components.ShadowCastMode.On;
        UpdateWhenOffscreen.Value = true;
        Quality.Value           = SkinQuality.FourBones;
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        // asset path populates no Bones, so a BonesReady-only gate never re-drives it and the mesh stays invisible -xlinka
        if (!HookBindingComplete && (BonesReady || MeshAsset.Target != null))
        {
            RunApplyChanges();
        }

        if (_leftAloneChanged)
            ApplyLeftAlone();

        // these flags are the hook's, a queued apply can be held back by the frame budget

        ulong frame = World?.Time.UpdateIndex ?? 0;
        if ((frame + (ulong)_viewStagger) % ViewCheckEvery == 0)
            CheckViewerDistance(frame);
    }

    private const ulong ViewCheckEvery = 8;
    private static int s_viewStaggers;
    private readonly int _viewStagger = System.Threading.Interlocked.Increment(ref s_viewStaggers) & 7;
    private Slot? _viewRoot;
    private ulong _viewRootFrame = ulong.MaxValue;
    private float _appliedShadowDistance = float.NaN;
    private float _appliedDrawDistance = float.NaN;

    // on an avatar the local user isn't wearing
    public bool LocalOthersAvatar { get; private set; }

    // past the viewers avatar shadow distance the hook drops the shadow regardless of ShadowCastMode
    public bool LocalShadowCulled { get; private set; }

    // 0 = unlimited
    public float LocalDrawDistance { get; private set; }

    public bool LocalSimpleShading { get; private set; }

    // past the viewers drawn count, hidden and the hook lets go of its mesh
    public bool LocalParked { get; private set; }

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

    private void CheckViewerDistance(ulong frame)
    {
        if (_viewRootFrame == ulong.MaxValue || frame - _viewRootFrame >= 64 || _viewRoot is { IsDestroyed: true })
        {
            _viewRoot = Avatar.AvatarViewLod.RootOf(Slot);
            _viewRootFrame = frame;
        }

        var local = World?.LocalUser?.Root;
        bool others = _viewRoot != null && local != null && !ReferenceEquals(_viewRoot.ActiveUserRoot, local);
        float shadowDistance = EngineSettings.AvatarShadowDistance;
        float drawDistance = others ? EngineSettings.AvatarDrawDistance : 0f;
        bool culled = false;
        if (others && shadowDistance > 0f && local!.HeadSlot is { IsDestroyed: false } head)
        {
            // 1 m of give so standing on the line doesn't flicker the shadow
            float distance = (_viewRoot!.GlobalPosition - head.GlobalPosition).Length;
            culled = LocalShadowCulled ? distance > shadowDistance - 1f : distance > shadowDistance;
        }

        int shaders = EngineSettings.OthersAvatarShaders;
        // standalone never builds the toon shader PoiyomiMaterial, so every avatar there including your own wears the stand-in
        bool simple = Engine.UseConstrainedResources
            || (others && shaders != EngineSettings.OthersShadersFull && _viewRoot!.ActiveUserRoot is { } wearer
            && (shaders == EngineSettings.OthersShadersSimple || wearer.ActiveUser is not { IsFriendOfMine: true }));
        // past this viewers full detail budget the stand-in, past its drawn count nothing held at all, see AvatarBudget
        var detail = others ? Avatar.AvatarBudget.Of(_viewRoot) : Avatar.AvatarBudget.Detail.Full;
        simple |= detail != Avatar.AvatarBudget.Detail.Full;
        bool parked = detail == Avatar.AvatarBudget.Detail.Parked;

        if (others == LocalOthersAvatar && culled == LocalShadowCulled && drawDistance == LocalDrawDistance
            && simple == LocalSimpleShading && parked == LocalParked && shadowDistance == _appliedShadowDistance && drawDistance == _appliedDrawDistance)
            return;
        LocalParked = parked;
        LocalOthersAvatar = others;
        LocalShadowCulled = culled;
        LocalDrawDistance = drawDistance;
        LocalSimpleShading = simple;
        _appliedShadowDistance = shadowDistance;
        _appliedDrawDistance = drawDistance;
        RunApplyChanges();
    }

    private void OnSkeletonTargetChanged(SyncRef<SkeletonBuilder> reference)
    {
        SubscribeToSkeleton();
        SkeletonChanged = true;
        RunApplyChanges();
    }

    private void OnSlotActiveChanged(Slot _) => RunApplyChanges();

    public override void OnDestroy()
    {
        UnwatchBoneBindings();
        Bones.OnChanged -= BindingChanged;
        DropShows(restore: false);
        _dormancy?.Stop();
        Materials.OnChanged -= OnMaterialsChanged;
        Skeleton.OnTargetChange -= OnSkeletonTargetChanged;
        if (Slot != null)
            Slot.ActiveChanged -= OnSlotActiveChanged;
        if (_watchedSkeleton != null)
        {
            _watchedSkeleton.SkeletonReady -= OnSkeletonReady;
            _watchedSkeleton.BoneSlots.OnChanged -= SkeletonSlotsChanged;
            WatchSkeletonNames(_watchedSkeleton.BoneNames, false);
            _watchedSkeleton = null;
        }
        base.OnDestroy();
        LumoraLogger.Debug($"SkinnedMeshRenderer: Destroyed on slot '{Slot?.SlotName.Value}'");
    }

    // BONE SETUP

    // call after mesh data is loaded and bone names are known
    public void SetupBones(Slot rootSlot)
    {
        if (rootSlot == null)
        {
            LumoraLogger.Warn("SkinnedMeshRenderer: Cannot setup bones with null root slot");
            return;
        }

        if (BoneNames.Count == 0)
        {
            LumoraLogger.Warn("SkinnedMeshRenderer: No bone names to setup");
            return;
        }

        Bones.Clear();

        for (int i = 0; i < BoneNames.Count; i++)
        {
            string boneName = BoneNames[i];
            Slot boneSlot = FindBoneInHierarchy(rootSlot, boneName);

            if (boneSlot != null)
            {
                Bones.Add(boneSlot);
            }
            else
            {
                // null keeps the bone indices aligned
                Bones.Add(null);
                LumoraLogger.Warn($"SkinnedMeshRenderer: Bone '{boneName}' not found in hierarchy");
            }
        }

        SkeletonChanged = true;
        RunApplyChanges();
        LumoraLogger.Debug($"SkinnedMeshRenderer: Setup {Bones.Count} bones from root '{rootSlot.SlotName.Value}'");
    }

    public void SetupBonesFromSkeleton(SkeletonBuilder skeleton)
    {
        if (skeleton == null || !skeleton.IsBuilt.Value)
        {
            LumoraLogger.Warn("SkinnedMeshRenderer: Cannot setup bones - skeleton not ready");
            return;
        }

        Skeleton.Target = skeleton;
        Bones.Clear();

        for (int i = 0; i < BoneNames.Count; i++)
        {
            string boneName = BoneNames[i];
            Slot boneSlot = skeleton.GetBoneSlot(boneName);

            if (boneSlot != null)
            {
                Bones.Add(boneSlot);
            }
            else
            {
                Bones.Add(null);
                LumoraLogger.Warn($"SkinnedMeshRenderer: Bone '{boneName}' not found in skeleton");
            }
        }

        SkeletonChanged = true;
        RunApplyChanges();
        LumoraLogger.Debug($"SkinnedMeshRenderer: Setup {Bones.Count} bones from skeleton");
    }

    private static Slot FindBoneInHierarchy(Slot root, string boneName)
    {
        if (root == null || string.IsNullOrEmpty(boneName))
            return null!;

        if (root.SlotName.Value == boneName)
            return root;

        foreach (var child in root.Children)
        {
            var found = FindBoneInHierarchy(child, boneName);
            if (found != null)
                return found;
        }

        return null!;
    }

    public bool BindsBoneUnder(Slot slot)
    {
        if (slot == null || slot.IsDestroyed)
            return false;

        // Armature links can override the mesh's original bone list.
        foreach (var binding in BoneBindings)
        {
            var mapped = binding.Bone.Target;
            if (mapped is { IsDestroyed: false } && (mapped == slot || mapped.IsDescendantOf(slot)))
                return true;
        }

        if (Bones.Count > 0)
        {
            foreach (var bone in Bones)
            {
                if (bone != null && !bone.IsDestroyed && (bone == slot || bone.IsDescendantOf(slot)))
                    return true;
            }
            return false;
        }

        var skeleton = Skeleton.Target;
        if (skeleton == null || skeleton.IsDestroyed)
            return false;
        var weighted = WeightedBones(skeleton);
        for (int i = 0; i < skeleton.BoneSlots.Count; i++)
        {
            var bone = skeleton.BoneSlots[i];
            if (bone == null || bone.IsDestroyed || (bone != slot && !bone.IsDescendantOf(slot)))
                continue;
            if (weighted == null || (i < skeleton.BoneNames.Count && weighted.Contains(BoneNameMatcher.Normalize(skeleton.BoneNames[i]))))
                return true;
        }
        return false;
    }

    public bool KnowsWeightedBones
        => Bones.Count == 0 && Skeleton.Target is { IsDestroyed: false } skeleton && WeightedBones(skeleton) != null;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MeshDataAsset, HashSet<string>> _weightedBones = new();
    private sealed record WeightedBoneCache(System.WeakReference<MeshDataAsset> Asset, SkeletonBuilder Skeleton, int Version, HashSet<string>? Names);
    private WeightedBoneCache? _weightedBoneCache;

    // matched by name. null until the mesh loads, or when a name matches no skeleton bone
    private HashSet<string>? WeightedBones(SkeletonBuilder skeleton)
    {
        if (MeshAsset.Asset is not { BoneCount: > 0 } asset || asset.MeshData is not { HasBoneBindings: true } mesh)
        {
            _weightedBoneCache = null;
            return null;
        }
        int version = BoneBindingVersion;
        var cached = _weightedBoneCache;
        if (cached != null && cached.Asset.TryGetTarget(out var cachedAsset) && ReferenceEquals(cachedAsset, asset)
            && ReferenceEquals(cached.Skeleton, skeleton) && cached.Version == version)
            return cached.Names;
        HashSet<string>? names;
        lock (_weightedBones)
        {
            if (!_weightedBones.TryGetValue(asset, out names))
            {
                var used = new bool[asset.BoneCount];
                var bindings = mesh.RawBoneBindings;
                int count = System.Math.Min(mesh.VertexCount, bindings?.Length ?? 0);
                for (int v = 0; v < count; v++)
                {
                    var b = bindings![v];
                    Mark(b.boneIndices.x, b.boneWeights.x);
                    Mark(b.boneIndices.y, b.boneWeights.y);
                    Mark(b.boneIndices.z, b.boneWeights.z);
                    Mark(b.boneIndices.w, b.boneWeights.w);
                }
                names = new HashSet<string>(System.StringComparer.Ordinal);
                for (int i = 0; i < used.Length; i++)
                {
                    if (used[i] && asset.GetBoneName(i) is { Length: > 0 } name)
                        names.Add(name);
                }
                _weightedBones.Add(asset, names);

                void Mark(float index, float weight)
                {
                    int at = (int)index;
                    if (weight > 0f && at >= 0 && at < used.Length)
                        used[at] = true;
                }
            }
        }
        var mapped = new HashSet<string>(System.StringComparer.Ordinal);
        foreach (string name in names)
        {
            if (!TryGetBoneBinding(name, out var bone, out _))
            {
                mapped.Add(BoneNameMatcher.Normalize(name));
                continue;
            }
            for (int i = 0; i < skeleton.BoneSlots.Count && i < skeleton.BoneNames.Count; i++)
                if (ReferenceEquals(skeleton.BoneSlots[i], bone))
                    mapped.Add(BoneNameMatcher.Normalize(skeleton.BoneNames[i]));
        }
        names = mapped;
        var known = new HashSet<string>(System.StringComparer.Ordinal);
        foreach (var name in skeleton.BoneNames)
            known.Add(BoneNameMatcher.Normalize(name));
        var result = names.IsSubsetOf(known) ? names : null;
        _weightedBoneCache = new WeightedBoneCache(new System.WeakReference<MeshDataAsset>(asset), skeleton, version, result);
        return result;
    }

    public Slot GetBone(int index)
    {
        if (index < 0 || index >= Bones.Count)
            return null!;
        return Bones[index]!;
    }

    public Slot GetBone(string name)
    {
        int index = BoneNames.IndexOf(name);
        if (index < 0)
            return null!;
        return GetBone(index);
    }

    // MESH DATA METHODS

    public void SetMeshData(float3[]? vertices, float3[]? normals, float2[]? uvs, int[]? indices,
                            int4[]? boneIndices, float4[]? boneWeights, string[]? boneNames = null)
    {
        if (vertices == null || indices == null)
        {
            LumoraLogger.Warn("SkinnedMeshRenderer: Cannot set mesh data with null vertices or indices");
            return;
        }

        BoneBindings.Clear();
        Vertices.Clear();
        Normals.Clear();
        UVs.Clear();
        Indices.Clear();
        BoneIndices.Clear();
        BoneWeights.Clear();
        BoneNames.Clear();

        foreach (var v in vertices)
            Vertices.Add(v);

        if (normals != null)
        {
            foreach (var n in normals)
                Normals.Add(n);
        }
        else
        {
            for (int i = 0; i < vertices.Length; i++)
                Normals.Add(new float3(0, 1, 0));
        }

        if (uvs != null)
        {
            foreach (var uv in uvs)
                UVs.Add(uv);
        }
        else
        {
            for (int i = 0; i < vertices.Length; i++)
                UVs.Add(new float2(0, 0));
        }

        foreach (var idx in indices)
            Indices.Add(idx);

        if (boneIndices != null)
        {
            foreach (var bi in boneIndices)
                BoneIndices.Add(bi);
        }
        else
        {
            for (int i = 0; i < vertices.Length; i++)
                BoneIndices.Add(new int4(0, 0, 0, 0));
        }

        if (boneWeights != null)
        {
            foreach (var bw in boneWeights)
                BoneWeights.Add(bw);
        }
        else
        {
            for (int i = 0; i < vertices.Length; i++)
                BoneWeights.Add(new float4(1, 0, 0, 0));
        }

        if (boneNames != null)
        {
            foreach (var name in boneNames)
                BoneNames.Add(name);
        }

        MeshDataChanged = true;
        LumoraLogger.Debug($"SkinnedMeshRenderer: Set mesh data with {vertices.Length} vertices, {indices.Length / 3} triangles, {boneNames?.Length ?? 0} bones");
    }

    public void ClearMesh()
    {
        BoneBindings.Clear();
        Vertices.Clear();
        Normals.Clear();
        UVs.Clear();
        Indices.Clear();
        BoneIndices.Clear();
        BoneWeights.Clear();
        Bones.Clear();
        BoneNames.Clear();
        MeshDataChanged = true;
        LumoraLogger.Debug("SkinnedMeshRenderer: Cleared mesh data");
    }
}
