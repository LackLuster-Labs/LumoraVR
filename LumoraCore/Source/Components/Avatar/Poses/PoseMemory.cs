// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using System.Text;
using Lumora.Core.Logging;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar;

// a few numbered poses kept with the account, each number its own store key so two machines keeping into different
// numbers both keep theirs. parts sit round where the user stood looking in leg lengths, another body takes them at its
// size and a recall puts them round wherever the user looks then. p1 poses sat round the root and still do -xlinka
public static class PoseMemory
{
    public const int Count = 4;
    public const string KeyPrefix = "Engine.Pose.Memory.";

    private const string Version = "p2";
    private const string RootVersion = "p1";
    private const int Numbers = 38;
    // a stored part past this many leg lengths off the root is a broken value, not a pose -xlinka
    private const float FarthestPart = 20f;

    public sealed class Pose
    {
        public bool HeadPosed;
        // parts round the view's floor point turned to the way it looked, else round the root
        public bool AroundView = true;
        public float3 Hips, Head, LeftFoot, RightFoot, LeftKnee, RightKnee;
        public bool LeftKneeSet, RightKneeSet;
        public floatQ Swing = floatQ.Identity, HipsTurn = floatQ.Identity, HeadTurn = floatQ.Identity;
        public floatQ LeftFootTurn = floatQ.Identity, RightFootTurn = floatQ.Identity;
    }

    public static bool Follows(string key) => key.StartsWith(KeyPrefix, StringComparison.Ordinal);

    public static string KeyOf(int number) => KeyPrefix + number.ToString(CultureInfo.InvariantCulture);

    public static bool Has(int number) => Read(number) != null;

    // null for an empty number or one that does not read as a pose -xlinka
    public static Pose? Read(int number)
    {
        if (number < 1 || number > Count)
            return null;
        string text;
        try
        {
            text = Settings.ReadValue<string>(KeyOf(number), string.Empty) ?? string.Empty;
        }
        catch (Exception ex)
        {
            Logger.Warn($"PoseMemory: failed to read {number}: {ex.Message}");
            return null;
        }
        return Parse(text);
    }

    public static bool Write(int number, Pose pose)
    {
        if (number < 1 || number > Count || pose == null)
            return false;
        try
        {
            Settings.WriteValue(KeyOf(number), Format(pose));
            return true;
        }
        catch (Exception ex)
        {
            // no writable profile, the pose is lost and nothing else -xlinka
            Logger.Warn($"PoseMemory: failed to write {number}: {ex.Message}");
            return false;
        }
    }

    internal static string Format(Pose pose)
    {
        var text = new StringBuilder(Version.Length + Numbers * 8);
        text.Append(pose.AroundView ? Version : RootVersion).Append(';');
        text.Append(pose.HeadPosed ? '1' : '0').Append(pose.LeftKneeSet ? '1' : '0').Append(pose.RightKneeSet ? '1' : '0');
        foreach (var v in new[] { pose.Hips, pose.Head, pose.LeftFoot, pose.RightFoot, pose.LeftKnee, pose.RightKnee })
            Put(text, v.x, v.y, v.z);
        foreach (var q in new[] { pose.Swing, pose.HipsTurn, pose.HeadTurn, pose.LeftFootTurn, pose.RightFootTurn })
            Put(text, q.x, q.y, q.z, q.w);
        return text.ToString();
    }

    private static void Put(StringBuilder text, params float[] values)
    {
        foreach (float value in values)
            text.Append(';').Append(value.ToString("0.####", CultureInfo.InvariantCulture));
    }

    internal static Pose? Parse(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return null;
        var parts = text.Split(';');
        if (parts.Length != Numbers + 2 || (parts[0] != Version && parts[0] != RootVersion) || parts[1].Length != 3)
            return null;
        var flags = parts[1];
        var numbers = new float[Numbers];
        for (int i = 0; i < Numbers; i++)
        {
            if (!float.TryParse(parts[i + 2], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i]) || !float.IsFinite(numbers[i]))
                return null;
        }
        int at = 0;
        float3 Point()
        {
            var v = new float3(numbers[at], numbers[at + 1], numbers[at + 2]);
            at += 3;
            return v;
        }
        floatQ Turn()
        {
            var q = new floatQ(numbers[at], numbers[at + 1], numbers[at + 2], numbers[at + 3]);
            at += 4;
            float length = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            return length > 0.25f ? q.Normalized : floatQ.Identity;
        }
        var pose = new Pose
        {
            AroundView = parts[0] == Version,
            HeadPosed = flags[0] == '1',
            LeftKneeSet = flags[1] == '1',
            RightKneeSet = flags[2] == '1',
            Hips = Point(),
            Head = Point(),
            LeftFoot = Point(),
            RightFoot = Point(),
            LeftKnee = Point(),
            RightKnee = Point(),
        };
        pose.Swing = Turn();
        pose.HipsTurn = Turn();
        pose.HeadTurn = Turn();
        pose.LeftFootTurn = Turn();
        pose.RightFootTurn = Turn();
        foreach (var v in new[] { pose.Hips, pose.Head, pose.LeftFoot, pose.RightFoot, pose.LeftKnee, pose.RightKnee })
        {
            if (v.LengthSquared > FarthestPart * FarthestPart)
                return null;
        }
        return pose;
    }
}
