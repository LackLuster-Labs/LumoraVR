// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Diagnostics;
using System.Threading;
using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Components.Meshes;

public abstract class ProceduralMesh : ImplementableComponent, ICustomInspectorUI, IMeshSource
{
    protected PhosMesh? phosMesh { get; private set; }
    protected MeshChanges meshChanges;

    private bool _isDirty = false;

    // a field write builds nothing by itself, the change pass builds once for every write before it and a read before
    // then builds straight away, so nobody reads geometry older than the fields -xlinka
    private bool _pending;

    public PhosMesh? PhosMesh
    {
        get
        {
            Settle();
            return phosMesh;
        }
    }

    public MeshChanges MeshChanges
    {
        get
        {
            Settle();
            return meshChanges;
        }
    }

    public bool IsDirty
    {
        get
        {
            Settle();
            return _isDirty;
        }
    }

    [OldName("OverrideBoundingBox")]
    public readonly Sync<bool> UseCustomBounds;

    [OldName("OverridenBoundingBox")]
    public readonly Sync<BoundingBox> CustomBounds;

    // unwelds the mesh and overwrites vertex colors
    // re-applied after every regeneration since a one-shot bake gets wiped on any field change -xlinka
    public readonly Sync<bool> WireframeBarycentrics;

    private bool _barycentricsBaked;
    private bool _bakeBarycentrics;

    protected ProceduralMesh()
    {
        UseCustomBounds = new Sync<bool>(this, false);
        CustomBounds = new Sync<BoundingBox>(this, new BoundingBox());
        WireframeBarycentrics = new Sync<bool>(this, false);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        SubscribeToChanges(WireframeBarycentrics);
    }

    public override void OnStart()
    {
        base.OnStart();
        RegenerateMesh();
    }

    public override void OnChanges()
    {
        if (_pending && phosMesh != null && !IsDestroyed)
            BuildPending();
        base.OnChanges();
    }

    // copy sync field values here, an off-thread build reads only these
    protected abstract void PrepareAssetUpdateData();

    protected abstract void UpdateMeshData(PhosMesh mesh);

    // called when disabled/destroyed
    protected abstract void ClearMeshData();

    // true only when UpdateMeshData touches nothing but the mesh and what PrepareAssetUpdateData copied, no sync
    // field, slot, world or asset, then it can build on the pool
    protected virtual bool BuildsOffThread => false;

    // fires after a rebuild from this components settings, not for in-place bending, see RegenerateQuietly
    public event System.Action<ProceduralMesh>? Regenerated;

    // every build, quiet ones too, and the mesh going away on destroy. for whoever measures the geometry and would
    // otherwise have to look at it every frame to see it moved
    internal event System.Action<ProceduralMesh>? GeometryChanged;

    private bool _quiet;

    // goes up on every finished build, quiet ones too. most generators rewrite the same arrays in place so a collider
    // cant tell a rebuild from the arrays alone
    public int GeometryVersion { get; private set; }

    // only this machine, the fields it builds from are synced so every machine rebuilds off its own copy anyway
    [SyncMethod]
    public void RegenerateMesh()
    {
        Join(finish: true);
        BeginBuild();
        BuildBody();
        EndBuild();
    }

    protected void RegenerateQuietly()
    {
        _quiet = true;
        try
        {
            RegenerateMesh();
        }
        finally
        {
            _quiet = false;
        }
    }

    private void BeginBuild()
    {
        _pending = false;
        phosMesh ??= new PhosMesh();
        meshChanges.SetAll();

        if (_barycentricsBaked)
        {
            // the bake rewrote the buffers into an unwelded copy so the generators cached vertex range points at dead
            // geometry
            // clear first or a second copy gets appended onto the bake, piss easy to miss
            phosMesh.Clear();
            ClearMeshData();
            _barycentricsBaked = false;
        }

        _bakeBarycentrics = WireframeBarycentrics.Value;
        PrepareAssetUpdateData();
    }

    private void BuildBody()
    {
        long start = Stopwatch.GetTimestamp();
        UpdateMeshData(phosMesh!);
        if (_bakeBarycentrics)
        {
            _barycentricsBaked = PhosBarycentrics.Bake(phosMesh!);
            if (_barycentricsBaked)
                meshChanges.SetAll();
        }
        _lastBuildTicks = Stopwatch.GetTimestamp() - start;
    }

    private void EndBuild()
    {
        GeometryVersion++;
        MarkDirty();
        if (!_quiet)
            Regenerated?.Invoke(this);
        GeometryChanged?.Invoke(this);
    }

    // BUILDS ON THE POOL
    // handed over in the change pass and taken back on the world thread before moved-slot events and hooks so the
    // mesh still lands in the frame its fields were written
    // only worth it past a quarter millisecond, measured on the build before -xlinka

    private static readonly long OffThreadTicks = Stopwatch.Frequency / 4000;
    private long _lastBuildTicks;

    private const int JobIdle = 0;
    private const int JobQueued = 1;
    private const int JobRunning = 2;
    private const int JobDone = 3;
    private int _job;
    private ManualResetEventSlim? _jobDone;
    private Exception? _jobError;

    [ThreadStatic] private static ProceduralMesh? _buildingHere;

    private static readonly WaitCallback RunJobCallback = state => ((ProceduralMesh)state!).RunJob();

    private void BuildPending()
    {
        var world = World;
        if (BuildsOffThread && _lastBuildTicks >= OffThreadTicks && Volatile.Read(ref _job) == JobIdle
            && world != null && world.IsOnWorldThread)
        {
            BeginBuild();
            _jobError = null;
            (_jobDone ??= new ManualResetEventSlim(false)).Reset();
            Volatile.Write(ref _job, JobQueued);
            ProceduralMeshBuilds.Track(world, this);
            ThreadPool.UnsafeQueueUserWorkItem(RunJobCallback, this);
            return;
        }
        RegenerateMesh();
    }

    private void RunJob()
    {
        if (Interlocked.CompareExchange(ref _job, JobRunning, JobQueued) == JobQueued)
            RunJobBody();
    }

    private void RunJobBody()
    {
        _buildingHere = this;
        try
        {
            BuildBody();
        }
        catch (Exception ex)
        {
            _jobError = ex;
        }
        finally
        {
            _buildingHere = null;
            Volatile.Write(ref _job, JobDone);
            _jobDone!.Set();
        }
    }

    // a job the pool hasn't picked up yet runs right here instead of being waited for
    private void Join(bool finish)
    {
        int state = Volatile.Read(ref _job);
        if (state == JobIdle)
            return;
        if (state == JobQueued && Interlocked.CompareExchange(ref _job, JobRunning, JobQueued) == JobQueued)
            RunJobBody();
        else
            _jobDone!.Wait();
        Volatile.Write(ref _job, JobIdle);

        if (_jobError is { } error)
        {
            _jobError = null;
            Logging.Logger.Error($"ProceduralMesh: building {GetType().Name} on '{Slot?.SlotName?.Value}' failed: {error}");
        }
        if (finish && !IsDestroyed)
            EndBuild();
    }

    internal void FinishBuild() => Join(finish: true);

    // brings the geometry up to the fields before anyone reads it. off the world thread a read gets the last finished
    // build, a job in flight is waited out and a pending one is left for the world thread
    private void Settle()
    {
        if (!_pending && Volatile.Read(ref _job) == JobIdle)
            return;
        var world = World;
        if (world == null || !world.IsOnWorldThread)
        {
            if (!ReferenceEquals(_buildingHere, this) && Volatile.Read(ref _job) is JobQueued or JobRunning)
                _jobDone?.Wait();
            return;
        }
        Join(finish: true);
        if (_pending && phosMesh != null && !IsDestroyed)
            RegenerateMesh();
    }

    // snapshot of the geometry at build time, nothing computed beyond what the mesh holds
    public virtual void BuildInspectorBody(UIBuilder ui)
    {
        var mesh = PhosMesh;
        if (mesh == null)
        {
            AddStatRow(ui, "Inspector.Mesh.Statistics".AsLocale("Mesh statistics"),
                "Inspector.Mesh.NoData".AsLocale("no mesh data"));
            return;
        }

        int triangles = 0;
        foreach (var submesh in mesh.Submeshes)
            triangles += submesh.IndexCount / 3;

        AddStatRow(ui, "Inspector.Mesh.Vertices".AsLocale("Vertices"), mesh.VertexCount.ToString());
        AddStatRow(ui, "Inspector.Mesh.Triangles".AsLocale("Triangles"), triangles.ToString());
        AddStatRow(ui, "Inspector.Mesh.Submeshes".AsLocale("Submeshes"), mesh.Submeshes.Count.ToString());
        if (mesh.BlendShapeCount > 0)
            AddStatRow(ui, "Inspector.Mesh.BlendShapes".AsLocale("Blend shapes"), mesh.BlendShapeCount.ToString());
        if (mesh.BoneCount > 0)
            AddStatRow(ui, "Inspector.Mesh.Bones".AsLocale("Bones"), mesh.BoneCount.ToString());
    }

    private static void AddStatRow(UIBuilder ui, in LocaleText label, in LocaleText value)
    {
        // theme from the hosting panels UI tree not this components slot, the mesh slot has no UITheme above it and
        // Helio text without a font renders fuck all
        InspectorUI.FixedRow(ui.Root, label.Fallback ?? string.Empty, 24f, out var rowUi, ui.Root);
        rowUi.PushStyle();
        rowUi.MinWidth(150f);
        rowUi.PreferredWidth(220f);
        rowUi.FlexibleWidth(0.34f);
        var labelText = rowUi.Text(in label, InspectorUI.FontSize - 1f, InspectorUI.MutedColor);
        InspectorUI.FillParent(labelText.RectTransform!);
        labelText.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        labelText.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        rowUi.PopStyle();
        rowUi.PushStyle();
        rowUi.FlexibleWidth(1f);
        var valueText = rowUi.Text(in value, InspectorUI.FontSize - 1f, InspectorUI.TextColor);
        InspectorUI.FillParent(valueText.RectTransform!);
        valueText.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        valueText.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        rowUi.PopStyle();
    }

    // triggers a hook update to apply changes to Godot
    protected void MarkDirty()
    {
        _isDirty = true;
        RunApplyChanges();
    }

    public void ClearDirty()
    {
        _isDirty = false;
    }

    public PhosMesh? GetPhosMesh()
    {
        return PhosMesh;
    }

    public MeshChanges GetMeshChanges()
    {
        return MeshChanges;
    }

    public BoundingBox GetBoundingBox()
    {
        if (UseCustomBounds.Value)
        {
            return CustomBounds.Value;
        }

        var mesh = PhosMesh;
        if (mesh != null)
        {
            return mesh.CalculateBoundingBox();
        }

        return new BoundingBox();
    }

    public override void OnDestroy()
    {
        Join(finish: false);
        _jobDone?.Dispose();
        _jobDone = null;
        _pending = false;
        phosMesh?.Clear();
        phosMesh = null;
        ClearMeshData();
        GeometryChanged?.Invoke(this);
        base.OnDestroy();
    }

    // ignored before the first build, OnStart builds from whatever it holds by then
    // so a copy, load or script filling a fresh mesh field by field builds once not once per field
    protected void SubscribeToChanges<T>(SyncField<T> sync)
    {
        sync.OnChanged += _ => MeshChanged();
    }

    // for a mesh setting that isnt a plain field, like a list or a reference followed by hand
    protected void MeshChanged()
    {
        if (phosMesh == null || IsDestroyed)
            return;
        if (!IsStarted)
        {
            // OnStart is still running, the change pass wouldn't take it yet
            RegenerateMesh();
            return;
        }
        if (!_pending)
        {
            _pending = true;
            // the hook reads the mesh when it drains, so a write the change pass misses, a late update or a second
            // write after this meshs change ran, still lands in the frame it was made
            RunApplyChanges();
        }
        MarkChangeDirty();
    }
}
