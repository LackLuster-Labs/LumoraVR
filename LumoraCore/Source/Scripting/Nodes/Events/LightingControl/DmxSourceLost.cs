// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Scripting;

// Stopped = the source said so itself, the sACN no-fault stop. Art-Net has no such flag so its always false there
public readonly record struct DmxSourceLost(string Address, string Name, bool Stopped);
