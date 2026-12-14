// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;
using Godot;
using Lumora.Core.Input;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Input.Drivers;

// HTC's facial tracking layer runs its own SRanipal client inside the game and a second one beside it freezes both,
// so with that layer in, eyes and lips come through the XR_HTC_facial_tracking extension the layer offers. the
// engine makes its tracker on the first read and that read can wait on the layer for as long as SRanipal likes, so a
// worker reads and the frame only applies what came back - xlinka
internal sealed class ViveLayerFace
{
    private static readonly StringName SupportedCall = new("is_htc_facial_tracking_supported");
    private static readonly StringName ReadCall = new("get_htc_facial_expressions");
    private const int EyeType = 1;
    private const int LipType = 2;

    // XrEyeExpressionHTC
    private const int LeftBlink = 0, LeftWide = 1, RightBlink = 2, RightWide = 3, LeftSqueeze = 4, RightSqueeze = 5;
    private const int LeftDown = 6, RightDown = 7, LeftOut = 8, RightIn = 9, LeftIn = 10, RightOut = 11, LeftUp = 12, RightUp = 13;
    public const int EyeCount = 14;
    // XrLipExpressionHTC keeps SRanipal's own lip order, the SRanipal lip indices read it as is
    public const int LipCount = 37;

    // look weights only when the runtime has no gaze ray, full weight read as this far off centre
    private static readonly float LookTan = MathF.Tan(30f * MathF.PI / 180f);
    private const int PollMs = 8;
    private const long StaleMs = 500;

    private readonly object _owner;
    private readonly object _lock = new();
    private GodotObject? _openxr;
    private Thread? _worker;
    private volatile bool _stop;
    private bool _eyeOk, _lipOk;
    private float[]? _eye, _lip;
    private long _eyeAtMs, _lipAtMs;
    private bool _eyesHeld, _lipsHeld;
    private bool _eyeAnnounced, _lipAnnounced, _missingLogged;
    private EyeReading _reading = EyeReading.Open;

    public ViveLayerFace(object owner) => _owner = owner;

    public void Update(InputInterface input)
    {
        if (_worker == null && !TryStart())
            return;

        float[]? eye, lip;
        long eyeAt, lipAt;
        lock (_lock)
        {
            eye = _eye;
            lip = _lip;
            eyeAt = _eyeAtMs;
            lipAt = _lipAtMs;
        }
        long now = System.Environment.TickCount64;

        if (eye is { Length: EyeCount } && now - eyeAt <= StaleMs)
            ApplyEyes(input.HeadDevice, eye);
        else
            DropEyes(input.HeadDevice);

        if (lip is { Length: LipCount } && now - lipAt <= StaleMs)
            ApplyLips(input.MouthDevice, lip);
        else
            DropLips(input.MouthDevice);
    }

    // the engine needs the facial extension patch and a live instance, without either this waits quietly
    private bool TryStart()
    {
        if (XRServer.FindInterface("OpenXR") is not OpenXRInterface openxr || !openxr.IsInitialized())
            return false;
        if (!openxr.HasMethod(ReadCall) || !openxr.HasMethod(SupportedCall))
        {
            if (!_missingLogged)
            {
                _missingLogged = true;
                LumoraLogger.Warn("SRanipal: HTC's facial layer holds the face but this engine build cannot read XR_HTC_facial_tracking, " +
                                  "eye and lip stay off this run.");
            }
            return false;
        }
        _eyeOk = openxr.Call(SupportedCall, EyeType).AsBool();
        _lipOk = openxr.Call(SupportedCall, LipType).AsBool();
        if (!_eyeOk && !_lipOk)
        {
            if (!_missingLogged)
            {
                _missingLogged = true;
                LumoraLogger.Log("SRanipal: HTC's facial layer is in but offers no eye or lip tracking to the game.");
            }
            return false;
        }
        _openxr = openxr;
        _stop = false;
        _worker = new Thread(Poll) { IsBackground = true, Name = "Vive layer face" };
        _worker.Start();
        LumoraLogger.Log($"SRanipal: reading the face through HTC's facial layer (eye {(_eyeOk ? "yes" : "no")}, lip {(_lipOk ? "yes" : "no")}).");
        return true;
    }

    private void Poll()
    {
        while (!_stop)
        {
            try
            {
                var openxr = _openxr;
                if (openxr == null || !GodotObject.IsInstanceValid(openxr))
                    break;
                float[]? eye = _eyeOk ? openxr.Call(ReadCall, EyeType).AsFloat32Array() : null;
                float[]? lip = _lipOk ? openxr.Call(ReadCall, LipType).AsFloat32Array() : null;
                long now = System.Environment.TickCount64;
                lock (_lock)
                {
                    if (eye is { Length: EyeCount })
                    {
                        _eye = eye;
                        _eyeAtMs = now;
                    }
                    if (lip is { Length: LipCount })
                    {
                        _lip = lip;
                        _lipAtMs = now;
                    }
                }
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"SRanipal: reading HTC's facial layer failed, {ex.GetType().Name}: {ex.Message}");
                break;
            }
            Thread.Sleep(PollMs);
        }
    }

    public void Stop(InputInterface? input)
    {
        _stop = true;
        _worker = null;
        _openxr = null;
        if (input != null)
        {
            DropEyes(input.HeadDevice);
            DropLips(input.MouthDevice);
        }
    }

    private void ApplyEyes(HeadDevice? head, float[] w)
    {
        if (head == null || !head.TakeEyes(_owner, HeadDevice.RankFaceTracker))
            return;
        _eyesHeld = true;

        if (OpenXREyeGaze.TryHeadLocalGaze(head, out var gaze))
        {
            _reading.CombinedGaze = gaze;
            _reading.LeftGaze = gaze;
            _reading.RightGaze = gaze;
        }
        else
        {
            // head-local, -Z forward, +X right. a left eye looking out turns left, a right eye looking out turns right
            float pitch = (Clamp01(w[LeftUp]) + Clamp01(w[RightUp]) - Clamp01(w[LeftDown]) - Clamp01(w[RightDown])) * 0.5f;
            _reading.LeftGaze = Look(Clamp01(w[LeftIn]) - Clamp01(w[LeftOut]), Clamp01(w[LeftUp]) - Clamp01(w[LeftDown]));
            _reading.RightGaze = Look(Clamp01(w[RightOut]) - Clamp01(w[RightIn]), Clamp01(w[RightUp]) - Clamp01(w[RightDown]));
            var mid = _reading.LeftGaze + _reading.RightGaze;
            _reading.CombinedGaze = mid.LengthSquared() > 1e-6f ? System.Numerics.Vector3.Normalize(mid) : Look(0f, pitch);
        }

        _reading.LeftOpenness = 1f - Clamp01(w[LeftBlink]);
        _reading.RightOpenness = 1f - Clamp01(w[RightBlink]);
        _reading.LeftWiden = Clamp01(w[LeftWide]);
        _reading.RightWiden = Clamp01(w[RightWide]);
        _reading.LeftSqueeze = Clamp01(w[LeftSqueeze]);
        _reading.RightSqueeze = Clamp01(w[RightSqueeze]);
        head.WriteEyes(_owner, in _reading);

        if (!_eyeAnnounced)
        {
            _eyeAnnounced = true;
            LumoraLogger.Log("SRanipal: eye tracking live through HTC's facial layer (lids, widen, squeeze, gaze).");
        }
    }

    private static System.Numerics.Vector3 Look(float right, float up)
        => System.Numerics.Vector3.Normalize(new System.Numerics.Vector3(right * LookTan, up * LookTan, -1f));

    private void DropEyes(HeadDevice? head)
    {
        if (!_eyesHeld)
            return;
        _eyesHeld = false;
        _reading = EyeReading.Open;
        head?.ReleaseEyes(_owner);
    }

    private void ApplyLips(MouthDevice? mouth, float[] w)
    {
        if (mouth == null || !mouth.TakeMouth(_owner, MouthDevice.RankHeadsetRuntime))
            return;
        _lipsHeld = true;
        SRanipalDriver.WriteLipShapes(mouth, w);
        mouth.IsTracking = true;
        mouth.IsWorn = true;
        if (!_lipAnnounced)
        {
            _lipAnnounced = true;
            LumoraLogger.Log("SRanipal: lip tracking live through HTC's facial layer.");
        }
    }

    private void DropLips(MouthDevice? mouth)
    {
        if (!_lipsHeld)
            return;
        _lipsHeld = false;
        mouth?.ReleaseMouth(_owner);
    }

    private static float Clamp01(float value)
        => float.IsNaN(value) ? 0f : value < 0f ? 0f : value > 1f ? 1f : value;
}
