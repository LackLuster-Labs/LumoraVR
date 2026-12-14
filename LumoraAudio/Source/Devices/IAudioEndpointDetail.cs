// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

public interface IAudioEndpointDetail
{
    // on an output monitor thats the outputs device name, same string as the output device setting, else null
    string? ReadsBackOutput { get; }

    // hardware capture like mic or line in, going by the platforms own flag never the name
    bool IsPhysicalInput { get; }
}
