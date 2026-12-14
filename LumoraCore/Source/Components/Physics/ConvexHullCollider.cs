// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Script;

namespace Lumora.Core.Components;

// hull solved here not by the backend so every peer collides against the same shape
// geometry edited in place behind other references raises no event, thats what the Rebuild Hull action is for
[ComponentCategory("Physics/Colliders")]
public class ConvexHullCollider : Collider
{
    // optional if Points is filled instead
    public readonly SyncRef<Component> Mesh;

    // local space, used alone or on top of Mesh
    public readonly SyncFieldList<float3> Points;

    // 0 falls back to a tolerance scaled to the cloud's own size
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MinPointDistance;

    // bumped whenever the cached hull goes stale, the hook keys its bake on it
    public int HullVersion { get; private set; }

    private readonly List<float3> _gathered = new();
    private readonly List<float3> _hull = new();
    private readonly List<int> _hullIndices = new();
    private int _cachedVersion = -1;
    private ConvexHullSolver.Result _cachedResult;
    private int _meshReadyRetries;

    public ConvexHullCollider()
    {
        Mesh = new SyncRef<Component>(this);
        Points = new SyncFieldList<float3>(this);
        MinPointDistance = new Sync<float>(this, 0f);
        _watch = new MeshSourceWatch(() =>
        {
            if (!IsDestroyed)
                MarkHullDirty();
        });
        _pointChanged = _ => MarkHullDirty();
    }

    private readonly MeshSourceWatch _watch;
    private readonly System.Action<float3> _pointChanged;

    public override void OnDestroy()
    {
        _watch.Watch(null);
        FollowRebuilds(null);
        base.OnDestroy();
    }

    private ProceduralMesh? _rebuildSource;

    private void FollowRebuilds(Component? source)
    {
        var procedural = source as ProceduralMesh;
        if (ReferenceEquals(procedural, _rebuildSource))
            return;
        if (_rebuildSource != null)
            _rebuildSource.Regenerated -= OnSourceRebuilt;
        _rebuildSource = procedural;
        if (procedural != null)
            procedural.Regenerated += OnSourceRebuilt;
    }

    private void OnSourceRebuilt(ProceduralMesh mesh)
    {
        if (!IsDestroyed && ReferenceEquals(mesh, Mesh.Target))
            MarkHullDirty();
    }

    public override void OnAwake()
    {
        base.OnAwake();

        Mesh.OnChanged += _ =>
        {
            _meshReadyRetries = 0;
            MarkHullDirty();
            ArmMeshReadyRetry();
        };
        Points.ElementsAdded += (_, index, count) => FollowPoints(index, count, true);
        Points.ElementsRemoving += (_, index, count) => FollowPoints(index, count, false);
        Points.OnChanged += _ => MarkHullDirty();
        FollowPoints(0, Points.Count, true);
        MinPointDistance.OnChanged += _ => MarkHullDirty();
    }

    // the list only reports adds and removes, a point written in place needs its own listener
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

    public override void OnStart()
    {
        base.OnStart();
        ArmMeshReadyRetry();
    }

    // for geometry that changed behind the reference without the reference itself changing, which
    // raises no event on this side
    [SyncMethod]
    public void RebuildHull()
    {
        MarkHullDirty();
    }

    private void MarkHullDirty()
    {
        HullVersion++;
        RunApplyChanges();
    }

    // provider meshes arrive through the watch. a procedural mesh builds within a frame or two, recheck a few frames
    // apart until it has -xlinka
    private void ArmMeshReadyRetry()
    {
        if (IsDestroyed || World == null)
            return;

        Component? source = Mesh.Target;
        _watch.Watch(source as Lumora.Core.Assets.IAssetProvider);
        FollowRebuilds(source);
        if (source == null)
            return;

        if (ConvexHullPointSource.IsReady(source))
        {
            MarkHullDirty();
            return;
        }

        if (source is not ProceduralMesh || _meshReadyRetries++ > 600)
            return;

        World.RunInUpdates(10, ArmMeshReadyRetry);
    }

    // local space, solved on first request after a change and cached
    // the hook calls this every time it rebuilds a shape so it mustnt re-solve on every call
    public IReadOnlyList<float3> GetHullPoints()
    {
        if (_cachedVersion != HullVersion)
        {
            ConvexHullPointSource.Gather(Mesh.Target, Points, _gathered);
            _cachedResult = ConvexHullSolver.Solve(
                _gathered,
                System.Math.Max(MinPointDistance.Value, 0f),
                _hull,
                _hullIndices);
            _pointBounds = BoundsOf(_gathered);
            _cachedVersion = HullVersion;
        }

        return _hull;
    }

    // read after GetHullPoints
    public ConvexHullSolver.Result LastResult => _cachedResult;

    // every gathered point, also when they sit on a line or one spot and the hull comes out empty. null with no points
    public BoundingBox? PointBounds
    {
        get
        {
            GetHullPoints();
            return _pointBounds;
        }
    }

    private BoundingBox? _pointBounds;

    private static BoundingBox? BoundsOf(List<float3> points)
    {
        if (points.Count == 0)
            return null;
        float3 min = points[0];
        float3 max = points[0];
        for (int i = 1; i < points.Count; i++)
        {
            float3 p = points[i];
            min = new float3(System.Math.Min(min.x, p.x), System.Math.Min(min.y, p.y), System.Math.Min(min.z, p.z));
            max = new float3(System.Math.Max(max.x, p.x), System.Math.Max(max.y, p.y), System.Math.Max(max.z, p.z));
        }
        return new BoundingBox(min, max);
    }

    // existing hull collider for this mesh on the slot, or a new one
    public static ConvexHullCollider Ensure(Slot slot, Component mesh)
    {
        foreach (var component in slot.Components)
        {
            if (component is ConvexHullCollider found && !found.IsDestroyed && ReferenceEquals(found.Mesh.Target, mesh))
                return found;
        }
        var made = slot.AttachComponent<ConvexHullCollider>();
        made.Mesh.Target = mesh;
        return made;
    }

    public override BoundingBox GetLocalBounds()
    {
        var hull = GetHullPoints();
        if (hull.Count == 0)
        {
            // points on a line or all in one spot still collide as a thin box over them. none at all is a zero-size box
            // at the offset, don't invent a size
            return _pointBounds is { } points
                ? new BoundingBox(points.Min + Offset.Value, points.Max + Offset.Value)
                : new BoundingBox(Offset.Value, Offset.Value);
        }

        float3 min = hull[0];
        float3 max = hull[0];
        for (int i = 1; i < hull.Count; i++)
        {
            float3 p = hull[i];
            min = new float3(System.Math.Min(min.x, p.x), System.Math.Min(min.y, p.y), System.Math.Min(min.z, p.z));
            max = new float3(System.Math.Max(max.x, p.x), System.Math.Max(max.y, p.y), System.Math.Max(max.z, p.z));
        }

        return new BoundingBox(min + Offset.Value, max + Offset.Value);
    }
}
