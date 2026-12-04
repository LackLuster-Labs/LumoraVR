// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.UI;

// published whole from the world thread for the desktop overlay - xlinka
public sealed record LoadingReadout(string Heading, string Subject, string Detail, float Progress,
    bool Failed = false, bool Complete = false);
