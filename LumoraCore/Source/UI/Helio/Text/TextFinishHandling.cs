// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;

namespace Helio.UI;

public enum TextFinishHandling
{
    [OldName("LeaveAsIs")]
    Keep,

    [OldName("NullOnEmpty")]
    EmptyBecomesNull,

    [OldName("NullOnWhitespace")]
    BlankBecomesNull,
}
