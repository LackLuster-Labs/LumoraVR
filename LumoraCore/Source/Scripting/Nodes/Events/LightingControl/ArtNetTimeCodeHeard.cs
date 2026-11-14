// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Scripting;

public readonly record struct ArtNetTimeCodeHeard(int Hours, int Minutes, int Seconds, int Frames, int Type, int Stream, string From);
