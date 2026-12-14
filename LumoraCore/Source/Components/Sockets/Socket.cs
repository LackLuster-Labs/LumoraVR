// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Touch;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Components.Sockets;

// an opening plugs bend into. the entrance is this slot and it opens along its forward axis, a plug comes in against
// it. every machine works the readings out itself from the synced poses, nothing per frame goes over the wire - xlinka
[ComponentCategory("Interaction/Touch")]
[DefaultUpdateOrder(2150)]
public sealed class Socket : ImplementableComponent, IContactShapeSource
{
    public readonly Sync<SocketKind> Kind;
    public readonly Sync<bool> On;
    // off = it still reads plugs near it but none bend into it
    public readonly Sync<bool> Guides;
    // its groups auto pick can hand it to a plug while On is off
    public readonly Sync<bool> AutoPick;
    public readonly Sync<bool> OwnPlugs;
    public readonly SyncRef<SocketGroup> Group;
    // how far in it goes, 0 = as far as the plug does. only the depth reading and the marker use it
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> ChannelDepth;
    // entrance ring and a line down to the depth, on this machine only
    public readonly Sync<bool> ShowMarker;
    public readonly Sync<bool> Haptics;
    public readonly Sync<float> HapticStrength;

    // readings, worked out on every machine and never saved
    [NonPersistent]
    public readonly Sync<bool> Active;
    [NonPersistent]
    public readonly Sync<bool> Occupied;
    [NonPersistent]
    public readonly Sync<bool> OwnPlug;
    // signed distance from the entrance to the nearest plug tip, + = still outside, in this slots units
    [NonPersistent]
    public readonly Sync<float> TipDistance;
    [NonPersistent]
    public readonly Sync<float> Depth;
    [NonPersistent]
    public readonly Sync<float> DepthAmount;
    [NonPersistent]
    public readonly Sync<float> Proximity;
    [NonPersistent]
    public readonly Sync<float> PlugLength;
    [NonPersistent]
    public readonly Sync<float> PlugWidth;

    public const float Nothing = 1000f;

    private SocketRegistry? _registry;

    // this frames gathering, world units. own = plugs worn by the same user
    internal float NearestOwn = float.MaxValue;
    internal float NearestOthers = float.MaxValue;
    internal float DeepestWorld;
    internal float ProximityNow;
    internal bool DeepestIsOwn;
    internal float NearestPlugLength;
    internal float NearestPlugRadius;
    internal bool Taken;
    internal bool CanTake;
    internal float LastDepthWorld;
    internal double NextPulse;

    public Socket()
    {
        Kind = new Sync<SocketKind>(this, SocketKind.Hole);
        On = new Sync<bool>(this, true);
        Guides = new Sync<bool>(this, true);
        AutoPick = new Sync<bool>(this, false);
        OwnPlugs = new Sync<bool>(this, true);
        Group = new SyncRef<SocketGroup>(this);
        ChannelDepth = new Sync<float>(this, 0f);
        ShowMarker = new Sync<bool>(this, false);
        Haptics = new Sync<bool>(this, false);
        HapticStrength = new Sync<float>(this, 0.5f);
        Active = new Sync<bool>(this, false);
        Occupied = new Sync<bool>(this, false);
        OwnPlug = new Sync<bool>(this, false);
        TipDistance = new Sync<float>(this, Nothing);
        Depth = new Sync<float>(this, 0f);
        DepthAmount = new Sync<float>(this, 0f);
        Proximity = new Sync<float>(this, 0f);
        PlugLength = new Sync<float>(this, 0f);
        PlugWidth = new Sync<float>(this, 0f);
    }

    public override void OnStart()
    {
        base.OnStart();
        _registry = SocketRegistry.For(World);
        _registry?.Add(this);
        ContactManager.For(World)?.Register(this);
    }

    public override void OnDestroy()
    {
        _registry?.Remove(this);
        _registry = null;
        ContactManager.For(World)?.Unregister(this);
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

    public override void OnDisabled()
    {
        base.OnDisabled();
        if (IsDestroyed || World == null)
            return;
        using var bypass = World.DataModelPermissions?.EnterSystemBypass();
        Begin();
        Publish(0f);
    }

    public float3 Entrance => Slot.GlobalPosition;

    // the way out of the opening, unit
    public float3 Outward
    {
        get
        {
            var dir = Slot.GlobalRotation * float3.Forward;
            float len = dir.Length;
            return len > 1e-6f ? dir / len : float3.Forward;
        }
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

    internal User? Wearer => Slot.ActiveUser;

    internal void Begin()
    {
        NearestOwn = float.MaxValue;
        NearestOthers = float.MaxValue;
        DeepestWorld = 0f;
        ProximityNow = 0f;
        DeepestIsOwn = false;
        NearestPlugLength = 0f;
        NearestPlugRadius = 0f;
        Taken = false;
        var group = Group.Target;
        bool allowed = group == null || group.IsDestroyed || group.AllowsSockets;
        bool picked = group is { IsDestroyed: false } && group.Picks && AutoPick.Value;
        CanTake = Enabled.Value && Slot.IsActive && allowed && (On.Value || picked);
    }

    // one plug this frame, world units, tip = signed distance of its tip from the entrance
    internal void Report(float tip, float plugLength, float plugRadius, bool own)
    {
        Taken = true;
        if (own)
            NearestOwn = MathF.Min(NearestOwn, tip);
        else
            NearestOthers = MathF.Min(NearestOthers, tip);
        float depth = MathF.Max(0f, -tip);
        if (depth > DeepestWorld || NearestPlugLength <= 0f)
        {
            DeepestWorld = MathF.Max(DeepestWorld, depth);
            DeepestIsOwn = own;
            NearestPlugLength = plugLength;
            NearestPlugRadius = plugRadius;
        }
        float near = plugLength > 1e-6f ? System.Math.Clamp(1f - tip / plugLength, 0f, 1f) : 0f;
        ProximityNow = MathF.Max(ProximityNow, near);
    }

    internal void Publish(float delta)
    {
        var group = Group.Target;
        bool allowed = group == null || group.IsDestroyed || group.AllowsSockets;
        bool active = Enabled.Value && Slot.IsActive && allowed && (On.Value || (CanTake && Taken));
        float scale = WorldScale;
        float nearest = MathF.Min(NearestOwn, NearestOthers);
        float depth = DeepestWorld / scale;
        float channel = ChannelDepth.Value > 1e-6f ? ChannelDepth.Value : NearestPlugLength / scale;

        Active.SetValueSilently(active);
        Occupied.SetValueSilently(DeepestWorld > 0f);
        OwnPlug.SetValueSilently(DeepestWorld > 0f ? DeepestIsOwn : NearestOwn <= NearestOthers && nearest < float.MaxValue);
        TipDistance.SetValueSilently(nearest < float.MaxValue ? nearest / scale : Nothing);
        Depth.SetValueSilently(depth);
        DepthAmount.SetValueSilently(channel > 1e-6f ? System.Math.Clamp(depth / channel, 0f, 1f) : 0f);
        Proximity.SetValueSilently(ProximityNow);
        PlugLength.SetValueSilently(NearestPlugLength / scale);
        PlugWidth.SetValueSilently(NearestPlugRadius * 2f / scale);

        if (Haptics.Value && delta > 0f)
            SocketHaptics.Feel(this, Wearer, DeepestWorld, ref LastDepthWorld, ref NextPulse, HapticStrength.Value, delta);
        else
            LastDepthWorld = DeepestWorld;
    }

    void IContactShapeSource.Contribute(ContactManager manager, ulong frame, float delta)
    {
        if (!Active.Value || Slot == null)
            return;
        var owner = SocketContacts.OwnerOf(Slot, out bool onAvatar);
        float radius = PlugWidth.Value > 1e-5f ? PlugWidth.Value * 0.5f : 0.025f;
        SocketContacts.AddSocket(manager, Entrance, radius * WorldScale, Kind.Value, owner, onAvatar);
    }

    // nearest tip in this slots units, own plugs counted or not
    public float NearestTip(bool includeOwn)
    {
        float world = includeOwn ? MathF.Min(NearestOwn, NearestOthers) : NearestOthers;
        return world < float.MaxValue ? world / WorldScale : Nothing;
    }
}
