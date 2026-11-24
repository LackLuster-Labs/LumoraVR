// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar/Hands")]
public sealed class HandPoseMultiplexer : HandPoseProcessor
{
    public readonly Sync<int> Index = new(-1);

    public readonly Sync<float> InterpolationSpeed = new(10f);

    public readonly SyncRefList<IHandPoseSourceComponent> Sources = new();

    // only a change of source eases, tracking to the idle hand and back, a single source is read as is so a fist
    // lands the frame its made. a remote hand already comes off an interpolating stream and only gets a light ease on
    // top for late packets -xlinka
    private const float RemoteSpeed = 30f;
    private const float SwitchDoneDegrees = 0.5f;
    private const float SwitchMaxSeconds = 1f;

    private readonly float3[] _targetPositions = HandPoseHelper.NewPositions();
    private readonly floatQ[] _targetRotations = HandPoseHelper.NewRotations();
    private IHandPoseSourceComponent? _activeLeft;
    private IHandPoseSourceComponent? _activeRight;
    private readonly float[] _switching = new float[3];

    public IHandPoseSourceComponent? ActiveSource(Chirality side)
        => side == Chirality.Left ? _activeLeft : side == Chirality.Right ? _activeRight : null;

    protected override void UpdatePoses()
    {
        bool metacarpals = true;
        bool any = false;
        foreach (var side in HandPoseHelper.Sides)
        {
            var source = Select(side);
            var data = Data(side);
            bool switched = !ReferenceEquals(source, ActiveSource(side));
            SetActive(side, source);
            if (source == null || !source.IsHandTracked(side)
                || !HandPoseHelper.Read(source, side, _targetRotations, _targetPositions, out bool targetPositions))
            {
                data.Tracking = false;
                continue;
            }

            bool wasTracking = data.Tracking;

            any = true;
            metacarpals &= source.TracksMetacarpals;
            HandPoseHelper.ToHierarchy(targetPositions ? _targetPositions : null, _targetRotations);

            float delta = World?.Time.Delta ?? 0f;
            int s = (int)side;
            if (switched && wasTracking)
                _switching[s] = SwitchMaxSeconds;

            float speed = _switching[s] > 0f ? InterpolationSpeed.Value : IsUnderLocalUser ? 0f : RemoteSpeed;
            if (!wasTracking || speed <= 0f)
            {
                Array.Copy(_targetRotations, data.Rotations, HandPoseHelper.NodesPerHand);
                if (targetPositions)
                    Array.Copy(_targetPositions, data.Positions, HandPoseHelper.NodesPerHand);
                data.HasPositions = targetPositions;
            }
            else
            {
                float lerp = System.Math.Clamp(delta * speed, 0f, 1f);
                bool positions = data.HasPositions && targetPositions;
                HandPoseHelper.ToHierarchy(data.HasPositions ? data.Positions : null, data.Rotations);
                HandPoseHelper.Interpolate(
                    positions ? data.Positions : null, data.Rotations,
                    positions ? _targetPositions : null, _targetRotations,
                    lerp, positions ? data.Positions : null, data.Rotations);
                data.HasPositions = positions;
                if (_switching[s] > 0f && Settled(data.Rotations))
                    _switching[s] = 0f;
            }
            if (_switching[s] > 0f)
                _switching[s] -= delta;

            HandPoseHelper.ToFlat(data.HasPositions ? data.Positions : null, data.Rotations);
            for (int i = 0; i < HandPoseHelper.NodesPerHand; i++)
                data.Rotations[i] = data.Rotations[i].Normalized;
            data.Tracking = true;
        }
        SetTracksMetacarpals(any && metacarpals);
    }

    // current and target are both in hierarchy form
    private bool Settled(floatQ[] current)
    {
        float most = 0f;
        for (int i = 0; i < HandPoseHelper.NodesPerHand; i++)
            most = MathF.Max(most, 1f - MathF.Abs(floatQ.Dot(current[i].Normalized, _targetRotations[i].Normalized)));
        // 1 - cos(half angle) at half a degree
        return most < 1f - MathF.Cos(SwitchDoneDegrees * MathF.PI / 360f);
    }

    private IHandPoseSourceComponent? Select(Chirality side)
    {
        if (Sources == null)
            return null;
        int index = Index.Value;
        if (index >= 0)
            return index < Sources.Count ? Sources[index] : null;

        for (int i = 0; i < Sources.Count; i++)
        {
            var source = Sources[i];
            if (source != null && !ReferenceEquals(source, this) && source.IsHandTracked(side))
                return source;
        }
        return null;
    }

    private void SetActive(Chirality side, IHandPoseSourceComponent? source)
    {
        if (side == Chirality.Left)
            _activeLeft = source;
        else
            _activeRight = source;
    }
}
