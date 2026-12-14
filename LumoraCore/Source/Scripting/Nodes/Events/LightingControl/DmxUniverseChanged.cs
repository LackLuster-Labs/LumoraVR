// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Scripting;

// first and last channel that changed since the last fire, 1..512
public readonly record struct DmxUniverseChanged(int Universe, int FirstChannel, int LastChannel);
