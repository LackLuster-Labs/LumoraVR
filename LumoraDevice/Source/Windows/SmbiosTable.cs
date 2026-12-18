// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Text;

namespace Lumora.Device.Windows;

// the raw firmware table: 8 byte header then structures of type, length, handle, formatted bytes and a string set
// ending in two zeros. string fields hold a 1 based index into that set, 0 = no string
internal sealed class SmbiosTable
{
    public string? SystemUuid;
    public string? SystemSerial;
    public string? SystemProduct;
    public string? BoardSerial;
    public string? BoardProduct;

    public static SmbiosTable? Read()
    {
        uint size = WindowsNative.GetSystemFirmwareTable(WindowsNative.FirmwareRsmb, 0, null, 0);
        if (size == 0 || size > 1 << 20)
            return null;
        var raw = new byte[size];
        if (WindowsNative.GetSystemFirmwareTable(WindowsNative.FirmwareRsmb, 0, raw, size) != size || size < 8)
            return null;
        int length = BitConverter.ToInt32(raw, 4);
        if (length <= 0 || length > raw.Length - 8)
            length = raw.Length - 8;
        return Parse(raw.AsSpan(8, length));
    }

    public static SmbiosTable Parse(ReadOnlySpan<byte> table)
    {
        var result = new SmbiosTable();
        int at = 0;
        while (at + 4 <= table.Length)
        {
            byte type = table[at];
            byte length = table[at + 1];
            if (length < 4 || at + length > table.Length)
                break;
            var formatted = table.Slice(at, length);
            int strings = at + length;
            int end = strings;
            while (end + 1 < table.Length && !(table[end] == 0 && table[end + 1] == 0))
                end++;
            var set = table.Slice(strings, Math.Max(0, end - strings));

            if (type == 1)
            {
                result.SystemProduct = Text(formatted, set, 5);
                result.SystemSerial = Text(formatted, set, 7);
                if (length >= 24)
                    result.SystemUuid = new Guid(formatted.Slice(8, 16)).ToString("D");
            }
            else if (type == 2)
            {
                result.BoardProduct = Text(formatted, set, 5);
                result.BoardSerial = Text(formatted, set, 7);
            }
            else if (type == 127)
            {
                break;
            }
            at = end + 2;
        }
        return result;
    }

    private static string? Text(ReadOnlySpan<byte> formatted, ReadOnlySpan<byte> set, int offset)
    {
        if (offset >= formatted.Length)
            return null;
        int index = formatted[offset];
        if (index == 0)
            return null;
        int start = 0;
        for (int i = 1; i <= index; i++)
        {
            int stop = set.Slice(start).IndexOf((byte)0);
            if (stop < 0)
                stop = set.Length - start;
            if (i == index)
                return Encoding.ASCII.GetString(set.Slice(start, stop));
            start += stop + 1;
            if (start >= set.Length)
                return null;
        }
        return null;
    }
}
