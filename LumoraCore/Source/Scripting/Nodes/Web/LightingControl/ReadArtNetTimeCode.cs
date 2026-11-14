// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Network;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Network/Art-Net/Read Time Code", Capability.Web, Description = "The latest time code a receiver heard, and who sent it. Type: 0 film, 1 EBU, 2 drop frame, 3 SMPTE. Found is false until this machine, handling the receiver, has heard one.",
    Keywords = "artnet, dmx, light, lighting, timecode, smpte, ebu, film, drop frame, clock")]
public sealed class ReadArtNetTimeCode : ReadNode
{
    [return: Port("found")]
    public static bool Run(ArtNetReceiver? receiver, out int hours, out int minutes, out int seconds, out int frames, out int type, out int stream, out string from)
    {
        Networking.ArtNet.ArtNetTimeCode code = default;
        from = string.Empty;
        bool found = receiver != null && receiver.TryReadTimeCode(out code, out from);
        hours = code.Hours;
        minutes = code.Minutes;
        seconds = code.Seconds;
        frames = code.Frames;
        type = code.Type;
        stream = code.Stream;
        return found;
    }
}
