// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Numerics;
using Lumora.Core.Input;

namespace Lumora.Source.Godot.Input.Drivers;

internal sealed class VrcFaceTrackingData
{
    private const string Prefix = "/avatar/parameters/";
    private const long PacketGraceMs = 3000;

    private static readonly (string Name, MouthShape Shape)[] MouthParameters =
    {
        ("LipPucker", MouthShape.MouthPucker),
        ("MouthSmileLeft", MouthShape.SmileLeft), ("MouthSmileRight", MouthShape.SmileRight),
        ("MouthFrownLeft", MouthShape.FrownLeft), ("MouthFrownRight", MouthShape.FrownRight),
        ("MouthUpperUpLeft", MouthShape.UpperUpLeft), ("MouthUpperUpRight", MouthShape.UpperUpRight),
        ("MouthLowerDownLeft", MouthShape.LowerDownLeft), ("MouthLowerDownRight", MouthShape.LowerDownRight),
        ("LipFunnelUpper", MouthShape.UpperLipOverturn), ("LipFunnelLower", MouthShape.LowerLipOverturn),
        ("LipSuckUpper", MouthShape.UpperLipInside), ("LipSuckLower", MouthShape.LowerLipInside),
        ("MouthRaiserLower", MouthShape.LowerLipOverlay), ("MouthRaiserUpper", MouthShape.UpperLipShrug),
        ("MouthDimpleLeft", MouthShape.DimpleLeft), ("MouthDimpleRight", MouthShape.DimpleRight),
        ("MouthPressLeft", MouthShape.PressLeft), ("MouthPressRight", MouthShape.PressRight),
        ("NoseSneerLeft", MouthShape.NoseSneerLeft), ("NoseSneerRight", MouthShape.NoseSneerRight),
        ("TongueRoll", MouthShape.TongueRoll),
    };

    private static readonly string[] EyeParameters =
    {
        "EyeLeftX", "EyeLeftY", "EyeRightX", "EyeRightY", "EyeOpenLeft", "EyeOpenRight",
        "EyeWideLeft", "EyeWideRight", "EyeSquintLeft", "EyeSquintRight",
        "BrowLowererLeft", "BrowLowererRight", "PupilDilation",
    };

    private static readonly string[] MouthDerived =
    {
        "JawOpen", "MouthClosed", "JawX", "JawZ", "MouthStretchLeft", "MouthStretchRight",
        "CheekPuffSuckLeft", "CheekPuffSuckRight", "MouthUpperX", "MouthLowerX", "TongueOut", "TongueX", "TongueY",
    };

    public static IReadOnlyList<string> Parameters { get; } = BuildParameters();
    private static readonly Dictionary<string, int> Indices = BuildIndices();
    private readonly float[] _values = new float[Parameters.Count];
    private readonly bool[] _received = new bool[Parameters.Count];
    private long _eyesAt;
    private long _mouthAt;
    private bool? _eyesActive;
    private bool? _mouthActive;

    private static string[] BuildParameters()
    {
        var names = new List<string> { "EyeTrackingActive", "LipTrackingActive", "ExpressionTrackingActive" };
        foreach (string name in EyeParameters)
            names.Add("v2/" + name);
        foreach (var parameter in MouthParameters)
            names.Add("v2/" + parameter.Name);
        foreach (string name in MouthDerived)
            names.Add("v2/" + name);
        return names.ToArray();
    }

    private static Dictionary<string, int> BuildIndices()
    {
        var indices = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < Parameters.Count; i++)
        {
            string name = Parameters[i];
            indices.Add(name.StartsWith("v2/", StringComparison.Ordinal) ? name[3..] : name, i);
        }
        return indices;
    }

    public bool Receive(string address, ReadOnlySpan<float> values, long now)
    {
        if (values.Length != 1 || !float.IsFinite(values[0]) || !address.StartsWith(Prefix, StringComparison.Ordinal))
            return false;
        string name = address[Prefix.Length..];
        if (name.StartsWith("v2/", StringComparison.Ordinal))
            name = name[3..];
        else if (name is not ("EyeTrackingActive" or "LipTrackingActive" or "ExpressionTrackingActive"))
            return false;
        if (!Indices.TryGetValue(name, out int index))
            return false;

        float value = Math.Clamp(values[0], -1f, 1f);
        _values[index] = value;
        _received[index] = true;
        if (name == "EyeTrackingActive")
        {
            _eyesActive = value > 0f;
            return true;
        }
        if (name is "LipTrackingActive" or "ExpressionTrackingActive")
        {
            _mouthActive = value > 0f;
            return true;
        }
        if (index < 3 + EyeParameters.Length)
            _eyesAt = now;
        else
            _mouthAt = now;
        return true;
    }

    public void CopyTo(VrcFaceTrackingData other)
    {
        Array.Copy(_values, other._values, _values.Length);
        Array.Copy(_received, other._received, _received.Length);
        other._eyesAt = _eyesAt;
        other._mouthAt = _mouthAt;
        other._eyesActive = _eyesActive;
        other._mouthActive = _mouthActive;
    }

    public void Clear()
    {
        Array.Clear(_values);
        Array.Clear(_received);
        _eyesAt = _mouthAt = 0;
        _eyesActive = _mouthActive = null;
    }

    public bool TryReadEyes(long now, bool senderAlive, out EyeReading reading)
    {
        reading = EyeReading.Open;
        if (_eyesActive == false || !Live(_eyesAt, now, senderAlive))
            return false;
        for (int i = 0; i < 6; i++)
        {
            if (!_received[3 + i])
                return false;
        }

        // these are tangent coordinates in VRCFT's native eye output, not angles - xlinka
        reading.LeftGaze = Vector3.Normalize(new Vector3(Get("EyeLeftX"), Get("EyeLeftY"), -1f));
        reading.RightGaze = Vector3.Normalize(new Vector3(Get("EyeRightX"), Get("EyeRightY"), -1f));
        reading.CombinedGaze = Vector3.Normalize(reading.LeftGaze + reading.RightGaze);
        reading.LeftOpenness = Positive("EyeOpenLeft");
        reading.RightOpenness = Positive("EyeOpenRight");
        reading.LeftWiden = Positive("EyeWideLeft");
        reading.RightWiden = Positive("EyeWideRight");
        reading.LeftSqueeze = Positive("EyeSquintLeft");
        reading.RightSqueeze = Positive("EyeSquintRight");
        reading.LeftFrown = Positive("BrowLowererLeft");
        reading.RightFrown = Positive("BrowLowererRight");
        reading.PupilDilation = Positive("PupilDilation");
        return true;
    }

    public bool MouthLive(long now, bool senderAlive) => _mouthActive != false && Live(_mouthAt, now, senderAlive);

    // unchanged values aren't resent, the OSCQuery peer keeps a still face alive - xlinka
    private static bool Live(long last, long now, bool senderAlive) => last != 0 && (senderAlive || now - last <= PacketGraceMs);

    public void WriteMouth(MouthDevice mouth)
    {
        mouth.ClearWeights();
        foreach (var parameter in MouthParameters)
            mouth.SetWeight(parameter.Shape, Positive(parameter.Name));
        // the jaw and the lips held over it go out apart, the avatar decides how they meet. folding MouthClosed into
        // the jaw left a talking mouth near shut, both read high through speech -xlinka
        mouth.SetWeight(MouthShape.JawOpen, Positive("JawOpen"));
        mouth.SetWeight(MouthShape.MouthClosed, Positive("MouthClosed"));
        Split(mouth, "JawX", MouthShape.JawLeft, MouthShape.JawRight);
        mouth.SetWeight(MouthShape.JawForward, Positive("JawZ"));
        mouth.SetWeight(MouthShape.MouthWide, Average("MouthStretchLeft", "MouthStretchRight"));
        mouth.SetWeight(MouthShape.UpperUp, Average("MouthUpperUpLeft", "MouthUpperUpRight"));
        mouth.SetWeight(MouthShape.LowerDown, Average("MouthLowerDownLeft", "MouthLowerDownRight"));
        float leftPuff = Positive("CheekPuffSuckLeft"), rightPuff = Positive("CheekPuffSuckRight");
        mouth.SetWeight(MouthShape.CheekPuffLeft, leftPuff);
        mouth.SetWeight(MouthShape.CheekPuffRight, rightPuff);
        mouth.SetWeight(MouthShape.CheekPuff, (leftPuff + rightPuff) * 0.5f);
        mouth.SetWeight(MouthShape.CheekSuck, (Math.Max(0f, -Get("CheekPuffSuckLeft")) + Math.Max(0f, -Get("CheekPuffSuckRight"))) * 0.5f);
        Split(mouth, "MouthUpperX", MouthShape.UpperLipLeft, MouthShape.UpperLipRight);
        Split(mouth, "MouthLowerX", MouthShape.LowerLipLeft, MouthShape.LowerLipRight);
        mouth.SetWeight(MouthShape.TongueOut, Positive("TongueOut"));
        mouth.SetWeight(MouthShape.TongueExtend, Positive("TongueOut"));
        Split(mouth, "TongueX", MouthShape.TongueLeft, MouthShape.TongueRight);
        Split(mouth, "TongueY", MouthShape.TongueDown, MouthShape.TongueUp);
        mouth.IsTracking = true;
    }

    private void Split(MouthDevice mouth, string name, MouthShape negative, MouthShape positive)
    {
        float value = Get(name);
        mouth.SetWeight(negative, Math.Max(0f, -value));
        mouth.SetWeight(positive, Math.Max(0f, value));
    }

    private float Get(string name) => _values[Indices[name]];
    private float Positive(string name) => Math.Max(0f, Get(name));
    private float Average(string left, string right) => (Positive(left) + Positive(right)) * 0.5f;
}
