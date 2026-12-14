// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Osc;

namespace Lumora.Core.Scripting;

public readonly record struct OscMessageHeard(OscMessage? Message, string Path, int Count);
