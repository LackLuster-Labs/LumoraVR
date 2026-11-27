// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering")]
public sealed class TrailRenderer : ImplementableComponent
{
    // points past this drop oldest first. changing it RESETS the trail
    public const int MaxPointLimit = 512;

    [Group("Recording")]
    // false stops new points, existing ones still age out so the trail dies off, doesn't vanish
    public readonly Sync<bool> Emit = new();

    // empty = world space
    public readonly SyncRef<Slot> Space = new();

    // metres of travel before another point commits
    // the head point follows the slot every frame anyway so the tip stays on the object
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MinVertexDistance = new();

    // seconds a point lives
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> MaxPointAge = new();

    public readonly Sync<int> MaxPoints = new();

    [Group("Shape")]
    // world diameter at the head, before the curve below
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Width = new();

    // keys 0 at the head on the object to 1 at the oldest end, empty = constant width
    public readonly SyncFieldList<float> WidthTimes = new();
    public readonly SyncFieldList<float> WidthValues = new();

    // drawn vertices per control segment, 1 = raw polyline
    public readonly Sync<int> Smoothing = new();

    [Group("Color")]
    public readonly Sync<colorHDR> Color = new();

    // 0 at the head like the width curve, empty leaves the tint alone
    public readonly SyncFieldList<float> ColorTimes = new();
    public readonly SyncFieldList<colorHDR> ColorValues = new();

    public readonly Sync<float> EmissionStrength = new();

    [Group("Rendering")]
    public readonly Sync<StrandUVMode> UVMode = new();

    // world length of one texture repeat under TilePerSegment
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> TileLength = new();

    public readonly Sync<StrandAlignment> Alignment = new();

    // band face normal under VelocityAligned, in recording space
    public readonly Sync<float3> AlignmentUp = new();

    public readonly AssetRef<TextureAsset> Texture = new();

    public readonly Sync<int> RenderQueue = new();

    // metres, 0 = always drawn
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MaxViewDistance = new();

    private static readonly float3[] EmptyPositions = System.Array.Empty<float3>();
    private static readonly colorHDR[] EmptyColors = System.Array.Empty<colorHDR>();
    private static readonly float[] EmptyWidths = System.Array.Empty<float>();

    // committed points as a ring, newest at _head, so a full trail never shifts its whole history per new point
    private float3[] _ringPositions = System.Array.Empty<float3>();
    private double[] _ringTimes = System.Array.Empty<double>();
    private int _head;
    private int _count;
    private int _capacity;

    private float3[] _positions = EmptyPositions;
    private colorHDR[] _colors = EmptyColors;
    private float[] _widths = EmptyWidths;
    private int _pointCount;

    private readonly FloatCurve _widthCurve = new();
    private readonly ColorGradient _colorGradient = new();
    private int _widthRevision = -1;
    private int _colorRevision = -1;

    private float3 _lastHead;
    private bool _haveHead;
    private Slot? _lastSpace;

    // head first, oldest last, recording space, valid [0, PointCount)
    public float3[] Positions => _positions;

    public colorHDR[] Colors => _colors;

    // diameters like the particle sim publishes, the renderer offsets by half
    public float[] Widths => _widths;

    public int PointCount => _pointCount;

    // bumped only when published points change, a parked non-emitting trail costs the renderer no rebuilds
    public int Version { get; private set; }

    // null = world space
    public Slot? RecordingSpace => Space.Target;

    public override void OnInit()
    {
        base.OnInit();
        Emit.Value = true;
        MinVertexDistance.Value = 0.03f;
        MaxPointAge.Value = 0.5f;
        MaxPoints.Value = 48;
        Width.Value = 0.08f;
        Smoothing.Value = 4;
        Color.Value = colorHDR.White;
        EmissionStrength.Value = 1.4f;
        TileLength.Value = 1f;
        Alignment.Value = StrandAlignment.CameraFacing;
        AlignmentUp.Value = float3.Up;
        RenderQueue.Value = 60;
        MaxViewDistance.Value = 0f;
    }

    // anything teleporting the object has to call this or the trail streaks right across the bloody map
    public void ResetTrail()
    {
        _head = 0;
        _count = 0;
        _pointCount = 0;
        _haveHead = false;
        Version++;
    }

    public override void OnLateUpdate(float delta)
    {
        base.OnLateUpdate(delta);
        if (IsDestroyed || Slot == null)
            return;

        var space = Space.Target;
        if (!ReferenceEquals(space, _lastSpace))
        {
            _lastSpace = space;
            ResetTrail();
        }

        EnsureCapacity();
        RebuildCurves();

        double now = World?.Time.TotalTime ?? 0.0;
        var head = space != null && !space.IsDestroyed
            ? space.GlobalPointToLocal(Slot.GlobalPosition)
            : Slot.GlobalPosition;

        bool changed = Expire(now);
        changed |= Record(head, now);

        // stopped object with unexpired points draws the same ribbon as last frame, bumping anyway rebuilds it every
        // frame for nothing
        changed |= !_haveHead || (head - _lastHead).LengthSquared > 1e-10f;
        _lastHead = head;
        _haveHead = true;

        Publish(head);
        if (changed)
            Version++;
    }

    private bool Record(in float3 head, double now)
    {
        if (!Emit.Value || !Enabled || !Slot.IsActive)
            return false;

        if (_count == 0)
        {
            Push(head, now);
            return true;
        }

        float minimum = System.Math.Max(1e-4f, MinVertexDistance.Value);
        if ((head - _ringPositions[_head]).LengthSquared < minimum * minimum)
            return false;

        Push(head, now);
        return true;
    }

    private void Push(in float3 point, double time)
    {
        if (_capacity == 0)
            return;
        if (_count == 0)
        {
            _head = 0;
            _count = 1;
        }
        else
        {
            _head++;
            if (_head == _capacity)
                _head = 0;
            if (_count < _capacity)
                _count++;
        }
        _ringPositions[_head] = point;
        _ringTimes[_head] = time;
    }

    private bool Expire(double now)
    {
        float age = System.Math.Max(0f, MaxPointAge.Value);
        if (age <= 0f || _count == 0)
            return false;

        bool dropped = false;
        while (_count > 0)
        {
            int oldest = _head - (_count - 1);
            if (oldest < 0)
                oldest += _capacity;
            if (now - _ringTimes[oldest] <= age)
                break;
            _count--;
            dropped = true;
        }
        return dropped;
    }

    // head first, index 0 sits on the object and the curves read 0 there, same as the particle sims strands
    // so one geometry builder draws both -xlinka
    private void Publish(in float3 head)
    {
        int points = _count > 0 ? _count + 1 : 0;
        if (points < 2)
        {
            _pointCount = 0;
            return;
        }

        if (_positions.Length < points)
        {
            _positions = new float3[points];
            _colors = new colorHDR[points];
            _widths = new float[points];
        }

        float width = System.Math.Max(0f, Width.Value);
        var tint = Color.Value;
        float step = 1f / (points - 1);

        _positions[0] = head;
        for (int i = 1; i < points; i++)
        {
            int index = _head - (i - 1);
            if (index < 0)
                index += _capacity;
            _positions[i] = _ringPositions[index];
        }

        for (int i = 0; i < points; i++)
        {
            float t = i * step;
            _widths[i] = width * _widthCurve.Sample(t);
            _colors[i] = tint * _colorGradient.Sample(t);
        }

        _pointCount = points;
    }

    private void EnsureCapacity()
    {
        int wanted = System.Math.Clamp(MaxPoints.Value, 2, MaxPointLimit);
        if (wanted == _capacity)
            return;

        _capacity = wanted;
        _ringPositions = new float3[wanted];
        _ringTimes = new double[wanted];
        ResetTrail();
    }

    private void RebuildCurves()
    {
        ParticleCurveHelper.Rebuild(WidthTimes, WidthValues, _widthCurve, ref _widthRevision);
        ParticleCurveHelper.RebuildGradient(ColorTimes, ColorValues, _colorGradient, ref _colorRevision);
    }
}
