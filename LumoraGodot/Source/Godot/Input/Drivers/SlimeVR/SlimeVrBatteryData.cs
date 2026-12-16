// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Buffers.Binary;

namespace Lumora.Source.Godot.Input.Drivers;

// the battery part of SlimeVRs server protocol, read straight off the FlatBuffer. a table starts with an offset back to
// its field list, and a field missing from that list was never reported - xlinka
internal static class SlimeVrBatteryData
{
    // the OSC points are worked out on a body, the battery is in the tracker strapped to one part of it. for each of the
    // eight points the parts that carry it, the closest first. body part numbers from the servers protocol
    private static readonly byte[][] PartsOfPoint =
    {
        new byte[] { 5, 4 },
        new byte[] { 10, 8 },
        new byte[] { 11, 9 },
        new byte[] { 6 },
        new byte[] { 7 },
        new byte[] { 22, 3 },
        new byte[] { 16 },
        new byte[] { 17 },
    };

    private const int MostDevices = 64;
    private const int MostTrackersEach = 16;
    private const byte DataFeedUpdate = 3;

    // MessageBundle > DataFeedMessageHeader > PollDataFeed > DataFeedConfig > DeviceDataMask > TrackerDataMask. asks once
    // for every device with which part each of its trackers is on, nothing about rotations and nothing that keeps coming
    public static readonly byte[] Request =
    {
        4, 0, 0, 0, 218, 255, 255, 255, 4, 0, 0, 0, 1, 0, 0, 0, 12, 0, 0, 0, 8, 0, 14, 0, 7, 0, 8, 0,
        8, 0, 0, 0, 0, 0, 0, 1, 12, 0, 0, 0, 0, 0, 6, 0, 8, 0, 4, 0, 6, 0, 0, 0, 12, 0, 0, 0,
        8, 0, 8, 0, 0, 0, 4, 0, 8, 0, 0, 0, 12, 0, 0, 0, 8, 0, 12, 0, 8, 0, 7, 0, 8, 0, 0, 0,
        0, 0, 0, 1, 12, 0, 0, 0, 8, 0, 8, 0, 7, 0, 6, 0, 8, 0, 0, 0, 0, 0, 1, 1,
    };

    // level 0..1 for each of the eight points, -1 where no tracker on that part reports one. false when it is no such answer
    public static bool TryRead(ReadOnlySpan<byte> data, Span<float> levels)
    {
        levels.Fill(-1f);
        Span<float> parts = stackalloc float[256];
        parts.Fill(-1f);
        try
        {
            if (data.Length < 8)
                return false;
            bool any = false;
            int bundle = Follow(data, 0);
            foreach (int header in Tables(data, bundle, 0, 16))
            {
                int type = Field(data, header, 0);
                int message = Field(data, header, 1);
                if (type == 0 || message == 0 || data[type] != DataFeedUpdate)
                    continue;
                any = true;
                foreach (int device in Tables(data, Follow(data, message), 0, MostDevices))
                    ReadDevice(data, device, parts);
            }
            if (!any)
                return false;
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException)
        {
            levels.Fill(-1f);
            return false;
        }
        for (int point = 0; point < PartsOfPoint.Length && point < levels.Length; point++)
        {
            foreach (byte part in PartsOfPoint[point])
            {
                if (parts[part] < 0f)
                    continue;
                levels[point] = parts[part];
                break;
            }
        }
        return true;
    }

    private static void ReadDevice(ReadOnlySpan<byte> data, int device, Span<float> parts)
    {
        int status = Field(data, device, 3);
        if (status == 0)
            return;
        int percentAt = Field(data, Follow(data, status), 6);
        if (percentAt == 0 || data[percentAt] > 100)
            return;
        float level = data[percentAt] / 100f;
        foreach (int tracker in Tables(data, device, 4, MostTrackersEach))
        {
            // 1 disconnected, 4 failed, 6 timed out, the last level it gave is stale
            int state = Field(data, tracker, 2);
            if (state != 0 && data[state] is 1 or 4 or 6)
                continue;
            int info = Field(data, tracker, 1);
            if (info == 0)
                continue;
            int part = Field(data, Follow(data, info), 1);
            if (part == 0 || data[part] == 0)
                continue;
            ref float known = ref parts[data[part]];
            known = known < 0f ? level : MathF.Min(known, level);
        }
    }

    private static int Follow(ReadOnlySpan<byte> data, int at)
        => checked(at + (int)BinaryPrimitives.ReadUInt32LittleEndian(data[at..]));

    // where a field of that table starts, 0 for one it does not have
    private static int Field(ReadOnlySpan<byte> data, int table, int index)
    {
        int list = table - BinaryPrimitives.ReadInt32LittleEndian(data[table..]);
        int slot = 4 + index * 2;
        if (slot + 2 > BinaryPrimitives.ReadUInt16LittleEndian(data[list..]))
            return 0;
        int offset = BinaryPrimitives.ReadUInt16LittleEndian(data[(list + slot)..]);
        return offset == 0 ? 0 : table + offset;
    }

    private static List<int> Tables(ReadOnlySpan<byte> data, int table, int index, int most)
    {
        var tables = new List<int>();
        int at = Field(data, table, index);
        if (at == 0)
            return tables;
        int vector = Follow(data, at);
        long count = BinaryPrimitives.ReadUInt32LittleEndian(data[vector..]);
        for (int i = 0; i < System.Math.Min(count, most); i++)
            tables.Add(Follow(data, vector + 4 + i * 4));
        return tables;
    }
}
