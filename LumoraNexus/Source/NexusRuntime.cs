// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Nexus;

// values fixed for the process only, Nexus sits below the engine and the host pushes these at startup
// anything that can change during a session belongs behind a provider on the type that needs it -xlinka
public static class NexusRuntime
{
    // set by the host at startup. the placeholder only shows if a transport ran before the engine came up
    public static string AppVersion { get; set; } = "0.0.0-unknown";
}
