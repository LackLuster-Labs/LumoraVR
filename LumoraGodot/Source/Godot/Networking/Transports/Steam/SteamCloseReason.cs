// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
// compile out on mobile: no Steamworks on Android, a type merely mentioning a Steamworks type can't load -xlinka
#if GODOT_PC

namespace Lumora.Godot.Networking.Transports.Steam;

public enum SteamCloseReason
{
    Undefined,
    ClosedLocally,
    ClosedRemotely,
    LocalProblem,
    ChannelMismatch,
    TransmissionError,
    ReceiveError,
    UnhandledException,
}
#endif
