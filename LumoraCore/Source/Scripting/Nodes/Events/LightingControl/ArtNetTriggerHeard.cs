// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Scripting;

public readonly record struct ArtNetTriggerHeard(int Key, int SubKey, int Maker, string From);
