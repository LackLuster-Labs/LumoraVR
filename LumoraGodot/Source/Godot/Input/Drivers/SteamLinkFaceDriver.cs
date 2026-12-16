// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Input;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Input.Drivers;

// reads Steam Link /sl/... on the configured custom port, 9015 by default, plus avatar parameter addresses on
// 9000. loopback only, a busy port waits for the next open
// lids only get claimed once values arrive and eyes only with lids, gaze only stays on OpenXR. gaze arriving
// decides liveness, not face confidence
// Lumora settings can turn this off, Steam Link has to be in its Custom OSC mode to send anything - xlinka
public sealed class SteamLinkFaceDriver : IInputDriver, IFaceSource
{
    private const int DefaultPort = 9000;
    // the Custom port the open listeners took, so a change in Settings is seen
    private int _port;
    // the face crosses the air from the headset before SteamVR sends it here so 500 ms drops it on every radio stall
    // a stopped stream still rests after this -xlinka
    private const long LiveForMs = 3000;

    public int UpdateOrder => 100;

    public FaceSourceKind Kind => FaceSourceKind.SteamLink;
    public int Port => EngineSettings.SteamLinkPort;

    public FaceSourceState State
    {
        get
        {
            if (!EngineSettings.SteamLinkFace)
                return FaceSourceState.Off;
            if (_started && _listeners.Count == 0)
                return FaceSourceState.PortTaken;
            lock (_gate)
            {
                long last = System.Math.Max(System.Math.Max(_gazePointMs, _gazeDirectionMs), System.Math.Max(_lidsMs, _faceMs));
                return last != 0 && Environment.TickCount64 - last <= LiveForMs ? FaceSourceState.Receiving : FaceSourceState.Waiting;
            }
        }
    }

    // true while this holds the head device's eyes, only one source can at a time
    public static bool EyesLive { get; private set; }

    private InputInterface? _input;
    private readonly List<OscListener> _listeners = new();
    private readonly object _gate = new();
    private bool _started;
    private bool _off;
    private bool _mouthFed;

    // receive threads write under _gate, copied once a frame into _frameWeights which only the frame thread touches
    private readonly Dictionary<string, float> _weights = new(StringComparer.Ordinal);
    private readonly Dictionary<string, float> _frameWeights = new(StringComparer.Ordinal);
    private System.Numerics.Vector3 _gazePoint;
    private System.Numerics.Vector3 _gazeDirection;
    private long _gazePointMs;
    private long _gazeDirectionMs;
    private long _lidsMs;
    private long _faceMs;
    private float _leftOpen = 1f;
    private float _rightOpen = 1f;
    private bool _announcedEyes;
    private bool _announcedFace;
    private bool _lidsEverOpen;
    private float _partialEyes;
    private bool _toldPartialEyes;
    private const float PartialEyesTellAfter = 5f;

    // the gaze point's distance range so far. Steam Link documents no frame or depth for it, so its distance becomes the
    // focus only once it is seen moving in depth, a point held at one distance is just a ray - xlinka
    private float _pointNearest = float.MaxValue, _pointFarthest;
    private bool _pointDepth, _toldPoint, _toldFlatPoint;
    private float _pointSeconds;
    private const float FlatPointTellAfter = 20f;

    public static bool ShouldRegister() => !global::Godot.OS.HasFeature("android");

    public void RegisterInputs(InputInterface inputInterface)
    {
        _input = inputInterface;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Shutdown();
    }

    public void UpdateInputs(float deltaTime)
    {
        var input = _input;
        if (input == null)
            return;

        if (!EngineSettings.SteamLinkFace)
        {
            if (!_off)
                TurnOff(input);
            return;
        }
        _off = false;

        // a new port in Settings, both close and what they fed rests, then they open again like a first start
        if (_started && EngineSettings.SteamLinkPort != _port)
        {
            Close(input);
            LumoraLogger.Log($"SteamLinkFace: port changed to {EngineSettings.SteamLinkPort} in settings");
        }

        // ports open the first time VR is on so a flat session never holds them
        if (!_started && input.IsVRActive)
            Start();

        var head = input.HeadDevice;
        var mouth = input.MouthDevice;
        long now = Environment.TickCount64;

        System.Numerics.Vector3 point, direction;
        long pointMs, directionMs, lidsMs, faceMs;
        float leftOpen, rightOpen;
        var w = _frameWeights;
        lock (_gate)
        {
            point = _gazePoint;
            direction = _gazeDirection;
            pointMs = _gazePointMs;
            directionMs = _gazeDirectionMs;
            lidsMs = _lidsMs;
            faceMs = _faceMs;
            leftOpen = _leftOpen;
            rightOpen = _rightOpen;
            foreach (var pair in _weights)
                w[pair.Key] = pair.Value;
        }

        // a lid that arrived holds its last value, a sender that only writes lids on change still has one
        bool haveGaze = now - pointMs <= LiveForMs || now - directionMs <= LiveForMs;
        bool haveLids = lidsMs != 0;
        bool eyes = input.IsVRActive && head != null && haveGaze && haveLids && head.TakeEyes(this, HeadDevice.RankFaceTracker);
        TellPartialEyes(haveGaze, haveLids, deltaTime);

        if (eyes)
            WriteEyes(head!, point, now - pointMs <= LiveForMs, direction, leftOpen, rightOpen, w, deltaTime);
        else if (EyesLive)
            head?.ReleaseEyes(this);
        if (eyes != EyesLive)
        {
            EyesLive = eyes;
            if (eyes && !_announcedEyes)
            {
                _announcedEyes = true;
                LumoraLogger.Log("SteamLinkFace: eyes and eyelids live from Steam Link");
            }
        }

        bool face = input.IsVRActive && mouth != null && now - faceMs <= LiveForMs
            && mouth.TakeMouth(this, MouthDevice.RankHeadsetRuntime);
        if (face)
        {
            _mouthFed = true;
            WriteMouth(mouth!, w);
            if (!_announcedFace)
            {
                _announcedFace = true;
                LumoraLogger.Log("SteamLinkFace: face tracking live from Steam Link");
            }
        }
        else if (_mouthFed)
            RestMouth(mouth);
    }

    // gaze without lids or lids without gaze leaves the eyes alone with no hint why, so warn
    private void TellPartialEyes(bool gaze, bool lids, float deltaTime)
    {
        if (_toldPartialEyes || gaze == lids)
        {
            _partialEyes = 0f;
            return;
        }
        _partialEyes += deltaTime;
        if (_partialEyes < PartialEyesTellAfter)
            return;
        _toldPartialEyes = true;
        LumoraLogger.Log(gaze
            ? "SteamLinkFace: gaze is arriving but no eyelid that has ever opened, so the eyes stay on the headset's gaze"
            : "SteamLinkFace: eyelids are arriving but no gaze, so the eyes stay on the headset's gaze");
    }

    // only rests a mouth this still owns, a source that took it over keeps what it wrote
    private void RestMouth(MouthDevice? mouth)
    {
        _mouthFed = false;
        mouth?.ReleaseMouth(this);
    }

    // off in Settings, both ports freed and the face rests at once. turned back on the ports open the next frame VR is on
    private void TurnOff(InputInterface input)
    {
        _off = true;
        Close(input);
        LumoraLogger.Log("SteamLinkFace: off in settings, not listening");
    }

    private void Close(InputInterface input)
    {
        input.HeadDevice?.ReleaseEyes(this);
        if (_mouthFed)
            RestMouth(input.MouthDevice);
        Shutdown();
        _started = false;
        _announcedEyes = false;
        _announcedFace = false;
    }

    private void WriteEyes(HeadDevice head, System.Numerics.Vector3 point, bool havePoint,
        System.Numerics.Vector3 direction, float leftOpen, float rightOpen, Dictionary<string, float> w, float deltaTime)
    {
        // head-local, -Z forward, same frame the eye fields are read in. one ray from between the eyes, per-eye fields
        // stay empty
        System.Numerics.Vector3 combined;
        float focus = 0f;
        if (havePoint && point.LengthSquared() > 1e-6f)
        {
            combined = System.Numerics.Vector3.Normalize(point);
            float distance = point.Length();
            NotePoint(point, distance, deltaTime);
            if (_pointDepth)
                focus = distance;
        }
        else if (direction.LengthSquared() > 1e-6f)
        {
            combined = System.Numerics.Vector3.Normalize(direction);
        }
        else
            return;

        var reading = EyeReading.Open;
        reading.CombinedGaze = combined;
        reading.FocusDistance = focus;
        reading.LeftOpenness = leftOpen;
        reading.RightOpenness = rightOpen;
        reading.LeftWiden = Get(w, "UpperLidRaiserL");
        reading.RightWiden = Get(w, "UpperLidRaiserR");
        reading.LeftSqueeze = Get(w, "LidTightenerL");
        reading.RightSqueeze = Get(w, "LidTightenerR");
        reading.LeftFrown = Get(w, "BrowLowererL");
        reading.RightFrown = Get(w, "BrowLowererR");
        head.WriteEyes(this, in reading);
    }

    // the first point and what its distance does go to the log, a live session then shows the frame the headset sends
    private void NotePoint(System.Numerics.Vector3 point, float distance, float deltaTime)
    {
        if (!_toldPoint)
        {
            _toldPoint = true;
            LumoraLogger.Log($"SteamLinkFace: first gaze point ({point.X:0.###}, {point.Y:0.###}, {point.Z:0.###}), {distance:0.###} away");
        }
        if (!float.IsFinite(distance))
            return;
        _pointNearest = Math.Min(_pointNearest, distance);
        _pointFarthest = Math.Max(_pointFarthest, distance);
        _pointSeconds += deltaTime;
        if (!_pointDepth && _pointFarthest > _pointNearest * 1.25f && _pointFarthest - _pointNearest > 0.1f)
        {
            _pointDepth = true;
            LumoraLogger.Log($"SteamLinkFace: the gaze point moves in depth ({_pointNearest:0.##} to {_pointFarthest:0.##}), the eyes focus at its distance");
        }
        else if (!_pointDepth && !_toldFlatPoint && _pointSeconds > FlatPointTellAfter)
        {
            _toldFlatPoint = true;
            LumoraLogger.Log($"SteamLinkFace: the gaze point stays {_pointFarthest:0.##} away, the eyes focus on what the gaze lands on");
        }
    }

    private static void WriteMouth(MouthDevice mouth, Dictionary<string, float> w)
    {
        mouth.IsTracking = true;
        // lips toward = lips held together over the dropped jaw, sent on its own channel not taken off the jaw
        mouth.SetWeight(MouthShape.JawOpen, Clamp01(Get(w, "JawDrop")));
        mouth.SetWeight(MouthShape.MouthClosed, Clamp01(Get(w, "LipsToward")));
        mouth.SetWeight(MouthShape.JawLeft, Get(w, "JawSidewaysLeft"));
        mouth.SetWeight(MouthShape.JawRight, Get(w, "JawSidewaysRight"));
        mouth.SetWeight(MouthShape.JawForward, Get(w, "JawThrust"));
        mouth.SetWeight(MouthShape.MouthPucker, Avg(w, "LipPuckerL", "LipPuckerR"));
        mouth.SetWeight(MouthShape.MouthWide, Avg(w, "LipStretcherL", "LipStretcherR"));
        mouth.SetWeight(MouthShape.SmileLeft, Get(w, "LipCornerPullerL"));
        mouth.SetWeight(MouthShape.SmileRight, Get(w, "LipCornerPullerR"));
        mouth.SetWeight(MouthShape.FrownLeft, Get(w, "LipCornerDepressorL"));
        mouth.SetWeight(MouthShape.FrownRight, Get(w, "LipCornerDepressorR"));
        mouth.SetWeight(MouthShape.UpperUpLeft, Get(w, "UpperLipRaiserL"));
        mouth.SetWeight(MouthShape.UpperUpRight, Get(w, "UpperLipRaiserR"));
        mouth.SetWeight(MouthShape.UpperUp, Avg(w, "UpperLipRaiserL", "UpperLipRaiserR"));
        mouth.SetWeight(MouthShape.LowerDownLeft, Get(w, "LowerLipDepressorL"));
        mouth.SetWeight(MouthShape.LowerDownRight, Get(w, "LowerLipDepressorR"));
        mouth.SetWeight(MouthShape.LowerDown, Avg(w, "LowerLipDepressorL", "LowerLipDepressorR"));
        mouth.SetWeight(MouthShape.CheekPuffLeft, Get(w, "CheekPuffL"));
        mouth.SetWeight(MouthShape.CheekPuffRight, Get(w, "CheekPuffR"));
        mouth.SetWeight(MouthShape.CheekPuff, Avg(w, "CheekPuffL", "CheekPuffR"));
        mouth.SetWeight(MouthShape.CheekSuck, Avg(w, "CheekSuckL", "CheekSuckR"));
        mouth.SetWeight(MouthShape.UpperLipOverturn, Avg(w, "LipFunnelerLT", "LipFunnelerRT"));
        mouth.SetWeight(MouthShape.LowerLipOverturn, Avg(w, "LipFunnelerLB", "LipFunnelerRB"));
        mouth.SetWeight(MouthShape.UpperLipInside, Avg(w, "LipSuckLT", "LipSuckRT"));
        mouth.SetWeight(MouthShape.LowerLipInside, Avg(w, "LipSuckLB", "LipSuckRB"));
        mouth.SetWeight(MouthShape.UpperLipLeft, Get(w, "MouthLeft"));
        mouth.SetWeight(MouthShape.UpperLipRight, Get(w, "MouthRight"));
        mouth.SetWeight(MouthShape.LowerLipLeft, Get(w, "MouthLeft"));
        mouth.SetWeight(MouthShape.LowerLipRight, Get(w, "MouthRight"));
        float tongue = Get(w, "TongueOut");
        mouth.SetWeight(MouthShape.TongueOut, tongue);
        mouth.SetWeight(MouthShape.TongueExtend, tongue);
        mouth.SetWeight(MouthShape.DimpleLeft, Get(w, "DimplerL"));
        mouth.SetWeight(MouthShape.DimpleRight, Get(w, "DimplerR"));
        mouth.SetWeight(MouthShape.PressLeft, Get(w, "LipPressorL"));
        mouth.SetWeight(MouthShape.PressRight, Get(w, "LipPressorR"));
        mouth.SetWeight(MouthShape.NoseSneerLeft, Get(w, "NoseWrinklerL"));
        mouth.SetWeight(MouthShape.NoseSneerRight, Get(w, "NoseWrinklerR"));
        mouth.SetWeight(MouthShape.LowerLipOverlay, Get(w, "ChinRaiserB"));
        mouth.SetWeight(MouthShape.UpperLipShrug, Get(w, "ChinRaiserT"));
    }

    private static float Get(Dictionary<string, float> w, string name)
        => w.TryGetValue(name, out var v) ? Clamp01(v) : 0f;

    private static float Avg(Dictionary<string, float> w, string a, string b) => (Get(w, a) + Get(w, b)) * 0.5f;

    private static float Clamp01(float v) => float.IsFinite(v) ? Math.Clamp(v, 0f, 1f) : 0f;

    private void Start()
    {
        _started = true;
        ForgetValues();
        _port = EngineSettings.SteamLinkPort;
        foreach (int port in _port == DefaultPort ? new[] { DefaultPort } : new[] { _port, DefaultPort })
        {
            var listener = new OscListener("SteamLinkFace", port, Apply);
            if (listener.TryStart(out var error))
            {
                _listeners.Add(listener);
                LumoraLogger.Log($"SteamLinkFace: listening for Steam Link face and eye data on port {port}, this machine only");
            }
            else
            {
                LumoraLogger.Log($"SteamLinkFace: {error}; not listening there");
            }
        }
    }

    // a packet in flight when the ports closed must not read as live after they reopen
    private void ForgetValues()
    {
        lock (_gate)
        {
            _weights.Clear();
            _gazePointMs = 0;
            _gazeDirectionMs = 0;
            _lidsMs = 0;
            _faceMs = 0;
            _leftOpen = 1f;
            _rightOpen = 1f;
            _lidsEverOpen = false;
        }
        _frameWeights.Clear();
        _partialEyes = 0f;
        _toldPartialEyes = false;
        _pointNearest = float.MaxValue;
        _pointFarthest = 0f;
        _pointDepth = false;
        _pointSeconds = 0f;
    }

    public void Shutdown()
    {
        foreach (var listener in _listeners)
            listener.Close();
        _listeners.Clear();
        EyesLive = false;
    }

    private void Apply(string address, ReadOnlySpan<float> v)
    {
        long now = Environment.TickCount64;
        lock (_gate)
        {
            if (address.StartsWith("/sl/xrfb/facew/", StringComparison.Ordinal))
            {
                string name = address.Substring("/sl/xrfb/facew/".Length);
                _weights[name] = v[0];
                if (name == "EyesClosedL")
                {
                    _leftOpen = 1f - Clamp01(v[0]);
                    _lidsMs = now;
                }
                else if (name == "EyesClosedR")
                {
                    _rightOpen = 1f - Clamp01(v[0]);
                    _lidsMs = now;
                }
                else if (IsMouth(name))
                    _faceMs = now;
                return;
            }

            switch (address)
            {
                case "/sl/eyeTrackedGazePoint" when v.Length >= 3:
                    _gazePoint = new System.Numerics.Vector3(v[0], v[1], v[2]);
                    _gazePointMs = now;
                    break;
                // eye-tracking layout centre gaze is +Z forward, flip to our -Z forward
                case "/tracking/eye/CenterVecFull" when v.Length >= 3:
                    _gazeDirection = new System.Numerics.Vector3(v[0], v[1], -v[2]);
                    _gazeDirectionMs = now;
                    break;
                case "/tracking/eye/EyesClosedAmount":
                    _leftOpen = _rightOpen = 1f - Clamp01(v[0]);
                    _lidsMs = now;
                    break;
                // avatar-parameter lids: 1 open, 0 shut
                case "/avatar/parameters/LeftEyeLid":
                    if (LidHasOpened(v[0]))
                    {
                        _leftOpen = Clamp01(v[0]);
                        _lidsMs = now;
                    }
                    break;
                case "/avatar/parameters/RightEyeLid":
                    if (LidHasOpened(v[0]))
                    {
                        _rightOpen = Clamp01(v[0]);
                        _lidsMs = now;
                    }
                    break;
            }
        }
    }

    // a headset that leaves this field empty sends a steady 0 which reads as both eyes shut for good, fucking
    // brilliant
    // nobody puts one on with their eyes closed so count it from the first time it opens -xlinka
    private bool LidHasOpened(float value)
    {
        _lidsEverOpen |= value > 0.01f;
        return _lidsEverOpen;
    }

    private static bool IsMouth(string name)
        => name.StartsWith("Jaw", StringComparison.Ordinal) || name.StartsWith("Lip", StringComparison.Ordinal)
           || name.StartsWith("Mouth", StringComparison.Ordinal) || name.StartsWith("Cheek", StringComparison.Ordinal)
           || name.StartsWith("Tongue", StringComparison.Ordinal) || name.StartsWith("Chin", StringComparison.Ordinal)
           || name.StartsWith("Dimpler", StringComparison.Ordinal) || name.StartsWith("UpperLip", StringComparison.Ordinal)
           || name.StartsWith("LowerLip", StringComparison.Ordinal);
}
