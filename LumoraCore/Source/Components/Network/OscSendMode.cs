// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Network;

public enum OscSendMode
{
    [OldName("SendIndividually")]
    OneByOne,
    [OldName("SendAsBundles")]
    Bundled,
}
