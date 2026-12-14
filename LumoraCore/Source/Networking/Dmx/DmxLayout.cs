// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Networking.Dmx;

// how a value sits on channels from its start channel. a layout the type can't use reads as Single
public enum DmxLayout
{
    // one channel, three for a color
    Single,

    // two channels high byte first, ints to 65535 or a finer float
    CoarseFine,

    // color only, fourth channel is alpha
    RgbAlpha,

    // color only, fourth channel is white, what r, g and b share
    RgbWhite,

    // two channels low byte first, for fixtures that take fine before coarse
    FineCoarse,
}
