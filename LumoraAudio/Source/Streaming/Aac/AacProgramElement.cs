// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Audio;

// one front, side or back entry of a program config element, a channel pair or a single channel by instance tag
internal readonly record struct AacProgramElement(bool Pair, int Tag);
