// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components;

// local, each peer builds these from replicated tracking and nothing gets sent
// AffectOthersBones is replicated not EngineSettings, the peers that honour it cant read local settings -xlinka
[ComponentCategory("Physics/Dynamic Bones")]
public class DynamicBonePlayerColliders : UserRootComponent, IPlayerColliderSource
{
    public readonly Sync<bool> HeadCollider = new();
    public readonly Sync<bool> HandColliders = new();

    public readonly Sync<bool> BodyCollider = new();

    // radii = metres at 1:1 user scale, multiplied by the user roots global scale
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> HeadRadius = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> HandRadius = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> BodyRadius = new();

    // how far along the fingers from the wrist the hand reaches, spheres at a third, two thirds and the full length
    // middle one HandRadius and the ends 0.8 of it, 18 cm and 5 cm give spheres at 6, 12, 18 cm
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> HandLength = new();

    public readonly Sync<bool> AffectOthersBones = new();

    private DynamicBoneManager? _manager;

    private const double ResolveInterval = 1.0;
    private UserRoot? _cachedRoot;
    private Slot? _head;
    private Slot? _leftHand;
    private Slot? _rightHand;
    private double _nextResolve = double.NegativeInfinity;

    public override void OnInit()
    {
        base.OnInit();
        HeadCollider.Value = true;
        HandColliders.Value = true;
        HeadRadius.Value = 0.16f;
        HandRadius.Value = 0.05f;
        HandLength.Value = 0.18f;
        BodyCollider.Value = true;
        BodyRadius.Value = 0.18f;
        AffectOthersBones.Value = true;
    }

    public override void OnStart()
    {
        base.OnStart();
        _manager = DynamicBoneManager.For(World);
        _manager?.Register(this);
    }

    public override void OnDestroy()
    {
        _manager?.Unregister(this);
        _manager = null;
        base.OnDestroy();
    }

    // once per frame from the manager's collider gather
    public void Contribute(DynamicBoneManager manager)
    {
        if (!Enabled.Value || IsDestroyed || !AffectOthersBones.Value)
            return;

        var root = Slot?.ActiveUserRoot;
        if (root == null || root.IsDestroyed || root.Slot == null || !root.Slot.IsActive)
            return;

        ResolveBodyNodes(root);

        var owner = root.ActiveUser;
        float scale = root.GlobalScale;
        if (scale <= 1e-4f)
            scale = 1f;

        if (HeadCollider.Value && _head != null && !_head.IsDestroyed)
        {
            // pulled back from the eyes to mid skull, the head slot sits at the view point
            // a sphere centred there shoves hair off the face and leaves the back of the head hollow
            float3 centre = _head.LocalPointToGlobal(float3.Backward * 0.1f);
            int head = manager.PlayerColliderCount;
            manager.AddPlayerCollider(centre, centre, HeadRadius.Value * scale, owner);
            if (manager.PlayerColliderCount > head)
                manager.PlayerColliders[head].Head = true;
        }

        if (HandColliders.Value)
        {
            AddHand(manager, _leftHand, scale, owner);
            AddHand(manager, _rightHand, scale, owner);
        }

        if (BodyCollider.Value && _head != null && !_head.IsDestroyed)
            AddBody(manager, root, scale, owner);
    }

    // body capsule top below mid skull, metres at 1:1 scale
    private const float BodyTopBelowHead = 0.3f;

    // in user root space, floor at y = 0 and units already carry the users scale so a seated rig tipped with its seat
    // tips the capsule too
    private void AddBody(DynamicBoneManager manager, UserRoot root, float scale, User? owner)
    {
        float radius = BodyRadius.Value;
        if (radius <= 0f)
            return;
        var space = root.Slot;
        float3 head = space.GlobalPointToLocal(_head!.LocalPointToGlobal(float3.Backward * 0.1f));
        float top = MathF.Max(head.y - BodyTopBelowHead, radius);
        float3 a = space.LocalPointToGlobal(new float3(head.x, radius, head.z));
        float3 b = space.LocalPointToGlobal(new float3(head.x, top, head.z));

        int index = manager.PlayerColliderCount;
        manager.AddPlayerCollider(a, b, radius * scale, owner);
        if (manager.PlayerColliderCount > index)
            manager.PlayerColliders[index].SoftBodyOnly = true;
    }

    private void ResolveBodyNodes(UserRoot root)
    {
        bool stale = !ReferenceEquals(root, _cachedRoot)
            || (_head == null || _head.IsDestroyed)
            || (_leftHand == null || _leftHand.IsDestroyed)
            || (_rightHand == null || _rightHand.IsDestroyed);
        if (!stale)
            return;

        double now = World?.Time.TotalTime ?? 0d;
        if (ReferenceEquals(root, _cachedRoot) && now < _nextResolve)
            return;
        _nextResolve = now + ResolveInterval;

        _cachedRoot = root;
        _head = root.HeadSlot;
        _leftHand = root.LeftHandSlot;
        _rightHand = root.RightHandSlot;
    }

    private void AddHand(DynamicBoneManager manager, Slot? hand, float scale, User? owner)
    {
        if (hand == null || hand.IsDestroyed)
            return;
        // fingers point down -Z on the hand socket, +Z runs up the forearm -xlinka
        for (int i = 1; i <= 3; i++)
        {
            float3 centre = hand.LocalPointToGlobal(float3.Backward * (HandLength.Value * i / 3f));
            manager.AddPlayerCollider(centre, centre, HandRadius.Value * (i == 2 ? 1f : 0.8f) * scale, owner);
        }
    }
}
