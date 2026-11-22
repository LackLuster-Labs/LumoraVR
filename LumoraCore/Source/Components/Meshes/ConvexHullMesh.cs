// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Script;

namespace Lumora.Core.Components.Meshes;

// full rebuild on every change and vertex count follows the input, so dont drive it per frame off a moving source for
// fucks sake
// point edits and source rebuilds gather into one rebuild in the change pass -xlinka
[ComponentCategory("Assets/Procedural Meshes")]
public class ConvexHullMesh : ProceduralMesh
{
    // optional if Points is filled instead
    public readonly SyncRef<Component> SourceMesh;

    // local space, alone or on top of SourceMesh
    public readonly SyncFieldList<float3> Points;

    public readonly Sync<bool> FlatShading;

    // higher trades hull detail for speed on dense inputs, 0 uses a tolerance scaled to the cloud size
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MinPointDistance;

    public readonly Sync<float2> UVScale;

    // empty means nothing was drawn
    public ConvexHullSolver.Result LastResult { get; private set; }

    private readonly List<float3> _gathered = new();
    private bool _flatShading;
    private float _minPointDistance;
    private float2 _uvScale;
    private int _sourceReadyRetries;

    public ConvexHullMesh()
    {
        SourceMesh = new SyncRef<Component>(this);
        Points = new SyncFieldList<float3>(this);
        FlatShading = new Sync<bool>(this, false);
        MinPointDistance = new Sync<float>(this, 0f);
        UVScale = new Sync<float2>(this, float2.One);
        _watch = new MeshSourceWatch(() =>
        {
            if (!IsDestroyed)
                RegenerateMesh();
        });
        _pointChanged = _ => MeshChanged();
        _sourceRebuilt = OnSourceRebuilt;
    }

    private readonly MeshSourceWatch _watch;
    private readonly System.Action<float3> _pointChanged;
    private readonly System.Action<ProceduralMesh> _sourceRebuilt;

    public override void OnDestroy()
    {
        _watch.Watch(null);
        FollowRebuilds(null);
        base.OnDestroy();
    }

    public override void OnAwake()
    {
        base.OnAwake();

        SourceMesh.OnChanged += _ =>
        {
            _sourceReadyRetries = 0;
            RegenerateMesh();
            ArmSourceReadyRetry();
        };
        Points.ElementsAdded += (_, index, count) => FollowPoints(index, count, true);
        Points.ElementsRemoving += (_, index, count) => FollowPoints(index, count, false);
        Points.OnChanged += _ => MeshChanged();
        FollowPoints(0, Points.Count, true);
        SubscribeToChanges(FlatShading);
        SubscribeToChanges(MinPointDistance);
        SubscribeToChanges(UVScale);
    }

    public override void OnStart()
    {
        base.OnStart();
        ArmSourceReadyRetry();
    }

    // lists only notify structural changes so subscribe to each points value changes too - xlinka
    private void FollowPoints(int index, int count, bool follow)
    {
        for (int i = index; i < index + count && i < Points.Count; i++)
        {
            var point = Points.GetElement(i);
            if (point == null)
                continue;
            point.OnChanged -= _pointChanged;
            if (follow)
                point.OnChanged += _pointChanged;
        }
    }

    private ProceduralMesh? _rebuildSource;
    private bool _gathering;

    // a procedural source rewrites its own geometry when its fields change and the reference never moves, so nothing
    // else would tell this hull
    private void FollowRebuilds(Component? source)
    {
        var procedural = source as ProceduralMesh;
        if (ReferenceEquals(procedural, this) || FeedsBack(procedural))
            procedural = null;
        if (ReferenceEquals(procedural, _rebuildSource))
            return;
        if (_rebuildSource != null)
            _rebuildSource.Regenerated -= _sourceRebuilt;
        _rebuildSource = procedural;
        if (procedural != null)
            procedural.Regenerated += _sourceRebuilt;
    }

    // a source settling while this hull reads it is already in the build that read it
    private void OnSourceRebuilt(ProceduralMesh mesh)
    {
        if (!_gathering && !IsDestroyed && ReferenceEquals(mesh, SourceMesh.Target))
            MeshChanged();
    }

    // two hulls built off each other would keep rebuilding one another every frame for ever
    private bool FeedsBack(ProceduralMesh? source)
    {
        for (int hops = 0; hops < 32 && source is ConvexHullMesh hull; hops++)
        {
            source = hull.SourceMesh.Target as ProceduralMesh;
            if (ReferenceEquals(source, this))
                return true;
        }
        return false;
    }

    // provider meshes arrive through the watch. a procedural source builds within a frame or two, recheck a few
    // frames apart until it has -xlinka
    private void ArmSourceReadyRetry()
    {
        if (IsDestroyed || World == null)
            return;

        Component? source = SourceMesh.Target;
        _watch.Watch(source as Lumora.Core.Assets.IAssetProvider);
        FollowRebuilds(source);
        if (source == null)
            return;

        if (ConvexHullPointSource.IsReady(source))
        {
            RegenerateMesh();
            return;
        }

        if (source is not ProceduralMesh || _sourceReadyRetries++ > 600)
            return;

        World.RunInUpdates(10, ArmSourceReadyRetry);
    }

    protected override void PrepareAssetUpdateData()
    {
        _gathering = true;
        try
        {
            ConvexHullPointSource.Gather(SourceMesh.Target, Points, _gathered);
        }
        finally
        {
            _gathering = false;
        }
        _flatShading = FlatShading.Value;
        _minPointDistance = System.Math.Max(MinPointDistance.Value, 0f);
        _uvScale = UVScale.Value;
    }

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        uploadHint.SetAll();
        LastResult = PhosConvexHull.Build(mesh, _gathered, _minPointDistance, _flatShading, _uvScale);
    }

    protected override void ClearMeshData()
    {
        _gathered.Clear();
        LastResult = ConvexHullSolver.Result.Empty;
    }
}
