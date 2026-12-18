// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;

namespace Lumora.Device.Shared;

internal static class Files
{
    // root only files throw, a missing one is null, both just mean nothing to send
    public static string? ReadFirstLine(string path)
    {
        try
        {
            if (!File.Exists(path))
                return null;
            using var reader = new StreamReader(path);
            return reader.ReadLine()?.Trim();
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static string? ReadAll(string path, int max = 1 << 16)
    {
        try
        {
            if (!File.Exists(path))
                return null;
            using var reader = new StreamReader(path);
            var buffer = new char[max];
            int read = reader.ReadBlock(buffer, 0, max);
            return new string(buffer, 0, read);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
