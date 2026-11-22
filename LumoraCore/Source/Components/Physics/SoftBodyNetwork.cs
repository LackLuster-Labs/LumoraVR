// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Core.Networking.Streams;
using Lumora.Simulation.SoftBody;

namespace Lumora.Core.Components;

// move current and previous particle positions together or sync adds velocity out of fucking nowhere
// keep the resting shape on the host for joiners and stop streaming while at rest - xlinka
internal sealed class SoftBodyNetwork
{
    // 70 a second or twice the shape bytes look no better than these, at 60 or 90 Hz
    private const double PublishInterval = 1.0 / 30.0;
    private const float ShapeBytesPerSecond = 1200f;
    private const float Resolution = 0.002f;

    // seconds for an error to fall to about a third, whatever the frame rate
    private const float PlacementTime = 0.08f;
    private const float CarriedTime = 0.04f;
    private const float ShapeTime = 0.1f;

    // a shape update this old counts a third, the body has wobbled on since and old data would hold the wobble back
    private const float ShapeMemory = 0.3f;
    private const float VelocityGain = 0.5f;
    private const float SpinGain = 0.5f;

    // within these the stream and local agree, a resting body settled inside them can sleep
    private const float Agreed = 0.001f;
    private const float AgreedTurn = 0.002f;

    // a held body's free particles, pulled toward where it sat in the hand when it was picked up
    private const float CarryPull = 0.2f;

    private const byte HasPlacement = 1;
    private const byte HasSlice = 2;
    private const byte Resting = 4;

    private enum Mode : byte
    {
        // where it is, in the world
        Free = 0,

        // held, where it sits in the hand
        Carried = 1,

        // anchored bodies transmit shape without placement - xlinka
        Anchored = 2,
    }

    private readonly SquishyBody _body;
    private SoftBodySolver Solver => _body.Solver;

    public SoftBodyNetwork(SquishyBody body)
    {
        _body = body;
        _authority = new SimulationAuthority(body, body.SimulatingUser, () => !body.Solver.IsAwake);
    }

    // THE BODY'S OWN FRAME
    // rest offsets about the rest centre with the build turn taken out, the same on every machine whatever
    // pose the slot had when each built it
    private floatQ _buildTurn = floatQ.Identity;
    private float3[] _canon = Array.Empty<float3>();
    private float3[] _canonLocal = Array.Empty<float3>();
    private float3 _restCentreLocal;
    private floatQ _fit = floatQ.Identity;
    private int _count;
    private bool _bound;
    private bool _fresh;

    // counts this machines restarts of the body, a rebuild or a jump is no motion to match
    private byte _epoch;
    private byte _wordEpoch;
    private bool _epochKnown;

    public void Bind()
    {
        var solver = Solver;
        int n = solver.ParticleCount;
        _count = n;
        _bound = n > 0;
        _buildTurn = _body.Anchor.GlobalRotation;
        var undo = _buildTurn.Inverse;
        _canon = new float3[n];
        _canonLocal = new float3[n];
        var centre = float3.Zero;
        for (int i = 0; i < n; i++)
            centre += solver.RestLocal(i);
        _restCentreLocal = n > 0 ? centre / n : float3.Zero;
        for (int i = 0; i < n; i++)
        {
            _canon[i] = undo * solver.RestOffset(i);
            _canonLocal[i] = solver.RestLocal(i) - _restCentreLocal;
        }
        _fit = floatQ.Identity;
        _epoch++;
        _remote = new float3[n];
        _remoteAt = new double[n];
        _restSeen = new bool[n];
        Array.Fill(_remoteAt, -1.0);
        _carried = false;
        _fresh = true;
        _snapNext = true;
        _wasAwake = true;
        _finalLeft = 0;
        _lastPublish = double.NegativeInfinity;
        ForgetWord();
        var world = _body.World;
        if (world == null)
            return;
        UpdateRole(world);
        if (!_runs && _body.RestState.Count > 0)
            _recordChanged = true;
    }

    // restarted from the rest shape, paused out of view or a skin jumped, so the next update is applied whole
    public void Restarted()
    {
        _epoch++;
        _snapNext = true;
        _fresh = true;
        if (_body.RestState.Count > 0)
            _recordChanged = true;
    }

    // WHO RUNS IT

    private bool _runs = true;
    private User? _followed;
    private SoftBodyStream? _source;
    private SoftBodyStream? _own;
    private ulong _sourceLookedAt;
    private readonly SimulationAuthority _authority;

    public bool Runs => _runs;

    // true when another user is in the world to stream to
    public bool Watched => _body.World is { UserCount: > 1 };

    private static double Now(World world) => world.SessionClock.SessionSeconds;

    public User? Holder() => _authority.Holder();

    private void UpdateRole(World world)
    {
        bool runs = _authority.Runs();
        if (runs != _runs)
        {
            _runs = runs;
            ForgetWord();
            if (runs)
            {
                _lastPublish = double.NegativeInfinity;
                _finalLeft = 0;
                _wasAwake = Solver.IsAwake;
            }
            else
            {
                // handed over between two machines that both had it, close already so no snap
                _snapNext = false;
            }
        }
        var follow = runs ? null : _authority.Source();
        if (!ReferenceEquals(follow, _followed))
        {
            _source?.Forget((ulong)_body.ReferenceID);
            _source = null;
            _sourceLookedAt = 0UL;
            _followed = follow;
            _epochKnown = false;
            ForgetWord();
        }
    }

    private SoftBodyStream? Source(World world)
    {
        var user = _followed;
        if (user == null || user.IsDestroyed)
            return null;
        if (_source != null && !_source.IsDestroyed && _source.Owner == user)
            return _source;
        _source = null;
        ulong frame = world.Time.UpdateIndex;
        if (frame - _sourceLookedAt < 15UL && _sourceLookedAt != 0UL)
            return null;
        _sourceLookedAt = frame;
        _source = user.GetStream<SoftBodyStream>(IsSoftBodyStream);
        return _source;
    }

    private static readonly Func<SoftBodyStream, bool> IsSoftBodyStream = s => s.Name == SoftBodyStream.StreamName;

    private SoftBodyStream? Own(World world)
    {
        var local = world.LocalUser;
        if (local == null)
            return null;
        if (_own != null && !_own.IsDestroyed && _own.Owner == local)
            return _own;
        _own = local.GetStreamOrAdd<SoftBodyStream>(SoftBodyStream.StreamName, s => s.Group = SoftBodyStream.GroupName);
        return _own;
    }

    // HELD
    // a held body with no pins rides the hand, the anchor its pulled toward is where it sat in the hand when picked
    // up
    // without this a held jelly just sits where it lay while its slot buggers off with the hand -xlinka

    private bool _carried;
    private float4x4 _carry = float4x4.Identity;

    public bool Carried => _carried;

    // moved from outside with its slot, every machine takes the new placement whole
    public void Jumped(in floatQ turn)
    {
        _fit = (turn * _fit).Normalized;
        _epoch++;
        _pastCount = 0;
        _heldCount = 0;
        Remeasure();
    }

    public bool CarryFrame(out float4x4 frame)
    {
        frame = _carry;
        return _carried;
    }

    private void UpdateCarry()
    {
        var solver = Solver;
        bool can = solver.PinnedCount == 0 && !_body.FollowsPose;
        bool held = can && Holder() != null;
        if (held == _carried)
            return;
        _carried = held;
        ForgetWord();
        _heldCount = 0;
        if (!held)
        {
            _body.RestorePulls();
            return;
        }
        var anchor = _body.Anchor;
        var centre = solver.Centre;
        _fit = solver.FitTurn(_fit, centre);
        var turn = (anchor.GlobalRotation.Inverse * (_fit * _buildTurn)).Normalized;
        var inHand = anchor.GlobalPointToLocal(centre);
        _carry = float4x4.Translate(inHand) * float4x4.Rotate(turn) * float4x4.Translate(-_restCentreLocal);
        var pull = new float[_count];
        for (int i = 0; i < _count; i++)
            pull[i] = solver.IsPinned(i) ? 0f : CarryPull;
        solver.SetPull(pull);
        solver.Wake();
    }

    private Mode CurrentMode()
    {
        if (_body.FollowsPose || Solver.PinnedCount > 0)
            return Mode.Anchored;
        return _carried ? Mode.Carried : Mode.Free;
    }

    // call before stepping and return whether streamed placement or motion is active - xlinka
    public bool BeforeStep(float dt)
    {
        var world = _body.World;
        if (world == null || !_bound || Solver.ParticleCount != _count)
            return false;
        if (world.IsAuthority)
            _authority.Decide();
        UpdateRole(world);
        UpdateCarry();
        if (_runs)
            return false;
        return Follow(world, dt);
    }

    // after a step the runner streams and everyone else records where it was
    public void AfterStep()
    {
        var world = _body.World;
        if (world == null || !_bound)
            return;
        double now = Now(world);
        if (_runs)
            _fresh = false;
        bool awake = Solver.IsAwake;
        if (_runs)
        {
            if (awake)
                Publish(world, now, resting: false);
            else if (_wasAwake)
            {
                _finalLeft = -1;
                Publish(world, now, resting: true);
            }
            if (awake || _wasAwake)
                CarrySlot(now, final: !awake);
        }
        else
        {
            _placed = false;
        }
        Remember(now);
        if (world.IsAuthority && !awake && _wasAwake)
        {
            _recordDue = true;
            _asleepAt = now;
        }
        _wasAwake = awake;
    }

    // frame where the body didn't step
    public void WhileAsleep()
    {
        var world = _body.World;
        if (world == null || !_bound)
            return;
        double now = Now(world);
        if (_runs && _finalLeft != 0)
            Publish(world, now, resting: true);
        if (world.IsAuthority && _recordDue && now - _asleepAt > 0.25 && (_runs || _resting))
            WriteRecord(world, now);
        _wasAwake = false;
    }

    // TELLING

    private double _lastPublish = double.NegativeInfinity;
    private int _phase;
    private int _stride = 1;
    private int _finalLeft;
    private bool _wasAwake = true;
    private float _bitsPerParticle = 24f;
    private byte[] _out = new byte[256];
    private float3[] _residual = Array.Empty<float3>();
    private float3 _measuredCentre;
    private floatQ _measuredTurn = floatQ.Identity;
    private ulong _measuredFrame = ulong.MaxValue;

    private void Publish(World world, double now, bool resting)
    {
        if (!resting && now - _lastPublish < PublishInterval * 0.98)
            return;
        if (!Watched)
            return;
        // pinned cloth in the wind, every machine blows its own with gusts on the session clock. held, it streams
        if (Solver.PinnedCount > 0 && _body.Wind.Value.LengthSquared > 1e-8f && Holder() == null)
            return;
        var own = Own(world);
        if (own == null)
            return;
        var mode = CurrentMode();
        int n = _count;

        // strided pass over every particle spread across sends, one full pass once it comes to rest
        if (resting && _finalLeft < 0)
            _phase = 0;
        if (_phase >= _stride)
            _phase = 0;
        if (_phase == 0)
        {
            float perSecond = ShapeBytesPerSecond * 8f / MathF.Max(_bitsPerParticle, 1f);
            int perSend = System.Math.Clamp((int)MathF.Ceiling(perSecond * (float)PublishInterval), 1, n);
            if (resting)
                perSend = System.Math.Max(perSend, (n + 5) / 6);
            _stride = System.Math.Max(1, (n + perSend - 1) / perSend);
        }
        if (resting && _finalLeft < 0)
            _finalLeft = _stride;

        int length = Encode(mode, resting, stride: _stride, phase: _phase, ref _out);
        own.Put((ulong)_body.ReferenceID, now, _out, length);
        _lastPublish = now;
        _phase++;
        if (_finalLeft > 0)
            _finalLeft--;
    }

    // THE SLOT, where the body is. a few times a second while it moves, exactly once it settles
    private const double SlotInterval = 1.0 / 15.0;
    private const float SlotStep = 0.005f;
    private const float SlotTurn = 0.99999f;
    private double _slotAt = double.NegativeInfinity;
    private float3 _slotPos;
    private floatQ _slotTurn = floatQ.Identity;

    private void CarrySlot(double now, bool final)
    {
        if (!_body.CarriesSlot || (!final && now - _slotAt < SlotInterval))
            return;
        Remeasure();
        Measure(Mode.Free, out var centre, out var turn);
        Remeasure();
        var scale = _body.Slot.GlobalScale;
        var at = centre - turn * new float3(scale.x * _restCentreLocal.x, scale.y * _restCentreLocal.y, scale.z * _restCentreLocal.z);
        float same = MathF.Abs(turn.x * _slotTurn.x + turn.y * _slotTurn.y + turn.z * _slotTurn.z + turn.w * _slotTurn.w);
        if (!IsFinite(at) || (float3.DistanceSquared(at, _slotPos) < SlotStep * SlotStep && same > SlotTurn))
            return;
        _slotAt = now;
        _slotPos = at;
        _slotTurn = turn;
        _body.PlaceSlot(at, turn);
    }

    private void WriteRecord(World world, double now)
    {
        _recordDue = false;
        var buffer = new byte[64];
        int length = Encode(CurrentMode(), resting: true, stride: 1, phase: 0, ref buffer);
        var state = _body.RestState;
        using (world.DataModelPermissions?.EnterSystemBypass())
        {
            state.Clear();
            state.AddRange(new ArraySegment<byte>(buffer, 0, length));
        }
        RestBytesWritten += length;
    }

    public long RestBytesWritten { get; private set; }

    // centre and best-fit rotation this frame, in the mode's space
    private void Measure(Mode mode, out float3 centre, out floatQ turn)
    {
        var world = _body.World;
        ulong frame = world?.Time.UpdateIndex ?? 0UL;
        if (frame == _measuredFrame)
        {
            centre = _measuredCentre;
            turn = _measuredTurn;
            return;
        }
        var solver = Solver;
        var c = solver.Centre;
        _fit = solver.FitTurn(_fit, c);
        var t = _fit * _buildTurn;
        if (mode == Mode.Carried)
        {
            var anchor = _body.Anchor;
            c = anchor.GlobalPointToLocal(c);
            t = anchor.GlobalRotation.Inverse * t;
        }
        centre = c;
        turn = t.Normalized;
        _measuredCentre = centre;
        _measuredTurn = turn;
        _measuredFrame = frame;
    }

    private void Remeasure() => _measuredFrame = ulong.MaxValue;

    // particle offset from its rigid spot in the body's rotated frame, from the anchor rest or posed skin when anchored
    private float3 ResidualOf(Mode mode, int i, in float3 centre, in floatQ undo, in float4x4 toLocal)
    {
        var p = Solver.GetPosition(i);
        switch (mode)
        {
            case Mode.Free:
                return undo * (p - centre) - _canon[i];
            case Mode.Carried:
                return undo * (toLocal.MultiplyPoint(in p) - centre) - _canonLocal[i];
            default:
                return toLocal.MultiplyPoint(in p) - AnchoredRest(i, toLocal);
        }
    }

    private float3 AnchoredRest(int i, in float4x4 toLocal)
    {
        var goals = _body.Goals;
        if (_body.FollowsPose && goals != null && i < goals.Length)
            return toLocal.MultiplyPoint(in goals[i]);
        return Solver.RestLocal(i);
    }

    private int Encode(Mode mode, bool resting, int stride, int phase, ref byte[] buffer)
    {
        Remeasure();
        var w = new Writer(buffer);
        byte flags = (byte)((byte)mode << 3);
        if (mode != Mode.Anchored)
            flags |= HasPlacement;
        flags |= HasSlice;
        if (resting)
            flags |= Resting;
        w.Byte(flags);
        w.Byte(_epoch);

        var centre = float3.Zero;
        var turn = floatQ.Identity;
        if (mode != Mode.Anchored)
        {
            Measure(mode, out centre, out turn);
            w.Float(centre.x);
            w.Float(centre.y);
            w.Float(centre.z);
            w.Turn(turn);
        }

        int n = _count;
        if (_residual.Length < n)
            _residual = new float3[n];
        var undo = turn.Inverse;
        var toLocal = _body.Anchor.WorldToLocal;
        var range = float3.Zero;
        int taken = 0;
        for (int i = phase; i < n; i += stride)
        {
            var r = ResidualOf(mode, i, centre, undo, toLocal);
            if (!IsFinite(r))
                r = float3.Zero;
            _residual[taken++] = r;
            range = new float3(MathF.Max(range.x, MathF.Abs(r.x)), MathF.Max(range.y, MathF.Abs(r.y)), MathF.Max(range.z, MathF.Abs(r.z)));
        }
        w.Varint(n);
        w.Varint(stride);
        w.Varint(phase);
        int bx = BitsFor(range.x), by = BitsFor(range.y), bz = BitsFor(range.z);
        float rx = w.Range(range.x), ry = w.Range(range.y), rz = w.Range(range.z);
        int bits = bx | (by << 5) | (bz << 10);
        w.Byte((byte)bits);
        w.Byte((byte)(bits >> 8));
        for (int k = 0; k < taken; k++)
        {
            var r = _residual[k];
            w.Bits(Quantize(r.x, rx, bx), bx);
            w.Bits(Quantize(r.y, ry, by), by);
            w.Bits(Quantize(r.z, rz, bz), bz);
        }
        w.Flush();
        if (taken > 0)
            _bitsPerParticle = bx + by + bz;
        buffer = w.Buffer;
        return w.Length;
    }

    private static int BitsFor(float range)
    {
        if (!(range > Resolution * 0.5f))
            return 0;
        int bits = (int)MathF.Ceiling(MathF.Log2(2f * range / Resolution + 1f));
        return System.Math.Clamp(bits, 1, 16);
    }

    private static uint Quantize(float v, float range, int bits)
    {
        if (bits == 0 || !(range > 0f))
            return 0u;
        uint top = (1u << bits) - 1u;
        float t = (v + range) / (2f * range);
        return (uint)System.Math.Clamp(MathF.Round(t * top), 0f, top);
    }

    private static float Dequantize(uint q, float range, int bits)
    {
        if (bits == 0)
            return 0f;
        uint top = (1u << bits) - 1u;
        return q / (float)top * 2f * range - range;
    }

    // LISTENING

    // Retains world poses and hand-relative poses while held, so incoming updates remain aligned when the body is released.
    private struct Past
    {
        public double Time;
        public float3 Centre;
        public floatQ Turn;
        public float3 HeldCentre;
        public floatQ HeldTurn;
    }

    private struct Sample
    {
        public double Time;
        public float3 Centre;
        public floatQ Turn;
    }

    private const int PastLength = 48;
    private readonly Past[] _past = new Past[PastLength];
    private int _pastCount;
    private int _heldCount;
    private int _pastHead;

    private Sample _last;
    private Sample _prev;
    private bool _hasLast;
    private bool _hasPrev;
    private bool _newSample;
    private bool _resting;
    private bool _moving;
    private bool _snapNext = true;
    private float3[] _remote = Array.Empty<float3>();
    private double[] _remoteAt = Array.Empty<double>();
    private bool _anyRemote;
    private readonly List<SoftBodyStream.Frame> _frames = new();

    // full rest state, every particle heard since it came to rest. the body glides onto it and sleeps
    // left simulating its own settling keeps it slightly off the runners for good
    private const float GlideTime = 0.1f;
    private bool[] _restSeen = Array.Empty<bool>();
    private int _restCovered;
    private bool _placed;

    private struct Kick
    {
        public double Time;
        public float3 Linear;
        public float3 Angular;
    }

    // recent velocity corrections, the update they answered only shows up in local history later
    private readonly Kick[] _kicks = new Kick[16];
    private int _kickCount;
    private int _kickHead;

    private bool _recordChanged;
    private bool _recordDue;
    private double _asleepAt;
    private byte[] _record = Array.Empty<byte>();

    public void RecordChanged()
    {
        if (_body.World is { IsAuthority: false })
            _recordChanged = true;
    }

    private void ForgetWord()
    {
        _hasLast = false;
        _hasPrev = false;
        _newSample = false;
        _resting = false;
        _moving = false;
        if (_anyRemote)
            Array.Fill(_remoteAt, -1.0);
        _anyRemote = false;
        ClearRest();
        _kickCount = 0;
        _placed = false;
    }

    private void ClearRest()
    {
        if (_restCovered > 0)
            Array.Clear(_restSeen, 0, _restSeen.Length);
        _restCovered = 0;
    }

    private void Remember(double now)
    {
        var mode = CurrentMode();
        if (mode == Mode.Anchored)
            return;
        Remeasure();
        Measure(Mode.Free, out var centre, out var turn);
        var entry = new Past { Time = now, Centre = centre, Turn = turn };
        if (mode == Mode.Carried)
        {
            var anchor = _body.Anchor;
            entry.HeldCentre = anchor.GlobalPointToLocal(centre);
            entry.HeldTurn = (anchor.GlobalRotation.Inverse * turn).Normalized;
        }
        Remeasure();
        _pastHead = (_pastHead + 1) % PastLength;
        _past[_pastHead] = entry;
        if (_pastCount < PastLength)
            _pastCount++;
        _heldCount = mode == Mode.Carried ? System.Math.Min(_heldCount + 1, PastLength) : 0;
    }

    private ref Past PastAt(int back) => ref _past[(_pastHead - back + PastLength * 2) % PastLength];

    private static float3 CentreOf(in Past past, bool held) => held ? past.HeldCentre : past.Centre;

    private static floatQ TurnOf(in Past past, bool held) => held ? past.HeldTurn : past.Turn;

    // local pose at a past time from history, the current pose when out of range
    private bool LocalAt(double time, Mode mode, in float3 centreNow, in floatQ turnNow, out float3 centre, out floatQ turn)
    {
        centre = centreNow;
        turn = turnNow;
        bool held = mode == Mode.Carried;
        int count = held ? System.Math.Min(_heldCount, _pastCount) : _pastCount;
        if (count == 0)
            return false;
        ref var newest = ref PastAt(0);
        if (time >= newest.Time)
        {
            double ahead = time - newest.Time;
            if (ahead > 0.05)
                return false;
            if (count > 1)
            {
                ref var before = ref PastAt(1);
                double span = newest.Time - before.Time;
                if (span > 1e-3 && span < 0.1)
                {
                    float s = (float)System.Math.Min(ahead / span, 1.5);
                    centre = CentreOf(newest, held) + (CentreOf(newest, held) - CentreOf(before, held)) * s;
                    turn = TurnOf(newest, held);
                    return true;
                }
            }
            centre = CentreOf(newest, held);
            turn = TurnOf(newest, held);
            return true;
        }
        for (int back = 1; back < count; back++)
        {
            ref var older = ref PastAt(back);
            if (older.Time > time)
                continue;
            ref var newer = ref PastAt(back - 1);
            double span = newer.Time - older.Time;
            float s = span > 1e-6 ? (float)((time - older.Time) / span) : 1f;
            centre = CentreOf(older, held) + (CentreOf(newer, held) - CentreOf(older, held)) * s;
            turn = floatQ.Slerp(TurnOf(older, held), TurnOf(newer, held), s);
            return true;
        }
        return false;
    }

    private bool Follow(World world, float dt)
    {
        bool changed = false;
        _moving = false;
        var source = Source(world);
        if (source != null)
        {
            _frames.Clear();
            if (source.TakeFrames((ulong)_body.ReferenceID, _frames))
            {
                foreach (var frame in _frames)
                {
                    Read(frame.Data, frame.Length, frame.Time);
                    source.GiveBack(frame.Data);
                }
                _frames.Clear();
            }
        }
        if (_recordChanged)
        {
            _recordChanged = false;
            changed |= ApplyRecord(world);
        }
        var mode = CurrentMode();
        if (_resting && _restCovered >= _count - Solver.PinnedCount)
        {
            _fresh = false;
            if (!_placed)
                Glide(dt);
            return false;
        }
        if (mode != Mode.Anchored && _hasLast)
            changed |= CorrectPlacement(world, mode, dt);
        if (_anyRemote)
            changed |= CorrectShape(world, mode, dt);
        if (_hasLast || _anyRemote)
            _fresh = false;
        return changed || _moving;
    }

    private bool Read(byte[] data, int length, double time, bool record = false)
    {
        var r = new Reader(data, length);
        byte flags = r.Byte();
        byte epoch = r.Byte();
        var mode = (Mode)((flags >> 3) & 3);
        if (mode != CurrentMode() || r.Failed)
            return false;
        if (!record)
        {
            if (_epochKnown && epoch != _wordEpoch)
            {
                ForgetWord();
                _snapNext = true;
                _fresh = true;
            }
            _wordEpoch = epoch;
            _epochKnown = true;
        }
        bool resting = (flags & Resting) != 0;
        if (!resting)
            ClearRest();
        _placed = false;
        if ((flags & HasPlacement) != 0)
        {
            var centre = new float3(r.Float(), r.Float(), r.Float());
            var turn = r.Turn();
            if (r.Failed || !IsFinite(centre))
                return false;
            if (!_hasLast || time > _last.Time)
            {
                _prev = _last;
                _hasPrev = _hasLast;
                _last = new Sample { Time = time, Centre = centre, Turn = turn };
                _hasLast = true;
                _newSample = true;
            }
        }
        if ((flags & HasSlice) != 0)
        {
            int n = r.Varint();
            int stride = r.Varint();
            int phase = r.Varint();
            float rx = r.Range(), ry = r.Range(), rz = r.Range();
            int bits = r.Byte() | (r.Byte() << 8);
            int bx = bits & 31, by = (bits >> 5) & 31, bz = (bits >> 10) & 31;
            if (r.Failed || n != _count || stride < 1 || phase < 0 || bx > 16 || by > 16 || bz > 16)
                return false;
            for (int i = phase; i < n; i += stride)
            {
                float x = Dequantize(r.Bits(bx), rx, bx);
                float y = Dequantize(r.Bits(by), ry, by);
                float z = Dequantize(r.Bits(bz), rz, bz);
                if (r.Failed)
                    return false;
                _remote[i] = new float3(x, y, z);
                _remoteAt[i] = time;
                if (resting && !_restSeen[i])
                {
                    _restSeen[i] = true;
                    if (!Solver.IsPinned(i))
                        _restCovered++;
                }
            }
            _anyRemote = true;
        }
        _resting = resting;
        if (!resting)
            _moving = true;
        return true;
    }

    private bool ApplyRecord(World world)
    {
        var state = _body.RestState;
        int length = state.Count;
        if (length == 0)
            return false;
        if (_record.Length < length)
            _record = new byte[length];
        for (int i = 0; i < length; i++)
            _record[i] = state[i];
        double now = Now(world);
        // a record is the shape at rest here and now, no time to line up with
        _pastCount = 0;
        bool read = Read(_record, length, now, record: true);
        _moving = false;
        if (!read)
            return false;
        _hasPrev = false;
        _resting = true;
        if (!_fresh)
            return true;
        PlaceAtWord();
        return false;
    }

    private float3 WordPosition(Mode mode, int i, in float4x4 toWorld, in float4x4 toLocal)
    {
        var r = _remote[i];
        return mode switch
        {
            Mode.Free => _hasLast ? _last.Centre + _last.Turn * (_canon[i] + r) : Solver.GetPosition(i),
            Mode.Carried => _hasLast ? toWorld.MultiplyPoint(_last.Centre + _last.Turn * (_canonLocal[i] + r)) : Solver.GetPosition(i),
            _ => toWorld.MultiplyPoint(AnchoredRest(i, toLocal) + r),
        };
    }

    // moves onto the rest state a fraction per frame with no velocity, sleeps once it agrees
    private void Glide(float dt)
    {
        var mode = CurrentMode();
        var solver = Solver;
        var anchor = _body.Anchor;
        var toWorld = anchor.LocalToWorld;
        var toLocal = anchor.WorldToLocal;
        float a = 1f - MathF.Exp(-dt / GlideTime);
        float worst = 0f;
        for (int i = 0; i < _count; i++)
        {
            if (_remoteAt[i] < 0.0 || solver.IsPinned(i))
                continue;
            var at = solver.GetPosition(i);
            var d = WordPosition(mode, i, toWorld, toLocal) - at;
            worst = MathF.Max(worst, d.LengthSquared);
            solver.Place(i, at + d * a);
        }
        if (worst < Agreed * Agreed * 4f)
        {
            PlaceAtWord();
            _placed = true;
            return;
        }
        solver.Rest();
        Remeasure();
        _body.WriteBack();
    }

    // snaps onto the stream with no velocity, for a late joiner or a restarted body
    private void PlaceAtWord()
    {
        var mode = CurrentMode();
        var solver = Solver;
        var anchor = _body.Anchor;
        var toWorld = anchor.LocalToWorld;
        var toLocal = anchor.WorldToLocal;
        for (int i = 0; i < _count; i++)
        {
            if (_remoteAt[i] < 0.0 || solver.IsPinned(i))
                continue;
            solver.Place(i, WordPosition(mode, i, toWorld, toLocal));
        }
        var c = solver.Centre;
        for (int k = 0; k < 3; k++)
            _fit = solver.FitTurn(_fit, c);
        solver.ShapeTurn = _fit;
        solver.Rest();
        Remeasure();
        _snapNext = false;
        _body.WriteBack();
    }

    private bool CorrectPlacement(World world, Mode mode, float dt)
    {
        Measure(mode, out var centreNow, out var turnNow);
        bool known = LocalAt(_last.Time, mode, centreNow, turnNow, out var centreThen, out var turnThen);
        var error = _last.Centre - centreThen;
        var turnError = (_last.Turn * turnThen.Inverse).Normalized;
        if (turnError.w < 0f)
            turnError = new floatQ(-turnError.x, -turnError.y, -turnError.z, -turnError.w);
        float distance = error.Length;
        float angle = 2f * MathF.Acos(System.Math.Clamp(turnError.w, -1f, 1f));
        if (!float.IsFinite(distance) || !float.IsFinite(angle))
            return false;

        if (_snapNext && _fresh && _hasLast)
        {
            // a late joiners first word for a body already moving elsewhere, it starts there not where the slot is
            _snapNext = false;
            if (distance > 0.05f || angle > 0.1f)
            {
                MoveBody(mode, centreNow, turnError, error);
                return true;
            }
        }
        _snapNext = false;
        if (!known && !_resting)
        {
            _newSample = false;
            return false;
        }

        float far = MathF.Max(1.5f, Extent * 3f);
        if (distance > far)
        {
            MoveBody(mode, centreNow, turnError, error);
            return true;
        }
        bool moved = false;
        if (distance > Agreed || angle > AgreedTurn || !_resting)
        {
            float a = 1f - MathF.Exp(-dt / (mode == Mode.Carried ? CarriedTime : PlacementTime));
            var part = floatQ.Slerp(floatQ.Identity, turnError, a);
            MoveBody(mode, centreNow, part, error * a);
            moved = distance > Agreed || angle > AgreedTurn;
        }
        if (_newSample && _hasPrev && known && !_resting)
            moved |= MatchMotion(mode, centreNow, Now(world));
        _newSample = false;
        return moved;
    }

    private float Extent => MathF.Max(Solver.AverageEdgeLength * 4f, 0.1f);

    private void MoveBody(Mode mode, in float3 pivot, in floatQ turn, in float3 shift)
    {
        var solver = Solver;
        if (mode == Mode.Carried)
        {
            var anchor = _body.Anchor;
            var toWorld = anchor.LocalToWorld;
            var spin = anchor.GlobalRotation;
            var worldTurn = (spin * turn * spin.Inverse).Normalized;
            var worldShift = toWorld.MultiplyVector(in shift);
            solver.MoveRigid(toWorld.MultiplyPoint(in pivot), worldTurn, worldShift);
            _fit = (worldTurn * _fit).Normalized;
            _carry = float4x4.Translate(pivot + shift) * float4x4.Rotate(turn) * float4x4.Translate(-pivot) * _carry;
            for (int back = 0; back < _pastCount; back++)
            {
                ref var past = ref PastAt(back);
                past.Centre += worldShift;
                past.Turn = (worldTurn * past.Turn).Normalized;
                if (back < _heldCount)
                {
                    past.HeldCentre += shift;
                    past.HeldTurn = (turn * past.HeldTurn).Normalized;
                }
            }
        }
        else
        {
            solver.MoveRigid(pivot, turn, shift);
            _fit = (turn * _fit).Normalized;
            for (int back = 0; back < _pastCount; back++)
            {
                ref var past = ref PastAt(back);
                past.Centre += shift;
                past.Turn = (turn * past.Turn).Normalized;
            }
        }
        if (_measuredFrame != ulong.MaxValue)
        {
            _measuredCentre += shift;
            _measuredTurn = (turn * _measuredTurn).Normalized;
        }
    }

    // once per update compare local velocity to the streams and correct a fraction of the difference
    // without it a throw seen slightly differently here flies on slightly differently forever
    private bool MatchMotion(Mode mode, in float3 centreNow, double now)
    {
        double span = _last.Time - _prev.Time;
        if (span < 0.008 || span > 0.25)
            return false;
        if (!LocalAt(_prev.Time, mode, centreNow, floatQ.Identity, out var c0, out var t0)
            || !LocalAt(_last.Time, mode, centreNow, floatQ.Identity, out var c1, out var t1))
            return false;
        float inv = (float)(1.0 / span);
        var localLinear = (c1 - c0) * inv;
        var localSpin = Spin(t0, t1) * inv;
        for (int k = 0; k < _kickCount; k++)
        {
            ref var kick = ref _kicks[(_kickHead - k + _kicks.Length) % _kicks.Length];
            float share = kick.Time >= _last.Time ? 1f : kick.Time <= _prev.Time ? 0f : (float)((_last.Time - kick.Time) / span);
            localLinear += kick.Linear * share;
            localSpin += kick.Angular * share;
        }
        var linear = ((_last.Centre - _prev.Centre) * inv - localLinear) * VelocityGain;
        var angular = (Spin(_prev.Turn, _last.Turn) * inv - localSpin) * SpinGain;
        if (!IsFinite(linear) || !IsFinite(angular))
            return false;
        float most = 20f;
        if (linear.LengthSquared > most * most)
            linear = linear.Normalized * most;
        if (angular.LengthSquared > most * most)
            angular = angular.Normalized * most;
        if (linear.LengthSquared < 1e-6f && angular.LengthSquared < 1e-6f)
            return false;
        var solver = Solver;
        if (mode == Mode.Carried)
        {
            var anchor = _body.Anchor;
            solver.AddMotion(solver.Centre, anchor.LocalToWorld.MultiplyVector(in linear), anchor.GlobalRotation * angular);
        }
        else
        {
            solver.AddMotion(solver.Centre, linear, angular);
        }
        _kickHead = (_kickHead + 1) % _kicks.Length;
        _kicks[_kickHead] = new Kick { Time = now, Linear = linear, Angular = angular };
        if (_kickCount < _kicks.Length)
            _kickCount++;
        return true;
    }

    // rotation from a to b as axis * angle
    private static float3 Spin(in floatQ a, in floatQ b)
    {
        var d = (b * a.Inverse).Normalized;
        if (d.w < 0f)
            d = new floatQ(-d.x, -d.y, -d.z, -d.w);
        var axis = new float3(d.x, d.y, d.z);
        float sin = axis.Length;
        if (sin < 1e-7f)
            return float3.Zero;
        float angle = 2f * MathF.Atan2(sin, d.w);
        return axis * (angle / sin);
    }

    private bool CorrectShape(World world, Mode mode, float dt)
    {
        double now = Now(world);
        float a = 1f - MathF.Exp(-dt / ShapeTime);
        var centre = float3.Zero;
        var turn = floatQ.Identity;
        if (mode != Mode.Anchored)
            Measure(mode, out centre, out turn);
        var undo = turn.Inverse;
        var anchor = _body.Anchor;
        var toLocal = anchor.WorldToLocal;
        var toWorld = anchor.LocalToWorld;
        var solver = Solver;
        float agreed = Resolution;
        float agreedSq = agreed * agreed;
        bool moved = false;
        bool snap = _fresh;
        for (int i = 0; i < _count; i++)
        {
            double at = _remoteAt[i];
            if (at < 0.0 || solver.IsPinned(i))
                continue;
            float weight = _resting ? 1f : MathF.Exp(-(float)(now - at) / ShapeMemory);
            if (weight < 0.05f)
                continue;
            var error = _remote[i] - ResidualOf(mode, i, centre, undo, toLocal);
            float sq = error.LengthSquared;
            if (sq < agreedSq || !float.IsFinite(sq))
                continue;
            float k = snap ? 1f : a * weight;
            var step = mode == Mode.Anchored ? error * k : turn * (error * k);
            solver.Shift(i, mode == Mode.Free ? step : toWorld.MultiplyVector(in step));
            moved = true;
        }
        if (moved)
            Remeasure();
        return moved;
    }

    private static bool IsFinite(in float3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);

    // BYTES

    private struct Writer
    {
        public byte[] Buffer;
        public int Length;
        private ulong _bits;
        private int _bitCount;

        public Writer(byte[] buffer)
        {
            Buffer = buffer;
            Length = 0;
            _bits = 0;
            _bitCount = 0;
        }

        private void Room(int more)
        {
            if (Length + more <= Buffer.Length)
                return;
            Array.Resize(ref Buffer, System.Math.Max(Buffer.Length * 2, Length + more));
        }

        public void Byte(byte b)
        {
            Room(1);
            Buffer[Length++] = b;
        }

        public void Float(float f)
        {
            Room(4);
            BitConverter.TryWriteBytes(Buffer.AsSpan(Length, 4), f);
            Length += 4;
        }

        public void Varint(int value)
        {
            uint v = (uint)value;
            while (v >= 0x80)
            {
                Byte((byte)(v | 0x80));
                v >>= 7;
            }
            Byte((byte)v);
        }

        // w kept non-negative, so the sign rides free
        public void Turn(in floatQ q)
        {
            var t = q.w < 0f ? new floatQ(-q.x, -q.y, -q.z, -q.w) : q;
            Short(t.x);
            Short(t.y);
            Short(t.z);
            Short(t.w);
        }

        private void Short(float v)
        {
            short s = (short)System.Math.Clamp(MathF.Round(v * 32767f), -32767f, 32767f);
            Room(2);
            BitConverter.TryWriteBytes(Buffer.AsSpan(Length, 2), s);
            Length += 2;
        }

        // half-precision range rounded up, never smaller than asked, so no value falls outside
        public float Range(float range)
        {
            var half = (Half)range;
            float back = (float)half;
            if (back < range)
            {
                half = BitConverter.UInt16BitsToHalf((ushort)(BitConverter.HalfToUInt16Bits(half) + 1));
                back = (float)half;
            }
            if (!float.IsFinite(back))
            {
                half = Half.MaxValue;
                back = (float)half;
            }
            Room(2);
            BitConverter.TryWriteBytes(Buffer.AsSpan(Length, 2), BitConverter.HalfToUInt16Bits(half));
            Length += 2;
            return back;
        }

        public void Bits(uint value, int count)
        {
            if (count == 0)
                return;
            _bits |= (ulong)(value & ((1u << count) - 1u)) << _bitCount;
            _bitCount += count;
            while (_bitCount >= 8)
            {
                Byte((byte)_bits);
                _bits >>= 8;
                _bitCount -= 8;
            }
        }

        public void Flush()
        {
            if (_bitCount > 0)
                Byte((byte)_bits);
            _bits = 0;
            _bitCount = 0;
        }
    }

    private struct Reader
    {
        private readonly byte[] _data;
        private readonly int _length;
        private int _at;
        private ulong _bits;
        private int _bitCount;
        public bool Failed;

        public Reader(byte[] data, int length)
        {
            _data = data;
            _length = length;
            _at = 0;
            _bits = 0;
            _bitCount = 0;
            Failed = false;
        }

        public byte Byte()
        {
            if (_at >= _length)
            {
                Failed = true;
                return 0;
            }
            return _data[_at++];
        }

        public float Float()
        {
            if (_at + 4 > _length)
            {
                Failed = true;
                return 0f;
            }
            float f = BitConverter.ToSingle(_data, _at);
            _at += 4;
            return f;
        }

        public int Varint()
        {
            uint v = 0;
            for (int shift = 0; shift < 35; shift += 7)
            {
                byte b = Byte();
                v |= (uint)(b & 0x7f) << shift;
                if ((b & 0x80) == 0)
                    return (int)v;
            }
            Failed = true;
            return 0;
        }

        public floatQ Turn()
        {
            float x = Short(), y = Short(), z = Short(), w = Short();
            var q = new floatQ(x, y, z, w);
            float len = MathF.Sqrt(x * x + y * y + z * z + w * w);
            return len > 1e-4f ? new floatQ(x / len, y / len, z / len, w / len) : floatQ.Identity;
        }

        private float Short()
        {
            if (_at + 2 > _length)
            {
                Failed = true;
                return 0f;
            }
            short s = BitConverter.ToInt16(_data, _at);
            _at += 2;
            return s / 32767f;
        }

        public float Range()
        {
            if (_at + 2 > _length)
            {
                Failed = true;
                return 0f;
            }
            var half = BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(_data, _at));
            _at += 2;
            float f = (float)half;
            return float.IsFinite(f) && f >= 0f ? f : 0f;
        }

        public uint Bits(int count)
        {
            if (count == 0)
                return 0u;
            while (_bitCount < count)
            {
                if (_at >= _length)
                {
                    Failed = true;
                    return 0u;
                }
                _bits |= (ulong)_data[_at++] << _bitCount;
                _bitCount += 8;
            }
            uint v = (uint)(_bits & ((1UL << count) - 1UL));
            _bits >>= count;
            _bitCount -= count;
            return v;
        }
    }
}
