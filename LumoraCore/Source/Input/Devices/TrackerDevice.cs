// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Security.Cryptography;
using System.Text;
using Lumora.Core.Input.Worn;
using Lumora.Core.Math;

namespace Lumora.Core.Input;

// not a TrackedObject, InputInterface resets IsTracking on those each frame, this flag holds the runtimes -xlinka
public class TrackerDevice : InputDevice, ITracker, ITrackerMappingReceiver
{
    private float3 _rawPosition = float3.Zero;
    private floatQ _rawRotation = floatQ.Identity;
    private bool _isTracking;
    private float _trackingConfidence;

    public TrackerDevice()
    {
        IsDeviceActive = false;
    }

    public string UniqueID { get; private set; } = string.Empty;

    public string PublicID { get; private set; } = string.Empty;

    public TrackerRole SuggestedRole { get; set; } = TrackerRole.None;

    // model like VIVE Tracker, empty = unknown, never a serial
    public string Model { get; set; } = string.Empty;

    private BatteryState _battery = BatteryState.Unknown;

    public BatteryState Battery { get => _battery; set => _battery = value; }

    public float BatteryLevel { get => _battery.Level; set => _battery.Level = value; }

    public bool BatteryCharging { get => _battery.Charging; set => _battery.Charging = value; }

    public bool FreezeTracking { get; set; }

    public BodyNode CorrespondingBodyNode { get; set; } = BodyNode.NONE;

    public TrackingSpace TrackingSpace { get; set; } = null!;

    public int Priority { get; set; }

    // 0 not tracked, 0.5 extrapolating = pose valid not tracked, 1 fully tracked
    // IsTracking is true for both non-zero levels, gate on 1 for fresh optical fixes only
    public float TrackingConfidence => _trackingConfidence;

    public bool IsTracking
    {
        get => _isTracking;
        set
        {
            if (!FreezeTracking)
                _isTracking = value;
        }
    }

    public float3 RawPosition
    {
        get => _rawPosition;
        set
        {
            if (!FreezeTracking)
                _rawPosition = value;
        }
    }

    public floatQ RawRotation
    {
        get => _rawRotation;
        set
        {
            if (!FreezeTracking)
                _rawRotation = value;
        }
    }

    public float3 Position => TrackingSpace?.Transform(RawPosition) ?? RawPosition;

    public floatQ Rotation => TrackingSpace?.Transform(RawRotation) ?? RawRotation;

    public float3 BodyNodePositionOffset { get; set; } = float3.Zero;

    public floatQ BodyNodeRotationOffset { get; set; } = floatQ.Identity;

    public void ApplyMapping(in TrackerMapping mapping)
    {
        if (!mapping.Drives)
        {
            ClearMapping();
            return;
        }

        BodyNodePositionOffset = mapping.PositionOffset;
        BodyNodeRotationOffset = mapping.RotationOffset;
        CorrespondingBodyNode = mapping.Node;
    }

    public void ClearMapping()
    {
        CorrespondingBodyNode = BodyNode.NONE;
        BodyNodePositionOffset = float3.Zero;
        BodyNodeRotationOffset = floatQ.Identity;
    }

    public void SetIdentity(string uniqueId)
    {
        UniqueID = uniqueId ?? string.Empty;
        PublicID = TrackerIdentity.PublicIdFor(UniqueID);
    }

    // per-frame write for a valid runtime pose
    // frozen keeps everything incl the tracking flag, so a calibration pose doesn't blink off when the puck is occluded
    public void SetPose(float3 position, floatQ rotation, float confidence)
    {
        if (FreezeTracking)
            return;

        _rawPosition = position;
        _rawRotation = rotation;
        _isTracking = true;
        _trackingConfidence = confidence;
    }

    // no runtime pose this frame, last pose stays readable but untrusted
    // frozen devices ignore this, freeze overrides the runtime
    public void SetUntracked()
    {
        if (FreezeTracking)
            return;

        _isTracking = false;
        _trackingConfidence = 0f;
    }

    // hardware gone, profile unbound or VR off. Freeze doesnt apply, a missing device cant claim to track
    public void SetOffline()
    {
        _isTracking = false;
        _trackingConfidence = 0f;
        IsDeviceActive = false;
    }
}

// derive public tracker IDs with domain-separated deterministic signing under the private install key
// fallback uses a persisted random HMAC secret rather than exposing the hardware ID - xlinka
public static class TrackerIdentity
{
    private const string Domain = "lumora.tracker.publicid.v1:";
    private const string FallbackSecretKey = "Input.Trackers.PublicIdSecret";
    private static byte[]? _fallbackSecret;

    public static string PublicIdFor(string uniqueId)
    {
        if (string.IsNullOrEmpty(uniqueId))
            return string.Empty;

        var payload = Encoding.UTF8.GetBytes(Domain + uniqueId);
        byte[] keyed;
        try
        {
            keyed = Security.MachineIdentity.Local.SignChallenge(payload);
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"TrackerIdentity: machine identity unavailable ({ex.Message}); keying with the persisted fallback secret.");
            keyed = HMACSHA256.HashData(FallbackSecret(), payload);
        }

        var hash = SHA256.HashData(keyed);
        return Convert.ToBase64String(hash).Replace('+', '-').Replace('/', '_').TrimEnd('=');
    }

    private static byte[] FallbackSecret()
    {
        if (_fallbackSecret != null)
            return _fallbackSecret;

        var stored = Settings.ReadValue<string>(FallbackSecretKey, string.Empty);
        if (!string.IsNullOrEmpty(stored))
        {
            try
            {
                _fallbackSecret = Convert.FromBase64String(stored);
                return _fallbackSecret;
            }
            catch (FormatException)
            {
                // unreadable, regenerate below. PublicIDs from the old secret are lost either way
            }
        }

        var fresh = RandomNumberGenerator.GetBytes(32);
        Settings.WriteValue(FallbackSecretKey, Convert.ToBase64String(fresh));
        _fallbackSecret = fresh;
        return fresh;
    }
}
