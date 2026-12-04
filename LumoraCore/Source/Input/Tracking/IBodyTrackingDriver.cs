// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Input;

public interface IBodyTrackingDriver
{
    BodyTrackingSource Source { get; }
    BodyTrackingState State { get; }
    int TrackedCount { get; }
    string? Error { get; }
}
