// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Nexus.Transport;

// ONE AVATAR, MANY VIEWERS
// a host handing the same avatar to every viewer over TCP: the link says how much file data it holds unsent, so the
// asset transferer keeps a quarter MB queued per viewer there like it does on UDP rather than up to 16 MB, and world
// changes and join slices go ahead of file data in its window with files taking 4 KB turns. viewers on UDP keep least
// left first, a body only shows once the whole avatar is in so the average viewer is better off. LUMORA_FANOUT=0 puts
// all of it back as it was - xlinka
public static class FanOut
{
    public static readonly bool On = Environment.GetEnvironmentVariable("LUMORA_FANOUT") != "0";
}
