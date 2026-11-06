// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Networking.ArtNet;

// ART-NET 4 ON THE WIRE
// one port for both ends. universes are 0-based Port-Addresses -xlinka
public static class ArtNetProtocol
{
    public const int StandardPort = 6454;
    public const int Revision = 14;
    public const int MaxUniverse = 32767;

    public const ushort OpPoll = 0x2000;
    public const ushort OpPollReply = 0x2100;
    public const ushort OpDiagData = 0x2300;
    public const ushort OpCommand = 0x2400;
    public const ushort OpDmx = 0x5000;
    public const ushort OpNzs = 0x5100;
    public const ushort OpSync = 0x5200;
    public const ushort OpAddress = 0x6000;
    public const ushort OpTodRequest = 0x8000;
    public const ushort OpTodData = 0x8100;
    public const ushort OpRdm = 0x8300;
    public const ushort OpTimeCode = 0x9700;
    public const ushort OpTrigger = 0x9900;

    // trigger/command for all makers, meaning defined by the protocol
    public const int AnyMaker = 0xFFFF;

    public const int MaxTextLength = 512;

    public const int MaxTimeCodeType = 3;

    // keys under AnyMaker: 0 key press, 1 macro, 2 soft key, 3 show
    public const int MaxTriggerKey = 3;

    public const byte StartCodeRdm = 0xCC;

    // unregistered product OEM code, until a registered one replaces it
    public const ushort OemCode = 0x00FF;

    public static int Port => StandardPort;

    public static bool IsUniverse(int universe) => universe is >= 0 and <= MaxUniverse;
}
