// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Networking.Streams;

namespace Lumora.Core.Components;

// the free camera for everyone else, user root space like the feet and its own group. the streams only exist once it
// has flown and only run while its out, nothing on the wire otherwise -xlinka
internal sealed class FreeCameraFeed
{
    public const string PlaceName = "FreeCamera.Place";
    public const string TurnName = "FreeCamera.Turn";
    public const string GroupName = "FreeCamera";

    // same steps as the tracked head and hands
    private const int PlaceBits = 24;
    private const float PlaceReach = 1024f;
    private const int TurnBits = 16;

    private User? _user;
    private Float3ValueStream? _place;
    private FloatQValueStream? _turn;
    // a lookup that found nothing waits for the user's stream list to change, never walks it every frame
    private int _missedAt = -1;

    private bool Open(User user, bool own)
    {
        if (ReferenceEquals(user, _user) && _place is { IsRemoved: false } && _turn is { IsRemoved: false })
            return true;
        if (!own && ReferenceEquals(user, _user) && _missedAt == user.StreamCount)
            return false;
        _user = user;
        if (own)
        {
            _place = user.GetStreamOrAdd<Float3ValueStream>(PlaceName, s =>
            {
                s.Group = GroupName;
                s.Encoding = ValueEncoding.Quantized;
                s.FullFrameBits = PlaceBits;
                s.FullFrameMin = new float3(-PlaceReach, -PlaceReach, -PlaceReach);
                s.FullFrameMax = new float3(PlaceReach, PlaceReach, PlaceReach);
                s.SetUpdatePeriod(1, 0);
                s.Active = false;
            });
            _turn = user.GetStreamOrAdd<FloatQValueStream>(TurnName, s =>
            {
                s.Group = GroupName;
                s.Encoding = ValueEncoding.Quantized;
                s.FullFrameBits = TurnBits;
                s.FullFrameMin = new floatQ(-1f, -1f, -1f, -1f);
                s.FullFrameMax = new floatQ(1f, 1f, 1f, 1f);
                s.SetUpdatePeriod(1, 0);
                s.Active = false;
            });
        }
        else
        {
            _place = user.GetStream<Float3ValueStream>(s => s.Name == PlaceName);
            _turn = user.GetStream<FloatQValueStream>(s => s.Name == TurnName);
        }
        bool found = _place != null && _turn != null;
        _missedAt = found ? -1 : user.StreamCount;
        return found;
    }

    // owner, every frame. flying false stops the streams, never opens them
    public void Send(User user, Slot root, bool flying, in float3 position, in floatQ rotation)
    {
        if (!user.IsLocal)
            return;
        if (!flying)
        {
            if (ReferenceEquals(user, _user) && _place is { IsRemoved: false, Active: true } place && _turn is { IsRemoved: false } turn)
            {
                place.Active = false;
                turn.Active = false;
            }
            return;
        }
        if (!Open(user, own: true))
            return;
        _place!.Value = root.GlobalPointToLocal(position);
        _turn!.Value = root.GlobalRotationToLocal(rotation).Normalized;
        if (!_place.Active)
        {
            _place.Active = true;
            _turn.Active = true;
        }
    }

    // everyone, the owner included. false while the camera is in or nothing has arrived
    public bool TryRead(User user, Slot root, out float3 position, out floatQ rotation)
    {
        position = float3.Zero;
        rotation = floatQ.Identity;
        if (!Open(user, own: false) || !_place!.Active || !_place.HasValidData || !_turn!.HasValidData)
            return false;
        position = root.LocalPointToGlobal(_place.Value);
        rotation = root.LocalRotationToGlobal(_turn.Value.Normalized).Normalized;
        return float.IsFinite(position.x) && float.IsFinite(position.y) && float.IsFinite(position.z);
    }
}
