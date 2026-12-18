// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Device;

// board makers ship placeholder serials and uuids by the thousand. sending one would tie strangers together, so
// they never leave. the server also skips any value too many accounts share, this is the first line - xlinka
public static class DeviceJunk
{
    private static readonly HashSet<string> Placeholders = new(StringComparer.Ordinal)
    {
        "TOBEFILLEDBYO.E.M.", "TOBEFILLEDBYOEM", "DEFAULTSTRING", "NONE", "NOTSPECIFIED", "NOTAPPLICABLE",
        "SYSTEMSERIALNUMBER", "BASEBOARDSERIALNUMBER", "CHASSISSERIALNUMBER", "SERIALNUMBER", "SERIAL", "O.E.M.",
        "OEM", "INVALID", "N/A", "NA", "NULL", "UNKNOWN", "EMPTY", "DEFAULT", "0123456789", "123456789", "1234567890",
        "12345678", "SYSTEMPRODUCTNAME", "XXXXXXXXXX",
        "03000200-0400-0500-0006-000700080009", "00020003-0004-0005-0006-000700080009",
        "12345678-1234-5678-90AB-CDDEEFAABBCC", "4C4C4544-0000-0000-0000-000000000000",
        "020000000001", "000000000000", "FFFFFFFFFFFF",
    };

    public static bool IsJunk(string normalised)
    {
        if (normalised.Length < 4)
            return true;
        if (Placeholders.Contains(normalised))
            return true;
        if (normalised.StartsWith("TOBEFILLED", StringComparison.Ordinal) || normalised.Contains("O.E.M", StringComparison.Ordinal))
            return true;
        // all one character once the separators are gone, the zero and ff uuids and the like
        char first = '\0';
        bool same = true;
        foreach (char c in normalised)
        {
            if (c is '-' or ':' or '_' or '.' or ' ')
                continue;
            if (first == '\0')
                first = c;
            else if (c != first)
            {
                same = false;
                break;
            }
        }
        return same;
    }

    // locally administered bit set means software picked the address (vpn, hyper-v, randomised wifi), worthless
    public static bool IsLocalMac(ReadOnlySpan<byte> address)
        => address.Length != 6 || (address[0] & 0x02) != 0 || (address[0] & 0x01) != 0;
}
