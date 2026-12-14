// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Numerics;

namespace Lumora.Script;

// Handle NaN before casting; cast behavior differs across platforms. - xlinka
internal static class Saturate
{
    public static T Whole<T>(double value) where T : IBinaryInteger<T>
        => double.IsNaN(value) ? T.Zero : T.CreateSaturating(value);
}
