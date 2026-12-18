// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Touch;

public abstract class ContactVolume : Component
{
    // empty = this slot. the component stays here, so turning this object off still turns the contact off
    public readonly SyncRef<Slot> Anchor;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Radius;

    // end to end along the rotated local Y, up to 2x radius is a sphere
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Height;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> Offset;
    public readonly Sync<floatQ> Rotation;

    public readonly SyncFieldList<string> Tags;

    // only runs on the wearer's machine
    public readonly Sync<bool> LocalOnly;

    private int[] _tagIds = Array.Empty<int>();
    private ulong _tagMask;
    private bool _tagsDirty = true;

    private object? _owner;
    private Slot? _top;
    private bool _onAvatar;
    private bool _onAvatarKnown;
    private ulong _ownerFrame;
    private bool _ownerKnown;

    private float3 _lastCentre;
    private ulong _lastFrame;
    private bool _hasLast;

    protected ContactVolume()
    {
        Anchor = new SyncRef<Slot>(this);
        Radius = new Sync<float>(this, 0.05f);
        Height = new Sync<float>(this, 0f);
        Offset = new Sync<float3>(this, float3.Zero);
        Rotation = new Sync<floatQ>(this, floatQ.Identity);
        Tags = new SyncFieldList<string>(this);
        LocalOnly = new Sync<bool>(this, false);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        Tags.OnChanged += _ => _tagsDirty = true;
        Slot.ActiveUserRootChanged += OnUserChanged;
    }

    public override void OnDestroy()
    {
        Slot.ActiveUserRootChanged -= OnUserChanged;
        base.OnDestroy();
    }

    private void OnUserChanged(Slot slot) => _ownerKnown = false;

    internal int[] TagIds
    {
        get
        {
            RefreshTags();
            return _tagIds;
        }
    }

    internal ulong TagMask
    {
        get
        {
            RefreshTags();
            return _tagMask;
        }
    }

    private void RefreshTags()
    {
        if (!_tagsDirty)
            return;
        _tagsDirty = false;
        var names = new string[Tags.Count];
        for (int i = 0; i < names.Length; i++)
            names[i] = Tags[i] ?? "";
        _tagIds = ContactTags.Ids(names);
        _tagMask = ContactTags.Mask(_tagIds);
    }

    // the wearing user, else its object, the nearest marked object root or the slot right under the world root
    // looked up again every 120 frames and when the slot changes user
    internal object? Owner(ulong frame)
    {
        ResolveOwner(frame);
        return _owner;
    }

    // whether an unworn object holds a rig is only asked by senders, a receiver never reads it - xlinka
    internal object? Owner(ulong frame, out bool onAvatar)
    {
        ResolveOwner(frame);
        if (!_onAvatarKnown)
        {
            _onAvatarKnown = true;
            _onAvatar = HumanoidRigs.AnyUnder(World, _top);
        }
        onAvatar = _onAvatar;
        return _owner;
    }

    private void ResolveOwner(ulong frame)
    {
        if (_ownerKnown && frame - _ownerFrame <= 120)
            return;
        _ownerKnown = true;
        _ownerFrame = frame;
        var user = Slot.ActiveUser;
        if (user != null)
        {
            _owner = user;
            _top = null;
            _onAvatar = true;
            _onAvatarKnown = true;
            return;
        }
        Slot? top = null;
        for (var s = Slot; s != null; s = s.Parent)
        {
            if (s.GetComponent<ObjectRoot>() != null)
            {
                top = s;
                break;
            }
            if (s.Parent != null && s.Parent.Parent == null)
            {
                top = s;
                break;
            }
        }
        _owner = top;
        _top = top;
        _onAvatarKnown = false;
    }

    internal bool Live(World world, object? owner)
        => Enabled.Value && Slot.IsActive && (!LocalOnly.Value || owner is not User user || ReferenceEquals(user, world.LocalUser));

    internal bool Shape(out float3 a, out float3 b, out float radius)
    {
        var anchor = Anchor.Target;
        if (anchor == null || anchor.IsDestroyed)
            anchor = Slot;
        return ContactShape.Place(anchor, Radius.Value, Height.Value, Offset.Value, Rotation.Value, out a, out b, out radius);
    }

    // centre velocity since last frame, zero when it wasn't placed then
    internal float3 Velocity(in float3 centre, ulong frame, float delta)
    {
        float3 velocity = _hasLast && frame == _lastFrame + 1 && delta > 1e-5f ? (centre - _lastCentre) / delta : float3.Zero;
        _lastCentre = centre;
        _lastFrame = frame;
        _hasLast = true;
        return velocity;
    }
}
