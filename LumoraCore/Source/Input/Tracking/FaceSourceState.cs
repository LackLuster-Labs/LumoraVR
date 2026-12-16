// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Input;

public enum FaceSourceState
{
    Off,
    // on, nothing has come in lately
    Waiting,
    Receiving,
    // another program holds its port
    PortTaken,
    // this machine or runtime has none
    Unavailable,
}
