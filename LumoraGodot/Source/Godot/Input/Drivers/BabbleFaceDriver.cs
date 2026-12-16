// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using Lumora.Core;
using Lumora.Core.Input;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Input.Drivers;

// OSC port 8888 by default, one float per flat address such as /jawOpen or /LeftEyeX - xlinka
// allow LAN for streamed headset trackers, optional prefix and port come from settings - xlinka
// share occupied in-game ports or retry external conflicts, live values outrank other face drivers - xlinka
// reset when packets stop - xlinka
public sealed class BabbleFaceDriver : IInputDriver, IFaceSource
{
    // a Frame sends over wifi and the radio holds packets a second or more then dumps them all at once, cheers wifi
    // 2 s drops the face on every stall, a tracker that really stopped still rests after this -xlinka
    private const long LiveForMs = 3000;
    private const float RetryPortSeconds = 5f;

    private static readonly HashSet<string> FaceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "cheekPuffLeft", "cheekPuffRight", "cheekSuckLeft", "cheekSuckRight", "jawOpen", "jawForward", "jawLeft", "jawRight",
        "noseSneerLeft", "noseSneerRight", "mouthFunnel", "mouthPucker", "mouthLeft", "mouthRight", "mouthRollUpper",
        "mouthRollLower", "mouthShrugUpper", "mouthShrugLower", "mouthClose", "mouthSmileLeft", "mouthSmileRight",
        "mouthFrownLeft", "mouthFrownRight", "mouthDimpleLeft", "mouthDimpleRight", "mouthUpperUpLeft", "mouthUpperUpRight",
        "mouthLowerDownLeft", "mouthLowerDownRight", "mouthPressLeft", "mouthPressRight", "mouthStretchLeft",
        "mouthStretchRight", "tongueOut", "tongueUp", "tongueDown", "tongueLeft", "tongueRight", "tongueRoll",
        "tongueBendDown", "tongueCurlUp", "tongueSquish", "tongueFlat", "tongueTwistLeft", "tongueTwistRight",
    };

    private static readonly string[] EyeNames = { "LeftEyeX", "LeftEyeY", "LeftEyeLid", "RightEyeX", "RightEyeY", "RightEyeLid" };

    // optional, only sent if the tracker has them, eyes work without
    private static readonly HashSet<string> ExtraEyeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "LeftEyeWiden", "RightEyeWiden", "LeftEyeDilation", "RightEyeDilation",
        "LeftEyeSquint", "RightEyeSquint",
    };

    // eye turn for a gaze value of 1
    private const float GazeRangeRadians = MathF.PI / 4f;
    private const float PartialEyesTellAfter = 3f;

    // true while this drives the mouth device, only one source can at a time
    public static bool MouthLive { get; private set; }

    // true while this drives the head device's eyes, only one source can at a time
    public static bool EyesLive { get; private set; }

    public int UpdateOrder => 100;

    public FaceSourceKind Kind => FaceSourceKind.Babble;
    public int Port => EngineSettings.BabblePort;

    public FaceSourceState State
    {
        get
        {
            if (!EngineSettings.BabbleTracking)
                return FaceSourceState.Off;
            if (_listener == null)
                return _toldTaken ? FaceSourceState.PortTaken : FaceSourceState.Waiting;
            lock (_gate)
                return Environment.TickCount64 - System.Math.Max(_faceMs, _eyesMs) <= LiveForMs ? FaceSourceState.Receiving : FaceSourceState.Waiting;
        }
    }

    private InputInterface? _input;
    private OscListener? _listener;
    private int _port;
    private float _retry;
    private bool _toldTaken;
    private bool _off;
    private float _partialEyes;
    private bool _toldPartialEyes;
    private int _toldStrangeName;

    // receive thread writes under _gate, copied once a frame into _frameWeights which only the frame thread touches
    private readonly object _gate = new();
    private readonly Dictionary<string, float> _weights = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, float> _frameWeights = new(StringComparer.OrdinalIgnoreCase);
    private long _faceMs;
    private long _eyesMs;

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

        if (!EngineSettings.BabbleTracking)
        {
            if (!_off)
                TurnOff(input);
            return;
        }
        _off = false;

        KeepListening(input, deltaTime);

        var w = _frameWeights;
        long faceMs, eyesMs;
        lock (_gate)
        {
            faceMs = _faceMs;
            eyesMs = _eyesMs;
            foreach (var pair in _weights)
                w[pair.Key] = pair.Value;
        }
        long now = Environment.TickCount64;

        var mouth = input.MouthDevice;
        bool mouthLive = mouth != null && now - faceMs <= LiveForMs && mouth.TakeMouth(this, MouthDevice.RankBabble);
        if (mouthLive)
            WriteMouth(mouth!, w);
        else if (MouthLive)
            mouth?.ReleaseMouth(this);
        if (mouthLive != MouthLive)
        {
            MouthLive = mouthLive;
            LumoraLogger.Log(mouthLive ? "Babble: mouth tracking live" : "Babble: mouth tracking stopped");
        }

        var head = input.HeadDevice;
        bool arriving = head != null && now - eyesMs <= LiveForMs && HasEveryEyeValue(w);
        bool eyesLive = arriving && head!.TakeEyes(this, HeadDevice.RankFaceTracker);
        if (eyesLive)
            WriteEyes(head!, w);
        else if (EyesLive)
            head?.ReleaseEyes(this);
        TellPartialEyes(w, now - eyesMs <= LiveForMs, deltaTime);
        if (eyesLive != EyesLive)
        {
            EyesLive = eyesLive;
            LumoraLogger.Log(eyesLive ? "Babble: eye tracking live"
                : arriving ? "Babble: another tracker has the eyes" : "Babble: eye tracking stopped");
        }
    }

    // lids without gaze or gaze without lids leave the eyes untouched with no hint why, so warn
    private void TellPartialEyes(Dictionary<string, float> w, bool arriving, float deltaTime)
    {
        if (_toldPartialEyes || !arriving || HasEveryEyeValue(w))
        {
            _partialEyes = 0f;
            return;
        }
        _partialEyes += deltaTime;
        if (_partialEyes < PartialEyesTellAfter)
            return;
        _toldPartialEyes = true;
        var missing = Array.FindAll(EyeNames, eye => !w.ContainsKey(eye));
        LumoraLogger.Log($"Babble: eye values are arriving but never {string.Join(", ", missing)}, so the eyes stay as they are");
    }

    private void KeepListening(InputInterface input, float deltaTime)
    {
        // port change opens the new one next frame, whether the old one was bound or still retrying
        int port = EngineSettings.BabblePort;
        if (port != _port)
        {
            _port = port;
            CloseAndRest(input);
        }
        if (_listener != null)
            return;
        _retry -= deltaTime;
        if (_retry > 0f)
            return;
        _retry = RetryPortSeconds;
        ForgetValues();

        var listener = new OscListener("Babble", port, Apply, localNetwork: true);
        if (listener.TryStart(out var error))
        {
            _listener = listener;
            LumoraLogger.Log($"Babble: listening for a tracker on port {port}, this machine and the local network");
        }
        else if (!_toldTaken)
        {
            _toldTaken = true;
            LumoraLogger.Log($"Babble: {error}; asking again until it is free");
        }
    }

    // turned off in Settings, frees the port, stops retrying and rests the face at once without waiting out LiveForMs
    private void TurnOff(InputInterface input)
    {
        _off = true;
        CloseAndRest(input);
        LumoraLogger.Log("Babble: off in settings, not listening");
    }

    private void CloseAndRest(InputInterface input)
    {
        input.MouthDevice?.ReleaseMouth(this);
        input.HeadDevice?.ReleaseEyes(this);
        Shutdown();
        _retry = 0f;
        _toldTaken = false;
    }

    // a packet in flight when the port closed must not read as live after it reopens
    private void ForgetValues()
    {
        lock (_gate)
        {
            _weights.Clear();
            _faceMs = 0;
            _eyesMs = 0;
        }
        _frameWeights.Clear();
        _partialEyes = 0f;
        _toldPartialEyes = false;
    }

    public void Shutdown()
    {
        _listener?.Close();
        _listener = null;
        MouthLive = false;
        EyesLive = false;
    }

    // receive thread. the name is the last address segment whatever prefix the app uses
    private void Apply(string address, ReadOnlySpan<float> values)
    {
        string name = address.Substring(address.LastIndexOf('/') + 1);
        bool face = FaceNames.Contains(name);
        bool extra = !face && ExtraEyeNames.Contains(name);
        if (!face && !extra && Array.FindIndex(EyeNames, eye => string.Equals(eye, name, StringComparison.OrdinalIgnoreCase)) < 0)
        {
            if (Interlocked.Exchange(ref _toldStrangeName, 1) == 0)
                LumoraLogger.Log($"Babble: a value named '{name}' arrived that this game does not read");
            return;
        }

        long now = Environment.TickCount64;
        lock (_gate)
        {
            _weights[name] = values[0];
            if (face)
                _faceMs = now;
            else if (!extra)
                _eyesMs = now;
        }
    }

    private static void WriteMouth(MouthDevice mouth, Dictionary<string, float> w)
    {
        mouth.IsTracking = true;
        mouth.SetWeight(MouthShape.JawOpen, Clamp01(Get(w, "jawOpen")));
        mouth.SetWeight(MouthShape.MouthClosed, Clamp01(Get(w, "mouthClose")));
        mouth.SetWeight(MouthShape.JawLeft, Get(w, "jawLeft"));
        mouth.SetWeight(MouthShape.JawRight, Get(w, "jawRight"));
        mouth.SetWeight(MouthShape.JawForward, Get(w, "jawForward"));
        mouth.SetWeight(MouthShape.MouthPucker, Get(w, "mouthPucker"));
        mouth.SetWeight(MouthShape.MouthWide, Avg(w, "mouthStretchLeft", "mouthStretchRight"));
        mouth.SetWeight(MouthShape.SmileLeft, Get(w, "mouthSmileLeft"));
        mouth.SetWeight(MouthShape.SmileRight, Get(w, "mouthSmileRight"));
        mouth.SetWeight(MouthShape.FrownLeft, Get(w, "mouthFrownLeft"));
        mouth.SetWeight(MouthShape.FrownRight, Get(w, "mouthFrownRight"));
        mouth.SetWeight(MouthShape.UpperUpLeft, Get(w, "mouthUpperUpLeft"));
        mouth.SetWeight(MouthShape.UpperUpRight, Get(w, "mouthUpperUpRight"));
        mouth.SetWeight(MouthShape.UpperUp, Avg(w, "mouthUpperUpLeft", "mouthUpperUpRight"));
        mouth.SetWeight(MouthShape.LowerDownLeft, Get(w, "mouthLowerDownLeft"));
        mouth.SetWeight(MouthShape.LowerDownRight, Get(w, "mouthLowerDownRight"));
        mouth.SetWeight(MouthShape.LowerDown, Avg(w, "mouthLowerDownLeft", "mouthLowerDownRight"));
        mouth.SetWeight(MouthShape.CheekPuffLeft, Get(w, "cheekPuffLeft"));
        mouth.SetWeight(MouthShape.CheekPuffRight, Get(w, "cheekPuffRight"));
        mouth.SetWeight(MouthShape.CheekPuff, Avg(w, "cheekPuffLeft", "cheekPuffRight"));
        mouth.SetWeight(MouthShape.CheekSuck, Avg(w, "cheekSuckLeft", "cheekSuckRight"));
        // tracker has one value for these, both lips get it
        mouth.SetWeight(MouthShape.UpperLipOverturn, Get(w, "mouthFunnel"));
        mouth.SetWeight(MouthShape.LowerLipOverturn, Get(w, "mouthFunnel"));
        mouth.SetWeight(MouthShape.UpperLipLeft, Get(w, "mouthLeft"));
        mouth.SetWeight(MouthShape.UpperLipRight, Get(w, "mouthRight"));
        mouth.SetWeight(MouthShape.LowerLipLeft, Get(w, "mouthLeft"));
        mouth.SetWeight(MouthShape.LowerLipRight, Get(w, "mouthRight"));
        mouth.SetWeight(MouthShape.UpperLipInside, Get(w, "mouthRollUpper"));
        mouth.SetWeight(MouthShape.LowerLipInside, Get(w, "mouthRollLower"));
        mouth.SetWeight(MouthShape.LowerLipOverlay, Get(w, "mouthShrugLower"));
        mouth.SetWeight(MouthShape.UpperLipShrug, Get(w, "mouthShrugUpper"));
        mouth.SetWeight(MouthShape.DimpleLeft, Get(w, "mouthDimpleLeft"));
        mouth.SetWeight(MouthShape.DimpleRight, Get(w, "mouthDimpleRight"));
        mouth.SetWeight(MouthShape.PressLeft, Get(w, "mouthPressLeft"));
        mouth.SetWeight(MouthShape.PressRight, Get(w, "mouthPressRight"));
        mouth.SetWeight(MouthShape.NoseSneerLeft, Get(w, "noseSneerLeft"));
        mouth.SetWeight(MouthShape.NoseSneerRight, Get(w, "noseSneerRight"));
        float tongue = Get(w, "tongueOut");
        mouth.SetWeight(MouthShape.TongueOut, tongue);
        mouth.SetWeight(MouthShape.TongueExtend, tongue);
        mouth.SetWeight(MouthShape.TongueUp, Get(w, "tongueUp"));
        mouth.SetWeight(MouthShape.TongueDown, Get(w, "tongueDown"));
        mouth.SetWeight(MouthShape.TongueLeft, Get(w, "tongueLeft"));
        mouth.SetWeight(MouthShape.TongueRight, Get(w, "tongueRight"));
        mouth.SetWeight(MouthShape.TongueRoll, Get(w, "tongueRoll"));
    }

    private void WriteEyes(HeadDevice head, Dictionary<string, float> w)
    {
        var left = Gaze(w["LeftEyeX"], w["LeftEyeY"]);
        var right = Gaze(w["RightEyeX"], w["RightEyeY"]);
        var reading = EyeReading.Open;
        reading.LeftGaze = left;
        reading.RightGaze = right;
        reading.CombinedGaze = Vector3.Normalize(left + right);
        reading.LeftOpenness = Clamp01(w["LeftEyeLid"]);
        reading.RightOpenness = Clamp01(w["RightEyeLid"]);
        reading.LeftWiden = Get(w, "LeftEyeWiden");
        reading.RightWiden = Get(w, "RightEyeWiden");
        reading.LeftSqueeze = Get(w, "LeftEyeSquint");
        reading.RightSqueeze = Get(w, "RightEyeSquint");
        reading.PupilDilation = Avg(w, "LeftEyeDilation", "RightEyeDilation");
        head.WriteEyes(this, in reading);
    }

    // x right, y up, each a fraction of the eye range, out in head space with -Z forward
    private static Vector3 Gaze(float x, float y)
    {
        x = float.IsFinite(x) ? Math.Clamp(x, -1f, 1f) : 0f;
        y = float.IsFinite(y) ? Math.Clamp(y, -1f, 1f) : 0f;
        return Vector3.Normalize(new Vector3(MathF.Tan(x * GazeRangeRadians), MathF.Tan(y * GazeRangeRadians), -1f));
    }

    private static bool HasEveryEyeValue(Dictionary<string, float> w)
    {
        foreach (var name in EyeNames)
        {
            if (!w.ContainsKey(name))
                return false;
        }
        return true;
    }

    private static float Get(Dictionary<string, float> w, string name)
        => w.TryGetValue(name, out var v) ? Clamp01(v) : 0f;

    private static float Avg(Dictionary<string, float> w, string a, string b) => (Get(w, a) + Get(w, b)) * 0.5f;

    private static float Clamp01(float v) => float.IsFinite(v) ? Math.Clamp(v, 0f, 1f) : 0f;
}
