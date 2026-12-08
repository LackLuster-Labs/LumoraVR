// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.Touch;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Phos;
using Lumora.Script;

namespace Lumora.Core.Components.Sockets;

// a mesh that bends into the nearest socket in reach. this slot is its base and it points along the slots forward
// axis. the bend runs in the renderers shader so the mesh asset and its skinning are never touched, and with no
// socket near the shader leaves every vertex exactly where it was. every machine works the path out from the synced
// poses so everyone sees the same bend - xlinka
[ComponentCategory("Interaction/Touch")]
[DefaultUpdateOrder(2150)]
public sealed class Plug : ImplementableComponent, IContactShapeSource
{
    // MeshRenderer or SkinnedMeshRenderer, a plug inside a bigger mesh takes MaskRoot to say which part is it
    public readonly SyncRefList<Component> Renderers;
    // 0 = measured from the mesh once it has loaded
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Length;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Radius;
    // skinned only, vertices on bones at or under this slot are the plug. empty = the whole mesh, or with FindRenderers
    // on, the slot this plug hangs off
    public readonly SyncRef<Slot> MaskRoot;
    // with no renderers listed, every mesh on the same body with bones under the mask root bends. looked up on each
    // machine once the bones are in, so a body whose bones resolve late or get merged on import still finds them
    public readonly Sync<bool> FindRenderers;
    // how far ahead it looks for a socket, in plug lengths
    public readonly Sync<float> Reach;
    public readonly Sync<bool> OwnSockets;
    public readonly Sync<bool> Haptics;
    public readonly Sync<float> HapticStrength;

    // readings, worked out on every machine and never saved
    [NonPersistent]
    public readonly Sync<bool> Engaged;
    [NonPersistent]
    public readonly Sync<bool> Inside;
    [NonPersistent]
    public readonly Sync<bool> InOwnSocket;
    [NonPersistent]
    public readonly Sync<float> Depth;
    [NonPersistent]
    public readonly Sync<float> DepthAmount;
    [NonPersistent]
    public readonly Sync<float> Proximity;

    private SocketRegistry? _registry;

    // where it lies this frame and the socket its going for, null when none
    public PlugPath Path { get; private set; }
    public Socket? Target { get; private set; }
    internal int PathVersion;
    internal float LastDepthWorld;
    internal double NextPulse;
    private bool _bentLast;
    private int _claimTick;

    private float _measuredLength;
    private float _measuredRadius;
    private string? _measuredKey;
    private int _measureTries;

    private readonly Dictionary<Component, (string Key, int[]? Bits)> _masks = new();

    public Plug()
    {
        Renderers = new SyncRefList<Component>(this);
        Length = new Sync<float>(this, 0f);
        Radius = new Sync<float>(this, 0f);
        MaskRoot = new SyncRef<Slot>(this);
        FindRenderers = new Sync<bool>(this, false);
        Reach = new Sync<float>(this, 1.5f);
        OwnSockets = new Sync<bool>(this, true);
        Haptics = new Sync<bool>(this, false);
        HapticStrength = new Sync<float>(this, 0.5f);
        Engaged = new Sync<bool>(this, false);
        Inside = new Sync<bool>(this, false);
        InOwnSocket = new Sync<bool>(this, false);
        Depth = new Sync<float>(this, 0f);
        DepthAmount = new Sync<float>(this, 0f);
        Proximity = new Sync<float>(this, 0f);
    }

    public override void OnStart()
    {
        base.OnStart();
        _registry = SocketRegistry.For(World);
        _registry?.Add(this);
        ContactManager.For(World)?.Register(this);
        PlugDeforms.Claim(this);
    }

    public override void OnDestroy()
    {
        _registry?.Remove(this);
        _registry = null;
        ContactManager.For(World)?.Unregister(this);
        PlugDeforms.Release(this);
        base.OnDestroy();
    }

    public override void OnLateUpdate(float delta)
    {
        base.OnLateUpdate(delta);
        if (IsDestroyed)
            return;
        _registry ??= SocketRegistry.For(World);
        _registry?.Tick();
    }

    // the renderers it claims, looked at every pass so a list filled after it started still counts
    private string? _claimKey;
    private readonly List<Component> _found = new();
    private readonly List<Component> _active = new();

    public IReadOnlyList<Component> ActiveRenderers => _active;

    // the slot whose bones carry the plug, null = every vertex
    public Slot? UsedMaskRoot
        => MaskRoot.Target is { IsDestroyed: false } root ? root : FindRenderers.Value && Renderers.Count == 0 ? Slot?.Parent : null;

    private void Reclaim()
    {
        _active.Clear();
        foreach (var renderer in Renderers)
            if (renderer != null && !renderer.IsDestroyed)
                _active.Add(renderer);
        if (_active.Count == 0 && FindRenderers.Value && Slot.IsActive)
        {
            Find();
            _active.AddRange(_found);
        }
        var key = new System.Text.StringBuilder();
        foreach (var renderer in _active)
            key.Append(renderer.ReferenceID.ToString()).Append(',');
        key.Append(UsedMaskRoot?.ReferenceID.ToString() ?? "-");
        var text = key.ToString();
        if (text == _claimKey)
            return;
        _claimKey = text;
        _masks.Clear();
        _measuredKey = null;
        PlugDeforms.Claim(this);
    }

    private void Find()
    {
        _found.Clear();
        var root = UsedMaskRoot;
        if (root == null)
            return;
        var names = MaskNames(root);
        foreach (var skinned in Body().GetComponentsInChildren<SkinnedMeshRenderer>())
            if (UsesAny(skinned, names))
                _found.Add(skinned);
    }

    private Slot Body()
    {
        Slot body = Slot;
        for (var at = Slot; at?.Parent != null; at = at.Parent)
        {
            body = at;
            if (at.GetComponent<Lumora.Core.Components.Avatar.AvatarForm>() != null || at.GetComponent<ObjectRoot>() != null)
                break;
        }
        return body;
    }

    public float WorldScale
    {
        get
        {
            var s = Slot.GlobalScale;
            float scale = (MathF.Abs(s.x) + MathF.Abs(s.y) + MathF.Abs(s.z)) / 3f;
            return scale > 1e-6f ? scale : 1f;
        }
    }

    // the length and radius in use, this slots units, 0 while a measured one is still waiting on its mesh
    public float UsedLength => Length.Value > 1e-6f ? Length.Value : _measuredLength;
    public float UsedRadius => Radius.Value > 1e-6f ? Radius.Value : _measuredRadius;

    public bool Bending => Path.Bends;

    internal User? Wearer => Slot.ActiveUser;

    internal void Solve(IReadOnlyList<Socket> sockets)
    {
        if (_claimTick++ % (_active.Count == 0 ? 30 : 300) == 0)
            Reclaim();
        var slot = Slot;
        float scale = WorldScale;
        var origin = slot.GlobalPosition;
        var forward = slot.GlobalRotation * float3.Forward;
        float flen = forward.Length;
        forward = flen > 1e-6f ? forward / flen : float3.Forward;
        if (Length.Value <= 1e-6f || Radius.Value <= 1e-6f)
            Measure();
        float length = UsedLength * scale;
        if (!Enabled.Value || !slot.IsActive || length <= 1e-5f || _active.Count == 0)
        {
            Settle(PlugPath.Rest(origin, forward, MathF.Max(length, 0f)), null);
            return;
        }

        float reach = MathF.Max(Reach.Value, 1.01f) * length;
        var wearer = Wearer;
        Socket? best = null;
        float bestWeight = 0f;
        float bestDistance = float.MaxValue;
        float3 bestInto = float3.Zero;
        for (int i = 0; i < sockets.Count; i++)
        {
            var socket = sockets[i];
            if (socket.IsDestroyed || !socket.CanTake || !socket.Guides.Value)
                continue;
            if (wearer != null && ReferenceEquals(socket.Wearer, wearer) && (!OwnSockets.Value || !socket.OwnPlugs.Value))
                continue;
            if (socket.Slot.IsDescendantOf(slot))
                continue;
            var entry = socket.Entrance;
            var toward = entry - origin;
            float distance = toward.Length;
            if (distance > reach)
                continue;
            bool held = ReferenceEquals(socket, Target);
            var outward = socket.Outward;
            float side = float3.Dot(origin - entry, outward);
            if (socket.Kind.Value == SocketKind.Ring && side < 0f)
            {
                outward = -outward;
                side = -side;
            }
            if (side < (held ? -0.6f : -0.05f) * length)
                continue;
            float weight = 1f - Smooth(length, reach, distance);
            if (distance > 0.35f * length)
            {
                float cos = float3.Dot(forward, toward / distance);
                weight *= Smooth(0.26f, 0.71f, cos);
            }
            if (held)
                weight *= 1.1f;
            if (weight <= 0.001f || weight < bestWeight || (weight == bestWeight && distance >= bestDistance))
                continue;
            best = socket;
            bestWeight = weight;
            bestDistance = distance;
            bestInto = -outward;
        }

        if (best == null)
        {
            Settle(PlugPath.Rest(origin, forward, length), null);
            return;
        }
        var path = PlugPath.Toward(origin, forward, length, best.Entrance, bestInto, MathF.Min(bestWeight, 1f));
        Settle(path, best);
        float tip = float3.Dot(path.Tip - best.Entrance, -bestInto);
        best.Report(tip, length, UsedRadius * scale, wearer != null && ReferenceEquals(best.Wearer, wearer));
    }

    private static float Smooth(float edge0, float edge1, float x)
    {
        float t = System.Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private void Settle(in PlugPath path, Socket? target)
    {
        bool was = _bentLast;
        Path = path;
        Target = target;
        _bentLast = path.Bends;
        if (path.Bends || was)
        {
            PathVersion++;
            MarkChangeDirty();
        }
        if (path.Bends != was)
            PlugDeforms.TellRenderers(this);
    }

    internal void Publish(float delta)
    {
        float scale = WorldScale;
        float length = UsedLength * scale;
        var target = Target;
        float tip = Socket.Nothing;
        if (target != null && Path.Bends)
            tip = float3.Dot(Path.Tip - Path.Entry, -Path.Into);
        float depth = MathF.Max(0f, -tip);
        if (!Path.Bends)
            depth = 0f;
        Engaged.SetValueSilently(Path.Bends);
        Inside.SetValueSilently(depth > 0f);
        InOwnSocket.SetValueSilently(target != null && Wearer != null && ReferenceEquals(target.Wearer, Wearer));
        Depth.SetValueSilently(depth / scale);
        DepthAmount.SetValueSilently(length > 1e-6f ? System.Math.Clamp(depth / length, 0f, 1f) : 0f);
        Proximity.SetValueSilently(Path.Bends && length > 1e-6f ? System.Math.Clamp(1f - tip / length, 0f, 1f) : 0f);
        if (Haptics.Value && delta > 0f)
            SocketHaptics.Feel(this, Wearer, depth, ref LastDepthWorld, ref NextPulse, HapticStrength.Value, delta);
        else
            LastDepthWorld = depth;
    }

    void IContactShapeSource.Contribute(ContactManager manager, ulong frame, float delta)
    {
        if (!Enabled.Value || Slot == null || !Slot.IsActive)
            return;
        var owner = SocketContacts.OwnerOf(Slot, out bool onAvatar);
        SocketContacts.AddPlug(manager, Path, UsedRadius * WorldScale, owner, onAvatar);
    }

    // bit per mesh bone index for a skinned renderer, null = every vertex of it. 32 ints = the first 1024 bones.
    // by name, an imported body binds its mesh bones to its skeleton by name and never fills the slot list - xlinka
    public int[]? MaskBits(Component renderer)
    {
        if (renderer is not SkinnedMeshRenderer skinned || UsedMaskRoot is not { } root)
            return null;
        var mesh = MeshSource.Geometry(skinned);
        string key = $"{root.ReferenceID}|{skinned.BoneNames.Count}|{mesh?.BoneCount ?? -1}";
        if (_masks.TryGetValue(renderer, out var known) && known.Key == key)
            return known.Bits;
        var names = MaskNames(root);
        var bits = new int[32];
        int count = mesh?.BoneCount ?? skinned.BoneNames.Count;
        for (int i = 0; i < count && i < 1024; i++)
        {
            string? name = mesh != null ? mesh.GetBoneName(i) : skinned.BoneNames[i];
            if (name != null && names.Contains(name))
                bits[i >> 5] |= 1 << (i & 31);
        }
        _masks[renderer] = (key, bits);
        return bits;
    }

    private Slot? _namesRoot;
    private int _namesCount = -1;
    private readonly HashSet<string> _maskNames = new(StringComparer.Ordinal);

    private HashSet<string> MaskNames(Slot root)
    {
        int count = root.Children.Count;
        if (ReferenceEquals(root, _namesRoot) && count == _namesCount)
            return _maskNames;
        _namesRoot = root;
        _namesCount = count;
        _maskNames.Clear();
        void Walk(Slot at, int depth)
        {
            _maskNames.Add(at.SlotName.Value ?? "");
            if (depth < 64)
                foreach (var child in at.Children)
                    Walk(child, depth + 1);
        }
        Walk(root, 0);
        return _maskNames;
    }

    private static bool UsesAny(SkinnedMeshRenderer skinned, HashSet<string> names)
    {
        foreach (var name in skinned.BoneNames)
            if (name != null && names.Contains(name))
                return true;
        if (MeshSource.Geometry(skinned) is { } mesh)
            for (int i = 0; i < mesh.BoneCount; i++)
                if (names.Contains(mesh.GetBoneName(i)))
                    return true;
        return false;
    }

    private static float MaskWeight(in PhosBoneBinding binding, int[] bits)
    {
        float sum = 0f;
        for (int k = 0; k < 4; k++)
        {
            int bone = (int)binding.boneIndices[k];
            float w = binding.boneWeights[k];
            if (w > 0f && bone >= 0 && bone < 1024 && (bits[bone >> 5] & (1 << (bone & 31))) != 0)
                sum += w;
        }
        return sum;
    }

    // done once when the mesh is there. a skinned mesh is measured through its bones as they stand, the way the
    // renderer draws it. the bones can sit further apart than its bind poses say, a rescaled import does that, and
    // the drawn mesh follows the bones, so going by the bind poses alone came up short and the tip never bent
    private void Measure()
    {
        string key = _claimKey ?? "";
        if (_measuredKey == key || _measureTries > 600)
            return;
        _measureTries++;
        var zs = new List<float>();
        var radials = new List<(float Z, float R)>();
        foreach (var renderer in _active)
        {
            if (renderer.IsDestroyed)
                continue;
            var mesh = MeshSource.Geometry(renderer);
            if (mesh == null || mesh.VertexCount == 0)
                return;
            if (!Gather(renderer, mesh, zs, radials))
                return;
        }
        _measuredKey = key;
        _measureTries = 0;
        if (zs.Count == 0)
        {
            _measuredLength = 0f;
            _measuredRadius = 0f;
            return;
        }
        float length = 0f;
        foreach (float z in zs)
            length = MathF.Max(length, z);
        var middle = new List<float>();
        foreach (var (z, r) in radials)
            if (z >= length * 0.2f && z <= length * 0.8f)
                middle.Add(r);
        if (middle.Count == 0)
            foreach (var (_, r) in radials)
                middle.Add(r);
        middle.Sort();
        _measuredLength = length;
        _measuredRadius = middle.Count > 0 ? middle[(int)(middle.Count * 0.8f) == middle.Count ? middle.Count - 1 : (int)(middle.Count * 0.8f)] : 0f;
    }

    private bool Gather(Component renderer, PhosMesh mesh, List<float> zs, List<(float, float)> radials)
    {
        var positions = mesh.RawPositions;
        int count = mesh.VertexCount;
        if (renderer is SkinnedMeshRenderer skinned && mesh.HasBoneBindings && mesh.BoneCount > 0)
        {
            var bits = MaskBits(renderer);
            // the bone the plug hangs off, its bind pose takes mesh space straight into that bones space
            var index = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < mesh.BoneCount; i++)
                index.TryAdd(mesh.GetBoneName(i) ?? "", i);
            int anchor = -1;
            Slot? anchorSlot = null;
            for (var at = Slot.Parent; at != null && anchor < 0; at = at.Parent)
            {
                if (index.TryGetValue(at.SlotName.Value ?? "", out int found))
                {
                    anchor = found;
                    anchorSlot = at;
                }
            }
            if (anchor < 0 || anchorSlot == null)
                return false;
            // mesh space into this slots space through each bone, a bone with no slot rides the anchor
            var plugFromWorld = Slot.WorldToLocal;
            var viaAnchor = plugFromWorld * anchorSlot.LocalToWorld * mesh.GetBoneBindPose(anchor);
            var bones = BoneSlots(mesh, anchorSlot);
            var toPlug = new float4x4[mesh.BoneCount];
            for (int i = 0; i < toPlug.Length; i++)
                toPlug[i] = bones[i] is { } bone ? plugFromWorld * bone.LocalToWorld * mesh.GetBoneBindPose(i) : viaAnchor;
            var bindings = mesh.RawBoneBindings;
            for (int v = 0; v < count; v++)
            {
                var binding = bindings[v];
                if (bits != null && MaskWeight(binding, bits) < 0.5f)
                    continue;
                var at = float3.Zero;
                float sum = 0f;
                for (int k = 0; k < 4; k++)
                {
                    int b = (int)binding.boneIndices[k];
                    float w = binding.boneWeights[k];
                    if (w <= 0f || b < 0 || b >= toPlug.Length)
                        continue;
                    at += toPlug[b].MultiplyPoint(positions[v]) * w;
                    sum += w;
                }
                Add(sum > 1e-6f ? at / sum : viaAnchor.MultiplyPoint(positions[v]), zs, radials);
            }
            return true;
        }
        var meshSlot = renderer.Slot;
        for (int v = 0; v < count; v++)
            Add(Slot.GlobalPointToLocal(meshSlot.LocalPointToGlobal(positions[v])), zs, radials);
        return true;
    }

    // the slot of each mesh bone by name, the way the renderer binds them, nearest the anchor first so a body with
    // two bones of one name gets the one in this chain
    private Slot?[] BoneSlots(PhosMesh mesh, Slot anchor)
    {
        var found = new Slot?[mesh.BoneCount];
        var wanted = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (int i = 0; i < mesh.BoneCount; i++)
        {
            string name = mesh.GetBoneName(i) ?? "";
            if (!wanted.TryGetValue(name, out var list))
                wanted[name] = list = new List<int>();
            list.Add(i);
        }
        var body = Body();
        Slot? walked = null;
        for (var at = anchor; at != null && wanted.Count > 0; at = at.Parent)
        {
            Walk(at, walked, 0);
            walked = at;
            if (ReferenceEquals(at, body))
                break;
        }
        return found;

        void Walk(Slot slot, Slot? skip, int depth)
        {
            if (wanted.Remove(slot.SlotName.Value ?? "", out var indices))
                foreach (int i in indices)
                    found[i] = slot;
            if (depth >= 64 || wanted.Count == 0)
                return;
            foreach (var child in slot.Children)
                if (!ReferenceEquals(child, skip))
                    Walk(child, null, depth + 1);
        }
    }

    private static void Add(in float3 local, List<float> zs, List<(float, float)> radials)
    {
        if (local.z <= 0f)
            return;
        zs.Add(local.z);
        radials.Add((local.z, MathF.Sqrt(local.x * local.x + local.y * local.y)));
    }
}
