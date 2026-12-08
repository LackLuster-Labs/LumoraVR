// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Avatar;

public sealed partial class EyeGazeDriver
{
    private readonly HashSet<Slot> _claimedEyes = new();
    private bool _hasAdditionalEyes;
    private float3 _trackedFocus;

    public EyeGazeDriver()
    {
        AdditionalEyes.ElementsRemoving += OnEyesRemoving;
    }

    private bool ResolveAdditionalEyes(float delta)
    {
        if (AdditionalEyes.Count == 0)
        {
            _hasAdditionalEyes = false;
            return false;
        }
        _claimedEyes.Clear();
        if (_leftEye is { IsDestroyed: false }) _claimedEyes.Add(_leftEye);
        if (_rightEye is { IsDestroyed: false }) _claimedEyes.Add(_rightEye);
        var form = OwnParts.Above<AvatarForm>(Slot);
        _hasAdditionalEyes = false;

        // restore all old targets before capturing new rests or swapping two entries captures a driven pose - xlinka
        foreach (var entry in AdditionalEyes)
        {
            var eye = entry.Eye.Target;
            entry.PendingEye = eye is { IsDestroyed: false } && form != null
                && ReferenceEquals(OwnParts.Above<AvatarForm>(eye), form) && _claimedEyes.Add(eye) ? eye : null;
            if (entry.DrivenEye != entry.PendingEye || entry.RestParent != entry.PendingEye?.Parent
                || entry.RestPivot != entry.Pivot.Value)
                ReleaseAdditionalEye(entry);
        }

        foreach (var entry in AdditionalEyes)
        {
            if (entry.PendingEye is not { } eye)
                continue;
            if (entry.RestEye != eye || entry.RestParent != eye.Parent || entry.RestPivot != entry.Pivot.Value)
            {
                ClearAdditionalFallback(entry);
                entry.RestEye = eye;
                entry.RestParent = eye.Parent;
                entry.RestPivot = entry.Pivot.Value;
                var rest = floatQ.Identity;
                entry.RestKnown = !entry.RestPivot && SkeletonRestAt(eye, form?.Slot ?? Slot, out rest);
                entry.FoundRest = entry.RestKnown ? rest : eye.LocalRotation.Value;
                entry.RestRecheck = 1f;
                entry.RestTries = 0;
                if (!entry.RestKnown && !ValidEyeRest(entry.Rest.Value) && Slot is { IsUnderLocalUser: true })
                {
                    using (World?.DataModelPermissions?.EnterSystemBypass())
                        entry.Rest.Value = entry.FoundRest;
                    entry.StoredFallback = entry.FoundRest;
                }
                if (entry.RestPivot)
                    entry.RestKnown = true;
            }
            else if (!entry.RestKnown && entry.RestTries < 30 && (entry.RestRecheck -= delta) <= 0f)
            {
                entry.RestRecheck = 1f;
                entry.RestTries++;
                if (SkeletonRestAt(eye, form?.Slot ?? Slot, out var rest))
                {
                    entry.FoundRest = rest;
                    entry.RestKnown = true;
                    if (ValidEyeRest(entry.StoredFallback) && entry.Rest.Value.Equals(entry.StoredFallback)
                        && Slot is { IsUnderLocalUser: true })
                    {
                        using (World?.DataModelPermissions?.EnterSystemBypass())
                            entry.Rest.Value = rest;
                        entry.StoredFallback = rest;
                    }
                }
            }
            entry.DrivenEye = eye;
            entry.AppliedRest = ValidEyeRest(entry.Rest.Value) ? entry.Rest.Value.Normalized : entry.FoundRest;
            _hasAdditionalEyes = true;
        }
        _claimedEyes.Clear();
        return _hasAdditionalEyes;
    }

    private void DriveAdditionalEyes(UserRoot wearer, bool tracked)
    {
        if (!_hasAdditionalEyes)
            return;
        var frame = tracked ? ViewFrame(wearer) : FaceFrame(wearer);
        var point = tracked ? _trackedFocus : EyeCentre(wearer) + GazeFrom(frame, _curYaw, _curPitch) * _curDistance;
        foreach (var entry in AdditionalEyes)
        {
            if (entry.DrivenEye is not { IsDestroyed: false } eye)
                continue;
            if (!tracked && entry.Pivot.Value)
            {
                AimPivot(eye, entry.AppliedRest, entry.Limits.Value, point,
                    entry.MaxSwing.Value, entry.MotionScale.Value, entry.MotionExponent.Value);
                continue;
            }
            var toward = point - eye.GlobalPosition;
            if (!float.IsFinite(toward.LengthSquared) || toward.LengthSquared < 1e-10f)
                continue;
            var look = PivotDirection(frame.Inverse * toward.Normalized, entry.Limits.Value,
                entry.MaxSwing.Value, entry.MotionScale.Value, entry.MotionExponent.Value);
            TurnPivot(eye, entry.AppliedRest, frame, look);
        }
    }

    private void ClearAdditionalFallback(EyeGazeBone entry)
    {
        if (ValidEyeRest(entry.StoredFallback) && entry.Rest.Value.Equals(entry.StoredFallback)
            && Slot is { IsUnderLocalUser: true })
        {
            using (World?.DataModelPermissions?.EnterSystemBypass())
                entry.Rest.Value = default;
        }
        entry.StoredFallback = default;
    }

    private static bool ValidEyeRest(floatQ rest) => float.IsFinite(rest.LengthSquared) && rest.LengthSquared > 0.25f;

    private void ReleaseAdditionalEye(EyeGazeBone entry)
    {
        if (entry.DrivenEye is { IsDestroyed: false } eye)
        {
            var rest = entry.AppliedRest;
            if (eye.Parent != entry.RestParent)
            {
                var oldParent = entry.RestParent is { IsDestroyed: false } parent ? parent.GlobalRotation : floatQ.Identity;
                rest = (eye.Parent?.GlobalRotation ?? floatQ.Identity).Inverse * oldParent * rest;
            }
            SetPivot(eye, rest);
        }
        entry.DrivenEye = null;
    }

    private void ReleaseAdditionalEyes()
    {
        foreach (var entry in AdditionalEyes)
            ReleaseAdditionalEye(entry);
        _hasAdditionalEyes = false;
    }

    private void OnEyesRemoving(SyncElementList<EyeGazeBone> list, int index, int count)
    {
        for (int i = index; i < index + count; i++)
            ReleaseAdditionalEye(list[i]);
    }
}
