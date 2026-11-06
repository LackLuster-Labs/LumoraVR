// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Networking.ArtNet;

// Targeted = reply only if a universe is in Bottom..Top
public readonly record struct ArtPollPacket(bool Targeted, int Top, int Bottom);
