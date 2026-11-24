// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar.IK;

// snapshot and writeback require the world thread but the numeric solve does not
// preserve Slot transform arithmetic exactly or the two solve paths drift - xlinka
internal sealed class SolvePose
{
    private const int DirtyTrs = 1;
    private const int DirtyLocalToWorld = 2;
    private const int DirtyWorldToLocal = 4;
    private const int DirtyPosition = 8;
    private const int DirtyRotation = 16;
    private const int DirtyScale = 32;
    private const int DirtyGlobal = DirtyLocalToWorld | DirtyWorldToLocal | DirtyPosition | DirtyRotation | DirtyScale;

    private readonly Dictionary<Slot, int> _index = new(ReferenceEqualityComparer.Instance);
    private Slot[] _slots = Array.Empty<Slot>();
    private Slot?[] _builtParent = Array.Empty<Slot?>();
    private int[] _parent = Array.Empty<int>();
    private int[] _firstChild = Array.Empty<int>();
    private int[] _nextSibling = Array.Empty<int>();
    private int[] _dirty = Array.Empty<int>();
    private float3[] _lp = Array.Empty<float3>(), _ls = Array.Empty<float3>();
    private floatQ[] _lr = Array.Empty<floatQ>();
    private float3[] _gp = Array.Empty<float3>(), _gs = Array.Empty<float3>();
    private floatQ[] _gr = Array.Empty<floatQ>();
    private float4x4[] _trs = Array.Empty<float4x4>(), _l2w = Array.Empty<float4x4>(), _w2l = Array.Empty<float4x4>();
    // an entry whose parent isnt in the pose hangs off that parents world numbers, which nothing in a solve moves
    private float4x4[] _outerL2W = Array.Empty<float4x4>();
    private floatQ[] _outerRot = Array.Empty<floatQ>();
    private float3[] _outerScale = Array.Empty<float3>();
    // fields the slot would refuse, drive holds it or world config lock, ignore the solves write too. apply passes
    // the
    // last refused value to the field so its refused the same way
    private bool[] _lockPos = Array.Empty<bool>(), _lockRot = Array.Empty<bool>();
    private bool[] _refusedPos = Array.Empty<bool>(), _refusedRot = Array.Empty<bool>();
    private float3[] _triedPos = Array.Empty<float3>();
    private floatQ[] _triedRot = Array.Empty<floatQ>();
    // written at least once in the solve. on the slots that drops every cached transform below it, even if the value
    // came back the same
    private bool[] _touched = Array.Empty<bool>();
    private int _count;

    public int Count => _count;

    // false when a given slot isnt under stop, the pose would reach above its own avatar and maybe into another ones
    public bool Contained { get; private set; }

    // every slot given and every slot between it and stop, stop included, parents ahead of their children
    public void Build(List<Slot> seeds, Slot? stop)
    {
        _index.Clear();
        Contained = stop != null;
        var found = new List<Slot>();
        foreach (var seed in seeds)
        {
            bool reached = false;
            for (var cursor = seed; cursor != null && !cursor.IsDestroyed; cursor = cursor.Parent)
            {
                if (_index.ContainsKey(cursor) || ReferenceEquals(cursor, stop))
                {
                    if (!_index.ContainsKey(cursor))
                    {
                        _index[cursor] = -1;
                        found.Add(cursor);
                    }
                    reached = true;
                    break;
                }
                _index[cursor] = -1;
                found.Add(cursor);
            }
            Contained &= reached;
        }
        var depth = new Dictionary<Slot, int>(ReferenceEqualityComparer.Instance);
        foreach (var slot in found)
            depth[slot] = slot.Depth;
        var order = new List<Slot>(found);
        // stable, equal depths keep the order they were found in
        var position = new Dictionary<Slot, int>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < order.Count; i++)
            position[order[i]] = i;
        order.Sort((a, b) =>
        {
            int d = depth[a].CompareTo(depth[b]);
            return d != 0 ? d : position[a].CompareTo(position[b]);
        });

        int was = _count;
        _count = order.Count;
        Grow(_count);
        if (was > _count)
            Array.Clear(_slots, _count, was - _count);
        for (int i = 0; i < _count; i++)
        {
            _slots[i] = order[i];
            _index[order[i]] = i;
        }
        for (int i = 0; i < _count; i++)
        {
            var parent = _slots[i].Parent;
            _builtParent[i] = parent;
            _parent[i] = parent != null && _index.TryGetValue(parent, out int p) ? p : -1;
            _firstChild[i] = -1;
            _nextSibling[i] = -1;
        }
        for (int i = _count - 1; i >= 0; i--)
        {
            int p = _parent[i];
            if (p < 0)
                continue;
            _nextSibling[i] = _firstChild[p];
            _firstChild[p] = i;
        }
    }

    private void Grow(int count)
    {
        if (_slots.Length >= count)
            return;
        int size = System.Math.Max(count, 16);
        Array.Resize(ref _slots, size);
        Array.Resize(ref _builtParent, size);
        Array.Resize(ref _parent, size);
        Array.Resize(ref _firstChild, size);
        Array.Resize(ref _nextSibling, size);
        Array.Resize(ref _dirty, size);
        Array.Resize(ref _lp, size);
        Array.Resize(ref _ls, size);
        Array.Resize(ref _lr, size);
        Array.Resize(ref _gp, size);
        Array.Resize(ref _gs, size);
        Array.Resize(ref _gr, size);
        Array.Resize(ref _trs, size);
        Array.Resize(ref _l2w, size);
        Array.Resize(ref _w2l, size);
        Array.Resize(ref _outerL2W, size);
        Array.Resize(ref _outerRot, size);
        Array.Resize(ref _outerScale, size);
        Array.Resize(ref _lockPos, size);
        Array.Resize(ref _lockRot, size);
        Array.Resize(ref _refusedPos, size);
        Array.Resize(ref _refusedRot, size);
        Array.Resize(ref _triedPos, size);
        Array.Resize(ref _triedRot, size);
        Array.Resize(ref _touched, size);
    }

    // must match what BeginModification refuses a silent write for, minus the permission check the solves bypass skips
    private static bool Refuses<T>(SyncField<T> field)
        => (field.IsBlockedByDrive && !field.IsLoading && !field.IsWithinHookCallback && !field.IsInInitPhase)
           || !field.AllowsConfigWrite;

    // world thread. false when a slot went away or got reparented since the build, then this frame solves on the slots
    public bool Gather()
    {
        for (int i = 0; i < _count; i++)
        {
            var slot = _slots[i];
            if (slot.IsDestroyed || !ReferenceEquals(slot.Parent, _builtParent[i]))
                return false;
        }
        for (int i = 0; i < _count; i++)
        {
            var slot = _slots[i];
            _lp[i] = slot.LocalPosition.Value;
            _lr[i] = slot.LocalRotation.Value;
            _ls[i] = slot.LocalScale.Value;
            // the slots cached state exactly as it holds it, a value a setter left there reads back as that value
            slot.ReadTransformState(out _dirty[i], out _trs[i], out _l2w[i], out _w2l[i], out _gp[i], out _gr[i], out _gs[i]);
            _lockPos[i] = Refuses(slot.LocalPosition);
            _lockRot[i] = Refuses(slot.LocalRotation);
            _refusedPos[i] = _refusedRot[i] = _touched[i] = false;
            if (_parent[i] < 0)
            {
                // nothing in the solve moves these, the solve on the slots would read them the same
                var outer = slot.Parent;
                if (outer != null)
                {
                    _outerL2W[i] = outer.LocalToWorld;
                    _outerRot[i] = outer.GlobalRotation;
                    _outerScale[i] = outer.GlobalScale;
                }
            }
        }
        return true;
    }

    // world thread, parents first. one write per field and only where the solve left something different, then the
    // slots cached state becomes what the solve left cached so the reads after it find the transforms ready
    public int Apply()
    {
        int written = 0;
        for (int i = 0; i < _count; i++)
        {
            var slot = _slots[i];
            if (slot.IsDestroyed)
                continue;
            bool wrote = false;
            if (_lockPos[i])
            {
                if (_refusedPos[i])
                    slot.LocalPosition.SetValueSilently(_triedPos[i], change: true);
            }
            else if (Put(slot.LocalPosition, _lp[i], Nudge(_lp[i])))
            {
                wrote = true;
                written++;
            }
            if (_lockRot[i])
            {
                if (_refusedRot[i])
                    slot.LocalRotation.SetValueSilently(_triedRot[i], change: true);
            }
            else if (Put(slot.LocalRotation, _lr[i], Nudge(_lr[i])))
            {
                wrote = true;
                written++;
            }
            if (!wrote && _touched[i])
                slot.DropTransformCache();
            slot.TakeTransformState(_dirty[i], in _trs[i], in _l2w[i], in _w2l[i], in _gp[i], in _gr[i], in _gs[i]);
        }
        return written;
    }

    // a write the field treats as no change, 0 turned -0, floats are fucking great, still has to land the same
    // way the solves own writes through some other value on the way would have landed it
    private static bool Put<T>(SyncField<T> field, T value, T other) where T : unmanaged
    {
        T held = field.Value;
        if (Same(held, value))
            return false;
        if (EqualityComparer<T>.Default.Equals(held, value))
            field.SetValueSilently(other, change: true);
        field.SetValueSilently(value, change: true);
        return true;
    }

    private static unsafe bool Same<T>(T a, T b) where T : unmanaged
        => new ReadOnlySpan<byte>(&a, sizeof(T)).SequenceEqual(new ReadOnlySpan<byte>(&b, sizeof(T)));

    private static float3 Nudge(float3 v) => new float3(v.x + 1f, v.y, v.z);

    private static floatQ Nudge(floatQ q) => new floatQ(q.x, q.y, q.z, q.w + 1f);

    private int At(Slot slot)
    {
        if (slot != null && _index.TryGetValue(slot, out int i))
            return i;
        throw new InvalidOperationException("a solve away from the slots reached a bone it did not gather");
    }

    public float3 Position(Slot slot) => PositionAt(At(slot));

    public floatQ Rotation(Slot slot) => RotationAt(At(slot));

    public float3 Scale(Slot slot) => ScaleAt(At(slot));

    public float3 LocalPosition(Slot slot) => _lp[At(slot)];

    public floatQ LocalRotation(Slot slot) => _lr[At(slot)];

    public float3 LocalScale(Slot slot) => _ls[At(slot)];

    public float3 PointToLocal(Slot slot, float3 point)
    {
        int i = At(slot);
        EnsureWorldToLocal(i);
        return _w2l[i].MultiplyPoint(point);
    }

    public floatQ RotationToLocal(Slot slot, floatQ rotation) => RotationAt(At(slot)).Inverse * rotation;

    public float3 DirectionToGlobal(Slot slot, float3 direction)
    {
        int i = At(slot);
        EnsureLocalToWorld(i);
        return _l2w[i].MultiplyVector(direction);
    }

    public void SetLocalPosition(Slot slot, float3 value)
    {
        int i = At(slot);
        if (EqualityComparer<float3>.Default.Equals(_lp[i], value))
            return;
        if (_lockPos[i])
        {
            _refusedPos[i] = true;
            _triedPos[i] = value;
            return;
        }
        _lp[i] = value;
        Changed(i);
    }

    public void SetLocalRotation(Slot slot, floatQ value)
    {
        int i = At(slot);
        if (EqualityComparer<floatQ>.Default.Equals(_lr[i], value))
            return;
        if (_lockRot[i])
        {
            _refusedRot[i] = true;
            _triedRot[i] = value;
            return;
        }
        _lr[i] = value;
        Changed(i);
    }

    private void Changed(int i)
    {
        _touched[i] = true;
        _dirty[i] |= DirtyTrs;
        Unsettle(i);
    }

    private void Unsettle(int i)
    {
        if ((_dirty[i] & DirtyGlobal) == DirtyGlobal)
            return;
        _dirty[i] |= DirtyGlobal;
        for (int c = _firstChild[i]; c >= 0; c = _nextSibling[c])
            Unsettle(c);
    }

    private void EnsureTrs(int i)
    {
        if ((_dirty[i] & DirtyTrs) == 0)
            return;
        _trs[i] = float4x4.TRS(_lp[i], _lr[i], _ls[i]);
        _dirty[i] &= ~DirtyTrs;
    }

    private void EnsureLocalToWorld(int i)
    {
        if ((_dirty[i] & DirtyLocalToWorld) == 0)
            return;
        int p = _parent[i];
        if (p < 0)
        {
            EnsureTrs(i);
            _l2w[i] = _builtParent[i] == null ? _trs[i] : _outerL2W[i] * _trs[i];
        }
        else
        {
            EnsureLocalToWorld(p);
            EnsureTrs(i);
            _l2w[i] = _l2w[p] * _trs[i];
        }
        _dirty[i] &= ~DirtyLocalToWorld;
    }

    private void EnsureWorldToLocal(int i)
    {
        if ((_dirty[i] & DirtyWorldToLocal) == 0)
            return;
        EnsureLocalToWorld(i);
        _w2l[i] = _l2w[i].Inverse;
        _dirty[i] &= ~DirtyWorldToLocal;
    }

    private float3 PositionAt(int i)
    {
        if ((_dirty[i] & DirtyPosition) != 0)
        {
            EnsureLocalToWorld(i);
            var c3 = _l2w[i].c3;
            _gp[i] = new float3(c3.x, c3.y, c3.z);
            _dirty[i] &= ~DirtyPosition;
        }
        return _gp[i];
    }

    private floatQ RotationAt(int i)
    {
        if ((_dirty[i] & DirtyRotation) != 0)
        {
            int p = _parent[i];
            if (p >= 0)
                _gr[i] = RotationAt(p) * _lr[i];
            else
                _gr[i] = _builtParent[i] == null ? _lr[i] : _outerRot[i] * _lr[i];
            _dirty[i] &= ~DirtyRotation;
        }
        return _gr[i];
    }

    private float3 ScaleAt(int i)
    {
        if ((_dirty[i] & DirtyScale) != 0)
        {
            int p = _parent[i];
            var local = _ls[i];
            if (p < 0 && _builtParent[i] == null)
            {
                _gs[i] = local;
            }
            else
            {
                var parentScale = p >= 0 ? ScaleAt(p) : _outerScale[i];
                _gs[i] = new float3(parentScale.x * local.x, parentScale.y * local.y, parentScale.z * local.z);
            }
            _dirty[i] &= ~DirtyScale;
        }
        return _gs[i];
    }
}
