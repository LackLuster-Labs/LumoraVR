// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Core.Networking.Osc;

namespace Lumora.Source.Godot.Input.Drivers;

internal static class SlimeVrProtocol
{
    private const float Degrees = 180f / MathF.PI;
    private const string Prefix = "/tracking/trackers/";

    // trackers 1 to 8 land on 0 to 7, the sender's own head on this slot after them
    public const int Head = 8;

    public static bool TryServer(string text, out IPAddress address)
    {
        address = IPAddress.None;
        if (!IPAddress.TryParse(text, out var parsed) || parsed.AddressFamily != AddressFamily.InterNetwork)
            return false;
        var bytes = parsed.GetAddressBytes();
        bool local = bytes[0] == 127 || bytes[0] == 10
            || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
            || (bytes[0] == 192 && bytes[1] == 168)
            || (bytes[0] == 169 && bytes[1] == 254);
        if (!local || bytes[3] == 255)
            return false;
        address = parsed;
        return true;
    }

    // this machine's own IPv4 addresses. reading the interfaces can block, call it off the frame - xlinka
    public static HashSet<IPAddress> OwnAddresses()
    {
        var own = new HashSet<IPAddress>();
        try
        {
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up)
                    continue;
                foreach (var unicast in adapter.GetIPProperties().UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily == AddressFamily.InterNetwork)
                        own.Add(unicast.Address);
                }
            }
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException or NotImplementedException)
        {
        }
        return own;
    }

    // a server on this machine sends from loopback or from any of its own addresses, whichever one was typed on
    // either side
    public static bool SameSender(IPAddress sender, IPAddress server, HashSet<IPAddress>? own)
    {
        if (sender.Equals(server))
            return true;
        return Here(sender, own) && Here(server, own);
    }

    private static bool Here(IPAddress address, HashSet<IPAddress>? own)
        => IPAddress.IsLoopback(address) || (own != null && own.Contains(address));

    public static bool TryAddress(string address, out int index, out bool rotation)
    {
        index = -1;
        rotation = false;
        if (!address.StartsWith(Prefix, StringComparison.Ordinal))
            return false;
        var tail = address.AsSpan(Prefix.Length);
        int slash = tail.IndexOf('/');
        if (slash <= 0)
            return false;
        var name = tail[..slash];
        var kind = tail[(slash + 1)..];
        rotation = kind.SequenceEqual("rotation".AsSpan());
        if (!rotation && !kind.SequenceEqual("position".AsSpan()))
            return false;
        if (name.SequenceEqual("head".AsSpan()))
        {
            index = Head;
            return true;
        }
        if (name.Length != 1 || name[0] is < '1' or > '8')
            return false;
        index = name[0] - '1';
        return true;
    }

    public static TrackerRole Role(int index) => index switch
    {
        0 => TrackerRole.Waist,
        1 => TrackerRole.LeftFoot,
        2 => TrackerRole.RightFoot,
        3 => TrackerRole.LeftKnee,
        4 => TrackerRole.RightKnee,
        5 => TrackerRole.Chest,
        6 => TrackerRole.LeftElbow,
        7 => TrackerRole.RightElbow,
        _ => TrackerRole.None,
    };

    public static bool Finite(float3 value)
        => float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

    public static bool ValidRotation(floatQ value)
    {
        float length = value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w;
        return float.IsFinite(length) && length > 1e-8f;
    }

    public static float3 Position(float3 value) => new(value.x, value.y, -value.z);

    public static floatQ Rotation(float3 degrees)
    {
        var q = floatQ.Euler((degrees.y % 360f) / Degrees, (degrees.x % 360f) / Degrees, (degrees.z % 360f) / Degrees);
        return new floatQ(-q.x, -q.y, q.z, q.w);
    }

    // heading about straight up for a raw tracking pose, 0 looking down -z, positive turning left
    public static float Yaw(floatQ rotation)
    {
        float3 forward = rotation * new float3(0f, 0f, -1f);
        if (forward.x * forward.x + forward.z * forward.z < 1e-8f)
        {
            // looking straight up or down the heading comes off where the top of the head points
            float3 up = rotation * float3.Up;
            forward = forward.y > 0f ? -up : up;
        }
        return MathF.Atan2(-forward.x, -forward.z);
    }

    public static float Wrap(float radians)
    {
        radians %= MathF.Tau;
        if (radians > MathF.PI)
            radians -= MathF.Tau;
        else if (radians < -MathF.PI)
            radians += MathF.Tau;
        return radians;
    }

    public static OscMessage Pose(string address, float3 position, floatQ rotation)
    {
        position = Position(position);
        var angles = EulerDegrees(new floatQ(-rotation.x, -rotation.y, rotation.z, rotation.w));
        return new OscMessage(address,
            OscArgument.Float(position.x), OscArgument.Float(position.y), OscArgument.Float(position.z),
            OscArgument.Float(angles.x), OscArgument.Float(angles.y), OscArgument.Float(angles.z));
    }

    private static float3 EulerDegrees(floatQ rotation)
    {
        double x = rotation.x, y = rotation.y, z = rotation.z, w = rotation.w;
        double inverse = 1d / System.Math.Sqrt(x * x + y * y + z * z + w * w);
        x *= inverse; y *= inverse; z *= inverse; w *= inverse;
        double m10 = 2d * (x * y + w * z);
        double m11 = 1d - 2d * (x * x + z * z);
        // float asin loses the remaining pitch near 90 degrees so keep the matrix in doubles - xlinka
        double cosine = System.Math.Sqrt(m10 * m10 + m11 * m11);
        double pitch = System.Math.Atan2(2d * (w * x - y * z), cosine);
        double yaw, roll;
        if (cosine > 1e-10d)
        {
            yaw = System.Math.Atan2(2d * (x * z + w * y), 1d - 2d * (x * x + y * y));
            roll = System.Math.Atan2(m10, m11);
        }
        else
        {
            yaw = System.Math.Atan2(2d * (w * y - x * z), 1d - 2d * (y * y + z * z));
            roll = 0d;
        }
        return new float3((float)(pitch * (180d / System.Math.PI)),
            (float)(yaw * (180d / System.Math.PI)), (float)(roll * (180d / System.Math.PI)));
    }
}
